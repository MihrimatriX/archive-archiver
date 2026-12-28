using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArchiveArchiver;

/// Which version this is and whether GitHub has a newer one. Only tells: the user downloads it from the release page.
public static class Updates
{
    public const string Repo = "https://github.com/MihrimatriX/archive-archiver";
    public const string LatestPage = Repo + "/releases/latest";

    /// The release workflow builds with -p:Version=1.5.0; any other build carries the csproj's 0.0.0-dev.
    public static readonly Version Current = typeof(Updates).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    public static bool IsDev => Current == new Version(0, 0, 0);
    public static string CurrentText => IsDev ? "geliştirme derlemesi" : Current.ToString();

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1 << 20 };

    static Updates()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Arsivci/{Current}");   // GitHub refuses requests without one
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// "v1.5.0" -> 1.5.0; null for anything that isn't exactly a release tag.
    public static Version? Parse(string? tag) =>
        tag is not null && Regex.IsMatch(tag, @"^v?[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}$") ? Version.Parse(tag.TrimStart('v')) : null;

    public static bool IsNewer(Version? v) => !IsDev && v is not null && v > Current;

    /// The newest release's version; throws HttpRequestException, TaskCanceledException or JsonException when it can't be read.
    public static async Task<Version?> Latest()
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://api.github.com/repos/MihrimatriX/archive-archiver/releases/latest"));
        return doc.RootElement.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String ? Parse(tag.GetString()) : null;
    }
}
