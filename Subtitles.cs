using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace ArchiveArchiver;

/// Out of downloads for today, the key was refused, or OpenSubtitles keeps saying "too fast": the rest of the run skips subtitles.
public class SubtitleStopException(string message) : InvalidOperationException(message);

/// Finds and downloads a missing subtitle from OpenSubtitles.com (REST API v1) for a video Arşivci just moved.
/// Searches by the film's IMDb/TMDb id (the show's id plus season and episode for a series) together with the
/// file's OpenSubtitles hash, so a subtitle cut for this exact release wins when there is one.
public class SubtitleService(string apiKey, IReadOnlyList<string> languages)
{
    private static readonly HttpClient Http = new() { BaseAddress = new Uri("https://api.opensubtitles.com/api/v1/"), Timeout = TimeSpan.FromSeconds(30),
                                                      MaxResponseContentBufferSize = 16 << 20 };   // subtitles are text: anything bigger isn't one

    static SubtitleService()
    {
        // OpenSubtitles asks every consumer to name itself as "App vX.Y"
        var v = typeof(SubtitleService).Assembly.GetName().Version;
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Arsivci v{v?.Major ?? 1}.{v?.Minor ?? 0}");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public IReadOnlyList<string> Languages => languages;

    /// "tr, EN ,tr" -> ["tr", "en"]
    public static List<string> ParseLanguages(string list) =>
        list.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().ToLowerInvariant()).Where(l => l.Length is 2 or 5).Distinct().ToList();

    /// The subtitle file it wrote next to the video ("Film.2016.1080p.tr.srt"), or null when OpenSubtitles had none
    /// worth taking. present: languages the video already has (embedded or as a file); nothing better is fetched then.
    /// A file with two episodes ("S01E01-E02") only gets one made for that very file: any other ends halfway.
    public async Task<string?> Fetch(string video, Meta m, ParsedName parsed, IReadOnlyCollection<string> present, CancellationToken ct = default)
    {
        if (languages.Count == 0 || present.Contains(languages[0])) return null;   // the first choice is already there

        var q = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["languages"] = string.Join(",", languages.Order()) };
        if (m.Kind == MediaKind.Series && parsed.IsEpisode)
        {
            if (parsed.Episode is null) return null;   // nobody knows which episode it is
            if (m.TmdbId is int tv) q["parent_tmdb_id"] = tv.ToString(CultureInfo.InvariantCulture);
            else if (ImdbNumber(m.ImdbId) is { } pi) q["parent_imdb_id"] = pi;
            else return null;
            q["season_number"] = parsed.Season!.Value.ToString(CultureInfo.InvariantCulture);
            q["episode_number"] = m.InSeason(parsed.Season.Value, parsed.Episode.Value).ToString(CultureInfo.InvariantCulture);
        }
        else if (ImdbNumber(m.ImdbId) is { } imdb) q["imdb_id"] = imdb;
        else if (m.TmdbId is int tmdb) q["tmdb_id"] = tmdb.ToString(CultureInfo.InvariantCulture);
        else return null;
        var two = parsed.LastEpisode is not null;
        if (MovieHash(video) is { } hash) q["moviehash"] = hash;
        else if (two) return null;

        // The API wants its parameters sorted and lower-case; otherwise it answers with a redirect to that form.
        var url = "subtitles?" + string.Join("&", q.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value.ToLowerInvariant()).Replace("%2C", ",")}"));
        using var res = await Send(() => new HttpRequestMessage(HttpMethod.Get, url), ct);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (Pick(doc.RootElement, languages, exact: two) is not var (fileId, lang) || present.Contains(lang)) return null;

        using var link = await Send(() => new HttpRequestMessage(HttpMethod.Post, "download") { Content = JsonContent.Create(new { file_id = fileId }) }, ct);
        if (!link.IsSuccessStatusCode) return null;
        using var info = await JsonDocument.ParseAsync(await link.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!info.RootElement.TryGetProperty("link", out var l) || MetadataService.Web(l.GetString()) is not { } fileUrl) return null;

        var bytes = await Http.GetByteArrayAsync(fileUrl, ct);
        var ext = Extension(info.RootElement.TryGetProperty("file_name", out var fn) ? fn.GetString() : null);
        var target = Path.Combine(Path.GetDirectoryName(video)!, $"{Path.GetFileNameWithoutExtension(video)}.{lang}{ext}");
        if (File.Exists(target)) return null;
        await File.WriteAllBytesAsync(target, bytes, CancellationToken.None);   // it is here already; Durdur must not leave half a file
        return target;
    }

    /// The uploader named the file, so only a subtitle's extension is taken from it: "x.hta" must not land next to the video.
    internal static string Extension(string? fileName) =>
        fileName is not null && Organizer.IsSubtitle(fileName) ? Path.GetExtension(fileName).ToLowerInvariant() : ".srt";

    /// The best file in a /subtitles answer: wanted language order first, then an exact match for this release
    /// (hash), a trusted uploader, not for the hearing impaired, most downloaded. Machine translations never.
    /// exact: nothing but a match for this release will do.
    internal static (long FileId, string Language)? Pick(JsonElement root, IReadOnlyList<string> languages, bool exact = false)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
        static bool Flag(JsonElement a, string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        var best = data.EnumerateArray()
            .Select(d => d.TryGetProperty("attributes", out var a) ? a : default)
            .Where(a => a.ValueKind == JsonValueKind.Object && !Flag(a, "ai_translated") && !Flag(a, "machine_translated") && (!exact || Flag(a, "moviehash_match")))
            .Select(a => (
                A: a,
                Lang: a.TryGetProperty("language", out var lg) ? (lg.GetString() ?? "").ToLowerInvariant() : "",
                Files: a.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Array ? f : default))
            .Where(x => languages.Contains(x.Lang) && x.Files.ValueKind == JsonValueKind.Array && x.Files.GetArrayLength() == 1)   // multi-CD sets don't fit one video
            .OrderBy(x => languages.ToList().IndexOf(x.Lang))
            .ThenByDescending(x => Flag(x.A, "moviehash_match"))
            .ThenByDescending(x => Flag(x.A, "from_trusted"))
            .ThenBy(x => Flag(x.A, "hearing_impaired"))
            .ThenByDescending(x => x.A.TryGetProperty("download_count", out var c) && c.TryGetInt64(out var n) ? n : 0)
            .FirstOrDefault();
        return best.Files.ValueKind == JsonValueKind.Array && best.Files[0].TryGetProperty("file_id", out var id) && id.TryGetInt64(out var fid)
            ? (fid, best.Lang) : null;
    }

    /// 429 is "too fast", not "no more today" (that is 406): wait and ask again, with a new message, as one can't be sent twice.
    private async Task<HttpResponseMessage> Send(Func<HttpRequestMessage> request, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = request();
            req.Headers.Add("Api-Key", apiKey);
            var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return res;
            if (res.StatusCode == HttpStatusCode.TooManyRequests && attempt < 4)
            {
                var wait = MetadataService.RetryWait(res, attempt);
                res.Dispose();
                await Task.Delay(wait, ct);
                continue;
            }
            var code = (int)res.StatusCode;
            switch (res.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    res.Dispose();
                    throw new SubtitleStopException("OpenSubtitles anahtarı geçersiz");
                case HttpStatusCode.NotAcceptable:   // daily download quota used up
                    var msg = await res.Content.ReadAsStringAsync(ct);
                    res.Dispose();
                    throw new SubtitleStopException("OpenSubtitles günlük indirme hakkı doldu" + (Message(msg) is { } m ? $" ({m})" : ""));
                case HttpStatusCode.TooManyRequests:
                    res.Dispose();
                    throw new SubtitleStopException("OpenSubtitles çok sık istek geldiğini söylüyor ve beklemek yetmedi; biraz sonra yeniden dene");
                case >= HttpStatusCode.InternalServerError:
                    res.Dispose();
                    throw new HttpRequestException($"OpenSubtitles şu anda yanıt vermiyor (HTTP {code})");
                default:
                    return res;
            }
        }
    }

    private static string? Message(string json)
    {
        try { return JsonDocument.Parse(json).RootElement.TryGetProperty("message", out var m) ? m.GetString() : null; }
        catch (JsonException) { return null; }
    }

    /// "tt0110912" -> "110912": the API's form for IMDb ids.
    internal static string? ImdbNumber(string? imdb) =>
        imdb is { Length: > 2 } && long.TryParse(imdb.StartsWith("tt") ? imdb[2..] : imdb, out var n) ? n.ToString(CultureInfo.InvariantCulture) : null;

    /// The OpenSubtitles hash: file size plus the first and last 64 KB read as little-endian 64-bit words, summed
    /// with overflow; 16 lower-case hex digits. Null for files under 64 KB.
    public static string? MovieHash(string path)
    {
        const int chunk = 64 * 1024;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (fs.Length < chunk) return null;
        var hash = (ulong)fs.Length;
        var buf = new byte[chunk];
        foreach (var offset in new[] { 0, fs.Length - chunk })
        {
            fs.Position = offset;
            fs.ReadExactly(buf);
            for (var i = 0; i < chunk; i += 8) hash = unchecked(hash + BitConverter.ToUInt64(buf, i));
        }
        return hash.ToString("x16");
    }

    /// Settings' Test button: one search for Inception, so a bad key shows before Uygula.
    public static async Task<string> Test(string key)
    {
        if (key == "") throw new InvalidOperationException("önce anahtarı yaz");
        var svc = new SubtitleService(key, ["en"]);
        using var res = await svc.Send(() => new HttpRequestMessage(HttpMethod.Get, "subtitles?imdb_id=1375666&languages=tr"), CancellationToken.None);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"OpenSubtitles {(int)res.StatusCode} döndürdü");
        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        var n = doc.RootElement.TryGetProperty("total_count", out var c) && c.TryGetInt32(out var t) ? t : 0;
        return $"Inception için {n} Türkçe altyazı var";
    }
}
