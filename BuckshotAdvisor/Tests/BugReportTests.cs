using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Tests;

/// <summary>The bug report pop-up's report (<see cref="BugReport"/>): the bug form's link, the table, the log and the mods.</summary>
public sealed class BugReportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bug-report-" + Guid.NewGuid().ToString("N"));

    public BugReportTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    // A mid-load position with items on both sides.
    private static GameState Table() => StateDto.Parse("""
        { "live": 2, "blank": 1, "playerHp": 3, "dealerHp": 4, "maxHp": 4,
          "playerItems": { "Beer": 2, "MagnifyingGlass": 1 }, "dealerItems": { "Handsaw": 1 } }
        """);

    private static Advice SomeAdvice() => Advice.Solve(Table(), 200);

    // Every field the report fills in, read back out of the link.
    private static Dictionary<string, string> Fields(string url) =>
        new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

    // The state that goes with the advice reads back as the same position.
    [Fact]
    public void AdviceCarriesItsTableAsAStateFile()
    {
        var advice = SomeAdvice();
        Assert.NotNull(advice.State);
        var back = advice.State!.ToState();
        var table = Table();
        table.Normalize();
        Assert.Equal(table.Key(), back.Key());
        Assert.Equal(2, advice.State.PlayerItems![Item.Beer]);
        Assert.False(advice.State.PlayerItems.ContainsKey(Item.Handsaw)); // only what each side holds
    }

    // The table goes over to the overlay with the advice, and comes back whole.
    [Fact]
    public void TheTableSurvivesTheTripToTheOverlay()
    {
        var advice = SomeAdvice();
        var back = OverlayMessage.TryParse(OverlayMessage.ForAdvice(advice).ToLine())!.Advice!;
        Assert.Equal(advice.State!.ToState().Key(), back.State!.ToState().Key());
    }

    // The link opens the repository's bug form with its fields filled in.
    [Fact]
    public void TheLinkFillsInTheBugForm()
    {
        var report = new BugReport { Version = "v1.7.0", Advice = SomeAdvice(), Cheat = true, Note = "It said shoot myself" };
        string url = report.Url();
        Assert.StartsWith(BugReport.NewIssuePage + "?template=bug_report.yml&", url);
        var f = Fields(url);
        Assert.Equal("v1.7.0", f["mod-version"]);
        Assert.Equal("Normal", f["mode"]);
        Assert.Equal("It said shoot myself", f["title"]);
        Assert.StartsWith("It said shoot myself", f["what-happened"]);
        Assert.Contains("Your items: Magnifying Glass, Beer x2", f["steps"]);
        Assert.Contains("Dealer's items: Handsaw", f["steps"]);
        Assert.Contains("Cheat mode on, blind mode off", f["steps"]);
        Assert.Contains("\"playerItems\":{", f["steps"]); // the state file, on one line
        Assert.DoesNotContain("Session log", f["steps"]);   // not ticked
        Assert.DoesNotContain("Other mods", f["steps"]);
    }

    // The bug form's field ids and dropdown wording, as the template has them.
    [Fact]
    public void TheFieldsMatchTheTemplate()
    {
        string template = File.ReadAllText(Path.Combine(RepoRoot(), ".github", "ISSUE_TEMPLATE", BugReport.Template));
        foreach (string id in new[] { "mod-version", "mode", "what-happened", "steps" })
            Assert.Contains($"id: {id}", template);
        foreach (string mode in new[] { "Normal", "Double or nothing", "Not in a match (install, start-up, menus)" })
            Assert.Contains($"- {mode}", template);
        Assert.Equal("Not in a match (install, start-up, menus)", new BugReport().Mode);
        Assert.Equal("Double or nothing", new BugReport { Advice = Advice.Solve(StateDto.Parse("""{ "live": 1, "blank": 1, "playerHp": 2, "dealerHp": 2, "doubleOrNothing": true }"""), 100) }.Mode);
    }

    // Outside a match there's no table, and the report says so.
    [Fact]
    public void NoTableOutsideAMatch()
    {
        var f = Fields(new BugReport { Version = "v1.7.0" }.Url());
        Assert.Contains("there's no table", f["steps"]);
        Assert.Equal("Bug report from the overlay", f["title"]);
    }

    // A ticked log goes in from its end, cut to keep the link short enough for GitHub.
    [Fact]
    public void ALongLogKeepsItsLastLinesAndFits()
    {
        var lines = Enumerable.Range(1, 5000).Select(i => $"[12:00:00] status line number {i}").ToArray();
        string url = new BugReport { Advice = SomeAdvice(), SessionLog = string.Join("\r\n", lines) }.Url();
        Assert.True(url.Length <= BugReport.MaxUrlLength, $"{url.Length}");
        string steps = Fields(url)["steps"];
        Assert.Contains("status line number 5000", steps);
        Assert.DoesNotContain("status line number 1\n", steps);
        Assert.EndsWith("```", steps);
    }

    // After a crash, the crash log goes in before the session log and gets the room first; the
    // title says it's a crash when nothing was typed.
    [Fact]
    public void ACrashLogGoesInFirstAndKeepsItsEnd()
    {
        var session = Enumerable.Range(1, 5000).Select(i => $"[12:00:00] status line number {i}");
        string crash = "Shoot the dealer\n\nThe overlay crashed at 2026-12-21 21:04:15 (v1.7.0):\nSystem.NullReferenceException: boom\n   at Tick()";
        var f = Fields(new BugReport { Advice = SomeAdvice(), CrashLog = crash, SessionLog = string.Join("\n", session) }.Url());
        Assert.Equal("Crash report from the overlay", f["title"]);
        string steps = f["steps"];
        Assert.Contains("**Crash log** (the last lines)", steps);
        Assert.Contains("System.NullReferenceException: boom\n   at Tick()\n```", steps);
        Assert.True(steps.IndexOf("**Crash log**") < steps.IndexOf("**Session log**"));
        Assert.Contains("status line number 5000", steps);
        Assert.Equal("It froze", Fields(new BugReport { CrashLog = crash, Note = "It froze" }.Url())["title"]);
    }

    // Without a log, a link that still runs long (many mods with long names, a note in letters that
    // escape long) is cut at the limit, never inside an escaped letter, so it still reads back.
    [Fact]
    public void ALongLinkWithoutALogIsCutBetweenLetters()
    {
        var mods = Enumerable.Range(1, BugReport.MaxMods).Select(i => $"{i} {new string('ü', 40)} (in the mods folder)").ToList();
        for (int shift = 0; shift < 9; shift++) // the cut lands on each byte of an escape in turn
        {
            string note = new string('x', shift) + new string('€', BugReport.MaxNoteLength - shift);
            string url = new BugReport { Advice = SomeAdvice(), Note = note, Mods = mods }.Url();
            Assert.True(url.Length <= BugReport.MaxUrlLength, $"{url.Length}");
            Assert.InRange(url.Length, BugReport.MaxUrlLength - 9, BugReport.MaxUrlLength);
            string steps = Fields(url)["steps"];
            Assert.DoesNotMatch("%[0-9A-F]", steps[^12..]); // no escape left half done at the cut
            Assert.DoesNotContain('\uFFFD', steps);           // and no letter cut between its bytes
        }
    }

    // A short log goes in whole.
    [Fact]
    public void AShortLogGoesInWhole()
    {
        string steps = Fields(new BugReport { SessionLog = "first\nsecond" }.Url())["steps"];
        Assert.Contains("first\nsecond", steps);
    }

    // Ticked mods are listed, with the note that some may be missed; none found says so.
    [Fact]
    public void TickedModsAreListed()
    {
        string steps = Fields(new BugReport { Mods = ["ModLoader (loaded by override.cfg)"] }.Url())["steps"];
        Assert.Contains("- ModLoader (loaded by override.cfg)", steps);
        Assert.Contains(AdviceText.ModsMaySkip, steps);
        Assert.Contains("Other mods found**: none.", Fields(new BugReport { Mods = [] }.Url())["steps"]);
    }

    // Typed text loses control characters, keeps line breaks, and is cut at the box's limit.
    [Fact]
    public void TypedTextIsCleaned()
    {
        Assert.Equal("a\nb", BugReport.Clean("  a\r\n\u001bb\t "));
        Assert.Equal(BugReport.MaxNoteLength, BugReport.Clean(new string('x', 1000)).Length);
    }

    // The other mods: override.cfg's other scripts and a mods folder's files, never this mod's own.
    [Fact]
    public void OtherModsAreFoundButNotOurs()
    {
        File.WriteAllText(Path.Combine(_dir, BridgeInstaller.OverrideFileName), """
            [application]
            run/name="x"

            [autoload]
            ModLoaderStore="*res://addons/mod_loader/mod_loader_store.gd"
            ; Commented="*res://nope.gd"
            AdvisorBridge="*C:/Games/advisor_bridge.gd"
            AdvisorLauncher="*C:/Games/advisor_launcher.gd"
            """);
        Directory.CreateDirectory(Path.Combine(_dir, "mods"));
        File.WriteAllText(Path.Combine(_dir, "mods", "Cool-Mod.zip"), "");
        var mods = BugReport.FindOtherMods(_dir);
        Assert.Equal(["ModLoaderStore (loaded by override.cfg)", "Cool-Mod.zip (in the mods folder)"], mods);
        Assert.Empty(BugReport.FindOtherMods(null));
        Assert.Empty(BugReport.FindOtherMods(Path.Combine(_dir, "missing")));
    }

    // The log is read even while the running session holds it open for writing.
    [Fact]
    public void TheLogIsReadWhileItIsBeingWritten()
    {
        string path = Path.Combine(_dir, "session.log");
        using var writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        writer.WriteLine("[12:00:00] Waiting for a singleplayer game...");
        Assert.Equal("[12:00:00] Waiting for a singleplayer game...", BugReport.ReadSessionLog(path));
        Assert.Null(BugReport.ReadSessionLog(Path.Combine(_dir, "none.log")));
    }

    // The line under the mods box says what a click does, and how many were found.
    [Fact]
    public void TheModsHintSaysAddOrRemove()
    {
        Assert.Equal("Click to add the 2 other mods found.", AdviceText.ModsHint(false, 2));
        Assert.Equal("Click to remove the other mod found.", AdviceText.ModsHint(true, 1));
    }

    // The small line under Report counts the match's reports, never past the most allowed.
    [Fact]
    public void TheReportsLineCountsThisMatch()
    {
        Assert.Equal("(0 of 3 reports used this match)", AdviceText.ReportsUsed(0, BugReport.MaxPerMatch, inMatch: true));
        Assert.Equal("(3 of 3 reports used)", AdviceText.ReportsUsed(4, 3, inMatch: false));
    }

    // Each move's chance goes in to two decimals, so a close tie shows.
    [Fact]
    public void TheAdviceListHasTwoDecimals()
    {
        var advice = SomeAdvice();
        string steps = new BugReport { Advice = advice }.Steps();
        foreach (var option in advice.Options)
            Assert.Contains($". {Odds.Percent(option.WinChance, 2)} {option.Move}", steps);
        Assert.Matches(@"1\. \d+\.\d\d% ", steps);
    }

    [Fact]
    public void AutoloadKeysListsEveryScript() =>
        Assert.Equal(["A", "B"], OverrideCfg.AutoloadKeys("[autoload]\nA=\"*a.gd\"\n\nB = \"*b.gd\"\n[other]\nC=1"));

    // The repository's root, above the test's output folder.
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, ".github"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException(".github");
    }
}
