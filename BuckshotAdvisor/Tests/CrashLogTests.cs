using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Tests;

/// <summary>A crash keeps the session log as crash.log until it is reported or let go (<see cref="CrashLog"/>).</summary>
[Collection("AdvisorData")] // it moves AdvisorData.Folder and Console.Error, like AutostartTests
public class CrashLogTests
{
    // A crash writes its error into the session log and keeps the log, error and all; Forget lets it go.
    [Fact]
    public void ACrashKeepsTheLogUntilForgotten()
    {
        string saved = AdvisorData.Folder;
        var savedError = Console.Error;
        AdvisorData.Folder = Directory.CreateTempSubdirectory("crashlog").FullName;
        try
        {
            using (var log = new StreamWriter(new FileStream(AdvisorData.SessionLogPath, FileMode.Create, FileAccess.Write, FileShare.Read)) { AutoFlush = true })
            {
                Console.SetError(log);
                log.WriteLine("Walking to the table...");
                CrashLog.Logging = true;
                Assert.Null(CrashLog.Read());
                CrashLog.Record("The overlay", "System.InvalidOperationException: boom\n   at Tick()");
            }
            string kept = CrashLog.Read()!;
            Assert.StartsWith("Walking to the table...", kept);
            Assert.Contains("The overlay crashed at ", kept);
            Assert.EndsWith("System.InvalidOperationException: boom\n   at Tick()", kept.Replace("\r\n", "\n"));
            CrashLog.Forget();
            Assert.Null(CrashLog.Read());
        }
        finally
        {
            Console.SetError(savedError);
            CrashLog.Logging = false;
            Directory.Delete(AdvisorData.Folder, recursive: true);
            AdvisorData.Folder = saved;
        }
    }

    // Live mode, with its console, writes no session.log: a crash is only printed, not kept.
    [Fact]
    public void WithoutASessionLogNothingIsKept()
    {
        string saved = AdvisorData.Folder;
        var savedError = Console.Error;
        AdvisorData.Folder = Directory.CreateTempSubdirectory("crashlog").FullName;
        try
        {
            var printed = new StringWriter();
            Console.SetError(printed);
            CrashLog.Record("The overlay", "boom");
            Assert.Contains("boom", printed.ToString());
            Assert.Null(CrashLog.Read());
        }
        finally
        {
            Console.SetError(savedError);
            Directory.Delete(AdvisorData.Folder, recursive: true);
            AdvisorData.Folder = saved;
        }
    }
}
