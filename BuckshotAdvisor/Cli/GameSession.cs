using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Installer;

// Windows DLLs that P/Invoke loads come from System32 only, never from the app's own folder first,
// so a stray DLL of the same name next to the exe (say winmm.dll or dwmapi.dll) is never loaded.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace BuckshotAdvisor.Cli;

/// <summary>
/// `BuckshotAdvisor session --game-pid N`: what the game starts (through advisor_launcher.gd) when
/// the advisor is installed with autostart. It is live mode without a console: the advice goes to
/// the overlay, and the session ends by itself when
///   - the game closes (its process exits), or
///   - the player quits with Ctrl+Alt+Q on the overlay (a crashed overlay is reopened instead), or
///   - Ctrl+C, if it does have a visible console.
/// Only one session runs at a time; a second one (or one while `live` runs) quits straight away.
/// Status lines go to %LocalAppData%\BuckshotAdvisor\session.log instead of the hidden console.
/// </summary>
public static class GameSession
{
    // Name of the lock that makes sure only one session runs.
    private const string MutexName = @"Local\BuckshotAdvisor.Session";

    public static async Task<int> RunAsync(int? gamePid, int port)
    {
        // Take the lock; if another session has it, wait briefly or leave.
        using var single = new Mutex(initiallyOwned: true, MutexName, out bool first);
        if (!first && !WaitForPreviousSession(single, gamePid != null)) return 0; // already running

        // Keep hold of the game's process so we can end with it.
        Process? game = null;
        if (gamePid is { } pid)
        {
            try { game = Process.GetProcessById(pid); }
            catch (ArgumentException) { return 0; } // the game is already gone
        }

        using var log = HideConsoleAndLog();

        // Status lines go to the console (or the log file).
        var console = new ConsoleAdviceSink();
        // Listen first: if `live` already has the port, leave without opening a second overlay.
        await using var listener = new BridgeListener(port);
        try { listener.Start(); }
        catch (SocketException e)
        {
            console.ShowStatus($"Can't listen on 127.0.0.1:{port} ({e.Message}). Is `BuckshotAdvisor live` already running?");
            return 1;
        }

        // Started by the game, it is on its opening logo: the panel opens on the splash line straight
        // away, before the game's bridge has even connected (it then says where the game really is).
        string firstStatus = game != null ? LiveMode.PhaseStatus("Splash")! : LiveMode.WaitingForGame;
        // Open the overlay window.
        using var window = OverlayProcessSink.Start(splash: game != null);
        if (window.Problem is { } problem)
            console.ShowStatus($"No overlay: {problem}");
        // Everything is sent to both the console and the overlay.
        IAdviceSink sink = new MultiAdviceSink(console, window);

        // The cheat switch too: the overlay's screws, and the game told to send the real shells.
        LiveMode.Connect(sink, listener, console, window);
        sink.ShowStatus(firstStatus);
        // The panel is up; the brain isn't needed until the first load, so it warms up meanwhile.
        BrainWarmUp.Start();
        // An overlay that crashed comes back within a couple of seconds, showing what it showed.
        using var keepAlive = new Timer(_ => window.KeepRunning(), null, 2000, 2000);

        // Completed with the reason the session ends.
        var quit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult("Ctrl+C"); };
        // Started by hand (the shortcut) rather than by the game: end with the game all the same,
        // once it has been seen running.
        _ = Task.Run(async () =>
        {
            try
            {
                var found = game ?? await FindGameAsync(quit.Task);
                if (found != null) await found.WaitForExitAsync();
            }
            catch (Exception) { } // can't watch it (e.g. no access): end rather than linger
            finally { quit.TrySetResult("the game closed"); }
        });
        // Ctrl+Alt+Q on the overlay quits everything; an overlay that closed any other way is
        // reopened with the next update (see OverlayProcessSink).
        window.QuitByUser += () => quit.TrySetResult("Ctrl+Alt+Q");
        if (window.WasQuitByUser) quit.TrySetResult("Ctrl+Alt+Q");

        // Wait until one of the reasons above happens.
        string why = await quit.Task;
        console.ShowStatus($"Session over: {why}.");
        return 0;
    }

    /// <summary>
    /// Another session holds the mutex. Started by the game, it may be the last game's session
    /// still closing (a quick restart), so wait a few seconds for it; otherwise give up at once.
    /// </summary>
    private static bool WaitForPreviousSession(Mutex single, bool startedByGame)
    {
        // Started by hand: don't wait.
        if (!startedByGame) return false;
        try { return single.WaitOne(TimeSpan.FromSeconds(5)); }
        catch (AbandonedMutexException) { return true; }
    }

    /// <summary>The running game, looked for every 2 seconds until it appears or the session ends.</summary>
    private static async Task<Process?> FindGameAsync(Task ended)
    {
        // Check every 2 seconds until the game shows up or the session ends.
        while (!ended.IsCompleted)
        {
            if (Process.GetProcessesByName(GameWindowPolicy.GameProcessName).FirstOrDefault() is { } game) return game;
            await Task.WhenAny(ended, Task.Delay(TimeSpan.FromSeconds(2)));
        }
        return null;
    }

    /// <summary>
    /// The game starts us as a console app. If the console is ours alone (nobody typed the command),
    /// hide it and send the output to a log file instead. Returns the log writer (or null).
    /// </summary>
    private static IDisposable? HideConsoleAndLog()
    {
        // Only when the console is ours alone (started by the game, not typed in a terminal).
        if (!OperatingSystem.IsWindows() || !Native.OwnsConsoleAlone()) return null;
        Native.HideConsole();
        try
        {
            // In the advisor's data folder, which uninstalling deletes (see AdvisorData).
            // Send all output to session.log.
            Directory.CreateDirectory(AdvisorData.Folder);
            var writer = new StreamWriter(AdvisorData.SessionLogPath, append: false) { AutoFlush = true };
            Console.SetOut(writer);
            Console.SetError(writer);
            return writer;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>The few Win32 calls the launcher needs.</summary>
internal static class Native
{
    // Windows calls for finding and hiding the console window.
    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList([Out] uint[] processes, uint count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    /// <summary>
    /// True when no other process shares our console: we were started by a double-click or by the
    /// game, not typed into a terminal (where the shell shares it). Windows only.
    /// </summary>
    public static bool OwnsConsoleAlone()
    {
        if (!OperatingSystem.IsWindows()) return false;
        // Only we are attached to the console.
        try { return GetConsoleProcessList(new uint[4], 4) == 1; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    public static void HideConsole()
    {
        // Hide the console window if there is one.
        IntPtr window = GetConsoleWindow();
        if (window != IntPtr.Zero) ShowWindow(window, 0); // SW_HIDE
    }
}
