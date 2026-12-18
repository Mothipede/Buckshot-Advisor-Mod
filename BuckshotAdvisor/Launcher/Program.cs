using System.Diagnostics;

// BuckshotAdvisor.Launcher [args...]: starts BuckshotAdvisor.exe beside it with the same arguments
// (default "session"), without a console window, and exits at once. Windows gives a console
// program started by a windowed one (the game, Explorer) a console window of its own; this is
// how the advisor runs without one.
string advisor = Path.Combine(AppContext.BaseDirectory, "BuckshotAdvisor.exe");
// No advisor next to us: nothing to start.
if (!File.Exists(advisor)) return 1;

// Start it hidden, from its own folder.
var start = new ProcessStartInfo(advisor)
{
    UseShellExecute = false,
    CreateNoWindow = true,
    WorkingDirectory = AppContext.BaseDirectory,
};
// Pass our arguments on, or "session" when there are none.
foreach (string arg in args.Length > 0 ? args : ["session"]) start.ArgumentList.Add(arg);
try
{
    // Start it and leave right away; the advisor keeps running on its own.
    using var _ = Process.Start(start);
    return 0;
}
// Couldn't start it.
catch (System.ComponentModel.Win32Exception)
{
    return 1;
}