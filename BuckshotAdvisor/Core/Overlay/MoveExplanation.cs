namespace BuckshotAdvisor.Core.Overlay;

/// <summary>
/// Why one move gets its win chance, ready to show: the move as the advice words it, its win
/// chance and the <see cref="Explainer"/>'s plain sentences (first one is the summary).
/// </summary>
public sealed record MoveExplanation(string Move, string WinPercent, IReadOnlyList<string> Lines)
{
    /// <summary>
    /// Converts the explainer's output, wording moves the same way <see cref="Advice"/> does. Pass the
    /// advice's <see cref="Advice.Labels"/> so a move reads exactly as its line on the panel (an
    /// adrenaline steal with its follow-up, "Shoot yourself / the dealer"); the overlay matches the
    /// reasons to the advice by that text. Moves that end up with the same words are shown once.
    /// </summary>
    public static IReadOnlyList<MoveExplanation> From(IEnumerable<Explanation> explanations, Side turn,
        IReadOnlyDictionary<Move, string>? labels = null) =>
        explanations.Select(e => new MoveExplanation(
                // Use the panel's own wording when there is one, else the standard description.
                labels != null && labels.TryGetValue(e.Move, out var label) ? label : Recommender.Describe(e.Move, turn),
                AdviceText.Percent(e.WinChance), e.Lines))
            // Drop duplicates that read the same.
            .DistinctBy(e => e.Move).ToArray();
}
