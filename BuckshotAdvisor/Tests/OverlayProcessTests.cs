using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>
/// The overlay window's lifetime, with cmd.exe standing in for the overlay: "exit 3" is the player
/// pressing Ctrl+Alt+Q, any other exit is the window going away on its own.
/// </summary>
public class OverlayProcessTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static void WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "timed out");
            Thread.Sleep(20);
        }
    }

    // If the overlay window closed, the next update starts it again.
    [Fact]
    public void AWindowThatWentAwayComesBackWithTheNextUpdate()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var sink = OverlayProcessSink.Start(Cmd, "/c exit 0");
        sink.RestartAfter = TimeSpan.Zero;
        WaitUntil(() => !sink.Available);

        sink.ShowStatus("Waiting for the game to start...");

        Assert.Equal(2, sink.Starts);
        Assert.False(sink.WasQuitByUser);
    }

    // Only the first overlay opens on the splash line.
    [Fact]
    public void OnlyTheFirstWindowOpensOnTheSplashLine()
    {
        if (!OperatingSystem.IsWindows()) return;
        string file = Path.Combine(Path.GetTempPath(), $"overlay-args-{Guid.NewGuid():N}.txt");
        try
        {
            // Each start appends its extra arguments as a line: " --splash" for the first, nothing after.
            using var sink = OverlayProcessSink.Start(Cmd, $"/c echo.>>\"{file}\"", splash: true);
            sink.RestartAfter = TimeSpan.Zero;
            WaitUntil(() => !sink.Available);

            sink.ShowStatus("Waiting for the game to start..."); // reopens it
            WaitUntil(() => !sink.Available && File.Exists(file) && File.ReadAllLines(file).Length == 2);

            var lines = File.ReadAllLines(file);
            Assert.Contains(OverlayProcessSink.SplashArgument, lines[0]);
            Assert.DoesNotContain(OverlayProcessSink.SplashArgument, lines[1]);
        }
        finally { File.Delete(file); }
    }

    // An overlay that keeps crashing isn't restarted on every update.
    [Fact]
    public void ACrashingWindowIsNotRestartedOnEveryUpdate()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var sink = OverlayProcessSink.Start(Cmd, "/c exit 1");
        sink.RestartAfter = TimeSpan.FromMinutes(1);
        WaitUntil(() => !sink.Available);

        sink.ShowStatus("one");
        sink.ShowStatus("two");

        Assert.Equal(1, sink.Starts);
    }

    // An update sent while the window is down (and not yet due a restart) is what the reopened window shows.
    [Fact]
    public void AnUpdateWhileTheWindowIsDownShowsWhenItComesBack()
    {
        if (!OperatingSystem.IsWindows()) return;
        string dir = Path.Combine(Path.GetTempPath(), $"overlay-catch-up-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string started = Path.Combine(dir, "started"), received = Path.Combine(dir, "received.txt");
        try
        {
            // The first window closes at once; the second copies every line it is sent to a file.
            using (var sink = OverlayProcessSink.Start(Cmd,
                $"/c if exist \"{started}\" (findstr \"^\" > \"{received}\") else (type nul > \"{started}\")"))
            {
                sink.RestartAfter = TimeSpan.FromMinutes(1); // it only just started: not restarted yet
                WaitUntil(() => !sink.Available);
                sink.ShowStatus("New load: 2 live, 1 blank.");

                sink.RestartAfter = TimeSpan.Zero;
                sink.KeepRunning();
                Assert.Equal(2, sink.Starts);
                sink.KeepRunning(); // running now: sends nothing more
                WaitUntil(() => File.Exists(received)); // copying: a slow start would be killed by the closing below
            } // closing its input ends the copy

            string text = "";
            WaitUntil(() =>
            {
                try { text = File.Exists(received) ? File.ReadAllText(received) : ""; }
                catch (IOException) { return false; }
                return text.Contains("quit");
            });
            Assert.Single(text.Split('\n'), l => l.Contains("New load: 2 live, 1 blank."));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // A window reopened in the restroom still gets the ended match's stats; one reopened later doesn't.
    [Theory]
    [InlineData(StatusText.PillsStatus, true)]
    [InlineData(StatusText.SeatStatus, false)]
    public void AReopenedWindowGetsTheStatsStillOnOffer(string status, bool stats)
    {
        if (!OperatingSystem.IsWindows()) return;
        string dir = Path.Combine(Path.GetTempPath(), $"overlay-stats-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string started = Path.Combine(dir, "started"), received = Path.Combine(dir, "received.txt");
        try
        {
            // The first window closes at once; the second copies every line it is sent to a file.
            using (var sink = OverlayProcessSink.Start(Cmd,
                $"/c if exist \"{started}\" (findstr \"^\" > \"{received}\") else (type nul > \"{started}\")"))
            {
                sink.RestartAfter = TimeSpan.FromMinutes(1);
                WaitUntil(() => !sink.Available);
                sink.ShowStatus(StatusText.LostStatus);
                sink.ShowMatchStats(new MatchStats([new MoveStat("Shoot the dealer", true, 0.6, 0)]));
                sink.ShowStatus(status);

                sink.RestartAfter = TimeSpan.Zero;
                sink.KeepRunning();
                WaitUntil(() => File.Exists(received)); // copying: a slow start would be killed by the closing below
            } // closing its input ends the copy

            string text = "";
            WaitUntil(() =>
            {
                try { text = File.Exists(received) ? File.ReadAllText(received) : ""; }
                catch (IOException) { return false; }
                return text.Contains("quit");
            });
            Assert.Equal(stats, text.Contains("Shoot the dealer"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // Ctrl+Alt+Q keeps the overlay closed and ends live mode.
    [Fact]
    public void CtrlAltQKeepsItClosedAndTellsLiveModeToQuit()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var sink = OverlayProcessSink.Start(Cmd, $"/c ping -n 2 127.0.0.1 >nul & exit {OverlayProcessSink.QuitByUserExitCode}");
        sink.RestartAfter = TimeSpan.Zero;
        int quits = 0;
        sink.QuitByUser += () => Interlocked.Increment(ref quits);

        WaitUntil(() => Volatile.Read(ref quits) > 0);
        sink.ShowStatus("Waiting for the game to start...");

        Assert.True(sink.WasQuitByUser);
        Assert.Equal(1, sink.Starts);
        Assert.Equal(1, Volatile.Read(ref quits));
    }
}
