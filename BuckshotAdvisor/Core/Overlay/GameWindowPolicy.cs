namespace BuckshotAdvisor.Core.Overlay;

/// <summary>What owns the foreground window, as far as the overlay cares.</summary>
public enum ForegroundKind
{
    /// <summary>No foreground window (it flickers to nothing while windows switch).</summary>
    None,
    /// <summary>The game window, or another window of the game's process.</summary>
    Game,
    /// <summary>The overlay itself.</summary>
    Overlay,
    /// <summary>The desktop (Win+D, or a click on the wallpaper).</summary>
    Desktop,
    /// <summary>Any other app.</summary>
    Other,
}

/// <summary>
/// What the overlay sees of the game window at one moment. <paramref name="GameHidden"/> means the
/// window exists but can't be seen: minimized, not visible, or cloaked (another virtual desktop).
/// </summary>
public readonly record struct GameWindowSnapshot(bool GamePresent, bool GameHidden, ForegroundKind Foreground);

/// <summary>
/// Decides whether the overlay should be on screen, so it behaves like part of the game window:
/// shown while the game is in front, hidden while the game is minimized or another app (or the
/// desktop) is in front. Before the game has a window (advisor started first, demo and file modes)
/// it stays shown, so "Waiting for the game to start..." is visible.
/// </summary>
public static class GameWindowPolicy
{
    /// <summary>The game's process name, without ".exe".</summary>
    public const string GameProcessName = "Buckshot Roulette";

    /// <summary>True to show, false to hide, null to leave it as it is (no foreground window for a moment).</summary>
    public static bool? ShouldShow(GameWindowSnapshot s)
    {
        // No game window yet: keep the overlay visible.
        if (!s.GamePresent) return true;
        // Game minimized or on another desktop: hide.
        if (s.GameHidden) return false;
        return s.Foreground switch
        {
            // Show when the game or the overlay itself is in front.
            ForegroundKind.Game or ForegroundKind.Overlay => true,
            // Nothing in front for a moment: don't change anything.
            ForegroundKind.None => null,
            // Another app or the desktop: hide.
            _ => false,
        };
    }
}
