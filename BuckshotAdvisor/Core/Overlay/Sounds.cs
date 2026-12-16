namespace BuckshotAdvisor.Core.Overlay;

/// <summary>The overlay's few sounds. Each is made in code (see <see cref="Sounds"/>): no audio files.</summary>
public enum SoundCue
{
    /// <summary>A screw turns a notch: a small ratchet.</summary>
    ScrewTurn,
    /// <summary>A screw comes out: a light metal tink.</summary>
    ScrewOut,
    /// <summary>The last screw is out and the panel drops: a metal clang.</summary>
    PlateDrop,
    /// <summary>The cheat switch: a solid clunk.</summary>
    Switch,
    /// <summary>The put-back button: a soft press.</summary>
    PutBack,
    /// <summary>The info, expand and minimise buttons: a short tick.</summary>
    Button,
    /// <summary>A shot went your way against the odds: two rising blips.</summary>
    Lucky,
    /// <summary>A shot went against you against the odds: two falling blips.</summary>
    Unlucky,
    /// <summary>GOD on the waiver or from the box: a low, uneasy hum.</summary>
    God,
}

/// <summary>
/// Makes the overlay's sounds from sine waves and a little noise, as 16-bit mono WAV files in memory,
/// so the app ships no audio files. The volume is the game's own (see the bridge's "volume" message):
/// a muted or turned-down game makes the overlay quiet too, and there is no slider of its own.
/// </summary>
public static class Sounds
{
    public const int SampleRate = 22050;

    /// <summary>How loud the sounds are at the game's full volume: kept well under the game itself.</summary>
    public const double BaseGain = 0.32;

    private static readonly Dictionary<SoundCue, float[]> Cache = [];

    /// <summary>The cue's samples, -1 to 1, at full volume.</summary>
    public static float[] Samples(SoundCue cue)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(cue, out var s)) Cache[cue] = s = Make(cue);
            return s;
        }
    }

    /// <summary>
    /// The cue as a WAV file at <paramref name="volume"/> (0 to 1, the game's volume), or null when
    /// it would be silent.
    /// </summary>
    public static byte[]? Wav(SoundCue cue, double volume)
    {
        double gain = Math.Clamp(volume, 0, 1) * BaseGain;
        if (gain < 0.002) return null;
        var samples = Samples(cue);
        using var ms = new MemoryStream(44 + samples.Length * 2);
        using var w = new BinaryWriter(ms);
        int data = samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(SampleRate); w.Write(SampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data);
        foreach (float x in samples) w.Write((short)Math.Round(Math.Clamp(x * gain, -1, 1) * short.MaxValue));
        w.Flush();
        return ms.ToArray();
    }

    private static float[] Make(SoundCue cue) => cue switch
    {
        SoundCue.ScrewTurn => Mix(0.07, Click(0.000, 0.9, 3400), Click(0.022, 0.7, 3100), Click(0.044, 0.5, 3600)),
        SoundCue.ScrewOut => Mix(0.22, Click(0.0, 0.6, 2800), Ring(0.004, 0.45, 0.10, 2650, 4170, 6310)),
        SoundCue.PlateDrop => Mix(0.75, Noise(0.0, 0.8, 0.025), Ring(0.0, 0.55, 0.42, 187, 413, 738, 1162), Click(0.09, 0.5, 900), Ring(0.09, 0.25, 0.18, 520, 1240)),
        SoundCue.Switch => Mix(0.16, Noise(0.0, 0.7, 0.006), Thump(0.0, 0.9, 0.05, 115), Click(0.045, 0.45, 1900)),
        SoundCue.PutBack => Mix(0.10, Thump(0.0, 0.6, 0.03, 180), Click(0.012, 0.35, 1500)),
        SoundCue.Button => Mix(0.05, Click(0.0, 0.55, 1750)),
        SoundCue.Lucky => Mix(0.24, Blip(0.0, 0.5, 0.08, 660), Blip(0.11, 0.5, 0.10, 990)),
        SoundCue.Unlucky => Mix(0.28, Blip(0.0, 0.5, 0.09, 440), Blip(0.12, 0.5, 0.13, 294)),
        SoundCue.God => Mix(1.1, Hum(0.0, 0.5, 1.1, 55, 82.5, 110, 164.8)),
        _ => [],
    };

    // ---- building blocks: each adds itself into the buffer at a start time, in seconds ----

    private delegate void Part(float[] buffer);

    private static float[] Mix(double seconds, params Part[] parts)
    {
        var buffer = new float[(int)(seconds * SampleRate)];
        foreach (var p in parts) p(buffer);
        // A few milliseconds of fade at the end, so nothing stops with a pop.
        int fade = Math.Min(buffer.Length, SampleRate / 200);
        for (int i = 0; i < fade; i++) buffer[buffer.Length - 1 - i] *= i / (float)fade;
        return buffer;
    }

    private static IEnumerable<(int Index, double T)> From(float[] b, double start, double length)
    {
        int first = (int)(start * SampleRate), last = Math.Min(b.Length, first + (int)(length * SampleRate));
        for (int i = first; i < last; i++) yield return (i, (i - first) / (double)SampleRate);
    }

    /// <summary>A sharp tick: a short noise burst and a quickly dying ring at <paramref name="hz"/>.</summary>
    private static Part Click(double start, double level, double hz) => b =>
    {
        var rng = new Random(7 + (int)hz);
        foreach (var (i, t) in From(b, start, 0.03))
            b[i] += (float)(level * (0.6 * (rng.NextDouble() * 2 - 1) * Math.Exp(-t / 0.0015) + Math.Sin(2 * Math.PI * hz * t) * Math.Exp(-t / 0.006)));
    };

    /// <summary>Metal ringing: inharmonic partials, the higher ones dying faster.</summary>
    private static Part Ring(double start, double level, double decay, params double[] hz) => b =>
    {
        foreach (var (i, t) in From(b, start, decay * 5))
        {
            double x = 0;
            for (int k = 0; k < hz.Length; k++) x += Math.Sin(2 * Math.PI * hz[k] * t) * Math.Exp(-t / (decay / (1 + 0.5 * k))) / (1 + 0.4 * k);
            b[i] += (float)(level * x / Math.Sqrt(hz.Length));
        }
    };

    private static Part Noise(double start, double level, double decay) => b =>
    {
        var rng = new Random(11);
        foreach (var (i, t) in From(b, start, decay * 6))
            b[i] += (float)(level * (rng.NextDouble() * 2 - 1) * Math.Exp(-t / decay));
    };

    /// <summary>A low knock: a sine that drops in pitch as it dies.</summary>
    private static Part Thump(double start, double level, double decay, double hz) => b =>
    {
        double phase = 0;
        foreach (var (i, t) in From(b, start, decay * 5))
        {
            phase += 2 * Math.PI * hz * (1 + Math.Exp(-t / 0.01)) / SampleRate;
            b[i] += (float)(level * Math.Sin(phase) * Math.Exp(-t / decay));
        }
    };

    /// <summary>A soft square-ish beep, like an old terminal's.</summary>
    private static Part Blip(double start, double level, double length, double hz) => b =>
    {
        foreach (var (i, t) in From(b, start, length))
        {
            double s = Math.Sin(2 * Math.PI * hz * t);
            double shape = Math.Tanh(3 * s) * 0.7 + s * 0.3;
            double env = Math.Min(1, t / 0.004) * Math.Min(1, (length - t) / 0.02);
            b[i] += (float)(level * shape * env);
        }
    };

    /// <summary>A low chord that swells and fades, wavering slowly.</summary>
    private static Part Hum(double start, double level, double length, params double[] hz) => b =>
    {
        foreach (var (i, t) in From(b, start, length))
        {
            double x = 0;
            for (int k = 0; k < hz.Length; k++) x += Math.Sin(2 * Math.PI * hz[k] * t * (1 + 0.003 * Math.Sin(2 * Math.PI * 0.7 * t + k)));
            double env = Math.Sin(Math.PI * t / length);
            b[i] += (float)(level * env * (0.75 + 0.25 * Math.Sin(2 * Math.PI * 5.5 * t)) * x / hz.Length);
        }
    };
}
