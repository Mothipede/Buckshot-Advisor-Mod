using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// What happens when someone double-clicks BuckshotAdvisor.exe (no command, own console window):
/// install the bridge with autostart, or update / uninstall it if it's already there. Asks at most
/// one question and waits for Enter before the window closes, so nothing flashes past unread.
/// </summary>
public static class SetupCommand
{
    public static int Run()
    {
        Console.WriteLine("Buckshot Advisor setup");
        Console.WriteLine();
        int result = RunSteps();
        Console.WriteLine();
        Console.WriteLine("Press Enter to close this window.");
        Console.ReadLine();
        return result;
    }

    private static int RunSteps()
    {
        // Try the remembered folder first, then search the Steam libraries.
        string? folder = BridgeInstaller.FindGameFolder(GameFolderMemory.Load()) ?? BridgeInstaller.FindGameFolder(null);
        // Not found: ask the player to drag the game folder in.
        while (folder == null)
        {
            Console.WriteLine("I couldn't find Buckshot Roulette in your Steam libraries.");
            Console.WriteLine("In Steam: right-click the game > Manage > Browse local files, then drag that");
            Console.Write("folder into this window and press Enter (or just Enter to give up): ");
            string? typed = Console.ReadLine()?.Trim().Trim('"');
            if (string.IsNullOrEmpty(typed)) return 1;
            folder = BridgeInstaller.FindGameFolder(typed);
            if (folder == null) Console.WriteLine($"\"{BridgeInstaller.ExeName}\" isn't in {typed}.\n");
        }

        // Already installed: offer to uninstall, otherwise update.
        if (new BridgeInstaller(folder).IsInstalled)
        {
            Console.WriteLine($"The advisor is already installed in {folder}.");
            Console.Write("Type U and press Enter to uninstall it, or just press Enter to update it: ");
            if (Console.ReadLine()?.Trim().Equals("u", StringComparison.OrdinalIgnoreCase) == true)
                return InstallCommands.Uninstall(folder);
        }
        // Install (or update) the bridge.
        return InstallCommands.Install(folder);
    }
}
