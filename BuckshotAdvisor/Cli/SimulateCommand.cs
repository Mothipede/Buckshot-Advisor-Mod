using System.Net;
using System.Net.Sockets;
using System.Text;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// `BuckshotAdvisor simulate script.jsonl`: pretends to be the game. Sends a recorded event script
/// to a running `live` advisor so live mode can be tried without Buckshot Roulette.
///
/// Script format, one step per line:
///   {"type":"turn","side":"Player"}   a bridge message, sent as-is
///   wait 1500                         pause (milliseconds)
///   # anything                        comment; blank lines are ignored too
/// </summary>
public static class SimulateCommand
{
    /// <summary>One line of a simulation script.</summary>
    public abstract record Step;
    /// <summary>Send this bridge message line (newline JSON, as the game's bridge would) to the advisor.</summary>
    public sealed record SendStep(string Line) : Step;
    /// <summary>Pause before the next step, to see the overlay react as it would in a real match.</summary>
    public sealed record WaitStep(int Milliseconds) : Step;

    /// <summary>Parses a script. Throws <see cref="FormatException"/> naming the bad line.</summary>
    public static List<Step> Parse(IEnumerable<string> lines)
    {
        var steps = new List<Step>();
        int number = 0;
        foreach (string raw in lines)
        {
            number++;
            string line = raw.Trim();
            // Skip blank lines and comments.
            if (line.Length == 0 || line.StartsWith('#')) continue;

            // "wait 1500": a pause.
            if (line.StartsWith("wait ", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(line[5..].Trim(), out int ms) || ms < 0)
                    throw new FormatException($"Line {number}: \"wait\" needs a number of milliseconds.");
                steps.Add(new WaitStep(ms));
            }
            // Anything else has to be a valid bridge message.
            else if (BridgeJson.TryParse(line, out _, out string? error))
                steps.Add(new SendStep(line));
            else
                throw new FormatException($"Line {number}: not a bridge message ({error}).");
        }
        return steps;
    }

    /// <summary>Connects to the advisor and plays the steps, with a pause between messages.</summary>
    public static async Task SendAsync(IReadOnlyList<Step> steps, int port, int delayMs, Action<string>? log = null,
        CancellationToken cancel = default)
    {
        // Connect like the game's bridge would.
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, cancel);
        var stream = client.GetStream();

        // Run the script in order.
        foreach (var step in steps)
        {
            switch (step)
            {
                case WaitStep w:
                    await Task.Delay(w.Milliseconds, cancel);
                    break;
                case SendStep s:
                    log?.Invoke(s.Line);
                    // One message per line, then a short pause.
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(s.Line + "\n"), cancel);
                    await Task.Delay(delayMs, cancel);
                    break;
            }
        }
    }

    public static async Task<int> RunAsync(string path, int port, int delayMs)
    {
        // Read the script; a bad file ends here with a message.
        List<Step> steps;
        try { steps = Parse(File.ReadLines(path)); }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Can't use {path}: {e.Message}");
            return 1;
        }

        // Play it into the running advisor.
        try
        {
            await SendAsync(steps, port, delayMs, line => Console.WriteLine($"-> {line}"));
        }
        catch (SocketException)
        {
            Console.Error.WriteLine($"Nothing is listening on 127.0.0.1:{port}. Start `BuckshotAdvisor live` first.");
            return 1;
        }
        catch (IOException e)
        {
            Console.Error.WriteLine($"The advisor closed the connection: {e.Message}");
            return 1;
        }
        Console.WriteLine("Script finished.");
        return 0;
    }
}
