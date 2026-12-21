using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// A session that crashes keeps its session log. When the advisor crashes, or the overlay does (the
/// advisor reads what it wrote to its error output, see <see cref="OverlayProcessSink"/>), the error
/// goes into session.log and the log is copied to crash.log (<see cref="AdvisorData.CrashLogPath"/>),
/// so the next launch, which starts session.log afresh, doesn't lose it. The overlay then offers to
/// report the crash, at the next launch by the game (OverlayForm.ShowCrashNotice); the copy is
/// deleted once it is reported or the player says no, so each crash is asked about once. Only a
/// session that writes session.log (started by the game) keeps one.
/// </summary>
public static class CrashLog
{
    /// <summary>The session's output goes to session.log (set by Cli.GameSession), so a crash there is kept.</summary>
    public static bool Logging { get; set; }

    /// <summary>
    /// Writes the error into the session log (or the console, in live mode) and, when this session
    /// writes session.log, keeps a copy of the log as crash.log. Never throws: it runs while
    /// something is failing.
    /// </summary>
    public static void Record(string who, string error)
    {
        try
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine(Heading(who, DateTime.Now));
            Console.Error.WriteLine(error.TrimEnd());
            Console.Error.Flush();
            if (Logging && BugReport.ReadSessionLog() is { } log) AdvisorData.WriteText(AdvisorData.CrashLogPath, log);
        }
        catch (Exception) { /* crashing already: nothing more to do */ }
    }

    // The advisor's own crash is recorded once: it can come by both ways below (the filter, then the
    // runtime's unhandled exception event, as the exception leaves the session).
    private static int _advisorRecorded;

    private static void RecordAdvisor(object error)
    {
        if (Logging && Interlocked.Exchange(ref _advisorRecorded, 1) == 0) Record("The advisor", error.ToString() ?? "(no details)");
    }

    /// <summary>
    /// For an exception filter around the session (<c>catch (Exception e) when (CrashLog.Passing(e))</c>):
    /// records it before the stack unwinds, while the log is still open, and lets it carry on.
    /// </summary>
    public static bool Passing(Exception e)
    {
        RecordAdvisor(e);
        return false;
    }

    /// <summary>
    /// Records any crash of this process (an exception nothing caught, on any thread) into
    /// session.log; the runtime then ends the process as usual. With a console the runtime prints it there itself.
    /// </summary>
    public static void CatchUnhandled() =>
        AppDomain.CurrentDomain.UnhandledException += (_, e) => RecordAdvisor(e.ExceptionObject);

    /// <summary>"The overlay crashed at 2026-12-21 21:04:15 (v1.7.0):", the line before the error in the log.</summary>
    public static string Heading(string who, DateTime at) =>
        $"{who} crashed at {at:yyyy-MM-dd HH:mm:ss} ({AdviceText.VersionLabel(typeof(CrashLog).Assembly.GetName().Version) ?? "development build"}):";

    /// <summary>The log of a session that crashed and hasn't been reported or let go yet; null when there is none.</summary>
    public static string? Read() => BugReport.ReadSessionLog(AdvisorData.CrashLogPath);

    /// <summary>The crash was reported, or the player said no: it isn't offered again. Failing is fine: it's asked about again next launch.</summary>
    public static void Forget()
    {
        try { File.Delete(AdvisorData.CrashLogPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* asked about again next launch */ }
    }
}
