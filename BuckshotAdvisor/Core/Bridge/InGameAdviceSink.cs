using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Core.Bridge;

/// <summary>
/// Sends advice back down the bridge connection so the bridge can draw it inside the game. The
/// lines are the overlay's own messages (<see cref="OverlayMessage"/>), so the in-game panel and the
/// overlay window show the same thing.
///
/// Only bridges that say hello with <see cref="MinBridgeVersion"/> or later read what we send, so
/// nothing is sent until such a hello arrives (an older bridge would never read it).
/// </summary>
public sealed class InGameAdviceSink(Func<string, bool> send) : IAdviceSink
{
    /// <summary>The first bridge protocol version that draws advice in game.</summary>
    public const int MinBridgeVersion = 2;

    private volatile bool _enabled;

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
        if (_enabled) send(OverlayMessage.ForAdvice(advice).ToLine());
    }

    public void ShowStatus(string message)
    {
        if (_enabled) send(OverlayMessage.ForStatus(message).ToLine());
    }
}
