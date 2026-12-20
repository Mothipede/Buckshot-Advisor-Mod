using System.Runtime.InteropServices;

// Windows DLLs that P/Invoke loads come from System32 only, never from the app's own folder first,
// so a stray DLL of the same name next to the exe (say winmm.dll or dwmapi.dll) is never loaded.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace BuckshotAdvisor.Cli;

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
