using System.Diagnostics;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Installer;

/// <summary>
/// The one place the advisor's app lives, %LocalAppData%\Programs\Buckshot Advisor (the folder the
/// Windows installer uses too), so the game always starts the same, current copy however it was
/// installed. `install` run from anywhere else (an unzipped portable folder, a build's bin folder)
/// copies the app there first: only files that differ, and files left from an older copy are removed.
/// A folder the Windows installer manages (it has Inno Setup's unins000.exe) keeps its uninstaller.
/// </summary>
public static class AppFolder
{
    public const string AdvisorExeName = "BuckshotAdvisor.exe";
    // Process names of the advisor's three programs.
    private static readonly string[] ProcessNames = ["BuckshotAdvisor", "BuckshotAdvisor.Overlay", "BuckshotAdvisor.Launcher"];
    // File types that belong to the app.
    private static readonly string[] AppExtensions = [".exe", ".dll", ".json", ".pdb", ".txt"];

    // %LocalAppData%\Programs\Buckshot Advisor; tests point this somewhere else.
    public static string DefaultPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Buckshot Advisor");

    /// <summary>True when the Windows installer put the app in <paramref name="folder"/>; its uninstaller removes it.</summary>
    public static bool IsSetupManaged(string folder) => File.Exists(Path.Combine(folder, "unins000.exe"));

    // True when both paths name the same folder (ignoring case and trailing slashes).
    public static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>What <see cref="Sync"/> did.</summary>
    /// <param name="Changed">Files written (new or different).</param>
    /// <param name="Removed">Files from an older copy that are gone now.</param>
    /// <param name="Locked">Files that are in use, so nothing was copied (a session is running).</param>
    public sealed record SyncResult(int Changed, int Removed, IReadOnlyList<string> Locked)
    {
        public bool UpToDate => Changed == 0 && Removed == 0 && Locked.Count == 0;
    }

    /// <summary>
    /// The app's files in <paramref name="appDir"/> (the folder of the running exe), by the name they
    /// get in the app folder. A development build keeps the overlay in its own project's bin folder;
    /// its files come first so the advisor's own (BuckshotAdvisor.dll, runtimeconfig, deps) win.
    /// </summary>
    public static Dictionary<string, string> AppFiles(string appDir)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (DevOverlayFolder(appDir) is { } overlay) AddFolder(files, overlay);
        AddFolder(files, appDir);
        return files;
    }

    private static void AddFolder(Dictionary<string, string> files, string folder)
    {
        // Top-level app files: only the build's own (see BelongsToBuild), so other files that happen
        // to be in the same folder, say an unzipped copy in Downloads, never go into the app folder.
        var build = BuildFileNames(folder);
        foreach (string file in Directory.EnumerateFiles(folder))
            if (AppExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)
                && BelongsToBuild(Path.GetFileName(file), build))
                files[Path.GetFileName(file)] = file;
        // The font's licence, translated WinForms/runtime messages (de\, fr\, ...), native runtime parts.
        foreach (string dir in Directory.EnumerateDirectories(folder))
        {
            string name = Path.GetFileName(dir);
            if (name is not ("Fonts" or "runtimes") && !IsCultureName(name)) continue;
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                files[Path.GetRelativePath(folder, file)] = file;
        }
    }

    /// <summary>
    /// The file names the .deps.json files of the advisor's own programs list (their assemblies and
    /// native runtime files), and which of those programs are there. Null when none of them is.
    /// </summary>
    private static (HashSet<string> Assets, HashSet<string> Programs)? BuildFileNames(string folder)
    {
        var deps = ProcessNames.Select(name => Path.Combine(folder, name + ".deps.json")).Where(File.Exists).ToList();
        if (deps.Count == 0) return null;
        var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in deps)
        {
            programs.Add(Path.GetFileName(file)[..^".deps.json".Length]);
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                if (!doc.RootElement.TryGetProperty("targets", out var targets)) continue;
                // targets -> framework -> library -> runtime/native/resources -> "path/to/file.dll".
                foreach (var target in targets.EnumerateObject())
                    foreach (var library in target.Value.EnumerateObject())
                        foreach (string kind in (string[])["runtime", "native", "resources"])
                            if (library.Value.TryGetProperty(kind, out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Object)
                                foreach (var asset in list.EnumerateObject())
                                    assets.Add(Path.GetFileName(asset.Name));
            }
            catch (System.Text.Json.JsonException) { /* unreadable: its program's own files still count */ }
        }
        return (assets, programs);
    }

    /// <summary>
    /// True for a file of the build: one its programs' .deps.json files list, a program's own exe,
    /// .dll, .pdb, .deps.json or .runtimeconfig.json, or the licence. A folder without any of those
    /// .deps.json files (not a .NET build) keeps every file of the app's types.
    /// </summary>
    private static bool BelongsToBuild(string name, (HashSet<string> Assets, HashSet<string> Programs)? build)
    {
        if (build is not { } b) return true;
        if (b.Assets.Contains(name) || name.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (string suffix in (string[])[".exe", ".dll", ".pdb", ".deps.json", ".runtimeconfig.json"])
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && b.Programs.Contains(name[..^suffix.Length]))
                return true;
        return false;
    }

    private static bool IsCultureName(string name)
    {
        // Folder names like "de" or "pt-BR".
        if (name.Length is < 2 or > 10) return false;
        try { return System.Globalization.CultureInfo.GetCultureInfo(name, predefinedOnly: true).Name.Length > 0; }
        catch (System.Globalization.CultureNotFoundException) { return false; }
    }

    /// <summary>
    /// Built from source, the overlay sits in Overlay/bin/&lt;config&gt;/&lt;tfm&gt;-windows rather than
    /// beside the advisor (bin/&lt;config&gt;/&lt;tfm&gt;). Null when it is beside it, or not there.
    /// </summary>
    public static string? DevOverlayFolder(string appDir)
    {
        // Already beside the advisor: no dev folder needed.
        if (File.Exists(Path.Combine(appDir, OverlayProcessSink.ExeName))) return null;
        // Walk up from bin/<config>/<tfm> to the project folder.
        var tfm = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDir)));
        var config = tfm.Parent;
        var project = config?.Parent?.Parent;
        if (config == null || project == null) return null;
        // Only inside the source tree: its Overlay folder holds the overlay's project file. Without
        // that check, an exe copied out alone (say to Downloads) would look in a folder like
        // C:\Overlay\bin\..., which any account on the PC can create.
        if (!File.Exists(Path.Combine(project.FullName, "Overlay", "BuckshotAdvisor.Overlay.csproj"))) return null;
        string dev = Path.Combine(project.FullName, "Overlay", "bin", config.Name, tfm.Name + "-windows");
        return File.Exists(Path.Combine(dev, OverlayProcessSink.ExeName)) ? dev : null;
    }

    /// <summary>
    /// Makes <paramref name="target"/> hold exactly the app in <paramref name="appDir"/> (plus Inno
    /// Setup's uninstaller, if it is there). Copies nothing at all if a file it would change is in
    /// use: then <see cref="SyncResult.Locked"/> lists them.
    /// </summary>
    public static SyncResult Sync(string appDir, string target)
    {
        // Files that are new or different in the target...
        var files = AppFiles(appDir);
        var changed = files.Where(f => !SameContent(f.Value, Path.Combine(target, f.Key))).ToList();
        // ...and files in the target the app no longer has (the uninstaller excepted).
        var stale = Directory.Exists(target)
            ? Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(target, f))
                .Where(f => !files.ContainsKey(f) && !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase))
                .ToList()
            : [];

        // If any of those is in use, change nothing.
        var locked = changed.Select(f => f.Key).Concat(stale).Where(f => IsLocked(Path.Combine(target, f))).ToList();
        if (locked.Count > 0) return new SyncResult(0, 0, locked);

        // Copy the changed files, then delete the stale ones.
        foreach (var (name, source) in changed)
        {
            string to = Path.Combine(target, name);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(source, to, overwrite: true);
        }
        foreach (string name in stale) File.Delete(Path.Combine(target, name));
        RemoveEmptyFolders(target);
        return new SyncResult(changed.Count, stale.Count, []);
    }

    /// <summary>
    /// Deletes the app folder that `install` copied (never one the Windows installer manages).
    /// False when it is in use; files that could be deleted are gone either way.
    /// </summary>
    public static bool Remove(string target)
    {
        // Nothing there, or the Windows installer owns it.
        if (!Directory.Exists(target) || IsSetupManaged(target)) return true;
        bool all = true;
        // Delete every file we can.
        foreach (string file in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).ToList())
        {
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { all = false; }
        }
        RemoveEmptyFolders(target);
        if (all && !Directory.EnumerateFileSystemEntries(target).Any()) Directory.Delete(target);
        return all;
    }

    /// <summary>True when one of the advisor's processes (session, overlay, launcher) is running from <paramref name="folder"/>.</summary>
    public static bool IsRunningFrom(string folder)
    {
        bool found = false;
        foreach (string name in ProcessNames)
            foreach (var p in Process.GetProcessesByName(name))
                using (p)
                {
                    // Skip ourselves.
                    if (p.Id == Environment.ProcessId) continue;
                    string? path = null;
                    // Reading another process's path can fail; then it's skipped.
                    try { path = p.MainModule?.FileName; }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                    // Look for one running from this folder.
                    if (path != null && SameFolder(Path.GetDirectoryName(path)!, folder)) found = true;
                }
        return found;
    }

    private static bool SameContent(string a, string b)
    {
        // Missing, or a different size: not the same.
        if (!File.Exists(b)) return false;
        var fa = new FileInfo(a);
        if (fa.Length != new FileInfo(b).Length) return false;
        // Same size: compare byte by byte.
        return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }

    private static bool IsLocked(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            // Can't open it exclusively: something has it open.
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    private static void RemoveEmptyFolders(string root)
    {
        if (!Directory.Exists(root)) return;
        // Deepest folders first, so parents empty out too.
        foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }
}
