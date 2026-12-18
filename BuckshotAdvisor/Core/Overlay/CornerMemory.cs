using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// Remembers the screen corner the overlay was last moved to with Ctrl+Alt+P
/// (%LocalAppData%\BuckshotAdvisor\overlay-corner.txt), so it comes back there next time the game
/// starts. Kept as the corner's number in the overlay's Ctrl+Alt+P order, 0 to 3. Losing the file
/// only means the overlay starts in its first corner again.
/// </summary>
public static class CornerMemory
{
    // Number of screen corners the overlay can sit in.
    public const int Corners = 4;

    /// <summary>Where it's kept; tests point this somewhere else.</summary>
    public static string FilePath { get; set; } = Path.Combine(AdvisorData.Folder, "overlay-corner.txt");

    // Saves the corner number (0 to 3); anything else is ignored.
    public static void Save(int corner)
    {
        if (corner is < 0 or >= Corners) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, corner.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a convenience */ }
    }

    /// <summary>The saved corner, or 0 (the first) when there is none or the file doesn't make sense.</summary>
    public static int Load()
    {
        try
        {
            // No file yet: first corner.
            if (!File.Exists(FilePath)) return 0;
            // Read the number; anything odd falls back to 0.
            return int.TryParse(File.ReadAllText(FilePath).Trim(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int corner) && corner < Corners ? corner : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
