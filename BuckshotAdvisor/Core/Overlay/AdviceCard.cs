namespace BuckshotAdvisor.Core.Overlay;

/// <summary>A runner-up move and the win chance it would give, as <see cref="AdviceCard"/> shows it.</summary>
public sealed record AdviceAlternative(string Move, string WinPercent);

/// <summary>
/// What the overlay shows, already worded, so the painter needs nothing from the solver. Only
/// words and numbers live here; colours, fonts and shapes belong to the painter.
/// </summary>
public sealed record AdviceCard
{
    /// <summary>True on the dealer's turn: the card shows what the dealer will probably do.</summary>
    public bool DealersTurn { get; init; }
    /// <summary>The dealer is playing: the headline is "Dealer's turn..." and the counts show under the shells.</summary>
    public bool DealerPlaying { get; init; }
    /// <summary>Big top line: the move to make.</summary>
    public string Headline { get; init; } = "";
    /// <summary>Your chance of winning after the headline move, 0 to 1. Null when there's no move.</summary>
    public double? WinChance { get; init; }
    /// <summary>"73%" or "".</summary>
    public string WinPercent { get; init; } = "";
    /// <summary>How sure the number is: "exact" or "~2 shots ahead".</summary>
    public string Certainty { get; init; } = "";
    public Outlook Outlook { get; init; }

    /// <summary>Chance the chambered shell is live, 0 to 1, and its line, e.g. "Next shell: 67% live".</summary>
    public double ChanceLive { get; init; }
    public string ShellLine { get; init; } = "";
    /// <summary>"2 live, 1 blank".</summary>
    public string CountLine { get; init; } = "";
    /// <summary>One entry per shell left, chambered first.</summary>
    public IReadOnlyList<ShellKnowledge> Shells { get; init; } = [];

    // Health of each side and the round's max.
    public int PlayerHp { get; init; }
    public int DealerHp { get; init; }
    public int MaxHp { get; init; }
    /// <summary>The side's wire is cut: its health box says it's on its last life instead of a count.</summary>
    public bool PlayerWireCut { get; init; }
    public bool DealerWireCut { get; init; }

    /// <summary>Small label over the headline: "Best move" or "Dealer's turn". Empty while the dealer is playing.</summary>
    public string HeadlineLabel { get; init; } = "";

    /// <summary>
    /// The runner-up moves with the win chance each would give instead. They are not suggestions,
    /// so a display should show them under <see cref="AlternativesHeading"/>.
    /// </summary>
    public IReadOnlyList<AdviceAlternative> Alternatives { get; init; } = [];
    public string AlternativesHeading { get; init; } = "";

    /// <summary>The heading over the moves that aren't advice, for whoever's turn it is.</summary>
    public static string InsteadHeading(Side turn) => turn == Side.Dealer ? "If the dealer does this instead" : "If you do this instead";

    /// <summary>Achievement hint lines, the last one the Steam tag; empty when there are none.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    // Builds the card from the advice, using AdviceText for all the wording.
    public static AdviceCard From(Advice a)
    {
        // The top-ranked move, or null when there is none.
        var best = a.Best;
        return new AdviceCard
        {
            DealersTurn = a.Turn == Side.Dealer,
            DealerPlaying = a.DealerPlaying,
            Headline = AdviceText.Headline(a),
            WinChance = best?.WinChance,
            WinPercent = best == null ? "" : AdviceText.Percent(best.WinChance),
            Certainty = best == null ? "" : AdviceText.Certainty(a),
            Outlook = best == null ? Outlook.Even : AdviceText.OutlookOf(best.WinChance),
            ChanceLive = a.ChanceLive,
            ShellLine = AdviceText.ShellLine(a),
            CountLine = AdviceText.CountLine(a),
            Shells = a.Shells,
            PlayerHp = a.PlayerHp,
            DealerHp = a.DealerHp,
            MaxHp = a.MaxHp,
            PlayerWireCut = a.PlayerWireCut,
            DealerWireCut = a.DealerWireCut,
            HeadlineLabel = a.DealerPlaying ? "" : a.Turn == Side.Dealer ? "Dealer's turn" : "Best move",
            // Every move after the best becomes an "instead" row.
            Alternatives = a.Options.Skip(1)
                .Select(o => new AdviceAlternative(o.Move, AdviceText.Percent(o.WinChance))).ToArray(),
            AlternativesHeading = InsteadHeading(a.Turn),
            Notes = a.Turn == Side.Player && !a.DealerPlaying && a.Note is { } note ? note.Split('\n') : [],
        };
    }
}
