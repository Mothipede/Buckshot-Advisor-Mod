namespace BuckshotAdvisor.Installer;

/// <summary>
/// The advisor's own data folder, %LocalAppData%\BuckshotAdvisor: the only place it writes outside
/// the app folder (<see cref="AppFolder"/>) and the game folder (<see cref="BridgeInstaller"/>).
/// It holds:
///   game-folder.txt     where the bridge went (<see cref="GameFolderMemory"/>)
///   brain.txt           which brain gives the advice (<see cref="BrainChoice"/>)
///   overlay-corner.txt  the overlay's corner (Core.Overlay.CornerMemory)
///   overlay-muted.txt   whether the mute button is on (Core.Overlay.MuteMemory)
///   session.log         the last session's status lines (Cli.GameSession.HideConsoleAndLog)
///   crash.log           a copy of the session log from a session that crashed, kept until the
///                       player reports it or says no (Core.Overlay.CrashLog)
/// `uninstall` deletes the whole folder (<see cref="Remove"/>, from Cli.InstallCommands.Uninstall),
/// and the Windows uninstaller deletes it again afterwards ([UninstallDelete] in
/// packaging/BuckshotAdvisor.iss), so nothing is left behind either way.
/// </summary>
public static class AdvisorData
{
    /// <summary>The folder; tests point this somewhere else.</summary>
    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuckshotAdvisor");

    /// <summary>The log a session started by the game writes instead of its hidden console.</summary>
    public static string SessionLogPath => Path.Combine(Folder, "session.log");

    /// <summary>The session log as it was when a session crashed, kept for the next launch to offer to report.</summary>
    public static string CrashLogPath => Path.Combine(Folder, "crash.log");

    /// <summary>A small file kept here, trimmed; null when it's missing or can't be read.</summary>
    public static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes a small file kept here, making its folder first; failing is fine, it's only a convenience.</summary>
    public static void WriteText(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a convenience */ }
    }

    /// <summary>
    /// Deletes the folder and everything in it. False when something in it couldn't be deleted (a
    /// session still running holds session.log open); the rest is gone either way. True when it
    /// is gone, or never existed.
    /// </summary>
    public static bool Remove()
    {
        try
        {
            // Delete the folder and everything inside it.
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
