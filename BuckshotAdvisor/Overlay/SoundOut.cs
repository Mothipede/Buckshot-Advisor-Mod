using System.Diagnostics;
using System.Runtime.InteropServices;
using BuckshotAdvisor.Core.Overlay;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Plays the overlay's sounds (built in, see <see cref="Sounds"/>) through Windows' own PlaySound.
/// That plays one sound at a time, so a new sound is mixed over what's left of the one still
/// playing: a click doesn't cut off the clink before it. Silent until the advisor says how loud the
/// game is, and silent again when the game goes away; a pop-up's blip that comes before the game's
/// volume waits for it (see <see cref="EarlyCue"/>).
/// </summary>
internal sealed class SoundOut : IDisposable
{
    // Clock for working out how much of the current sound has played.
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private GCHandle _playing;     // the WAV being played: PlaySound reads it from memory
    private short[] _samples = []; // its samples, for mixing the next sound over what's left
    private long _startedMs;       // when it started, on _clock
    // The game's volume, 0 to 1.
    private double _volume;
    private bool _volumeHeard;     // the advisor has said how loud the game is, at least once
    // Holds a pop-up blip that came before the volume was known.
    private readonly EarlyCue _earlyPopup = new();

    /// <summary>The game's volume, 0 to 1. The first one plays a pop-up's blip that was waiting for it.</summary>
    public double Volume
    {
        get => _volume;
        set
        {
            _volume = value;
            // Only the first volume releases a waiting blip.
            if (_volumeHeard) return;
            _volumeHeard = true;
            if (_earlyPopup.Release(_clock.ElapsedMilliseconds)) Play(SoundCue.Popup);
        }
    }

    /// <summary>The panel's mute button: nothing plays while set, whatever the volume, but the GOD hum.</summary>
    public bool Muted { get; set; }

    /// <summary>
    /// Plays <paramref name="cue"/> over what's left of the sound playing now; with
    /// <paramref name="afterMs"/>, after it instead, that many milliseconds after it ends; with
    /// <paramref name="inMs"/>, over it but that many milliseconds from now. With <paramref name="then"/>,
    /// that cue follows it <paramref name="thenGapMs"/> after it ends, in the same go: a second Play
    /// straight after would restart the sound and could repeat the start of the first.
    /// </summary>
    public void Play(SoundCue cue, int? afterMs = null, int inMs = 0, SoundCue? then = null, int thenGapMs = 0)
    {
        if (cue == SoundCue.Popup && !_volumeHeard) { _earlyPopup.Hold(_clock.ElapsedMilliseconds); return; } // the mod-update pop-up can beat the volume
        if ((Muted && cue != SoundCue.God) || Volume < 0.01) return;
        int take = Random.Shared.Next(Sounds.Variants(cue)); // a few cues have two takes, for variety
        // How far into the current sound we are, in samples.
        var next = Sounds.Samples(cue, take, Volume);
        if (then is { } after)
            next = Sounds.Append(next, 0, Sounds.Samples(after, Random.Shared.Next(Sounds.Variants(after)), Volume), thenGapMs * Sounds.SampleRate / 1000);
        // Mix the new sound over the rest of the old one if it's still going, or queue it after.
        int played = Sounds.SamplesPlayed(_clock.ElapsedMilliseconds - _startedMs);
        var samples = inMs > 0 ? Sounds.Mix(_samples, played, next, inMs * Sounds.SampleRate / 1000)
            : played >= _samples.Length ? next
            : afterMs is { } gap ? Sounds.Append(_samples, played, next, gap * Sounds.SampleRate / 1000)
            : Sounds.Mix(_samples, played, next);
        // Stop the old one and start the new.
        Stop();
        _samples = samples;
        // Pin the WAV so PlaySound can read it from memory.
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
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _volume = 0; } // no sound on this PC
    }

    private void Stop()
    {
        // Silence whatever is playing and unpin its WAV.
        if (!_playing.IsAllocated) return;
        try { PlaySound(IntPtr.Zero, IntPtr.Zero, 0); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        _playing.Free();
    }

    public void Dispose() => Stop();
}
