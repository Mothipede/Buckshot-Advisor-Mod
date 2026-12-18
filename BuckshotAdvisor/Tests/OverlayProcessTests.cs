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
