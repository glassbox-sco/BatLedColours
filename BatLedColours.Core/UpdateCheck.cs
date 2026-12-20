using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BatLedColours.Core;

public sealed record UpdateInfo(string Version, string Url, string Notes);

/// <summary>
/// Asks GitHub for the newest release of BatLedColours and says whether it is newer than the running version.
/// Nothing is downloaded or installed: the app only offers to open the release page.
/// </summary>
public static class UpdateCheck
{
    /// <summary>"v0.2.0", "0.2", "V1.2.3-beta", "v0.2.0Beta" become comparable versions; anything else gives null.</summary>
    public static Version? Parse(string? tag)
    {
        var t = (tag ?? "").Trim().TrimStart('v', 'V');
        int cut = 0;
        while (cut < t.Length && (char.IsDigit(t[cut]) || t[cut] == '.')) cut++;
        t = t[..cut].TrimEnd('.'); // "0.2.0Beta", "1.0.0-rc1" and "0.3 final" all keep just the numbers
        if (t.Length == 0) return null;
        if (!Version.TryParse(t.Contains('.') ? t : t + ".0", out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
    }

    public static bool IsNewer(string? latest, string? current)
    {
        var l = Parse(latest);
        var c = Parse(current);
        return l != null && c != null && l > c;
    }

    /// <summary>Reads GitHub's release JSON. Returns null if it has no usable version.</summary>
    public static UpdateInfo? FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string Str(string name) => root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
        if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        var tag = Str("tag_name");
        if (Parse(tag) == null) return null;
        var url = Str("html_url");
        return new UpdateInfo(Parse(tag)!.ToString(3), url.Length > 0 ? url : AppInfo.ReleasesUrl, Str("body"));
    }

    /// <summary>
    /// The newest release if it is newer than <paramref name="currentVersion"/>, otherwise null. Never throws:
    /// no internet, no releases yet or GitHub being slow all just mean "no update".
    /// </summary>
    public static async Task<(UpdateInfo? Update, string? Problem)> CheckAsync(string currentVersion, CancellationToken token = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"BatLedColours/{currentVersion}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.GetAsync(AppInfo.LatestReleaseApi, token).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return (null, "No releases have been published yet.");
            if (!response.IsSuccessStatusCode) return (null, $"GitHub answered {(int)response.StatusCode}.");
            var info = FromJson(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            if (info == null) return (null, "The newest release has no version number.");
            return (IsNewer(info.Version, currentVersion) ? info : null, null);
        }
        catch (Exception ex)
        {
            return (null, "Couldn't reach GitHub: " + ex.Message);
        }
    }
}
