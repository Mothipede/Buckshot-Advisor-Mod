using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// `BuckshotAdvisor install [gamePath] [--no-autostart]` and `BuckshotAdvisor uninstall [gamePath]`.
/// Install can be run any number of times: each run brings the app folder
/// (<see cref="AppFolder.DefaultPath"/>) and the game's scripts up to this build, and says what changed.
/// </summary>
public static class InstallCommands
{
    /// <summary>Install's exit code when the game wasn't found (the setup then asks for its folder). Any other failure is 1.</summary>
    public const int GameNotFound = 2;

    public static int Install(string? gamePath, bool autostart = true)
    {
        // Find the game folder; nothing to do without it.
        var installer = Locate(gamePath);
        if (installer == null) return GameNotFound;

        // With autostart, copy the app to its fixed folder and point the game at it.
        string? exe = null;
        if (autostart && RunningAppFolder() is { } here)
        {
            string? app = UpdateAppFolder(here);
            if (app == null) return 1;
            exe = AdvisorExe(app);
        }

        // Put the bridge into the game and remember where it went.
        bool wasInstalled = installer.IsInstalled, changed;
        try
        {
            changed = installer.Install(ReadBridgeScript(), exe);
            GameFolderMemory.Save(installer.GameFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't install: {e.Message}");
            return 1;
        }
        // Say what happened and what to do next.
        Console.WriteLine(!wasInstalled ? $"Installed the bridge into {installer.GameFolder}"
            : changed ? $"Updated the bridge in {installer.GameFolder}"
            : $"The bridge in {installer.GameFolder} is already up to date.");
        Console.WriteLine($"  {installer.ScriptPath}");
        Console.WriteLine($"  override.cfg: {installer.AutoloadLine}");
        if (exe != null)
        {
            Console.WriteLine($"  override.cfg: {installer.LauncherAutoloadLine}");
            Console.WriteLine($"  the game starts: {exe}");
            Console.WriteLine("Next: start Buckshot Roulette from Steam. The advisor starts with it and closes with it.");
        }
        else
            Console.WriteLine("Next: run `BuckshotAdvisor live`, then start the game from Steam.");
        return 0;
    }

    /// <summary>
    /// Copies this build into the app folder unless it is running from there already. Returns the
    /// app folder, or null (and says why) when it is in use: the game started a session from it.
    /// </summary>
    private static string? UpdateAppFolder(string here)
    {
        string target = AppFolder.DefaultPath;
        // Already running from the app folder: nothing to copy.
        if (AppFolder.SameFolder(here, target)) return target;

        const string closeGame = "Close Buckshot Roulette (and the advisor's overlay), then run this again.";
        // Can't overwrite files the running advisor is using.
        var running = AppFolder.RunningFrom(target);
        foreach (var p in running) p.Dispose();
        if (running.Count > 0)
        {
            Console.Error.WriteLine($"The advisor is running from {target}, so it can't be updated now.");
            Console.Error.WriteLine(closeGame);
            return null;
        }
        try
        {
            // Copy only the files that changed.
            var result = AppFolder.Sync(here, target);
            if (result.Locked.Count > 0)
            {
                Console.Error.WriteLine($"Files in {target} are in use: {string.Join(", ", result.Locked.Take(3))}");
                Console.Error.WriteLine(closeGame);
                return null;
            }
            Console.WriteLine(result.UpToDate
                ? $"The app in {target} is already up to date."
                : $"Updated the app in {target} ({result.Changed} file(s) copied, {result.Removed} old one(s) removed).");
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't copy the app to {target}: {e.Message}");
            return null;
        }
    }

    public static int Uninstall(string? gamePath)
    {
        var installer = Locate(gamePath);
        if (installer == null)
        {
            // No game to take the bridge out of (it was moved or uninstalled first). Still remove our
            // own app folder and data, so a portable install doesn't stay behind; 1 as the bridge
            // itself wasn't touched.
            Console.WriteLine("The game wasn't found, so the bridge couldn't be removed from it.");
            RemoveAppFolder();
            RemoveData();
            return 1;
        }
        try
        {
            // Take the bridge out of the game.
            installer.Uninstall();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't uninstall: {e.Message}");
            return 1;
        }
        Console.WriteLine($"Removed the bridge from {installer.GameFolder}; the game's files are as they were.");
        RemoveAppFolder();
        // Last: the remembered game folder and the session log. Only once the bridge is out, as the
        // remembered folder is what finds a game outside Steam for another try.
        RemoveData();
        return 0;
    }

    /// <summary>Deletes %LocalAppData%\BuckshotAdvisor (see <see cref="AdvisorData"/>), or says what's in use.</summary>
    private static void RemoveData()
    {
        if (AdvisorData.Remove()) Console.WriteLine($"Removed the advisor's data from {AdvisorData.Folder}.");
        else Console.WriteLine($"Some files in {AdvisorData.Folder} are in use; delete that folder once the game is closed.");
    }

    /// <summary>Deletes the app folder `install` copied; the Windows installer's own is left to its uninstaller.</summary>
    private static void RemoveAppFolder()
    {
        string target = AppFolder.DefaultPath;
        // Nothing there, or the Windows installer owns it.
        if (!Directory.Exists(target) || AppFolder.IsSetupManaged(target)) return;
        // Can't delete the folder we're running from.
        if (RunningAppFolder() is { } here && AppFolder.SameFolder(here, target))
        {
            Console.WriteLine($"The app itself is in {target}; delete that folder once this window is closed.");
            return;
        }
        // Or one the game's session is running from.
        var running = AppFolder.RunningFrom(target);
        foreach (var p in running) p.Dispose();
        if (running.Count > 0)
        {
            Console.WriteLine($"The advisor is still running from {target}; delete that folder once the game is closed.");
            return;
        }
        if (AppFolder.Remove(target)) Console.WriteLine($"Removed the app from {target}.");
        else Console.WriteLine($"Some files in {target} are in use; delete that folder once the game is closed.");
    }

    /// <summary>The windowless exe built beside ours that starts us without a console window.</summary>
    public const string LauncherExeName = "BuckshotAdvisor.Launcher.exe";

    /// <summary>
    /// The folder of the running BuckshotAdvisor.exe. Null when running through "dotnet x.dll" (then
    /// there is no exe of ours the game could start; use `live` by hand instead) or not on Windows.
    /// </summary>
    private static string? RunningAppFolder()
    {
        string? exe = Environment.ProcessPath;
        // Only a real exe on Windows can be started by the game.
        if (exe == null || !OperatingSystem.IsWindows()) return null;
        // Running through "dotnet x.dll": no exe of ours.
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetDirectoryName(exe);
    }

    /// <summary>
    /// What the game should start: the windowless launcher in <paramref name="appFolder"/> (so no
    /// console window ever opens), or else the advisor's exe there.
    /// </summary>
    public static string AdvisorExe(string appFolder)
    {
        string launcher = Path.Combine(appFolder, LauncherExeName);
        return File.Exists(launcher) ? launcher : Path.Combine(appFolder, AppFolder.AdvisorExeName);
    }

    internal static BridgeInstaller? Locate(string? gamePath)
    {
        // A folder given earlier (e.g. picked in the setup wizard) beats searching Steam again.
        string? folder = BridgeInstaller.FindGameFolder(gamePath ?? GameFolderMemory.Load());
        // Still nothing and no folder given: search the Steam libraries.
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
        // Read the embedded advisor_bridge.gd.
        using var stream = typeof(InstallCommands).Assembly.GetManifestResourceStream(BridgeInstaller.ScriptFileName)
            ?? throw new InvalidOperationException("The bridge script is missing from this build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
