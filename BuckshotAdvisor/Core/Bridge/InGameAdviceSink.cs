using System.Text.Json;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Core.Bridge;

/// <summary>
/// Sends advice back down the bridge connection so the bridge can draw it inside the game.
///
/// Advice goes as the overlay's display-ready <see cref="AdviceCard"/>, so the in-game panel and the
/// overlay window say exactly the same thing:
///   {"type":"card","card":{...AdviceCard...},"howItWorks":["...", ...]}
///   {"type":"why","why":["..."]}  (why each move scores what it does, a moment after its card)
///   {"type":"status","status":"Waiting for the game to start..."}
///
/// Only bridges that say hello with <see cref="MinBridgeVersion"/> or later read what we send, so
/// nothing is sent until such a hello arrives (an older bridge would never read it).
/// </summary>
public sealed class InGameAdviceSink(Func<string, bool> send) : IAdviceSink
{
    /// <summary>The first bridge protocol version that draws advice in game.</summary>
    public const int MinBridgeVersion = 2;

    public const string CardType = "card";
    public const string WhyType = "why";

    private volatile bool _enabled;
    private volatile bool _cardShown; // reasons only belong under the card they explain

    /// <summary>Call for every message from the bridge (before live mode handles it).</summary>
    public void Observe(BridgeMessage message)
    {
        if (message is HelloMessage hello) _enabled = hello.Version >= MinBridgeVersion;
    }

    /// <summary>Call when the game disconnects: the next bridge has to say hello again.</summary>
    public void Reset() => _enabled = false;

    public bool Enabled => _enabled;

    public void ShowAdvice(Advice advice)
    {
        _cardShown = true;
        if (_enabled) send(CardLine(advice));
    }

    public void ShowExplanations(IReadOnlyList<MoveExplanation> explanations)
    {
        if (_enabled && _cardShown) send(WhyLine(explanations));
    }

    public void ShowStatus(string message)
    {
        _cardShown = false;
        if (_enabled) send(OverlayMessage.ForStatus(message).ToLine());
    }

    /// <summary>The line the bridge reads for <paramref name="advice"/>.</summary>
    public static string CardLine(Advice advice) => JsonSerializer.Serialize(
        new { type = CardType, card = AdviceCard.From(advice), howItWorks = AdviceText.HowItWorks },
        OverlayMessage.Options);

    /// <summary>
    /// The line the bridge reads for the reasons: each move's one-line summary, then the opponent's
    /// items once (every move's explanation repeats them).
    /// </summary>
    public static string WhyLine(IReadOnlyList<MoveExplanation> explanations) => JsonSerializer.Serialize(
        new
        {
            type = WhyType,
            why = explanations.Select(e => e.Lines.FirstOrDefault())
                .Concat(explanations.SelectMany(e => e.Lines.Skip(1)))
                .OfType<string>().Distinct().ToArray(),
        },
        OverlayMessage.Options);
}
