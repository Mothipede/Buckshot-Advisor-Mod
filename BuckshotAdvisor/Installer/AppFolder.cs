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
        // Top-level app files.
        foreach (string file in Directory.EnumerateFiles(folder))
            if (AppExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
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

    /// <summary>The advisor's processes (session, overlay, launcher) running from <paramref name="folder"/>.</summary>
    public static List<Process> RunningFrom(string folder)
    {
        var found = new List<Process>();
        foreach (string name in ProcessNames)
            foreach (var p in Process.GetProcessesByName(name))
            {
                // Skip ourselves.
                if (p.Id == Environment.ProcessId) continue;
                string? path = null;
                // Reading another process's path can fail; then it's skipped.
                try { path = p.MainModule?.FileName; }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                // Keep the ones running from this folder.
                if (path != null && SameFolder(Path.GetDirectoryName(path)!, folder)) found.Add(p);
                else p.Dispose();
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
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static void RemoveEmptyFolders(string root)
    {
        if (!Directory.Exists(root)) return;
        // Deepest folders first, so parents empty out too.
        foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }
}
