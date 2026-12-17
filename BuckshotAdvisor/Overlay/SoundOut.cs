using System.Diagnostics;
using System.Runtime.InteropServices;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Plays the overlay's sounds (built in, see <see cref="Sounds"/>) through Windows' own PlaySound.
/// That plays one sound at a time, so a new sound is mixed over what's left of the one still
/// playing: a click doesn't cut off the clink before it. Silent until the advisor says how loud the
/// game is, and silent again when the game goes away.
/// </summary>
internal sealed class SoundOut : IDisposable
{
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004;

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private GCHandle _playing;             // the WAV being played: PlaySound reads it from memory
    private short[] _samples = [];         // its samples, and when it started
    private long _startedMs;

    /// <summary>The game's volume, 0 to 1.</summary>
    public double Volume { get; set; }

    public void Play(SoundCue cue)
    {
        if (Volume < 0.01) return;
        int take = Random.Shared.Next(Sounds.Variants(cue)); // a few cues have two takes, for variety
        var next = Sounds.Samples(cue, take, Volume);
        int played = (int)((_clock.ElapsedMilliseconds - _startedMs) * Sounds.SampleRate / 1000);
        var samples = played < _samples.Length ? Sounds.Mix(_samples, played, next) : next;
        Stop();
        _samples = samples;
        _startedMs = _clock.ElapsedMilliseconds;
        _playing = GCHandle.Alloc(Sounds.ToWav(samples), GCHandleType.Pinned);
        try
        {
            // PlaySound can refuse while the audio device is still waking up or was just switched:
            // try once more, then just this sound is skipped (the next one tries afresh).
            const uint flags = SND_ASYNC | SND_MEMORY | SND_NODEFAULT;
            if (!PlaySound(_playing.AddrOfPinnedObject(), IntPtr.Zero, flags))
            {
                PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
                if (!PlaySound(_playing.AddrOfPinnedObject(), IntPtr.Zero, flags)) _samples = [];
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Volume = 0; } // no sound on this PC
    }

    private void Stop()
    {
        if (!_playing.IsAllocated) return;
        try { PlaySound(IntPtr.Zero, IntPtr.Zero, 0); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        _playing.Free();
    }

    public void Dispose() => Stop();
}
