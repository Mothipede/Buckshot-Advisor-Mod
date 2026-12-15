using System.Diagnostics;

// BuckshotAdvisor.Launcher [args...]: starts BuckshotAdvisor.exe beside it with the same arguments
// (default "session"), without a console window, and exits at once. Windows gives a console
// program started by a windowed one (the game, Explorer) a console window of its own; this is
// how the advisor runs without one.
string advisor = Path.Combine(AppContext.BaseDirectory, "BuckshotAdvisor.exe");
if (!File.Exists(advisor)) return 1;

var start = new ProcessStartInfo(advisor)
{
    UseShellExecute = false,
    CreateNoWindow = true,
    WorkingDirectory = AppContext.BaseDirectory,
};
foreach (string arg in args.Length > 0 ? args : ["session"]) start.ArgumentList.Add(arg);
try
{
    using var _ = Process.Start(start);
    return 0;
}
catch (System.ComponentModel.Win32Exception)
{
    return 1;
}