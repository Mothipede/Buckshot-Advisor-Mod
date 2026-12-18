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
/// <paramref name="Starting"/> means the game is still starting up: the game started the advisor,
/// the game window hasn't been in front yet, and <see cref="GameWindowPolicy.StartupGrace"/> hasn't
/// passed.
/// </summary>
public readonly record struct GameWindowSnapshot(bool GamePresent, bool GameHidden, ForegroundKind Foreground, bool Starting = false);

/// <summary>
/// Decides whether the overlay should be on screen, so it behaves like part of the game window:
/// shown while the game is in front, hidden while the game is minimized or another app (or the
/// desktop) is in front. Before the game has a window (advisor started first, demo and file modes)
/// it stays shown, so "Waiting for the game to start..." is visible. While the game is starting it
/// stays shown too, whatever is in front: a game started from Steam often opens behind Steam, as a
/// black box that only goes fullscreen once clicked, and the splash line should be seen before that.
/// </summary>
public static class GameWindowPolicy
{
    /// <summary>The game's process name, without ".exe".</summary>
    public const string GameProcessName = "Buckshot Roulette";

    /// <summary>
    /// The longest the overlay stays shown at start-up with the game not yet in front, so it can't
    /// sit over another app for long if the player switched away while the game loaded.
    /// </summary>
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(60);

    /// <summary>True to show, false to hide, null to leave it as it is (no foreground window for a moment).</summary>
    public static bool? ShouldShow(GameWindowSnapshot s)
    {
        // No game window yet: keep the overlay visible.
        if (!s.GamePresent) return true;
        // Game minimized or on another desktop: hide.
        if (s.GameHidden) return false;
        // Still starting up (not yet in front): show over whatever is in front.
        if (s.Starting) return true;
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
