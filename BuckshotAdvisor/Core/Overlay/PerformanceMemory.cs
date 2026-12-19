using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// Remembers the panel's performance mode (Ctrl+Alt+E, %LocalAppData%\BuckshotAdvisor\overlay-performance.txt),
/// so it stays on next time the game starts. Losing the file only means the full effects are back.
/// </summary>
public static class PerformanceMemory
{
    /// <summary>Where it's kept; tests point this somewhere else.</summary>
    public static string FilePath { get; set; } = Path.Combine(AdvisorData.Folder, "overlay-performance.txt");

    // Writes "1" when on, "0" when not.
    public static void Save(bool on)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, on ? "1" : "0");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a convenience */ }
    }

    /// <summary>Whether performance mode was left on; false when there is no file or it doesn't make sense.</summary>
    public static bool Load()
    {
        try { return File.Exists(FilePath) && File.ReadAllText(FilePath).Trim() == "1"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
