using System.Text.Json;
using System.Text.RegularExpressions;

namespace BuckshotAdvisor.Installer;

/// <summary>
/// Puts the bridge script into the game and takes it out again.
///
/// Godot reads an optional "override.cfg" next to the game's exe at start-up and merges it into the
/// project settings. Adding an [autoload] entry there makes the game load our script as an extra
/// node, without touching the game's own files:
///
///     [autoload]
///     AdvisorBridge="*C:/.../Buckshot Roulette_windows/advisor_bridge.gd"
///
/// Install copies advisor_bridge.gd next to the exe and adds that line (merging into an existing
/// override.cfg after backing it up). Uninstall puts everything back exactly as it was. Both can be
/// run any number of times.
/// </summary>
public sealed class BridgeInstaller
{
    public const string ExeName = "Buckshot Roulette.exe";
    public const string ScriptFileName = "advisor_bridge.gd";
    public const string AutoloadName = "AdvisorBridge";
    private const string OverrideFileName = "override.cfg";
    private const string BackupFileName = "override.cfg.advisor-backup";
    private const string RecordFileName = "advisor_bridge_install.json";

    /// <summary>The folder that holds the game's exe.</summary>
    public string GameFolder { get; }

    public BridgeInstaller(string gameFolder)
    {
        if (!File.Exists(Path.Combine(gameFolder, ExeName)))
            throw new DirectoryNotFoundException($"\"{ExeName}\" isn't in {gameFolder}.");
        GameFolder = gameFolder;
    }

    private string OverridePath => Path.Combine(GameFolder, OverrideFileName);
    private string BackupPath => Path.Combine(GameFolder, BackupFileName);
    private string RecordPath => Path.Combine(GameFolder, RecordFileName);
    public string ScriptPath => Path.Combine(GameFolder, ScriptFileName);

    /// <summary>The override.cfg line that makes Godot load the bridge ("*" = add it as a node).</summary>
    public string AutoloadLine => $"{AutoloadName}=\"*{ScriptPath.Replace('\\', '/')}\"";

    public bool IsInstalled => File.Exists(RecordPath);

    /// <summary>Remembers what install changed, so uninstall can undo exactly that.</summary>
    private sealed record InstallRecord(bool OverrideExisted);

    public void Install(string scriptSource)
    {
        // Only the first install decides what "before" looked like; later ones just refresh.
        if (!IsInstalled)
        {
            bool existed = File.Exists(OverridePath);
            if (existed) File.Copy(OverridePath, BackupPath, overwrite: true);
            File.WriteAllText(RecordPath, JsonSerializer.Serialize(new InstallRecord(existed)));
        }

        File.WriteAllText(ScriptPath, scriptSource);
        string current = File.Exists(OverridePath) ? File.ReadAllText(OverridePath) : "";
        File.WriteAllText(OverridePath, OverrideCfg.SetAutoload(current, AutoloadName, AutoloadLine));
    }

    public void Uninstall()
    {
        if (IsInstalled)
        {
            var record = JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(RecordPath))!;
            if (record.OverrideExisted && File.Exists(BackupPath))
                File.Copy(BackupPath, OverridePath, overwrite: true);
            else
                File.Delete(OverridePath);
            File.Delete(BackupPath);
            File.Delete(RecordPath);
        }
        File.Delete(ScriptPath); // no error if it's already gone
    }

    // ---- finding the game ----

    /// <summary>
    /// The folder with the game's exe: from <paramref name="hint"/> (the exe's folder or the game's
    /// Steam folder), or else by searching every Steam library listed in libraryfolders.vdf.
    /// </summary>
    public static string? FindGameFolder(string? hint, string? steamRoot = null)
    {
        if (hint != null) return ExeFolderIn(hint);

        steamRoot ??= DefaultSteamRoot();
        if (steamRoot == null) return null;
        foreach (string library in SteamLibraries(steamRoot))
        {
            string? found = ExeFolderIn(Path.Combine(library, "steamapps", "common", "Buckshot Roulette"));
            if (found != null) return found;
        }
        return null;
    }

    private static string? ExeFolderIn(string folder)
    {
        foreach (string candidate in new[] { folder, Path.Combine(folder, "Buckshot Roulette_windows") })
            if (File.Exists(Path.Combine(candidate, ExeName))) return WithRealCasing(candidate);
        return null;
    }

    /// <summary>
    /// The path spelled the way it is on disk. Steam's registry entry is all lower case
    /// ("c:/program files (x86)/steam"), and Godot warns about paths whose case doesn't match.
    /// </summary>
    public static string WithRealCasing(string path)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(path));
        if (dir.Parent == null) return dir.FullName.ToUpperInvariant(); // drive root, e.g. "C:\"
        string parent = WithRealCasing(dir.Parent.FullName);
        string? name = Directory.EnumerateFileSystemEntries(parent, dir.Name).Select(Path.GetFileName).FirstOrDefault();
        return Path.Combine(parent, name ?? dir.Name);
    }

    /// <summary>Steam's own folder plus every "path" in steamapps/libraryfolders.vdf.</summary>
    public static IEnumerable<string> SteamLibraries(string steamRoot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(steamRoot) };
        yield return steamRoot;

        string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\""))
        {
            string path = m.Groups[1].Value.Replace("\\\\", "\\");
            if (seen.Add(Path.GetFullPath(path))) yield return path;
        }
    }

    private static string? DefaultSteamRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string path && Directory.Exists(path)) return path;
        }
        string fallback = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(fallback) ? fallback : null;
    }
}

/// <summary>Minimal, text-preserving edits to a Godot override.cfg (an INI-style ConfigFile).</summary>
public static class OverrideCfg
{
    /// <summary>
    /// Returns <paramref name="cfg"/> with "<paramref name="key"/>=..." in [autoload] replaced by
    /// <paramref name="line"/> (or added). Everything else is kept as it was.
    /// </summary>
    public static string SetAutoload(string cfg, string key, string line)
    {
        var lines = cfg.Length == 0 ? new List<string>() : cfg.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);

        int section = lines.FindIndex(l => l.Trim() == "[autoload]");
        if (section < 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add("[autoload]");
            lines.Add("");
            lines.Add(line);
            return string.Join("\n", lines) + "\n";
        }

        int end = lines.FindIndex(section + 1, l => l.TrimStart().StartsWith('['));
        if (end < 0) end = lines.Count;
        int existing = lines.FindIndex(section + 1, end - section - 1, l => IsKey(l, key));
        if (existing >= 0) lines[existing] = line;
        else
        {
            // Add after the section's last non-blank line.
            int at = end;
            while (at > section + 1 && string.IsNullOrWhiteSpace(lines[at - 1])) at--;
            lines.Insert(at, line);
        }
        return string.Join("\n", lines) + "\n";
    }

    private static bool IsKey(string line, string key)
    {
        int eq = line.IndexOf('=');
        return eq > 0 && line[..eq].Trim() == key;
    }
}
