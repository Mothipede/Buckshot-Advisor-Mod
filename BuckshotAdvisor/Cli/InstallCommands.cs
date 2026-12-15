using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Cli;

/// <summary>`BuckshotAdvisor install [gamePath] [--no-autostart]` and `BuckshotAdvisor uninstall [gamePath]`.</summary>
public static class InstallCommands
{
    public static int Install(string? gamePath, bool autostart = true)
    {
        var installer = Locate(gamePath);
        if (installer == null) return 1;
        string? exe = autostart ? AdvisorExe() : null;
        try
        {
            installer.Install(ReadBridgeScript(), exe);
            GameFolderMemory.Save(installer.GameFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't install: {e.Message}");
            return 1;
        }
        Console.WriteLine($"Installed the bridge into {installer.GameFolder}");
        Console.WriteLine($"  {installer.ScriptPath}");
        Console.WriteLine($"  override.cfg: {installer.AutoloadLine}");
        if (exe != null)
        {
            Console.WriteLine($"  override.cfg: {installer.LauncherAutoloadLine}");
            Console.WriteLine("Next: start Buckshot Roulette from Steam. The advisor starts with it and closes with it.");
        }
        else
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
        GameFolderMemory.Forget();
        Console.WriteLine($"Removed the bridge from {installer.GameFolder}; the game's files are as they were.");
        return 0;
    }

    /// <summary>The windowless exe built beside ours that starts us without a console window.</summary>
    public const string LauncherExeName = "BuckshotAdvisor.Launcher.exe";

    /// <summary>
    /// What the game should start: the windowless launcher beside this app's exe (so no console
    /// window ever opens), or else this exe itself. Null when running through "dotnet x.dll" (then
    /// there is no exe of ours the game could start; use `live` by hand instead).
    /// </summary>
    public static string? AdvisorExe()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null || !OperatingSystem.IsWindows()) return null;
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return null;
        string launcher = Path.Combine(Path.GetDirectoryName(exe)!, LauncherExeName);
        return File.Exists(launcher) ? launcher : exe;
    }

    internal static BridgeInstaller? Locate(string? gamePath)
    {
        // A folder given earlier (e.g. picked in the setup wizard) beats searching Steam again.
        string? folder = BridgeInstaller.FindGameFolder(gamePath ?? GameFolderMemory.Load());
        if (folder == null && gamePath == null) folder = BridgeInstaller.FindGameFolder(null);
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
