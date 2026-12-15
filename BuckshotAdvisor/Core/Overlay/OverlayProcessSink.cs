using System.Diagnostics;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// An <see cref="IAdviceSink"/> that starts the overlay window (BuckshotAdvisor.Overlay.exe, next to
/// this app) and feeds it one JSON line per update over its standard input. The overlay is a
/// separate process so the advisor stays a plain cross-platform console app.
///
/// Never throws: if the overlay is missing, not on Windows, or was closed, updates are dropped and
/// <see cref="Available"/> turns false. Dispose closes the overlay.
/// </summary>
public sealed class OverlayProcessSink : IAdviceSink, IDisposable
{
    public const string ExeName = "BuckshotAdvisor.Overlay.exe";

    private readonly object _gate = new();
    private Process? _process;
    private StreamWriter? _stdin;

    /// <summary>Why the overlay couldn't start, if it couldn't.</summary>
    public string? Problem { get; private set; }
    public bool Available { get { lock (_gate) return _stdin != null && _process is { HasExited: false }; } }

    private OverlayProcessSink() { }

    /// <summary>Starts the overlay. <paramref name="exePath"/> defaults to the exe next to this app.</summary>
    public static OverlayProcessSink Start(string? exePath = null)
    {
        var sink = new OverlayProcessSink();
        exePath ??= FindExe();
        if (!OperatingSystem.IsWindows()) { sink.Problem = "The overlay only runs on Windows."; return sink; }
        if (!File.Exists(exePath)) { sink.Problem = $"Overlay not found at {exePath}."; return sink; }
        try
        {
            var psi = new ProcessStartInfo(exePath, "--stdin")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                StandardInputEncoding = new System.Text.UTF8Encoding(false),
            };
            sink._process = Process.Start(psi);
            if (sink._process == null) { sink.Problem = "The overlay didn't start."; return sink; }
            sink._stdin = sink._process.StandardInput;
            sink._stdin.AutoFlush = true;
        }
        catch (Exception e) { sink.Problem = $"The overlay didn't start: {e.Message}"; }
        return sink;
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

    private void Send(OverlayMessage m)
    {
        lock (_gate)
        {
            if (_stdin == null) return;
            try { _stdin.WriteLine(m.ToLine()); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                Problem = "The overlay was closed.";
                _stdin = null;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_stdin != null)
            {
                try { _stdin.WriteLine(OverlayMessage.Quit().ToLine()); _stdin.Close(); } catch { /* already gone */ }
                _stdin = null;
            }
            if (_process != null)
            {
                try { if (!_process.WaitForExit(1000)) _process.Kill(); } catch { /* already gone */ }
                _process.Dispose();
                _process = null;
            }
        }
    }
}
