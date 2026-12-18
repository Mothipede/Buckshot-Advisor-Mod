using System.Diagnostics;
using System.Text;
using BuckshotAdvisor.Core.Overlay;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Watches the game window and the foreground window and tells the overlay whether to be on screen
/// (the decision itself is <see cref="GameWindowPolicy"/>). Woken by WinEvents when the foreground
/// changes or a window is minimized, restored or cloaked, plus a slow timer as a backstop for what
/// those miss (the game window appearing or closing). When the game started the advisor it also
/// times the start-up, so the overlay stays up until the game window has first been in front.
/// Must be created on the UI thread: the hook callbacks arrive through its message loop.
/// </summary>
internal sealed class GameWindowTracker : IDisposable
{
    // Backstop timer interval, and how often to scan for the game's process.
    private const int BackstopMs = 500, SearchEveryMs = 2000;

    private readonly Action<bool> _apply;
    private readonly WinEventProc _proc; // kept alive: the hooks call it from native code
    // Hooks to remove on Dispose.
    private readonly List<IntPtr> _hooks = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = BackstopMs };
    private readonly Stopwatch _sinceSearch = new();
    // Our own process id, to recognise the overlay itself.
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    // The game's window and process, once found.
    private IntPtr _game;
    private uint _gamePid;
    // The last foreground window already checked, so it isn't checked again and again.
    private IntPtr _lastCheckedForeground;
    // Start-up: true while the game started us and its window hasn't been in front yet. Timed from
    // Start, and ends for good at GameWindowPolicy.StartupGrace.
    private bool _starting;
    private readonly Stopwatch _sinceStart = new();

    /// <summary>The game's main window once found (zero until then, or after it closed).</summary>
    public IntPtr GameWindow => _game != IntPtr.Zero && IsWindow(_game) ? _game : IntPtr.Zero;

    /// <param name="apply">Called with true to show the overlay, false to hide it.</param>
    /// <param name="startedByGame">
    /// The game started the advisor (the overlay opened on the splash line): stay shown while the
    /// game starts up, until its window is first in front (see <see cref="GameWindowPolicy"/>).
    /// </param>
    public GameWindowTracker(Action<bool> apply, bool startedByGame = false)
    {
        _apply = apply;
        _starting = startedByGame;
        // Every hook event and timer tick just re-checks everything.
        _proc = (_, _, _, _, _, _, _) => Update();
        _timer.Tick += (_, _) => Update();
    }

    public void Start()
    {
        // Wake up when the foreground changes, a window is minimized/restored, or cloaked.
        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED);
        _timer.Start();
        _sinceStart.Start();
        Update();
    }

    private void Hook(uint min, uint max)
    {
        IntPtr h = SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (h != IntPtr.Zero) _hooks.Add(h); // without it the backstop timer still catches up
    }

    private void Update()
    {
        // Null means "no change"; otherwise show or hide.
        if (GameWindowPolicy.ShouldShow(Snapshot()) is bool show) _apply(show);
    }

    private GameWindowSnapshot Snapshot()
    {
        // Find the game; without it, report that it isn't there.
        IntPtr fg = GetForegroundWindow();
        IntPtr game = FindGame(fg);
        if (game == IntPtr.Zero) return new(false, false, ForegroundKind.None);
        // Minimized, invisible or on another virtual desktop counts as hidden.
        bool hidden = IsIconic(game) || !IsWindowVisible(game) || IsCloaked(game);
        ForegroundKind front = Classify(fg);
        // Start-up ends once the game has been in front, or after the grace time.
        if (_starting && (front == ForegroundKind.Game || _sinceStart.Elapsed >= GameWindowPolicy.StartupGrace))
            _starting = false;
        return new(true, hidden, front, _starting);
    }

    private ForegroundKind Classify(IntPtr fg)
    {
        if (fg == IntPtr.Zero) return ForegroundKind.None;
        // Which process owns the front window?
        GetWindowThreadProcessId(fg, out uint pid);
        if (fg == _game || pid == _gamePid) return ForegroundKind.Game;
        if (pid == _ownPid) return ForegroundKind.Overlay;
        string cls = ClassName(fg);
        // The desktop's own windows have these class names.
        return cls is "Progman" or "WorkerW" ? ForegroundKind.Desktop : ForegroundKind.Other;
    }

    /// <summary>
    /// The game's main window, cached while it lives. When unknown, checks the foreground window
    /// (cheap, and where the game usually is when it starts) and every couple of seconds scans
    /// for the game process.
    /// </summary>
    private IntPtr FindGame(IntPtr fg)
    {
        // The cached window is still the game's: use it.
        if (_game != IntPtr.Zero && IsWindow(_game) && GetWindowThreadProcessId(_game, out uint pid) != 0 && pid == _gamePid)
            return _game;
        _game = IntPtr.Zero;
        _gamePid = 0;

        // Cheap check: is the front window the game?
        if (fg != IntPtr.Zero && fg != _lastCheckedForeground)
        {
            _lastCheckedForeground = fg;
            IntPtr root = GetAncestor(fg, GA_ROOTOWNER);
            if (root == IntPtr.Zero) root = fg;
            GetWindowThreadProcessId(root, out uint fgPid);
            if (IsGameProcess(fgPid)) return Remember(root, fgPid);
        }

        // Otherwise scan the processes, but only every couple of seconds.
        if (_sinceSearch.IsRunning && _sinceSearch.ElapsedMilliseconds < SearchEveryMs) return IntPtr.Zero;
        _sinceSearch.Restart();
        Process[] found = Process.GetProcessesByName(GameWindowPolicy.GameProcessName);
        try
        {
            foreach (var p in found)
            {
                IntPtr h = p.MainWindowHandle; // the first visible unowned window, minimized ones included
                if (h != IntPtr.Zero) return Remember(h, (uint)p.Id);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* exited meanwhile */ }
        finally { foreach (var p in found) p.Dispose(); }
        return IntPtr.Zero;
    }

    private IntPtr Remember(IntPtr hwnd, uint pid)
    {
        _game = hwnd;
        _gamePid = pid;
        return hwnd;
    }

    private bool IsGameProcess(uint pid)
    {
        // Not a process, or our own.
        if (pid == 0 || pid == _ownPid) return false;
        try
        {
            // Compare the process name with the game's.
            using var p = Process.GetProcessById((int)pid);
            return string.Equals(p.ProcessName, GameWindowPolicy.GameProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static string ClassName(IntPtr hwnd)
    {
        // Read the window's class name.
        var sb = new StringBuilder(64);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    public void Dispose()
    {
        // Stop the timer and remove every hook.
        _timer.Dispose();
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }
}
