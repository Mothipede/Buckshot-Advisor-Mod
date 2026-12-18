using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Tests;

/// <summary>Installs into a fake game folder in %TEMP%; never touches the real game.</summary>
public sealed class BridgeInstallerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("advisor-installer-").FullName;
    private readonly string _game;

    public BridgeInstallerTests()
    {
        _game = Path.Combine(_root, "steamapps", "common", "Buckshot Roulette", "Buckshot Roulette_windows");
        Directory.CreateDirectory(_game);
        File.WriteAllText(Path.Combine(_game, BridgeInstaller.ExeName), "not really an exe");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Override => Path.Combine(_game, "override.cfg");

    private string[] GameFiles() =>
        Directory.GetFiles(_game).Select(Path.GetFileName).Order().ToArray()!;

    // Install copies the bridge script and adds its autoload line.
    [Fact]
    public void InstallWritesScriptAndAutoload()
    {
        var installer = new BridgeInstaller(_game);
        installer.Install("extends Node");

        Assert.Equal("extends Node", File.ReadAllText(installer.ScriptPath));
        string cfg = File.ReadAllText(Override);
        Assert.Contains("[autoload]", cfg);
        Assert.Contains($"AdvisorBridge=\"*{_game.Replace('\\', '/')}/advisor_bridge.gd\"", cfg);
        Assert.True(installer.IsInstalled);
    }

    // Install reports whether it changed anything, so a repeat install can say so.
    [Fact]
    public void InstallSaysWhetherAnythingChanged()
    {
        const string exe = @"C:\Apps\Buckshot Advisor\BuckshotAdvisor.Launcher.exe";
        var installer = new BridgeInstaller(_game);

        Assert.True(installer.Install("v1", exe));
        Assert.False(installer.Install("v1", exe)); // the same build again: nothing to do
        Assert.True(installer.Install("v2", exe)); // a newer bridge script
        Assert.True(installer.Install("v2", @"D:\Elsewhere\BuckshotAdvisor.exe")); // the app moved
        Assert.Contains("D:/Elsewhere/BuckshotAdvisor.exe", File.ReadAllText(installer.LauncherPath));
        Assert.True(installer.Install("v2")); // launcher dropped
        Assert.False(installer.Install("v2"));
    }

    // With no override.cfg before, uninstalling leaves none behind.
    [Fact]
    public void UninstallWithoutAnOriginalLeavesNothingBehind()
    {
        string[] before = GameFiles();
        var installer = new BridgeInstaller(_game);

        installer.Install("v1");
        installer.Install("v2"); // twice is fine
        Assert.Equal("v2", File.ReadAllText(installer.ScriptPath));
        installer.Uninstall();
        installer.Uninstall(); // twice is fine too

        Assert.Equal(before, GameFiles());
        Assert.False(installer.IsInstalled);
    }

    // An override.cfg the player already had is merged into, then restored byte for byte.
    [Fact]
    public void ExistingOverrideIsMergedAndRestoredExactly()
    {
        // Unusual line endings and spacing must survive the round trip byte for byte.
        byte[] original = "[display]\r\nwindow/size/mode=3\r\n\r\n[autoload]\r\nOtherMod=\"*res://other.gd\"\r\n"u8.ToArray();
        File.WriteAllBytes(Override, original);
        var installer = new BridgeInstaller(_game);

        installer.Install("x");
        installer.Install("x");
        string merged = File.ReadAllText(Override);
        Assert.Contains("window/size/mode=3", merged);
        Assert.Contains("OtherMod=\"*res://other.gd\"", merged);
        Assert.Single(merged.Split('\n'), l => l.StartsWith("AdvisorBridge="));

        installer.Uninstall();
        Assert.Equal(original, File.ReadAllBytes(Override));
        Assert.Equal(new[] { BridgeInstaller.ExeName, "override.cfg" }, GameFiles());
    }

    // Uninstall takes out only the advisor's lines: what was added to override.cfg since install
    // (another mod, a setting) stays.
    [Fact]
    public void UninstallKeepsWhatWasAddedSinceInstall()
    {
        File.WriteAllText(Override, "[display]\nwindow/size/mode=3\n");
        var installer = new BridgeInstaller(_game);
        installer.Install("x", advisorExe: @"C:\Apps\BuckshotAdvisor.Launcher.exe");

        string cfg = File.ReadAllText(Override);
        cfg = OverrideCfg.SetAutoload(cfg, "LaterMod", "LaterMod=\"*res://later.gd\"");
        File.WriteAllText(Override, cfg + "\n[audio]\nbuses/default=\"res://bus.tres\"\n");

        installer.Uninstall();
        string after = File.ReadAllText(Override);
        Assert.Contains("window/size/mode=3", after);
        Assert.Contains("LaterMod=\"*res://later.gd\"", after);
        Assert.Contains("buses/default=\"res://bus.tres\"", after);
        Assert.DoesNotContain("AdvisorBridge", after);
        Assert.DoesNotContain("AdvisorLauncher", after);
        Assert.Equal(new[] { BridgeInstaller.ExeName, "override.cfg" }, GameFiles());
    }

    // An override.cfg that install created, then another mod added to, is kept for that mod.
    [Fact]
    public void UninstallKeepsAFileInstallMadeIfAnotherModUsesIt()
    {
        var installer = new BridgeInstaller(_game);
        installer.Install("x");
        File.WriteAllText(Override, OverrideCfg.SetAutoload(File.ReadAllText(Override), "LaterMod", "LaterMod=\"*res://later.gd\""));

        installer.Uninstall();
        Assert.Equal("[autoload]\n\nLaterMod=\"*res://later.gd\"\n", File.ReadAllText(Override));
    }

    // The section install added to a file that had none goes again with its lines.
    [Fact]
    public void UninstallRestoresAFileWithoutAnAutoloadSectionExactly()
    {
        byte[] original = "[display]\r\nwindow/size/mode=3\r\n"u8.ToArray();
        File.WriteAllBytes(Override, original);
        var installer = new BridgeInstaller(_game);
        installer.Install("x", advisorExe: @"C:\Apps\BuckshotAdvisor.Launcher.exe");
        Assert.Contains("[autoload]", File.ReadAllText(Override));

        installer.Uninstall();
        Assert.Equal(original, File.ReadAllBytes(Override));
    }

    // A folder without the game's exe is refused.
    [Fact]
    public void RefusesAFolderWithoutTheGame() =>
        Assert.Throws<DirectoryNotFoundException>(() => new BridgeInstaller(_root));

    // The game is found through Steam's libraryfolders.vdf.
    [Fact]
    public void FindsTheGameThroughLibraryFolders()
    {
        string steam = Path.Combine(_root, "Steam");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        // libraryfolders.vdf escapes backslashes.
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0" { "path"  "{{steam.Replace("\\", "\\\\")}}" }
                "1" { "path"  "{{_root.Replace("\\", "\\\\")}}" "apps" { "2835570" "1" } }
            }
            """);

        Assert.Equal(_game, BridgeInstaller.FindGameFolder(hint: null, steamRoot: steam));
    }

    // The found folder comes back with the casing it has on disk.
    [Fact]
    public void ReturnsTheFolderWithItsRealCasing()
    {
        string shouted = _game.ToUpperInvariant();
        if (!Directory.Exists(shouted)) return; // case-sensitive file system: nothing to fix
        Assert.Equal(_game, BridgeInstaller.FindGameFolder(shouted));
    }

    // Either the Steam folder or the game's own folder works as a hint.
    [Fact]
    public void AcceptsTheSteamFolderOrTheExeFolderAsAHint()
    {
        Assert.Equal(_game, BridgeInstaller.FindGameFolder(Path.GetDirectoryName(_game)));
        Assert.Equal(_game, BridgeInstaller.FindGameFolder(_game));
        Assert.Null(BridgeInstaller.FindGameFolder(_root));
    }

    // An override.cfg that was there before install and has since been deleted comes back from the
    // backup on uninstall: the backup is the only copy left.
    [Fact]
    public void UninstallBringsBackADeletedOriginal()
    {
        const string original = "[display]\nwindow/size/mode=3\n";
        File.WriteAllText(Override, original);
        var installer = new BridgeInstaller(_game);
        installer.Install("extends Node");
        File.Delete(Override);

        installer.Uninstall();
        Assert.Equal(original, File.ReadAllText(Override));
        Assert.DoesNotContain("override.cfg.advisor-backup", GameFiles());
    }

    // A cut-short install record doesn't stop the uninstall, and the original still comes back.
    [Fact]
    public void UninstallWithAnUnreadableRecord()
    {
        const string original = "[display]\nwindow/size/mode=3\n";
        File.WriteAllText(Override, original);
        var installer = new BridgeInstaller(_game);
        installer.Install("extends Node");
        File.WriteAllText(Path.Combine(_game, "advisor_bridge_install.json"), "{\"Overri");

        installer.Uninstall();
        Assert.Equal(original, File.ReadAllText(Override));
        Assert.False(installer.IsInstalled);
        Assert.DoesNotContain("advisor_bridge.gd", GameFiles());
    }
}

/// <summary>Installing the bridge: the override.cfg autoload lines are added once and removed exactly (see <see cref="Installer.BridgeInstaller"/>).</summary>
public class OverrideCfgTests
{
    // An empty override.cfg gets an [autoload] section.
    [Fact]
    public void AddsASectionToAnEmptyFile() =>
        Assert.Equal("[autoload]\n\nA=\"*x\"\n", OverrideCfg.SetAutoload("", "A", "A=\"*x\""));

    // Our key is replaced inside [autoload] only, not in other sections.
    [Fact]
    public void ReplacesTheKeyOnlyInsideAutoload()
    {
        string cfg = "[other]\nA=1\n\n[autoload]\nA=\"*old\"\nB=\"*b\"\n\n[later]\nC=2\n";
        string result = OverrideCfg.SetAutoload(cfg, "A", "A=\"*new\"");
        Assert.Equal("[other]\nA=1\n\n[autoload]\nA=\"*new\"\nB=\"*b\"\n\n[later]\nC=2\n", result);
    }

    // A new key goes at the end of an existing [autoload] section.
    [Fact]
    public void AppendsToTheEndOfAnExistingSection()
    {
        string cfg = "[autoload]\nB=\"*b\"\n\n[later]\nC=2\n";
        Assert.Equal("[autoload]\nB=\"*b\"\nA=\"*a\"\n\n[later]\nC=2\n", OverrideCfg.SetAutoload(cfg, "A", "A=\"*a\""));
    }

}
