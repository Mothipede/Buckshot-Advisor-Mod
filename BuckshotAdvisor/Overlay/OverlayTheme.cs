using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// The look of the panel: colours, font and a few style switches. The painter draws the same
/// layout for every theme, so a theme is just data.
///
/// <see cref="Roulette"/> (the default) is styled after the game's mood: a scuffed gun-metal box
/// with a green phosphor screen like the defibrillator display, scanlines, charges as lightning
/// bolts and shells drawn as shotgun shells. Everything is drawn here; no game assets are used.
/// <see cref="Plain"/> is the original flat dark panel, kept for anyone who prefers it.
/// <see cref="Rigged"/> turns either one red for cheat mode, with a RIGGED tag in the title bar.
/// </summary>
internal sealed record OverlayTheme
{
    // Theme name, font, and how text is drawn.
    public required string Name { get; init; }
    public required FontFamily Font { get; init; }
    /// <summary>Font sizes are multiplied by this (pixel fonts like VT323 read small).</summary>
    public float FontScale { get; init; } = 1f;
    /// <summary>The theme's font at <paramref name="px"/> pixels at 100%, scaled by the theme and the screen.</summary>
    public Font FontAt(float px, float scale) => new(Font, px * FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
    /// <summary>Show the headline and labels in capitals.</summary>
    public bool Capitals { get; init; }

    // The metal frame around the screen, and the screen itself.
    public Color Frame { get; init; }
    public Color FrameEdge { get; init; }
    /// <summary>Transparent = no frame, the screen fills the panel.</summary>
    public bool HasFrame { get; init; }
    public Color Screen { get; init; }
    public Color ScreenTop { get; init; }
    /// <summary>Alpha of the dark scanlines over the screen; 0 = none.</summary>
    public int ScanlineAlpha { get; init; }
    /// <summary>Alpha of the soft halo drawn behind bright text; 0 = none.</summary>
    public int GlowAlpha { get; init; }

    // Text colours: normal, dim, and the good / even / bad outlook colours.
    public Color Text { get; init; }
    public Color Dim { get; init; }
    public Color Good { get; init; }
    public Color Even { get; init; }
    public Color Bad { get; init; }
    public Color DealerAccent { get; init; }

    // Shell colours, the brass base, and the health charges (lit and unlit).
    public Color LiveShell { get; init; }
    public Color BlankShell { get; init; }
    public Color UnknownShell { get; init; }
    public Color Brass { get; init; }
    public Color Charge { get; init; }
    public Color ChargeOff { get; init; }

    /// <summary>Cheat mode is on: the title bar says RIGGED (see <see cref="Rigged"/>).</summary>
    public bool IsRigged { get; init; }

    /// <summary>
    /// What was played with cheat mode on, in the stats and the recap: a vivid red, the same in
    /// every theme and brighter than cheat mode's own red, so it stands out on that too.
    /// </summary>
    public static Color CheatRed { get; } = Color.FromArgb(255, 38, 38);

    // Default theme: green phosphor on gun-metal, VT323 font.
    public static OverlayTheme Roulette { get; } = new()
    {
        Name = "roulette",
        Font = EmbeddedFonts.Vt323 ?? new FontFamily(GenericFontFamilies.Monospace),
        FontScale = EmbeddedFonts.Vt323 != null ? 1.3f : 1f,
        Capitals = true,
        HasFrame = true,
        Frame = Color.FromArgb(217, 38, 36, 33),
        FrameEdge = Color.FromArgb(255, 78, 74, 66),
        Screen = Color.FromArgb(230, 6, 14, 8),
        ScreenTop = Color.FromArgb(230, 14, 30, 17),
        ScanlineAlpha = 70,
        GlowAlpha = 45,
        Text = Color.FromArgb(160, 255, 140),
        Dim = Color.FromArgb(70, 140, 70),
        Good = Color.FromArgb(150, 255, 110),
        Even = Color.FromArgb(255, 200, 70),
        Bad = Color.FromArgb(255, 70, 55),
        DealerAccent = Color.FromArgb(255, 90, 70),
        LiveShell = Color.FromArgb(185, 28, 24),
        BlankShell = Color.FromArgb(70, 100, 150),
        UnknownShell = Color.FromArgb(55, 60, 55),
        Brass = Color.FromArgb(200, 160, 75),
        Charge = Color.FromArgb(160, 255, 140),
        ChargeOff = Color.FromArgb(30, 60, 32),
    };

    // Flat dark panel with Segoe UI, no frame.
    public static OverlayTheme Plain { get; } = new()
    {
        Name = "plain",
        Font = new FontFamily("Segoe UI"),
        HasFrame = false,
        Screen = Color.FromArgb(200, 14, 14, 16),
        ScreenTop = Color.FromArgb(200, 14, 14, 16),
        Text = Color.FromArgb(240, 240, 240),
        Dim = Color.FromArgb(160, 160, 165),
        Good = Color.FromArgb(110, 220, 120),
        Even = Color.FromArgb(240, 190, 70),
        Bad = Color.FromArgb(240, 90, 80),
        DealerAccent = Color.FromArgb(240, 90, 80),
        LiveShell = Color.FromArgb(215, 55, 50),
        BlankShell = Color.FromArgb(80, 120, 190),
        UnknownShell = Color.FromArgb(60, 60, 65),
        Brass = Color.FromArgb(190, 160, 90),
        Charge = Color.FromArgb(240, 240, 240),
        ChargeOff = Color.FromArgb(70, 70, 75),
    };

    /// <summary>
    /// The same theme for cheat mode: the phosphor turns red, as if the screen were running hot, and
    /// the title bar says RIGGED, so it is never on without the player seeing it. The outlook colours
    /// (good, even, bad) keep their meaning.
    /// </summary>
    // Already rigged: keep it. Framed theme: red phosphor.
    public OverlayTheme Rigged() => IsRigged ? this : HasFrame
        ? this with
        {
            IsRigged = true,
            Screen = Color.FromArgb(230, 16, 6, 6),
            ScreenTop = Color.FromArgb(230, 36, 11, 10),
            Text = Color.FromArgb(255, 135, 110),
            Dim = Color.FromArgb(160, 64, 52),
            Charge = Color.FromArgb(255, 135, 110),
            ChargeOff = Color.FromArgb(66, 24, 22),
            UnknownShell = Color.FromArgb(64, 50, 48),
        }
        // Plain theme: a dark red background.
        : this with
        {
            IsRigged = true,
            Screen = Color.FromArgb(200, 26, 12, 12),
            ScreenTop = Color.FromArgb(200, 26, 12, 12),
            Dim = Color.FromArgb(190, 150, 145),
        };

    /// <summary>"roulette" or "plain"; anything else gets the default.</summary>
    public static OverlayTheme Named(string? name) =>
        string.Equals(name, Plain.Name, StringComparison.OrdinalIgnoreCase) ? Plain : Roulette;
}

/// <summary>Loads fonts built into the exe. Null if loading fails, so callers fall back to a system font.</summary>
internal static class EmbeddedFonts
{
    // The collection must outlive every Font made from it, and GDI+ reads the font memory lazily,
    // so both are kept for the life of the process.
    private static readonly PrivateFontCollection Collection = new();
    private static IntPtr _memory;

    public static FontFamily? Vt323 { get; } = Load("VT323-Regular.ttf", "VT323");

    /// <summary>Rock Salt (Apache 2.0, see Fonts/RockSalt-LICENSE.txt): the scrawl on the cheat board's sticky note.</summary>
    public static FontFamily? RockSalt { get; } = Load("RockSalt-Regular.ttf", "Rock Salt");

    private static FontFamily? Load(string resource, string family)
    {
        try
        {
            // Fonts are embedded resources in the exe.
            using var stream = typeof(EmbeddedFonts).Assembly.GetManifestResourceStream(resource);
            if (stream == null) return null;
            // Copy the font bytes into memory that stays put, then add it to the collection.
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            _memory = Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes, 0, _memory, bytes.Length);
            Collection.AddMemoryFont(_memory, bytes.Length);
            // By name: the collection holds every embedded font.
            return Collection.Families.FirstOrDefault(f => f.Name == family);
        }
        catch (Exception e) when (e is IOException or ArgumentException or ExternalException)
        {
            return null;
        }
    }
}
