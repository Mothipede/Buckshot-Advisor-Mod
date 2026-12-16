using System.Runtime.InteropServices;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Plays the overlay's sounds (made by <see cref="Sounds"/>) through Windows' own PlaySound, one at
/// a time: a new one cuts off the last, which suits clicks and blips. Silent until the advisor says
/// how loud the game is, and silent again when the game goes away.
/// </summary>
internal sealed class SoundOut : IDisposable
{
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004;

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    private readonly Dictionary<SoundCue, (double Volume, byte[] Wav)> _made = [];
    private GCHandle _playing; // the WAV being played: PlaySound reads it from memory while it plays

    /// <summary>The game's volume, 0 to 1.</summary>
    public double Volume { get; set; }

    public void Play(SoundCue cue)
    {
        if (Volume <= 0) return;
        if (!_made.TryGetValue(cue, out var made) || made.Volume != Volume)
        {
            if (Sounds.Wav(cue, Volume) is not { } wav) return;
            _made[cue] = made = (Volume, wav);
        }
        Stop();
        _playing = GCHandle.Alloc(made.Wav, GCHandleType.Pinned);
        try { PlaySound(_playing.AddrOfPinnedObject(), IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT); }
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
