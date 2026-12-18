using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// Remembers the panel's mute button (%LocalAppData%\BuckshotAdvisor\overlay-muted.txt), so the
/// mod stays quiet next time the game starts. Losing the file only means the sounds are on again.
/// </summary>
public static class MuteMemory
{
    /// <summary>Where it's kept; tests point this somewhere else.</summary>
    public static string FilePath { get; set; } = Path.Combine(AdvisorData.Folder, "overlay-muted.txt");

    // Writes "1" when muted, "0" when not.
    public static void Save(bool muted)
    {
        try
        {
            // Make sure the folder exists first.
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, muted ? "1" : "0");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a convenience */ }
    }

    /// <summary>Whether the mod was left muted; false when there is no file or it doesn't make sense.</summary>
    public static bool Load()
    {
        // Muted only if the file says exactly "1".
        try { return File.Exists(FilePath) && File.ReadAllText(FilePath).Trim() == "1"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
