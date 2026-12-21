using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Tests;

/// <summary>The launcher autoload that makes the game start the advisor. Fake game folder in %TEMP%.</summary>
[Collection("AdvisorData")] // it moves AdvisorData.Folder, like CrashLogTests
public sealed class AutostartTests : IDisposable
{
    private const string Exe = @"C:\Users\someone\AppData\Local\Programs\Buckshot Advisor\BuckshotAdvisor.exe";
    private readonly string _game = Directory.CreateTempSubdirectory("advisor-autostart-").FullName;

    public AutostartTests() => File.WriteAllText(Path.Combine(_game, BridgeInstaller.ExeName), "not really an exe");

    public void Dispose() => Directory.Delete(_game, recursive: true);

    private string Override => File.ReadAllText(Path.Combine(_game, "override.cfg"));

    // Installing with the advisor's exe path adds the launcher autoload beside the bridge.
    [Fact]
    public void InstallWithExeAddsLauncherNextToBridge()
    {
        var installer = new BridgeInstaller(_game);
        installer.Install("extends Node", Exe);

        Assert.True(installer.StartsAdvisor);
        Assert.Contains(installer.AutoloadLine, Override);
        Assert.Contains(installer.LauncherAutoloadLine, Override);
        string script = File.ReadAllText(installer.LauncherPath);
        Assert.Contains("const ADVISOR_EXE := \"C:/Users/someone/AppData/Local/Programs/Buckshot Advisor/BuckshotAdvisor.exe\"", script);
        Assert.Contains("\"session\", \"--game-pid\"", script);
    }

    // The launcher script uses tabs, as GDScript needs consistent indentation.
    [Fact]
    public void LauncherScriptIsIndentedWithTabs()
    {
        // GDScript won't load a file that mixes tabs and spaces; the function body must be tab-indented.
        string[] lines = BridgeInstaller.LauncherScript(Exe).Split('\n');
        Assert.StartsWith("# advisor_launcher.gd", lines[0]);
        Assert.Contains(lines, l => l.StartsWith("\tif OS.get_name()"));
        Assert.Contains(lines, l => l.StartsWith("\t\treturn"));
        Assert.DoesNotContain(lines, l => l.StartsWith(' '));
    }

    // Installing without an exe path takes out a launcher left by an earlier install.
    [Fact]
    public void InstallWithoutExeRemovesAnEarlierLauncher()
    {
        var installer = new BridgeInstaller(_game);
        installer.Install("extends Node", Exe);
        installer.Install("extends Node");

        Assert.False(installer.StartsAdvisor);
        Assert.DoesNotContain(BridgeInstaller.LauncherAutoloadName, Override);
        Assert.Contains(installer.AutoloadLine, Override);
    }

    // Uninstalling removes the launcher as well as the bridge.
    [Fact]
    public void UninstallRemovesLauncherToo()
    {
        string[] before = Directory.GetFiles(_game);
        var installer = new BridgeInstaller(_game);
        installer.Install("extends Node", Exe);
        installer.Uninstall();

        Assert.Equal(before, Directory.GetFiles(_game));
    }

    // Removing our autoload leaves the file's other lines alone.
    [Fact]
    public void RemoveAutoloadKeepsOtherLines()
    {
        string cfg = "[display]\nx=1\n\n[autoload]\nA=\"*a.gd\"\nB=\"*b.gd\"\n";
        Assert.Equal("[display]\nx=1\n\n[autoload]\nB=\"*b.gd\"\n", OverrideCfg.RemoveAutoload(cfg, "A"));
        Assert.Equal(cfg, OverrideCfg.RemoveAutoload(cfg, "Missing"));
        Assert.Equal("", OverrideCfg.RemoveAutoload("", "A"));
    }

    // The remembered game folder reads back as it was saved.
    [Fact]
    public void GameFolderMemoryRoundTrips()
    {
        string saved = GameFolderMemory.FilePath;
        GameFolderMemory.FilePath = Path.Combine(_game, "memory", "game-folder.txt");
        try
        {
            Assert.Null(GameFolderMemory.Load());
            GameFolderMemory.Save(_game);
            Assert.Equal(_game, GameFolderMemory.Load());
            File.Delete(GameFolderMemory.FilePath);
            Assert.Null(GameFolderMemory.Load());
        }
        finally { GameFolderMemory.FilePath = saved; }
    }

    // In this class, not its own: it moves GameFolderMemory.FilePath too, and tests in one class
    // never run at the same time.
    [Fact]
    public void UninstallLeavesNothingBehind()
    {
        string savedData = AdvisorData.Folder, savedMemory = GameFolderMemory.FilePath, savedApp = AppFolder.DefaultPath;
        string home = Directory.CreateTempSubdirectory("advisor-home-").FullName;
        AdvisorData.Folder = Path.Combine(home, "BuckshotAdvisor");
        GameFolderMemory.FilePath = Path.Combine(AdvisorData.Folder, "game-folder.txt");
        AppFolder.DefaultPath = Path.Combine(home, "Programs", "Buckshot Advisor"); // never the real one
        try
        {
            string[] gameBefore = Directory.GetFiles(_game);
            new BridgeInstaller(_game).Install("extends Node", Exe);
            GameFolderMemory.Save(_game);
            File.WriteAllText(AdvisorData.SessionLogPath, "a session's status lines");

            Assert.Equal(0, Cli.InstallCommands.Uninstall(_game));

            Assert.False(Directory.Exists(AdvisorData.Folder)); // session.log and game-folder.txt with it
            Assert.Equal(gameBefore, Directory.GetFiles(_game));
        }
        finally
        {
            AdvisorData.Folder = savedData;
            GameFolderMemory.FilePath = savedMemory;
            AppFolder.DefaultPath = savedApp;
            Directory.Delete(home, recursive: true);
        }
    }

    // Same class as above for the same reason. The game folder given has no game in it, as when the
    // game was moved or uninstalled before the advisor.
    [Fact]
    public void UninstallWithTheGameGoneStillRemovesAppAndData()
    {
        string savedData = AdvisorData.Folder, savedMemory = GameFolderMemory.FilePath, savedApp = AppFolder.DefaultPath;
        string home = Directory.CreateTempSubdirectory("advisor-home-").FullName;
        AdvisorData.Folder = Path.Combine(home, "BuckshotAdvisor");
        GameFolderMemory.FilePath = Path.Combine(AdvisorData.Folder, "game-folder.txt");
        AppFolder.DefaultPath = Path.Combine(home, "Programs", "Buckshot Advisor"); // never the real one
        try
        {
            Directory.CreateDirectory(AppFolder.DefaultPath);
            File.WriteAllText(Path.Combine(AppFolder.DefaultPath, "BuckshotAdvisor.dll"), "the app");
            GameFolderMemory.Save(_game);
            File.WriteAllText(AdvisorData.SessionLogPath, "a session's status lines");
            string noGame = Directory.CreateDirectory(Path.Combine(home, "empty")).FullName;

            Assert.Equal(1, Cli.InstallCommands.Uninstall(noGame)); // the bridge couldn't be reached

            Assert.False(Directory.Exists(AppFolder.DefaultPath));
            Assert.False(Directory.Exists(AdvisorData.Folder));
        }
        finally
        {
            AdvisorData.Folder = savedData;
            GameFolderMemory.FilePath = savedMemory;
            AppFolder.DefaultPath = savedApp;
            Directory.Delete(home, recursive: true);
        }
    }

    // Deleting the data folder when there is none doesn't throw.
    [Fact]
    public void RemovingDataThatIsNotThereIsFine()
    {
        string saved = AdvisorData.Folder;
        AdvisorData.Folder = Path.Combine(_game, "no such folder");
        try { Assert.True(AdvisorData.Remove()); }
        finally { AdvisorData.Folder = saved; }
    }
}
