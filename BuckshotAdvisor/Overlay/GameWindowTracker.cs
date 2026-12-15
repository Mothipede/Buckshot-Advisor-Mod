using System.Diagnostics;
using System.Text;
using BuckshotAdvisor.Core.Overlay;
using static BuckshotAdvisor.Overlay.NativeMethods;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Watches the game window and the foreground window and tells the overlay whether to be on screen
/// (the decision itself is <see cref="GameWindowPolicy"/>). Woken by WinEvents when the foreground
/// changes or a window is minimized, restored or cloaked, plus a slow timer as a backstop for what
/// those miss (the game window appearing or closing). Must be created on the UI thread: the hook
/// callbacks arrive through its message loop.
/// </summary>
internal sealed class GameWindowTracker : IDisposable
{
    private const string GameProcessName = "Buckshot Roulette";
    private const int BackstopMs = 500, SearchEveryMs = 2000;

    private readonly Action<bool> _apply;
    private readonly WinEventProc _proc; // kept alive: the hooks call it from native code
    private readonly List<IntPtr> _hooks = [];
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = BackstopMs };
    private readonly Stopwatch _sinceSearch = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private IntPtr _game;
    private uint _gamePid;
    private IntPtr _lastCheckedForeground;

    /// <param name="apply">Called with true to show the overlay, false to hide it.</param>
    public GameWindowTracker(Action<bool> apply)
    {
        _apply = apply;
        _proc = (_, _, _, _, _, _, _) => Update();
        _timer.Tick += (_, _) => Update();
    }

    public void Start()
    {
        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED);
        _timer.Start();
        Update();
    }

    private void Hook(uint min, uint max)
    {
        IntPtr h = SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (h != IntPtr.Zero) _hooks.Add(h); // without it the backstop timer still catches up
    }

    private void Update()
    {
        if (GameWindowPolicy.ShouldShow(Snapshot()) is bool show) _apply(show);
    }

    private GameWindowSnapshot Snapshot()
    {
        IntPtr fg = GetForegroundWindow();
        IntPtr game = FindGame(fg);
        if (game == IntPtr.Zero) return new(false, false, ForegroundKind.None);
        bool hidden = IsIconic(game) || !IsWindowVisible(game) || IsCloaked(game);
        return new(true, hidden, Classify(fg));
    }

    private ForegroundKind Classify(IntPtr fg)
    {
        if (fg == IntPtr.Zero) return ForegroundKind.None;
        GetWindowThreadProcessId(fg, out uint pid);
        if (fg == _game || pid == _gamePid) return ForegroundKind.Game;
        if (pid == _ownPid) return ForegroundKind.Overlay;
        string cls = ClassName(fg);
        return cls is "Progman" or "WorkerW" ? ForegroundKind.Desktop : ForegroundKind.Other;
    }

    /// <summary>
    /// The game's main window, cached while it lives. When unknown, checks the foreground window
    /// (cheap, and where the game usually is when it starts) and every couple of seconds scans
    /// for the game process.
    /// </summary>
    private IntPtr FindGame(IntPtr fg)
    {
        if (_game != IntPtr.Zero && IsWindow(_game) && GetWindowThreadProcessId(_game, out uint pid) != 0 && pid == _gamePid)
            return _game;
        _game = IntPtr.Zero;
        _gamePid = 0;

        if (fg != IntPtr.Zero && fg != _lastCheckedForeground)
        {
            _lastCheckedForeground = fg;
            IntPtr root = GetAncestor(fg, GA_ROOTOWNER);
            if (root == IntPtr.Zero) root = fg;
            GetWindowThreadProcessId(root, out uint fgPid);
            if (IsGameProcess(fgPid)) return Remember(root, fgPid);
        }

        if (_sinceSearch.IsRunning && _sinceSearch.ElapsedMilliseconds < SearchEveryMs) return IntPtr.Zero;
        _sinceSearch.Restart();
        Process[] found = Process.GetProcessesByName(GameProcessName);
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
        if (pid == 0 || pid == _ownPid) return false;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return string.Equals(p.ProcessName, GameProcessName, StringComparison.OrdinalIgnoreCase);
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
        var sb = new StringBuilder(64);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }
}
