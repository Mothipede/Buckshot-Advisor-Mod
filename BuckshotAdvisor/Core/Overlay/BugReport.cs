using System.Text;
using System.Text.Json;
using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// What the bug report pop-up (Ctrl+Alt+I) sends: it opens the repository's bug form on GitHub with
/// its fields filled in from the URL. Nothing is sent from here: the player reads the form in the
/// browser and submits it themselves. The session log and the other mods go in only when ticked.
/// The pop-up after a crash makes one too, with the crash log alone (see OverlayForm.ShowCrashNotice).
/// </summary>
public sealed record BugReport
{
    /// <summary>The bug form, by the file name of its template in .github/ISSUE_TEMPLATE.</summary>
    public const string NewIssuePage = "https://github.com/alexmartheze/Buckshot-Advisor-Mod/issues/new";
    public const string Template = "bug_report.yml";

    /// <summary>
    /// The longest URL it makes. Browsers take far more, but GitHub turns longer ones away; the
    /// session log is cut from the top to fit (its last lines matter most).
    /// </summary>
    public const int MaxUrlLength = 8000;

    /// <summary>The most the player can type into the pop-up's box.</summary>
    public const int MaxNoteLength = 300;

    /// <summary>
    /// How many reports the pop-up opens per match (outside a match, until the next one starts), so
    /// one match can't flood the issues: after that, Report is greyed out.
    /// </summary>
    public const int MaxPerMatch = 3;

    /// <summary>The mod's version as the panel shows it ("v1.7.0"), or null for a development build.</summary>
    public string? Version { get; init; }
    /// <summary>The advice on the panel when the report was made, with its table; null outside a match.</summary>
    public Advice? Advice { get; init; }
    public bool Cheat { get; init; }
    public bool Blind { get; init; }
    public bool Performance { get; init; }
    /// <summary>What the player typed into the pop-up, if anything.</summary>
    public string Note { get; init; } = "";
    /// <summary>The session log, when ticked and found.</summary>
    public string? SessionLog { get; init; }
    /// <summary>The log of the session that crashed last time (see <see cref="Core.Overlay.CrashLog"/>): a crash report, with nothing else.</summary>
    public string? CrashLog { get; init; }
    /// <summary>The other mods found, when ticked.</summary>
    public IReadOnlyList<string>? Mods { get; init; }

    /// <summary>The bug form's game mode, by its dropdown's wording.</summary>
    public string Mode => Advice?.State is not { } s ? "Not in a match (install, start-up, menus)"
        : s.DoubleOrNothing ? "Double or nothing" : "Normal";

    /// <summary>
    /// The bug form's address with every field this report fills in, at most <see cref="MaxUrlLength"/> long.
    /// A crash report (<see cref="CrashLog"/>, from the pop-up after a crash) has the crash log and nothing else.
    /// </summary>
    public string Url()
    {
        string note = Clean(Note);
        bool crash = CrashLog != null;
        string title = note.Length > 0 ? Shorten(note.Replace('\n', ' '), 70)
            : crash ? "Crash report from the overlay" : "Bug report from the overlay";
        string What() => crash
            ? "The advisor crashed. Its log is below, ending with the error.\n\n_Sent from the overlay's crash pop-up._"
            : (note.Length > 0 ? note : "_Describe what you saw, and what you expected instead._")
              + "\n\n_Sent from the overlay's bug report (Ctrl+Alt+I)._";
        string url = $"{NewIssuePage}?template={Template}"
                     + Field("title", title)
                     + Field("mod-version", Version ?? "development build")
                     + Field("mode", Mode)
                     + Field("what-happened", What());
        // The "how to make it happen again" box: a crash's log; or the table and the mods, then the
        // session log, as many of its last lines as fit.
        string steps = CrashLog is { } crashLog ? WithLog(url, "", "Crash log", crashLog, "crash.log").TrimStart('\n')
            : SessionLog is { } log ? WithLog(url, Steps(), "Session log", log, "session.log")
            : Steps();
        url += Field("steps", steps);
        return Fit(url);
    }

    /// <summary>
    /// The box with a log added under a heading: as many of its last lines as fit in the link (counted
    /// as escaped), or, when not even its last line does, where to find it.
    /// </summary>
    private static string WithLog(string url, string steps, string name, string log, string file)
    {
        string head = steps + $"\n\n**{name}** (the last lines)\n```\n", tail = "\n```";
        var lines = log.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        int room = MaxUrlLength - url.Length - Field("steps", head + tail).Length;
        int from = lines.Length;
        // Add lines from the end while they fit.
        while (from > 0 && Uri.EscapeDataString(lines[from - 1] + "\n").Length <= room)
            room -= Uri.EscapeDataString(lines[--from] + "\n").Length;
        if (from < lines.Length) return head + string.Join("\n", lines[from..]) + tail;
        return steps + $"\n\n**{name}**: too long for the link; it's at %LocalAppData%\\BuckshotAdvisor\\{file}.";
    }

    // Without the log, a link only runs long with a long list of mods with long names and a note
    // typed in letters that escape to many characters each. Then it is cut at the limit, never inside
    // an escape ("%E2%80" of "%E2%80%99"): the end of the box is lost, but GitHub still reads the link.
    private static string Fit(string url)
    {
        if (url.Length <= MaxUrlLength) return url;
        int cut = MaxUrlLength;
        // Not inside one "%XX".
        if (url[cut - 1] == '%') cut -= 1;
        else if (url[cut - 2] == '%') cut -= 2;
        // Not between the bytes of one letter: back while the next "%XX" carries on the one before it.
        while (cut >= 3 && url[cut - 3] == '%' && IsContinuation(url, cut)) cut -= 3;
        return url[..cut];
    }

    // A "%XX" at that index that is a UTF-8 byte carrying on a letter (%80 to %BF).
    private static bool IsContinuation(string url, int at) =>
        at + 2 < url.Length && url[at] == '%' && "89AB".Contains(url[at + 1]);

    /// <summary>The "how to make it happen again" box: the table and the state file, then the modes and the mods.</summary>
    public string Steps()
    {
        var sb = new StringBuilder();
        if (Advice is { } a)
        {
            sb.AppendLine("**The table when the report was made**");
            sb.AppendLine($"- Turn: {(a.Turn == Side.Player ? "yours" : "the dealer's")}");
            sb.AppendLine($"- Shells: {AdviceText.CountLine(a)}, chambered first [{AdviceText.ShellStrip(a)}]. {AdviceText.ShellLine(a)}");
            sb.AppendLine($"- Health: you {a.PlayerHp}, dealer {a.DealerHp} (max {a.MaxHp})");
            if (a.State is { } s)
            {
                sb.AppendLine($"- Your items: {Items(s.PlayerItems)}");
                sb.AppendLine($"- Dealer's items: {Items(s.DealerItems)}");
            }
            sb.AppendLine($"- Advice ({AdviceText.Certainty(a)}):");
            for (int i = 0; i < a.Options.Count; i++)
                sb.AppendLine($"  {i + 1}. {Odds.Percent(a.Options[i].WinChance, 2)} {a.Options[i].Move}"); // two decimals: a close tie shows
            if (a.State is { } state)
            {
                sb.AppendLine();
                sb.AppendLine("State file (`BuckshotAdvisor state.json` rates it again):");
                sb.AppendLine("```json");
                sb.AppendLine(JsonSerializer.Serialize(state, Compact));
                sb.AppendLine("```");
            }
        }
        else sb.AppendLine("Not in a match when the report was made, so there's no table.");
        sb.AppendLine();
        sb.Append($"Cheat mode {OnOff(Cheat)}, blind mode {OnOff(Blind)}, optimized mode {OnOff(Performance)}.");
        if (Mods is { } mods)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine(mods.Count == 0 ? "**Other mods found**: none." : "**Other mods found**:");
            foreach (string mod in mods) sb.AppendLine($"- {mod}");
            sb.Append("(Not every mod can be spotted, so this list may miss some.)");
        }
        return sb.ToString();
    }

    // The state file on one line, enums by name.
    private static readonly JsonSerializerOptions Compact = new(StateDto.Options) { WriteIndented = false };

    private static string OnOff(bool on) => on ? "on" : "off";

    // "Beer x2, Handsaw", or "none".
    private static string Items(Dictionary<Item, int>? items) =>
        items is { Count: > 0 } ? string.Join(", ", items.Select(i => i.Value > 1 ? $"{Name(i.Key)} x{i.Value}" : Name(i.Key))) : "none";

    // "MagnifyingGlass" as "Magnifying Glass".
    private static string Name(Item item) =>
        string.Concat(item.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + c : c.ToString()));

    private static string Field(string name, string value) => $"&{name}={Uri.EscapeDataString(value)}";

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 3)].TrimEnd() + "...";

    /// <summary>Typed text as it goes in: control characters out (line breaks kept), trimmed, at most <see cref="MaxNoteLength"/>.</summary>
    public static string Clean(string text)
    {
        string kept = Printable(text).Trim();
        return kept.Length <= MaxNoteLength ? kept : kept[..MaxNoteLength];
    }

    /// <summary>Text without control characters, its line breaks kept (as "\n"): what typing or pasting puts in the box.</summary>
    public static string Printable(string text) =>
        new(text.Replace("\r\n", "\n").Where(c => c == '\n' || !char.IsControl(c)).ToArray());

    /// <summary>
    /// The session log (see <see cref="AdvisorData.SessionLogPath"/>), or null when there is none or it
    /// can't be read. The running session holds it open, so it is read without locking it.
    /// </summary>
    public static string? ReadSessionLog(string? path = null)
    {
        path ??= AdvisorData.SessionLogPath;
        try
        {
            if (!File.Exists(path)) return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            string text = reader.ReadToEnd().Trim();
            return text.Length > 0 ? text : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Other mods in the game folder, as far as can be seen: the other scripts that override.cfg
    /// loads (the way this mod and most others load), and the files in a "mods" folder next to the
    /// game (where mod loaders keep theirs). A mod that patches the game's files is missed. Empty
    /// when the folder isn't known or nothing is found.
    /// </summary>
    public static List<string> FindOtherMods(string? gameFolder)
    {
        var found = new List<string>();
        if (gameFolder == null) return found;
        try
        {
            // Scripts loaded by override.cfg, other than this mod's two.
            string cfg = Path.Combine(gameFolder, BridgeInstaller.OverrideFileName);
            if (File.Exists(cfg))
                foreach (string key in OverrideCfg.AutoloadKeys(File.ReadAllText(cfg)))
                    if (key != BridgeInstaller.AutoloadName && key != BridgeInstaller.LauncherAutoloadName)
                        found.Add($"{key} (loaded by override.cfg)");
            // A mod loader's folder.
            string mods = Path.Combine(gameFolder, "mods");
            if (Directory.Exists(mods))
                foreach (string entry in Directory.EnumerateFileSystemEntries(mods).Order(StringComparer.OrdinalIgnoreCase).Take(MaxMods))
                    found.Add($"{Path.GetFileName(entry)} (in the mods folder)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* what was found so far */ }
        return found.Take(MaxMods).ToList();
    }

    /// <summary>The most mods listed: enough for any real setup, short enough for the link.</summary>
    public const int MaxMods = 40;
}
