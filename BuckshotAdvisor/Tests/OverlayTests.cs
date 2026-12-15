using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

public class OverlayTests
{
    private const string Example = """
        { "live": 2, "blank": 2, "known": ["Unknown", "Unknown", "Blank", "Unknown"],
          "playerHp": 2, "dealerHp": 3, "maxHp": 4,
          "playerItems": { "MagnifyingGlass": 1, "Handsaw": 1, "Beer": 1 },
          "dealerItems": { "Cigarettes": 1, "Handcuffs": 1 } }
        """;

    [Fact]
    public void AdviceCarriesBestMovesAndShellKnowledge()
    {
        var state = StateDto.Parse(Example);
        var solver = new Solver();
        var moves = solver.Analyze(state, 300);
        var a = Advice.From(state, moves, solver);

        Assert.InRange(a.Options.Count, 1, Advice.MaxOptions);
        var top = Recommender.Rank(state, moves)[0];
        Assert.Equal(Recommender.Describe(top.Move, state.Turn), a.Best!.Move);
        Assert.Equal(top.WinChance, a.Best.WinChance);
        Assert.Equal(2.0 / 3, a.ChanceLive, 6); // one of the three unknown shells is blank
        Assert.Equal([ShellKnowledge.Unknown, ShellKnowledge.Unknown, ShellKnowledge.Blank, ShellKnowledge.Unknown], a.Shells);
        Assert.Equal((2, 3, 4), (a.PlayerHp, a.DealerHp, a.MaxHp));
        Assert.Equal(solver.DepthReached, a.Depth);
    }

    [Fact]
    public void MessagesSurviveTheWire()
    {
        var a = Advice.Solve(StateDto.Parse(Example), 300);
        string line = OverlayMessage.ForAdvice(a).ToLine();
        Assert.DoesNotContain('\n', line);

        var back = OverlayMessage.TryParse(line);
        Assert.Equal(OverlayMessage.AdviceType, back!.Type);
        Assert.Equal(a.Options, back.Advice!.Options);
        Assert.Equal(a.Shells, back.Advice.Shells);
        Assert.Equal(a.ChanceLive, back.Advice.ChanceLive);

        Assert.Equal("Waiting…", OverlayMessage.TryParse(OverlayMessage.ForStatus("Waiting…").ToLine())!.Status);
        Assert.Equal(OverlayMessage.QuitType, OverlayMessage.TryParse(OverlayMessage.Quit().ToLine())!.Type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{\"type\": ")]
    public void BadLinesAreIgnored(string line) => Assert.Null(OverlayMessage.TryParse(line));

    [Fact]
    public void TextReadsNaturally()
    {
        var a = new Advice
        {
            Turn = Side.Player,
            Options = [new("Shoot the opponent", 0.734), new("Shoot yourself", 0.41)],
            ChanceLive = 2.0 / 3, Live = 2, Blank = 1,
            Shells = [ShellKnowledge.Unknown, ShellKnowledge.Live, ShellKnowledge.Unknown],
            CurrentInverted = true, SawActive = true, Depth = 2,
        };
        Assert.Equal("Shoot the opponent", AdviceText.Headline(a));
        Assert.Equal("Win 73% (~2 shots ahead)", AdviceText.WinLine(a));
        Assert.Equal("Next shell: 67% live (inverted), saw on", AdviceText.ShellLine(a));
        Assert.Equal("?L?", AdviceText.ShellStrip(a));
        Assert.Equal(["Shoot yourself  41%"], AdviceText.Alternatives(a));
        Assert.Equal(Outlook.Good, AdviceText.OutlookOf(0.734));

        var dealer = a with { Turn = Side.Dealer, Exact = true };
        Assert.Equal("Dealer's best: shoot the opponent", AdviceText.Headline(dealer));
        Assert.Equal("Win 73% (exact)", AdviceText.WinLine(dealer));
    }

    [Fact]
    public void EmptyAdviceIsSafe()
    {
        var a = new Advice();
        Assert.Equal("Nothing to do", AdviceText.Headline(a));
        Assert.Equal("", AdviceText.WinLine(a));
        Assert.Equal("Gun empty", AdviceText.ShellLine(a));
    }

    [Fact]
    public void SinkDoesNothingWhenOverlayIsMissing()
    {
        using var sink = OverlayProcessSink.Start(Path.Combine(Path.GetTempPath(), "no-such-overlay.exe"));
        Assert.False(sink.Available);
        Assert.NotNull(sink.Problem);
        sink.ShowStatus("hello"); // must not throw
        sink.ShowAdvice(new Advice());
    }

    [Fact]
    public void CardHoldsEverythingADisplayDraws()
    {
        var a = new Advice
        {
            Turn = Side.Player,
            Options = [new("Shoot the dealer", 0.734), new("Shoot yourself", 0.41), new("Use Beer", 0.30), new("x", 0.1)],
            ChanceLive = 0.5, Live = 1, Blank = 1,
            Shells = [ShellKnowledge.Unknown, ShellKnowledge.Live],
            PlayerHp = 2, DealerHp = 3, MaxHp = 4, Exact = true,
        };
        var c = AdviceCard.From(a);
        Assert.False(c.DealersTurn);
        Assert.Equal("Shoot the dealer", c.Headline);
        Assert.Equal(("73%", "exact", Outlook.Good), (c.WinPercent, c.Certainty, c.Outlook));
        Assert.Equal(0.734, c.WinChance);
        Assert.Equal("Next shell: 50% live", c.ShellLine);
        Assert.Equal((2, 3, 4), (c.PlayerHp, c.DealerHp, c.MaxHp));
        Assert.Equal(["Shoot yourself  41%", "Use Beer  30%"], c.Alternatives);
        Assert.Equal(a.Shells, c.Shells);
    }

    [Fact]
    public void CardForNoMoveHasNoWinChance()
    {
        var c = AdviceCard.From(new Advice());
        Assert.Null(c.WinChance);
        Assert.Equal("", c.WinPercent);
        Assert.Empty(c.Alternatives);
    }
}
