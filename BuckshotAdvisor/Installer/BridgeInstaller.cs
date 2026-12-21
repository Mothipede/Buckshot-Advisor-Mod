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
/// override.cfg after backing it up). Uninstall takes out only what install added. Both can be
/// run any number of times.
/// </summary>
public sealed class BridgeInstaller
{
    // File and autoload names in the game folder.
    public const string ExeName = "Buckshot Roulette.exe";
    public const string ScriptFileName = "advisor_bridge.gd";
    public const string AutoloadName = "AdvisorBridge";
    public const string LauncherFileName = "advisor_launcher.gd";
    public const string LauncherAutoloadName = "AdvisorLauncher";
    // override.cfg, its backup, and a small record of what install did.
    public const string OverrideFileName = "override.cfg";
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

    // Full paths to each of those files in this game folder.
    private string OverridePath => Path.Combine(GameFolder, OverrideFileName);
    private string BackupPath => Path.Combine(GameFolder, BackupFileName);
    private string RecordPath => Path.Combine(GameFolder, RecordFileName);
    public string ScriptPath => Path.Combine(GameFolder, ScriptFileName);
    public string LauncherPath => Path.Combine(GameFolder, LauncherFileName);

    /// <summary>The override.cfg line that makes Godot load the bridge ("*" = add it as a node).</summary>
    public string AutoloadLine => AutoloadEntry(AutoloadName, ScriptPath);

    /// <summary>The override.cfg line that makes Godot load the launcher.</summary>
    public string LauncherAutoloadLine => AutoloadEntry(LauncherAutoloadName, LauncherPath);

    // An [autoload] line for the script at path, with Godot's forward slashes.
    private static string AutoloadEntry(string name, string path) => $"{name}=\"*{path.Replace('\\', '/')}\"";

    // Installed means our install record is in the game folder.
    public bool IsInstalled => File.Exists(RecordPath);

    /// <summary>True when the game will start the advisor by itself (see <see cref="LauncherScript"/>).</summary>
    public bool StartsAdvisor => File.Exists(LauncherPath);

    /// <summary>Remembers what install changed, so uninstall can undo exactly that.</summary>
    private sealed record InstallRecord(bool OverrideExisted);

    /// <summary>
    /// Installs the bridge. With <paramref name="advisorExe"/>, also installs a second, tiny autoload
    /// that starts that exe ("session" mode) whenever the game starts; without it, removes that
    /// launcher if an earlier install added one. Every run writes this build's scripts; a file that
    /// already says exactly that is left alone. Returns false when nothing needed changing.
    /// </summary>
    public bool Install(string scriptSource, string? advisorExe = null)
    {
        bool changed = false;
        // Only the first install decides what "before" looked like; later ones just refresh.
        if (!IsInstalled)
        {
            // Back up an existing override.cfg and note whether there was one.
            bool existed = File.Exists(OverridePath);
            if (existed) File.Copy(OverridePath, BackupPath, overwrite: true);
            File.WriteAllText(RecordPath, JsonSerializer.Serialize(new InstallRecord(existed)));
            changed = true;
        }

        // Write the bridge script and its autoload line.
        changed |= WriteIfChanged(ScriptPath, scriptSource);
        string before = File.Exists(OverridePath) ? File.ReadAllText(OverridePath) : "";
        string cfg = OverrideCfg.SetAutoload(before, AutoloadName, AutoloadLine);
        // Autostart: add the launcher script and its line too.
        if (advisorExe != null)
        {
            changed |= WriteIfChanged(LauncherPath, LauncherScript(advisorExe));
            cfg = OverrideCfg.SetAutoload(cfg, LauncherAutoloadName, LauncherAutoloadLine);
        }
        else
        {
            // No autostart: take out any launcher an earlier install added.
            changed |= File.Exists(LauncherPath);
            File.Delete(LauncherPath);
            cfg = OverrideCfg.RemoveAutoload(cfg, LauncherAutoloadName);
        }
        changed |= WriteIfChanged(OverridePath, cfg);
        return changed;
    }

    private static bool WriteIfChanged(string path, string text)
    {
        // Same text already there: leave the file (and its date) alone.
        if (File.Exists(path) && File.ReadAllText(path) == text) return false;
        File.WriteAllText(path, text);
        return true;
    }

    /// <summary>
    /// The launcher autoload: on game start it runs "advisor session --game-pid &lt;game&gt;", which
    /// shows the overlay and exits by itself when the game closes. If the advisor's exe is gone
    /// (deleted without uninstalling), it does nothing and the game runs as normal.
    /// OS.create_process doesn't wait and never stops the game from starting. It also asks for the
    /// game window to come to the front, a few times while the game starts, until it has been there.
    /// </summary>
    public static string LauncherScript(string advisorExe)
    {
        // Godot wants forward slashes, and quotes would break the string.
        string exe = advisorExe.Replace('\\', '/').Replace("\"", "");
        return $$"""
            # advisor_launcher.gd - starts Buckshot Advisor together with the game.
            # Written by the advisor's installer; removed again by its uninstaller. Loaded through
            # override.cfg ([autoload] AdvisorLauncher). It only starts the advisor's own exe.
            extends Node

            const ADVISOR_EXE := "{{exe}}"

            # How many times, a second apart, to ask for the front while the game starts.
            const FRONT_TRIES := 5

            func _ready() -> void:
            	if OS.get_name() != "Windows" or not FileAccess.file_exists(ADVISOR_EXE):
            		return
            	OS.create_process(ADVISOR_EXE, PackedStringArray(["session", "--game-pid", str(OS.get_process_id())]), false)
            	_come_to_front()

            # Started from Steam, the game can open behind it, as a black box that only goes fullscreen
            # once clicked. Ask Windows to bring the game window to the front until it gets there once
            # (Windows may refuse and flash its taskbar button instead). Stops at the first focus, so
            # switching away later is left alone.
            func _come_to_front() -> void:
            	for i in FRONT_TRIES:
            		if DisplayServer.window_is_focused():
            			return
            		DisplayServer.window_move_to_foreground()
            		await get_tree().create_timer(1.0).timeout

            """;
    }

    /// <summary>
    /// Takes the bridge out: deletes its scripts and removes only its own two lines from
    /// override.cfg, so whatever else was added there since install (another mod, a setting) stays.
    /// When nothing else changed, the file comes back byte for byte as it was before install, or is
    /// deleted if install created it. Safe to run any number of times.
    /// </summary>
    public void Uninstall()
    {
        // What install found before it changed anything.
        InstallRecord? record = ReadRecord();
        // Install only backs up an override.cfg that was there, so a backup without a readable record is one too.
        string? original = record is not { OverrideExisted: false } && File.Exists(BackupPath) ? File.ReadAllText(BackupPath) : null;

        // Take our lines out of override.cfg.
        if (File.Exists(OverridePath))
        {
            string cfg = File.ReadAllText(OverridePath);
            string cleaned = OverrideCfg.RemoveAutoload(OverrideCfg.RemoveAutoload(cfg, AutoloadName), LauncherAutoloadName);
            // An [autoload] section install added, now empty, goes too.
            if (original == null || !OverrideCfg.HasAutoloadSection(original))
                cleaned = OverrideCfg.RemoveEmptyAutoloadSection(cleaned);

            if (original != null && OverrideCfg.SameSettings(cleaned, original))
                File.Copy(BackupPath, OverridePath, overwrite: true); // exactly as it was, line endings and all
            else if (record is { OverrideExisted: false } && string.IsNullOrWhiteSpace(cleaned))
                File.Delete(OverridePath); // install made it, and only our lines were in it
            else if (cleaned != cfg)
                File.WriteAllText(OverridePath, cleaned);
        }
        // override.cfg was there before install and is gone now (deleted by hand or by another tool):
        // the backup is the only copy of the player's file, so it goes back rather than away.
        else if (original != null)
            File.Copy(BackupPath, OverridePath);
        // Remove every file install added.
        File.Delete(BackupPath);
        File.Delete(RecordPath);
        File.Delete(ScriptPath); // no error if it's already gone
        File.Delete(LauncherPath);
    }

    /// <summary>What install recorded, or null when there's no record or it can't be read (cut short or edited).</summary>
    private InstallRecord? ReadRecord()
    {
        if (!IsInstalled) return null;
        try { return JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(RecordPath)); }
        catch (JsonException) { return null; }
    }

    // ---- finding the game ----

    /// <summary>
    /// The folder with the game's exe: from <paramref name="hint"/> (the exe's folder or the game's
    /// Steam folder), or else by searching every Steam library listed in libraryfolders.vdf.
    /// </summary>
    public static string? FindGameFolder(string? hint, string? steamRoot = null)
    {
        // A folder was given: look only there.
        if (hint != null) return ExeFolderIn(hint);

        steamRoot ??= DefaultSteamRoot();
        if (steamRoot == null) return null;
        // Otherwise look in every Steam library.
        foreach (string library in SteamLibraries(steamRoot))
        {
            string? found = ExeFolderIn(Path.Combine(library, "steamapps", "common", "Buckshot Roulette"));
            if (found != null) return found;
        }
        return null;
    }

    private static string? ExeFolderIn(string folder)
    {
        // The exe is either right in the folder or in its "_windows" subfolder.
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
        // Fix the parent first, then look up this folder's real name.
        string parent = WithRealCasing(dir.Parent.FullName);
        string? name = Directory.EnumerateFileSystemEntries(parent, dir.Name).Select(Path.GetFileName).FirstOrDefault();
        return Path.Combine(parent, name ?? dir.Name);
    }

    /// <summary>Steam's own folder plus every "path" in steamapps/libraryfolders.vdf.</summary>
    public static IEnumerable<string> SteamLibraries(string steamRoot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(steamRoot) };
        yield return steamRoot;

        // Read the extra library paths out of libraryfolders.vdf.
        string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\""))
        {
            // The file escapes backslashes; undo that.
            string path = m.Groups[1].Value.Replace("\\\\", "\\");
            if (seen.Add(Path.GetFullPath(path))) yield return path;
        }
    }

    private static string? DefaultSteamRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            // Steam's own path from the registry.
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string path && Directory.Exists(path)) return path;
        }
        // Otherwise the usual install folder.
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
        // Work line by line, ignoring the final empty line.
        var lines = cfg.Length == 0 ? new List<string>() : Lines(cfg);
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);

        var (section, end, existing) = FindAutoload(lines, key);
        // No [autoload] section yet: add one at the end with our line.
        if (section < 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.AddRange(["[autoload]", "", line]);
        }
        // Replace our old line, or add it to the section.
        else if (existing >= 0) lines[existing] = line;
        else
        {
            // Add after the section's last non-blank line.
            int at = end;
            while (at > section + 1 && string.IsNullOrWhiteSpace(lines[at - 1])) at--;
            lines.Insert(at, line);
        }
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>Returns <paramref name="cfg"/> without "<paramref name="key"/>=..." in [autoload].</summary>
    public static string RemoveAutoload(string cfg, string key)
    {
        if (cfg.Length == 0) return cfg;
        // Find our line and take it out.
        var lines = Lines(cfg);
        int existing = FindAutoload(lines, key).Existing;
        if (existing < 0) return cfg;
        lines.RemoveAt(existing);
        return string.Join("\n", lines);
    }

    /// <summary>The names of every script in <paramref name="cfg"/>'s [autoload] section, in order (ours too).</summary>
    public static List<string> AutoloadKeys(string cfg)
    {
        var lines = Lines(cfg);
        var (section, end) = FindSection(lines);
        var keys = new List<string>();
        if (section < 0) return keys;
        // "key=value" lines; blank lines and ;comments have no key.
        for (int i = section + 1; i < end; i++)
            if (lines[i].IndexOf('=') is var eq && eq > 0 && !lines[i].TrimStart().StartsWith(';'))
                keys.Add(lines[i][..eq].Trim());
        return keys;
    }

    /// <summary>True when <paramref name="cfg"/> has an [autoload] section, empty or not.</summary>
    public static bool HasAutoloadSection(string cfg) =>
        FindSection(Lines(cfg)).Section >= 0;

    /// <summary>
    /// Returns <paramref name="cfg"/> without its [autoload] section if that holds nothing but blank
    /// lines, along with the blank line <see cref="SetAutoload"/> puts before a section it adds at the end.
    /// </summary>
    public static string RemoveEmptyAutoloadSection(string cfg)
    {
        var lines = Lines(cfg);
        // The section and where it ends (the next header, or the end of the file).
        var (section, end) = FindSection(lines);
        if (section < 0) return cfg;
        bool last = end == lines.Count;
        // Leave it alone if anything is still in it.
        for (int i = section + 1; i < end; i++)
            if (!string.IsNullOrWhiteSpace(lines[i])) return cfg;

        // Remove the header (and the blank line before it, if it was last).
        int from = section;
        if (last && from > 0 && string.IsNullOrWhiteSpace(lines[from - 1])) from--;
        lines.RemoveRange(from, end - from);
        string result = string.Join("\n", lines);
        return result.Length > 0 && last ? result + "\n" : result;
    }

    /// <summary>The same text apart from line endings and blank lines at the end.</summary>
    public static bool SameSettings(string a, string b) =>
        a.Replace("\r\n", "\n").TrimEnd('\n') == b.Replace("\r\n", "\n").TrimEnd('\n');

    /// <summary>
    /// Line indexes: the [autoload] header, the first line past its section, and the
    /// "<paramref name="key"/>=..." line in it. -1 for what isn't there (all three with no section).
    /// </summary>
    private static (int Section, int End, int Existing) FindAutoload(List<string> lines, string key)
    {
        // The section header, where the section ends, and our key's line.
        var (section, end) = FindSection(lines);
        return (section, end, section < 0 ? -1 : lines.FindIndex(section + 1, end - section - 1, l => IsKey(l, key)));
    }

    /// <summary>Line indexes of the [autoload] header and the first line past its section; (-1, -1) with no section.</summary>
    private static (int Section, int End) FindSection(List<string> lines)
    {
        int section = lines.FindIndex(l => l.Trim() == "[autoload]");
        if (section < 0) return (-1, -1);
        int end = lines.FindIndex(section + 1, l => l.TrimStart().StartsWith('['));
        return (section, end < 0 ? lines.Count : end);
    }

    // The lines of a cfg, whatever its line endings.
    private static List<string> Lines(string cfg) => cfg.Replace("\r\n", "\n").Split('\n').ToList();

    private static bool IsKey(string line, string key)
    {
        // "key=value": compare the part before '='.
        int eq = line.IndexOf('=');
        return eq > 0 && line[..eq].Trim() == key;
    }
}
