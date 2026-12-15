namespace BuckshotAdvisor.Installer;

/// <summary>
/// Remembers which game folder the bridge went into (%LocalAppData%\BuckshotAdvisor\game-folder.txt),
/// so `uninstall` and later updates find a game that isn't in a Steam library without being told
/// again. Losing this file is harmless: the Steam search still runs.
/// </summary>
public static class GameFolderMemory
{
    /// <summary>Where it's kept; tests point this somewhere else.</summary>
    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuckshotAdvisor", "game-folder.txt");

    public static void Save(string gameFolder)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, gameFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a convenience */ }
    }

    /// <summary>The saved folder, or null if there is none or it no longer holds the game.</summary>
    public static string? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            string folder = File.ReadAllText(FilePath).Trim();
            return File.Exists(Path.Combine(folder, BridgeInstaller.ExeName)) ? folder : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Forget()
    {
        try { File.Delete(FilePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
