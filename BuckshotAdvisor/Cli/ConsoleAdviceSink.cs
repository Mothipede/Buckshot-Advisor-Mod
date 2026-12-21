using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Cli;

/// <summary>Live mode's console output: the same advice the overlay shows, as text.</summary>
public sealed class ConsoleAdviceSink : IAdviceSink
{
    // Lines come from several threads; the lock keeps them whole.
    private readonly object _gate = new();
    // Last status printed, to skip repeats.
    private string? _lastStatus;

    public void ShowAdvice(Advice a)
    {
        lock (_gate)
        {
            // New advice: the next status is new again.
            _lastStatus = null;
            Console.WriteLine();
            // Whose turn, the shells, and the live chance.
            Console.WriteLine($"{(a.Turn == Side.Player ? "Your turn" : "Dealer's turn")}. " +
                              $"Shells: {a.Live} live, {a.Blank} blank [{AdviceText.ShellStrip(a)}]. {AdviceText.ShellLine(a)}");
            Console.WriteLine($"HP: you {a.PlayerHp}, dealer {a.DealerHp} (max {a.MaxHp}).");
            // The moves, best first, with their win chances: to two decimals, so a close tie shows
            // in the session log the bug report can carry.
            for (int i = 0; i < a.Options.Count; i++)
                Console.WriteLine($"  {i + 1}. {Odds.Percent(a.Options[i].WinChance, 2),7} win  {a.Options[i].Move}");
            // How far ahead the search looked.
            Console.WriteLine($"  ({(a.Exact ? "exact" : $"looked {a.Depth} shot(s) ahead")})");
        }
    }

    public void ShowCheat(bool on) =>
        ShowStatus(on ? "Cheat mode on: the advice now uses the real shell order." : "Cheat mode off: back to what you can see.");

    public void ShowGameUpdated(IReadOnlyList<string> missing) =>
        ShowStatus($"{AdviceText.GameUpdatedText} The game no longer has: {string.Join(", ", missing)}.");

    public void ShowStatus(string message)
    {
        lock (_gate)
        {
            if (message == _lastStatus) return; // e.g. "Waiting for the game to start..." twice in a row
            _lastStatus = message;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {Printable(message)}");
        }
    }

    /// <summary>
    /// <paramref name="text"/> with control characters (escape codes included) shown as '?', so text
    /// that came over the bridge can't drive the terminal (set its title or clipboard, say). A line
    /// break stays.
    /// </summary>
    public static string Printable(string text) =>
        text.Any(c => char.IsControl(c) && c != '\n')
            ? string.Concat(text.Select(c => char.IsControl(c) && c != '\n' ? '?' : c))
            : text;
}
