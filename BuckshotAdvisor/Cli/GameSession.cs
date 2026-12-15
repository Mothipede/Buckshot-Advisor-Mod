using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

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
    private const string MutexName = @"Local\BuckshotAdvisor.Session";

    public static async Task<int> RunAsync(int? gamePid, int port)
    {
        using var single = new Mutex(initiallyOwned: true, MutexName, out bool first);
        if (!first) return 0; // already running for this game

        Process? game = null;
        if (gamePid is { } pid)
        {
            try { game = Process.GetProcessById(pid); }
            catch (ArgumentException) { return 0; } // the game is already gone
        }

        using var log = HideConsoleAndLog();

        var console = new ConsoleAdviceSink();
        using var window = OverlayProcessSink.Start();
        if (window.Problem is { } problem)
            console.ShowStatus($"No overlay: {problem}");
        IAdviceSink sink = new MultiAdviceSink(console, window);

        var live = new LiveMode(sink);
        await using var listener = new BridgeListener(port);
        listener.Disconnected += () => sink.ShowStatus(LiveMode.WaitingForGame);
        listener.BadLine += (_, error) => console.ShowStatus($"Skipped an unreadable game message ({error}).");
        listener.MessageReceived += live.OnMessage;

        try { listener.Start(); }
        catch (SocketException e)
        {
            console.ShowStatus($"Can't listen on 127.0.0.1:{port} ({e.Message}). Is `BuckshotAdvisor live` already running?");
            return 1;
        }
        sink.ShowStatus(LiveMode.WaitingForGame);

        var quit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult("Ctrl+C"); };
        // Started by hand (the shortcut) rather than by the game: end with the game all the same,
        // once it has been seen running.
        _ = Task.Run(async () =>
        {
            var found = game ?? await FindGameAsync(quit.Task);
            if (found != null) await found.WaitForExitAsync();
            quit.TrySetResult("the game closed");
        });
        // Ctrl+Alt+Q on the overlay quits everything; an overlay that closed any other way is
        // reopened with the next update (see OverlayProcessSink).
        window.QuitByUser += () => quit.TrySetResult("Ctrl+Alt+Q");
        if (window.WasQuitByUser) quit.TrySetResult("Ctrl+Alt+Q");

        string why = await quit.Task;
        console.ShowStatus($"Session over: {why}.");
        return 0;
    }

    /// <summary>The running game, looked for every 2 seconds until it appears or the session ends.</summary>
    private static async Task<Process?> FindGameAsync(Task ended)
    {
        while (!ended.IsCompleted)
        {
            if (Process.GetProcessesByName(GameProcessName).FirstOrDefault() is { } game) return game;
            await Task.WhenAny(ended, Task.Delay(TimeSpan.FromSeconds(2)));
        }
        return null;
    }

    public const string GameProcessName = "Buckshot Roulette";

    /// <summary>
    /// The game starts us as a console app. If the console is ours alone (nobody typed the command),
    /// hide it and send the output to a log file instead. Returns the log writer (or null).
    /// </summary>
    private static IDisposable? HideConsoleAndLog()
    {
        if (!OperatingSystem.IsWindows() || !Native.OwnsConsoleAlone()) return null;
        Native.HideConsole();
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuckshotAdvisor");
            Directory.CreateDirectory(dir);
            var writer = new StreamWriter(Path.Combine(dir, "session.log"), append: false) { AutoFlush = true };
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
        try { return GetConsoleProcessList(new uint[4], 4) == 1; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    public static void HideConsole()
    {
        IntPtr window = GetConsoleWindow();
        if (window != IntPtr.Zero) ShowWindow(window, 0); // SW_HIDE
    }
}
