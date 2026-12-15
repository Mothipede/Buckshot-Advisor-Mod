namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// Why one move gets its win chance, ready to show: the move as the advice words it, its win
/// chance and the <see cref="Explainer"/>'s plain sentences (first one is the summary).
/// </summary>
public sealed record MoveExplanation(string Move, string WinPercent, IReadOnlyList<string> Lines)
{
    /// <summary>Converts the explainer's output, wording moves the same way <see cref="Advice"/> does.</summary>
    public static IReadOnlyList<MoveExplanation> From(IEnumerable<Explanation> explanations, Side turn) =>
        explanations.Select(e => new MoveExplanation(
            Recommender.Describe(e.Move, turn), AdviceText.Percent(e.WinChance), e.Lines)).ToArray();
}
