using System.Net.Http.Headers;
using System.Text.Json;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>What the start-up check found about the mod's own version.</summary>
public enum ModUpdateState
{
    /// <summary>
    /// Not checked, the check failed (offline, GitHub down, rate-limited), a development build, or a
    /// build newer than the latest release (a test build of the next version): no mark.
    /// </summary>
    Unknown,
    /// <summary>This is exactly the newest release: a small check mark beside the version.</summary>
    UpToDate,
    /// <summary>A newer release is on GitHub: a small arrow beside the version and one pop-up per launch.</summary>
    Outdated,
}

/// <summary>The check's result: the state and, when known, the newest release's version.</summary>
public sealed record ModUpdateResult(ModUpdateState State, Version? Latest);

/// <summary>
/// Asks GitHub once, at start-up, for the newest release of the mod and compares it with the running
/// build. Read-only and silent: any failure (no network, a timeout, an unexpected answer) gives
/// <see cref="ModUpdateState.Unknown"/>, which shows nothing. A build with NO_UPDATE_CHECK (see
/// Directory.Build.props) has no code for it at all and always gives Unknown.
/// </summary>
public static class ModUpdate
{
#if !NO_UPDATE_CHECK
    /// <summary>GitHub's API for the newest published release (drafts and pre-releases are left out).</summary>
    public const string LatestReleaseApi = "https://api.github.com/repos/alexmartheze/Buckshot-Advisor-Mod/releases/latest";
#endif

    /// <summary>The page the pop-up's button opens.</summary>
    public const string ReleasesPage = "https://github.com/alexmartheze/Buckshot-Advisor-Mod/releases/latest";

#if !NO_UPDATE_CHECK
    // Give up on GitHub after this long.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(6);
#endif

    /// <summary>
    /// A release tag as a three-part version: "v1.2.4" and "1.2.4" give 1.2.4, "v1.3" gives 1.3.0, and
    /// anything after a '-' or '+' ("v1.3.0-beta") is ignored. Null when it isn't a version.
    /// </summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        // Drop spaces and a leading "v".
        string s = tag.Trim().TrimStart('v', 'V');
        // Cut off "-beta" or "+build" parts.
        int cut = s.IndexOfAny(['-', '+']);
        if (cut >= 0) s = s[..cut];
        if (!Version.TryParse(s, out var v)) return null;
        return Normalize(v);
    }

    /// <summary>Major.minor.patch only: the build's fourth part and a missing third part don't count.</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>
    /// Compares the running build with the newest release. A development build (0.0.0) or an unknown
    /// side is <see cref="ModUpdateState.Unknown"/>, and so is a build newer than the release (a test
    /// build of the next version): only the release itself is up to date.
    /// </summary>
    public static ModUpdateState Compare(Version? current, Version? latest)
    {
        // Can't compare without both versions.
        if (current == null || latest == null) return ModUpdateState.Unknown;
        var now = Normalize(current);
        // A development build never says it's out of date.
        if (now == new Version(0, 0, 0)) return ModUpdateState.Unknown;
        var newest = Normalize(latest);
        return newest > now ? ModUpdateState.Outdated : newest == now ? ModUpdateState.UpToDate : ModUpdateState.Unknown;
    }

    /// <summary>
    /// Whether the check's result puts up the update pop-up: only when GitHub has a release strictly
    /// newer than this build. It depends on nothing from the game (no bridge, no scene), so where the
    /// player is (the bathroom, the menu, the table) can't set it off, and an unknown or failed check,
    /// the same version or an older release never does.
    /// </summary>
    public static bool ShouldNotify(ModUpdateResult result) =>
        result.State == ModUpdateState.Outdated && result.Latest != null;

    /// <summary>The "tag_name" of GitHub's release JSON, or null if it has none or isn't JSON.</summary>
    public static string? TagFromJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("tag_name", out var tag)
                && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Fetches the newest release and compares it with <paramref name="current"/>. Never throws; a
    /// development build doesn't ask at all.
    /// </summary>
#if NO_UPDATE_CHECK
    public static Task<ModUpdateResult> CheckAsync(Version? current, CancellationToken cancel = default) =>
        Task.FromResult(new ModUpdateResult(ModUpdateState.Unknown, null));
#else
    public static async Task<ModUpdateResult> CheckAsync(Version? current, CancellationToken cancel = default)
    {
        // Development builds don't ask.
        if (current == null || Normalize(current) == new Version(0, 0, 0)) return new(ModUpdateState.Unknown, null);
        try
        {
            using var http = new HttpClient { Timeout = Timeout };
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
            // GitHub refuses requests without a User-Agent.
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("BuckshotAdvisor", Normalize(current!).ToString()));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            // Ask GitHub; anything but a success answer means "unknown".
            using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new(ModUpdateState.Unknown, null);
            // Read the tag out of the JSON and turn it into a version.
            var latest = ParseTag(TagFromJson(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false)));
            return new(Compare(current, latest), latest);
        }
        catch (Exception) { return new(ModUpdateState.Unknown, null); } // offline, timeout, TLS, anything: say nothing
    }
#endif
}
