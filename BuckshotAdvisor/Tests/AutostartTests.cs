using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Tests;

/// <summary>The launcher autoload that makes the game start the advisor. Fake game folder in %TEMP%.</summary>
public sealed class AutostartTests : IDisposable
{
    private const string Exe = @"C:\Users\someone\AppData\Local\Programs\Buckshot Advisor\BuckshotAdvisor.exe";
    private readonly string _game = Directory.CreateTempSubdirectory("advisor-autostart-").FullName;

    public AutostartTests() => File.WriteAllText(Path.Combine(_game, BridgeInstaller.ExeName), "not really an exe");

    public void Dispose() => Directory.Delete(_game, recursive: true);

    private string Override => File.ReadAllText(Path.Combine(_game, "override.cfg"));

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

    [Fact]
    public void UninstallRemovesLauncherToo()
    {
        string[] before = Directory.GetFiles(_game);
        var installer = new BridgeInstaller(_game);
        installer.Install("extends Node", Exe);
        installer.Uninstall();

        Assert.Equal(before, Directory.GetFiles(_game));
    }

    [Fact]
    public void RemoveAutoloadKeepsOtherLines()
    {
        string cfg = "[display]\nx=1\n\n[autoload]\nA=\"*a.gd\"\nB=\"*b.gd\"\n";
        Assert.Equal("[display]\nx=1\n\n[autoload]\nB=\"*b.gd\"\n", OverrideCfg.RemoveAutoload(cfg, "A"));
        Assert.Equal(cfg, OverrideCfg.RemoveAutoload(cfg, "Missing"));
        Assert.Equal("", OverrideCfg.RemoveAutoload("", "A"));
    }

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
            GameFolderMemory.Forget();
            Assert.Null(GameFolderMemory.Load());
        }
        finally { GameFolderMemory.FilePath = saved; }
    }
}
