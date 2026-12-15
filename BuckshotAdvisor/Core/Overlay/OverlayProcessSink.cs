using System.Diagnostics;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// An <see cref="IAdviceSink"/> that starts the overlay window (BuckshotAdvisor.Overlay.exe, next to
/// this app) and feeds it one JSON line per update over its standard input. The overlay is a
/// separate process so the advisor stays a plain cross-platform console app.
///
/// If the window goes away on its own (crashed, killed), the next update starts it again. If the
/// player quit it with Ctrl+Alt+Q (exit code <see cref="QuitByUserExitCode"/>) it stays closed and
/// <see cref="QuitByUser"/> fires, so live mode can stop too.
///
/// Never throws: if the overlay is missing or not on Windows, updates are dropped and
/// <see cref="Problem"/> says why. Dispose closes the overlay.
/// </summary>
public sealed class OverlayProcessSink : IAdviceSink, IDisposable
{
    public const string ExeName = "BuckshotAdvisor.Overlay.exe";

    /// <summary>The overlay's exit code when the player pressed Ctrl+Alt+Q.</summary>
    public const int QuitByUserExitCode = 3;

    private readonly object _gate = new();
    private readonly string _exePath;
    private readonly string _arguments;
    private Process? _process;
    private StreamWriter? _stdin;
    private DateTime _startedAt;
    private bool _disposed, _quitByUser, _quitReported;

    /// <summary>Why the overlay can't show anything right now, if it can't.</summary>
    public string? Problem { get; private set; }
    public bool Available { get { lock (_gate) return _stdin != null && _process is { HasExited: false }; } }

    /// <summary>How many times the window was started, the first time included.</summary>
    public int Starts { get { lock (_gate) return _starts; } }
    private int _starts;

    /// <summary>Wait at least this long between starts, so a window that keeps crashing isn't restarted on every update.</summary>
    public TimeSpan RestartAfter { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Raised once, from a background thread, when the player quits the window with Ctrl+Alt+Q.</summary>
    public event Action? QuitByUser;

    /// <summary>True once the player quit the window with Ctrl+Alt+Q.</summary>
    public bool WasQuitByUser { get { lock (_gate) { IsRunning(); return _quitByUser; } } }

    private OverlayProcessSink(string exePath, string arguments)
    {
        _exePath = exePath;
        _arguments = arguments;
    }

    /// <summary>
    /// Starts the overlay. <paramref name="exePath"/> defaults to the exe next to this app;
    /// <paramref name="arguments"/> is only changed by tests.
    /// </summary>
    public static OverlayProcessSink Start(string? exePath = null, string arguments = "--stdin")
    {
        var sink = new OverlayProcessSink(exePath ?? FindExe(), arguments);
        lock (sink._gate) sink.Launch();
        return sink;
    }

    // Caller holds _gate.
    private void Launch()
    {
        _stdin = null;
        _process?.Dispose();
        _process = null;
        _startedAt = DateTime.UtcNow;
        if (!OperatingSystem.IsWindows()) { Problem = "the overlay only runs on Windows"; return; }
        if (!File.Exists(_exePath)) { Problem = $"overlay not found at {_exePath}"; return; }
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(_exePath, _arguments)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                StandardInputEncoding = new System.Text.UTF8Encoding(false),
            },
            EnableRaisingEvents = true,
        };
        process.Exited += (_, _) => OnExited(process);
        _process = process; // before Start, so even a very quick exit is recognised as ours
        try
        {
            process.Start();
            _starts++;
            _stdin = process.StandardInput;
            _stdin.AutoFlush = true;
            Problem = null;
        }
        catch (Exception e)
        {
            _process = null;
            process.Dispose();
            Problem = $"the overlay didn't start: {e.Message}";
        }
    }

    private void OnExited(Process process)
    {
        bool report;
        lock (_gate)
        {
            if (_disposed || process != _process) return;
            try { if (process.ExitCode == QuitByUserExitCode) _quitByUser = true; }
            catch (InvalidOperationException) { return; }
            report = _quitByUser && !_quitReported;
            _quitReported |= report;
        }
        if (report) QuitByUser?.Invoke();
    }

    // Caller holds _gate. Notices a Ctrl+Alt+Q exit even before the Exited event has run.
    private bool IsRunning()
    {
        if (_stdin == null || _process == null) return false;
        if (!_process.HasExited) return true;
        if (_process.ExitCode == QuitByUserExitCode) _quitByUser = true;
        return false;
    }

    /// <summary>
    /// Next to this app when published together; otherwise, when run from Visual Studio, the overlay
    /// project's own output folder for the same configuration (bin/Debug/net10.0 -> Overlay/bin/Debug/net10.0-windows).
    /// </summary>
    private static string FindExe()
    {
        string here = AppContext.BaseDirectory;
        string beside = Path.Combine(here, ExeName);
        if (File.Exists(beside)) return beside;
        var tfm = new DirectoryInfo(here.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var config = tfm.Parent;
        var projectDir = config?.Parent?.Parent;
        if (config != null && projectDir != null)
        {
            string dev = Path.Combine(projectDir.FullName, "Overlay", "bin", config.Name, tfm.Name + "-windows", ExeName);
            if (File.Exists(dev)) return dev;
        }
        return beside;
    }

    public void ShowAdvice(Advice advice) => Send(OverlayMessage.ForAdvice(advice));
    public void ShowStatus(string message) => Send(OverlayMessage.ForStatus(message));
    public void ShowExplanations(IReadOnlyList<MoveExplanation> explanations) => Send(OverlayMessage.ForExplanations(explanations));

    /// <summary>
    /// Reopens an overlay that went away (not by Ctrl+Alt+Q) without waiting for the next update,
    /// showing what it showed before. Cheap when it's running; call it every second or two.
    /// </summary>
    public void KeepRunning() => Send(null);

    // What a reopened overlay needs to show the same as before: the advice or status, then the
    // explanations that go with it.
    private string? _lastMain, _lastExplain;

    private void Send(OverlayMessage? m)
    {
        lock (_gate)
        {
            if (_disposed) return;
            string? line = m?.ToLine();
            if (!IsRunning())
            {
                if (_quitByUser || DateTime.UtcNow - _startedAt < RestartAfter) return;
                Launch();
                if (_stdin == null) return;
                if (_lastMain != null) Write(_lastMain);
                if (_lastExplain != null) Write(_lastExplain);
            }
            if (m == null || line == null) return;
            if (m.Type == OverlayMessage.ExplainType) _lastExplain = line;
            else { _lastMain = line; _lastExplain = null; }
            Write(line);
        }
    }

    // Caller holds _gate.
    private void Write(string line)
    {
        if (_stdin == null) return;
        try { _stdin.WriteLine(line); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _stdin = null; // gone; a later update starts it again
        }
    }

    public void Dispose()
    {
        Process? process;
        lock (_gate)
        {
            _disposed = true;
            if (_stdin != null)
            {
                try { _stdin.WriteLine(OverlayMessage.Quit().ToLine()); _stdin.Close(); } catch { /* already gone */ }
                _stdin = null;
            }
            process = _process;
            _process = null;
        }
        // Outside the lock: the Exited handler takes it too.
        if (process != null)
        {
            try { if (!process.WaitForExit(1000)) process.Kill(); } catch { /* already gone */ }
            process.Dispose();
        }
    }
}
