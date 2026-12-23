using System.Reflection;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>The overlay's few sounds (see <see cref="Sounds"/>).</summary>
public enum SoundCue
{
    /// <summary>A screw turns a notch: a metal scrape or a thread grind (one of two, at random).</summary>
    ScrewTurn,
    /// <summary>A screw comes out: a thick, dull pop.</summary>
    ScrewOut,
    /// <summary>A falling screw leaves the bottom of the screen: a soft, distant clink.</summary>
    ScrewGone,
    /// <summary>The last screw is out and the panel lets go: a toggle snap.</summary>
    PlateDrop,
    /// <summary>The falling panel leaves the bottom of the screen: a distant steel landing or a heavy thud (one of two).</summary>
    PlateGone,
    /// <summary>The cheat switch's lever snapping over: a quick rush into a hard mechanical click (one of two).</summary>
    SwitchSnap,
    /// <summary>The cheat switch, just after its snap: an arc's crackle.</summary>
    Switch,
    /// <summary>The put-back button going in: the rubber cap's soft bump and the steel dome under it snapping flat.</summary>
    PutBackPress,
    /// <summary>The put-back button let go: the dome popping back up, a higher, lighter snap.</summary>
    PutBackRelease,
    /// <summary>The put-back button, just after its release: a clang played backwards.</summary>
    PutBack,
    /// <summary>
    /// The five title bar buttons (mute, info, eye, expand, minimise), the stats window's show and hide
    /// buttons and the pop-ups' buttons: a small tick (one of two).
    /// </summary>
    Button,
    /// <summary>A shot went your way against the odds: a short, higher buzzer.</summary>
    Lucky,
    /// <summary>A shot went against you against the odds: a gritty wrong-answer buzzer.</summary>
    Unlucky,
    /// <summary>GOD on the waiver or from the box: a sub-bass drone.</summary>
    God,
    /// <summary>
    /// A pop-up comes up (mod update, game updated): a deep, growling "dun, din" like an old computer's,
    /// the second note a fourth up.
    /// </summary>
    Popup,
    /// <summary>The mouse came onto a button, a hover spot, or another move in the stats window: a tiny, quiet tap.</summary>
    HoverTick,
}

/// <summary>
/// The overlay's sounds: short 16-bit mono WAVs built into the app. They were made in code by the
/// scripts in tools/sounds (sine waves, noise and filters, no recorded samples, so nothing to
/// license) and picked and levelled by ear; the levels are in the files. On top of that they play at
/// the game's own volume (see the bridge's "volume" message): turn the game down or mute it and they
/// follow. There is no slider of their own.
///
/// How a sound gets played: the bridge reads the game's master volume (<c>_watch_volume</c> in
/// advisor_bridge.gd) and sends it as a <see cref="Bridge.VolumeMessage"/>; <c>LiveMode</c> passes
/// it to <see cref="IAdviceSink.SetVolume"/>, and <see cref="OverlayProcessSink"/> on to the overlay
/// (<see cref="OverlayMessage.ForVolume"/>), whose <c>SoundOut</c> plays at that volume. The overlay
/// plays the screw, panel, switch, button, pop-up and hover-tick cues itself (<c>OverlayForm</c>, <c>HatchStage</c>);
/// lucky, unlucky and GOD come from <c>LiveMode</c> through <see cref="IAdviceSink.PlayCue"/>.
/// </summary>
public static class Sounds
{
    // Each cue and its WAV file names (built into the app); a cue with two picks one at random.
    private static readonly Dictionary<SoundCue, string[]> Files = new()
    {
        [SoundCue.ScrewTurn] = ["screw-turn-1", "screw-turn-2"],
        [SoundCue.ScrewOut] = ["screw-out"],
        [SoundCue.ScrewGone] = ["screw-gone"],
        [SoundCue.PlateDrop] = ["plate-drop"],
        [SoundCue.PlateGone] = ["plate-gone-1", "plate-gone-2"],
        [SoundCue.SwitchSnap] = ["switch-snap-1", "switch-snap-2"],
        [SoundCue.Switch] = ["switch"],
        [SoundCue.PutBackPress] = ["put-back-press"],
        [SoundCue.PutBackRelease] = ["put-back-release"],
        [SoundCue.PutBack] = ["put-back"],
        [SoundCue.Button] = ["button-1", "button-2"],
        [SoundCue.Lucky] = ["lucky"],
        [SoundCue.Unlucky] = ["unlucky"],
        [SoundCue.God] = ["god"],
        [SoundCue.Popup] = ["popup"],
        [SoundCue.HoverTick] = ["hover-tick"],
    };

    // WAV files read so far, by name, so each is loaded once.
    private static readonly Dictionary<string, byte[]> Loaded = [];

    /// <summary>How many takes a cue has; one is picked at random each time it plays.</summary>
    public static int Variants(SoundCue cue) => Files[cue].Length;

    /// <summary>A take of the cue as it is built in (its own level, full game volume).</summary>
    public static byte[] Original(SoundCue cue, int variant)
    {
        // Name of the take we want.
        string name = Files[cue][variant];
        lock (Loaded)
        {
            // Already loaded: reuse it.
            if (Loaded.TryGetValue(name, out var wav)) return wav;
            // Read it out of the app's embedded resources.
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"sounds/{name}.wav")
                ?? throw new InvalidOperationException($"Sound {name} is missing from the build.");
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return Loaded[name] = ms.ToArray();
        }
    }

    /// <summary>The rate all the sounds are recorded at (mono, 16-bit).</summary>
    public const int SampleRate = 44100;

    /// <summary>How long the switch's crackle fades in over, in milliseconds.</summary>
    public const int CrackleFadeMs = 12;

    /// <summary>A take's samples at <paramref name="volume"/> (0 to 1, the game's volume).</summary>
    public static short[] Samples(SoundCue cue, int variant, double volume)
    {
        var wav = Original(cue, variant);
        // Find where the samples are in the file.
        var (data, bytes) = DataChunk(wav);
        volume = Math.Clamp(volume, 0, 1);
        // Each sample is 2 bytes (16-bit), scaled by the volume.
        var samples = new short[bytes / 2];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (short)Math.Round((short)(wav[data + 2 * i] | wav[data + 2 * i + 1] << 8) * volume);
        // The crackle opens on a sharp hit of its own; after the switch's snap that sounded like a
        // second click, so it fades in over its first CrackleFadeMs instead.
        if (cue == SoundCue.Switch)
        {
            int fade = Math.Min(samples.Length, CrackleFadeMs * SampleRate / 1000);
            for (int i = 0; i < fade; i++) samples[i] = (short)(samples[i] * i / fade);
        }
        return samples;
    }

    /// <summary>
    /// How many samples of a sound have played <paramref name="elapsedMs"/> after it started. Held at
    /// int.MaxValue (long past any sound's end) so a long quiet spell can't wrap it round to negative.
    /// </summary>
    public static int SamplesPlayed(long elapsedMs) =>
        (int)Math.Clamp(elapsedMs * SampleRate / 1000, 0, int.MaxValue);

    /// <summary>
    /// What's left of a sound already playing (from sample <paramref name="playedSoFar"/> on) with a
    /// new one over it, so a click doesn't cut off the clink before it. Clipped, not wrapped. With
    /// <paramref name="offsetSamples"/>, the new one starts that far in, after silence if the playing
    /// one ends first.
    /// </summary>
    public static short[] Mix(short[] playing, int playedSoFar, short[] next, int offsetSamples = 0)
    {
        // How much of the playing sound is still to come.
        playedSoFar = Math.Max(0, playedSoFar);
        int rest = Math.Max(0, playing.Length - playedSoFar);
        offsetSamples = Math.Max(0, offsetSamples);
        // Long enough for whichever ends last.
        var mixed = new short[Math.Max(rest, offsetSamples + next.Length)];
        for (int i = 0; i < mixed.Length; i++)
        {
            // Add the two together, then clip to the 16-bit range.
            int j = i - offsetSamples;
            int sum = (i < rest ? playing[playedSoFar + i] : 0) + (j >= 0 && j < next.Length ? next[j] : 0);
            mixed[i] = (short)Math.Clamp(sum, short.MinValue, short.MaxValue);
        }
        return mixed;
    }

    /// <summary>
    /// What's left of a sound already playing (from sample <paramref name="playedSoFar"/> on), then
    /// <paramref name="gapSamples"/> of silence, then a new one: for a sound that follows another
    /// rather than landing on top of it, like the switch's crackle after its snap.
    /// </summary>
    public static short[] Append(short[] playing, int playedSoFar, short[] next, int gapSamples = 0)
    {
        // How much of the playing sound is still to come.
        playedSoFar = Math.Clamp(playedSoFar, 0, playing.Length);
        int rest = playing.Length - playedSoFar;
        gapSamples = Math.Max(0, gapSamples);
        var joined = new short[rest + gapSamples + next.Length];
        Array.Copy(playing, playedSoFar, joined, 0, rest);
        Array.Copy(next, 0, joined, rest + gapSamples, next.Length);
        return joined;
    }

    /// <summary>Samples as a WAV file, for Windows' PlaySound.</summary>
    public static byte[] ToWav(short[] samples)
    {
        using var ms = new MemoryStream(44 + samples.Length * 2);
        using var w = new BinaryWriter(ms);
        int data = samples.Length * 2; // size of the sample data in bytes
        // Standard 44-byte WAV header: RIFF, fmt (PCM, mono, 16-bit) and data chunks.
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(SampleRate); w.Write(SampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        foreach (short x in samples) w.Write(x);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>Where the samples start (just after the "data" chunk's header), and how many bytes they take.</summary>
    private static (int Start, int Bytes) DataChunk(byte[] wav)
    {
        // WAV chunks start after the 12-byte RIFF header.
        int at = 12;
        while (at + 8 <= wav.Length)
        {
            // Each chunk: 4-byte name, 4-byte size, then the data.
            int size = BitConverter.ToInt32(wav, at + 4);
            if (wav[at] == 'd' && wav[at + 1] == 'a' && wav[at + 2] == 't' && wav[at + 3] == 'a') return (at + 8, Math.Min(size, wav.Length - at - 8));
            // Skip to the next chunk (sizes are padded to an even number).
            at += 8 + size + (size & 1);
        }
        throw new InvalidDataException("No data chunk in the sound.");
    }
}
