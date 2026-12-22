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

    /// <summary>`brain new` or `brain old` chooses the brain; without a name it only tells which one is in use.</summary>
    public static int Brain(string? name)
    {
        if (name != null)
        {
            bool old = name.Equals(Name(true), StringComparison.OrdinalIgnoreCase);
            if (!old && !name.Equals(Name(false), StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Usage: BuckshotAdvisor brain [new|old]");
                return 1;
            }
            if (!BrainChoice.Choose(old))
            {
                Console.Error.WriteLine($"Couldn't save the choice in {BrainChoice.FilePath}.");
                return 1;
            }
        }
        Console.WriteLine($"The advisor uses the {Name(BrainChoice.Old)} brain{(name != null ? " from the next time the game starts" : "")}.");
        return 0;
    }

    private static string Name(bool old) => old ? "old" : "new";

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
            Console.WriteLine($"It uses the {Name(BrainChoice.Old)} brain. Type B and press Enter to switch to the {Name(!BrainChoice.Old)} one.");
            Console.Write("Type U and press Enter to uninstall it, or just press Enter to update it: ");
            switch (Console.ReadLine()?.Trim().ToLowerInvariant())
            {
                case "u": return InstallCommands.Uninstall(folder);
                case "b": return Brain(Name(!BrainChoice.Old));
            }
        }
        // Install (or update) the bridge.
        return InstallCommands.Install(folder);
    }
}
