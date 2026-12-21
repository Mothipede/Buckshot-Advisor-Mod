using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The start-up check for a newer release of the mod (<see cref="ModUpdate"/>), without the network.</summary>
public class ModUpdateTests
{
    // Release tags like v1.2.3 read as versions.
    [Theory]
    [InlineData("v1.2.4", "1.2.4")]
    [InlineData("1.2.4", "1.2.4")]
    [InlineData("V2.0", "2.0.0")]
    [InlineData("v1.3.0-beta", "1.3.0")]
    [InlineData(" v1.2.3 ", "1.2.3")]
    public void TagsReadAsThreePartVersions(string tag, string version) =>
        Assert.Equal(Version.Parse(version), ModUpdate.ParseTag(tag));

    // Tags that aren't versions read as null.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("vNext")]
    public void NonVersionTagsAreNull(string? tag) => Assert.Null(ModUpdate.ParseTag(tag));

    // The build's version is compared with the newest release.
    [Theory]
    [InlineData("1.2.3.0", "1.2.4", ModUpdateState.Outdated)]
    [InlineData("1.2.3.0", "1.3.0", ModUpdateState.Outdated)]
    [InlineData("1.2.3.0", "1.2.3", ModUpdateState.UpToDate)]   // the build's fourth part doesn't count
    [InlineData("1.2.4.0", "1.2.3", ModUpdateState.Unknown)]    // a test build of the next version: no mark
    [InlineData("0.0.0.0", "1.2.3", ModUpdateState.Unknown)]    // a development build says nothing
    public void ComparesTheBuildWithTheNewestRelease(string current, string latest, ModUpdateState expected) =>
        Assert.Equal(expected, ModUpdate.Compare(Version.Parse(current), Version.Parse(latest)));

    // With either version missing, the result is unknown.
    [Fact]
    public void AnUnknownSideIsUnknown()
    {
        Assert.Equal(ModUpdateState.Unknown, ModUpdate.Compare(null, new Version(1, 2, 3)));
        Assert.Equal(ModUpdateState.Unknown, ModUpdate.Compare(new Version(1, 2, 3), null));
    }

    // The pop-up shows only for a release newer than this build.
    [Theory]
    [InlineData("1.3.0.0", "1.3.1", true)]
    [InlineData("1.3.0.0", "1.3.0", false)]  // the same version: just the check mark
    [InlineData("1.3.0.0", "1.2.2", false)]  // an older release (a build ahead of GitHub): no pop-up
    [InlineData("0.0.0.0", "9.9.9", false)]  // a development build never asks
    public void OnlyAStrictlyNewerReleasePutsUpThePopUp(string current, string latest, bool notify)
    {
        var state = ModUpdate.Compare(Version.Parse(current), Version.Parse(latest));
        Assert.Equal(notify, ModUpdate.ShouldNotify(new ModUpdateResult(state, Version.Parse(latest))));
    }

    // A check that failed or couldn't be read never shows the pop-up.
    [Fact]
    public void AFailedOrUnreadableCheckNeverPutsUpThePopUp()
    {
        Assert.False(ModUpdate.ShouldNotify(new ModUpdateResult(ModUpdateState.Unknown, null)));
        Assert.False(ModUpdate.ShouldNotify(new ModUpdateResult(ModUpdateState.Outdated, null)));
        // A rate-limit answer or a page that isn't the release JSON reads as no version at all.
        var latest = ModUpdate.ParseTag(ModUpdate.TagFromJson("""{ "message": "API rate limit exceeded" }"""));
        Assert.False(ModUpdate.ShouldNotify(new ModUpdateResult(ModUpdate.Compare(new Version(1, 3, 0), latest), latest)));
    }

    // Nothing the game sends can show the update pop-up.
    [Fact]
    public void TheGameCannotSetOffTheUpdatePopUp()
    {
        // Every message the advisor sends the overlay (it is the only side that reads the game, in the
        // bathroom too) is a game-side one: none of them is the mod-update pop-up, which only the
        // overlay's own release check puts up.
        var types = typeof(OverlayMessage).GetFields()
            .Where(f => f.IsLiteral && f.Name.EndsWith("Type")).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Contains(OverlayMessage.GameUpdatedType, types);
        Assert.DoesNotContain(types, t => t.Contains("mod", StringComparison.OrdinalIgnoreCase) || t.Contains("release", StringComparison.OrdinalIgnoreCase));
    }

    // The tag is read from GitHub's latest-release JSON.
    [Fact]
    public void TheTagComesFromGitHubsReleaseJson()
    {
        Assert.Equal("v1.2.4", ModUpdate.TagFromJson("""{ "tag_name": "v1.2.4", "name": "Buckshot Advisor v1.2.4", "draft": false }"""));
        Assert.Null(ModUpdate.TagFromJson("""{ "message": "API rate limit exceeded" }"""));
        Assert.Null(ModUpdate.TagFromJson("[]"));
        Assert.Null(ModUpdate.TagFromJson("<html>not json</html>"));
    }

    // A dev build doesn't check for updates.
    [Fact]
    public async Task ADevelopmentBuildDoesNotAsk() =>
        Assert.Equal(ModUpdateState.Unknown, (await ModUpdate.CheckAsync(new Version(0, 0, 0, 0))).State);

    // The pop-up names this version and the new one.
    [Fact]
    public void ThePopUpNamesBothVersions()
    {
        string text = AdviceText.ModOutdatedText(new Version(1, 2, 4), new Version(1, 2, 3, 0));
        Assert.Contains("v1.2.4", text);
        Assert.Contains("v1.2.3", text);
        Assert.DoesNotContain("v1.2.4", AdviceText.ModOutdatedText(new Version(1, 2, 4), null).Replace("Advisor v1.2.4", ""));
    }
}
