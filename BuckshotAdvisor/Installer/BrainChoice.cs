namespace BuckshotAdvisor.Installer;

/// <summary>
/// Which brain gives the advice: the new one, or the one up to version 1.7.0. Kept as a small file in the
/// advisor's data folder (<see cref="AdvisorData"/>), there only while the old brain is chosen. Set with
/// `BuckshotAdvisor brain old` or `brain new`, or from the setup window; read when the game starts the advisor.
/// </summary>
public static class BrainChoice
{
    /// <summary>Where it's kept.</summary>
    public static string FilePath => Path.Combine(AdvisorData.Folder, "brain.txt");

    private const string OldName = "old";

    /// <summary>Whether the old brain is chosen.</summary>
    public static bool Old => string.Equals(AdvisorData.ReadText(FilePath), OldName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Chooses a brain. False when it couldn't be saved.</summary>
    public static bool Choose(bool old)
    {
        AdvisorData.WriteText(FilePath, old ? OldName : "new");
        return Old == old;
    }
}
