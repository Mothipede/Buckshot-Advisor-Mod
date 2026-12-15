using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Cli;

/// <summary>`BuckshotAdvisor install [gamePath]` and `BuckshotAdvisor uninstall [gamePath]`.</summary>
public static class InstallCommands
{
    public static int Install(string? gamePath)
    {
        var installer = Locate(gamePath);
        if (installer == null) return 1;
        try
        {
            installer.Install(ReadBridgeScript());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't install: {e.Message}");
            return 1;
        }
        Console.WriteLine($"Installed the bridge into {installer.GameFolder}");
        Console.WriteLine($"  {installer.ScriptPath}");
        Console.WriteLine($"  override.cfg: {installer.AutoloadLine}");
        Console.WriteLine("Next: run `BuckshotAdvisor live`, then start the game from Steam.");
        return 0;
    }

    public static int Uninstall(string? gamePath)
    {
        var installer = Locate(gamePath);
        if (installer == null) return 1;
        try
        {
            installer.Uninstall();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't uninstall: {e.Message}");
            return 1;
        }
        Console.WriteLine($"Removed the bridge from {installer.GameFolder}; the game's files are as they were.");
        return 0;
    }

    private static BridgeInstaller? Locate(string? gamePath)
    {
        string? folder = BridgeInstaller.FindGameFolder(gamePath);
        if (folder == null)
        {
            Console.Error.WriteLine(gamePath == null
                ? "Couldn't find Buckshot Roulette in your Steam libraries. Pass the game folder: BuckshotAdvisor install \"D:\\Games\\Buckshot Roulette\""
                : $"\"{BridgeInstaller.ExeName}\" isn't in {gamePath}.");
            return null;
        }
        return new BridgeInstaller(folder);
    }

    /// <summary>The bridge script is embedded in this exe (see BuckshotAdvisor.csproj).</summary>
    public static string ReadBridgeScript()
    {
        using var stream = typeof(InstallCommands).Assembly.GetManifestResourceStream(BridgeInstaller.ScriptFileName)
            ?? throw new InvalidOperationException("The bridge script is missing from this build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
