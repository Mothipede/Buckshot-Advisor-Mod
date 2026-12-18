using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Tests;

/// <summary>Copying the app into its fixed folder. Fake build and app folders in %TEMP%.</summary>
public sealed class AppFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("advisor-appfolder-").FullName;
    private readonly string _build, _overlayBuild, _target;

    public AppFolderTests()
    {
        // The layout of a build from source: the overlay is in its own project's bin folder.
        _build = Path.Combine(_root, "BuckshotAdvisor", "bin", "Debug", "net10.0");
        _overlayBuild = Path.Combine(_root, "BuckshotAdvisor", "Overlay", "bin", "Debug", "net10.0-windows");
        _target = Path.Combine(_root, "Programs", "Buckshot Advisor");
        Write(_build, "BuckshotAdvisor.exe", "advisor exe");
        Write(_build, "BuckshotAdvisor.dll", "advisor dll");
        Write(_build, "BuckshotAdvisor.runtimeconfig.json", "advisor runtimeconfig");
        Write(_build, "BuckshotAdvisor.Launcher.exe", "launcher");
        Write(_build, "notes.md", "not part of the app");
        Write(Path.Combine(_build, "obj"), "junk.dll", "not part of the app");
        Write(_overlayBuild, "BuckshotAdvisor.Overlay.exe", "overlay exe");
        Write(_overlayBuild, "BuckshotAdvisor.dll", "older advisor dll copied with the overlay");
        Write(Path.Combine(_overlayBuild, "Fonts"), "VT323-OFL.txt", "licence");
        Write(Path.Combine(_overlayBuild, "de"), "System.Windows.Forms.resources.dll", "german");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Write(string dir, string name, string text)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name), text);
    }

    private string Target(string name) => File.ReadAllText(Path.Combine(_target, name));

    // A dev build's separate output folders are merged into one; where files clash, the advisor's own are kept.
    [Fact]
    public void DevBuildIsGatheredIntoOneFolderWithTheAdvisorsFilesWinning()
    {
        Assert.Equal(_overlayBuild, AppFolder.DevOverlayFolder(_build));
        var result = AppFolder.Sync(_build, _target);

        Assert.Equal(7, result.Changed); // the overlay's copy of BuckshotAdvisor.dll gives way to the advisor's
        Assert.Equal("advisor dll", Target("BuckshotAdvisor.dll"));
        Assert.Equal("overlay exe", Target("BuckshotAdvisor.Overlay.exe"));
        Assert.Equal("licence", Target(Path.Combine("Fonts", "VT323-OFL.txt")));
        Assert.Equal("german", Target(Path.Combine("de", "System.Windows.Forms.resources.dll")));
        Assert.False(File.Exists(Path.Combine(_target, "notes.md")));
        Assert.False(Directory.Exists(Path.Combine(_target, "obj")));
    }

    // Syncing again copies only changed files and removes ones no longer in the build.
    [Fact]
    public void SecondSyncCopiesOnlyWhatChangedAndDropsOldFiles()
    {
        AppFolder.Sync(_build, _target);
        Assert.True(AppFolder.Sync(_build, _target).UpToDate);

        Write(_build, "BuckshotAdvisor.dll", "advisor dll, newer");
        Write(_target, "Removed.dll", "left from an older version");
        Write(_target, "unins000.exe", "Inno Setup's uninstaller");
        var result = AppFolder.Sync(_build, _target);

        Assert.Equal((1, 1), (result.Changed, result.Removed));
        Assert.Equal("advisor dll, newer", Target("BuckshotAdvisor.dll"));
        Assert.False(File.Exists(Path.Combine(_target, "Removed.dll")));
        Assert.True(File.Exists(Path.Combine(_target, "unins000.exe")));
    }

    // A locked file stops the sync before it writes anything, so the folder is never half-updated.
    [Fact]
    public void FilesInUseStopTheCopyBeforeAnythingIsWritten()
    {
        AppFolder.Sync(_build, _target);
        Write(_build, "BuckshotAdvisor.dll", "advisor dll, newer");
        Write(_build, "BuckshotAdvisor.exe", "advisor exe, newer");

        AppFolder.SyncResult result;
        using (new FileStream(Path.Combine(_target, "BuckshotAdvisor.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
            result = AppFolder.Sync(_build, _target);

        Assert.Equal(new[] { "BuckshotAdvisor.exe" }, result.Locked);
        Assert.Equal("advisor dll", Target("BuckshotAdvisor.dll")); // untouched
        Assert.Equal(2, AppFolder.Sync(_build, _target).Changed); // and fine once it is free
    }

    // A published build already holds the overlay, so nothing is fetched from another folder.
    [Fact]
    public void PublishedFolderNeedsNoOverlayFromElsewhere()
    {
        Write(_build, "BuckshotAdvisor.Overlay.exe", "published overlay");
        Assert.Null(AppFolder.DevOverlayFolder(_build));
        Assert.DoesNotContain(AppFolder.AppFiles(_build).Values, f => f.StartsWith(_overlayBuild));
    }

    // Remove leaves a folder the installer owns (its uninstaller is there) in place, and deletes our own copy.
    [Fact]
    public void RemoveDeletesOurCopyButNotTheInstallersFolder()
    {
        AppFolder.Sync(_build, _target);
        Write(_target, "unins000.exe", "Inno Setup's uninstaller");
        Assert.True(AppFolder.Remove(_target));
        Assert.True(File.Exists(Path.Combine(_target, "BuckshotAdvisor.exe")));

        File.Delete(Path.Combine(_target, "unins000.exe"));
        Assert.True(AppFolder.Remove(_target));
        Assert.False(Directory.Exists(_target));
    }
}
