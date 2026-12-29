using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArchiveArchiver;

/// TMDb finds the title and hands out IMDb/TVDB ids; OMDb and Fanart.tv are queried by those ids,
/// never by name, so every API describes the same movie.
public partial class MetadataService(Settings s)
{
    /// Problems with the optional providers (OMDb, Fanart.tv): reported once, never fail a match.
    public System.Collections.Concurrent.ConcurrentDictionary<string, string> Warnings { get; } = new();

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 64 << 20 };
    private const string Img = "https://image.tmdb.org/t/p/";

    static MetadataService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("ArchiveArchiver/1.0");

    // ---------- search ----------

    public async Task<List<Candidate>> Search(MediaKind kind, string title, int? year)
    {
        var list = new List<Candidate>();
        if (title.Length == 0) return list;

        if (s.TmdbKey != "")
        {
            list = await SearchTmdb(kind, title, year);
            // Years in file names are often off by one or belong to the release, not the film.
            if (list.Count == 0 && year is not null) list = await SearchTmdb(kind, title, null);
        }
        if (list.Count == 0 && s.OmdbKey != "")
        {
            async Task Fallback()
            {
                list = await SearchOmdb(kind, title, year);
                if (list.Count == 0 && year is not null) list = await SearchOmdb(kind, title, null);
            }
            // TMDb already said "no such title": a broken OMDb key is a warning, not a failed match.
            if (s.TmdbKey != "") await Optional("OMDb", Fallback);
            else await Fallback();
        }
        return list;
    }

    /// Search, and when that finds no sure match the other ways to read the name (ParsedName.Others). Returns the reading that
    /// fitted, with its hits; the name as it was read at first when none did.
    public async Task<(ParsedName Read, List<Candidate> Found)> Find(MediaKind kind, ParsedName p)
    {
        var found = await Search(kind, p.Title, p.Year);
        if (Matcher.PickBest(found, p) is { } best && Matcher.Confident(best, p, found)) return (p, found);
        foreach (var other in p.Others())
        {
            var more = await Search(other.IsEpisode && !p.IsEpisode ? MediaKind.Series : kind, other.Title, other.Year);
            if (Matcher.PickBest(more, other) is { } hit && Matcher.Fits(hit, other)) return (other, more);
        }
        return (p, found);
    }

    private async Task<List<Candidate>> SearchTmdb(MediaKind kind, string title, int? year)
    {
        var tv = kind == MediaKind.Series;
        var q = "&query=" + Uri.EscapeDataString(title)
              + (year is null ? "" : tv ? $"&first_air_date_year={year}" : $"&year={year}");
        var r = await Tmdb(tv ? "search/tv" : "search/movie", q);
        if (r is not { } root || !root.TryGetProperty("results", out var results)) return [];

        return results.EnumerateArray().Select(x => Hit(kind, x)).ToList();
    }

    /// A film or show in a TMDb answer; the search and the title's own page have these fields in common.
    private static Candidate Hit(MediaKind kind, JsonElement x)
    {
        var tv = kind == MediaKind.Series;
        return new(
            kind,
            Str(x, tv ? "name" : "title"),
            Str(x, tv ? "original_name" : "original_title"),
            YearOf(Str(x, tv ? "first_air_date" : "release_date")),
            x.GetProperty("id").GetInt32(),
            null,
            x.TryGetProperty("popularity", out var p) ? p.GetDouble() : 0,
            Str(x, "poster_path") is { Length: > 0 } pp ? Img + "w185" + pp : null,
            Str(x, "overview"),
            x.TryGetProperty("vote_count", out var vc) && vc.TryGetInt32(out var votes) ? votes : 0);
    }

    private async Task<List<Candidate>> SearchOmdb(MediaKind kind, string title, int? year)
    {
        var r = await Omdb($"&s={Uri.EscapeDataString(title)}&type={(kind == MediaKind.Series ? "series" : "movie")}"
                           + (year is null ? "" : $"&y={year}"));
        if (r is not { } root || !root.TryGetProperty("Search", out var results)) return [];

        return results.EnumerateArray().Select(x => new Candidate(
            kind, Str(x, "Title"), Str(x, "Title"), YearOf(Str(x, "Year")), null, Str(x, "imdbID"),
            0, Web(Str(x, "Poster")), "")).ToList();
    }

    // ---------- a pasted link ----------

    /// The title a link names: by TMDb's id, which counts films and shows apart, or by IMDb's.
    public record Link(MediaKind Kind, int? TmdbId, string? ImdbId);

    // "https://www.themoviedb.org/tv/1396-breaking-bad/season/2"
    [GeneratedRegex(@"themoviedb\.org/(?:[a-z]{2}(?:-[a-z]{2})?/)?(?<kind>movie|tv)/(?<id>\d{1,9})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TmdbLinkRx();

    // "https://m.imdb.com/title/tt0903747/?ref_=...", "https://www.imdb.com/tr/title/tt0903747/" or only "tt0903747"
    [GeneratedRegex(@"(?:imdb\.com/(?:[a-z-]{2,5}/)?title/|^)(?<id>tt\d{7,10})(?:$|[/?#])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ImdbLinkRx();

    /// Null for anything that isn't the address of a film or a show. Only the id is taken from it.
    public static Link? ReadLink(string text)
    {
        text = text.Trim();
        if (TmdbLinkRx().Match(text) is { Success: true } t)
            return new(t.Groups["kind"].Value.Equals("tv", StringComparison.OrdinalIgnoreCase) ? MediaKind.Series : MediaKind.Movie, int.Parse(t.Groups["id"].Value), null);
        return ImdbLinkRx().Match(text) is { Success: true } i ? new(MediaKind.Movie, null, i.Groups["id"].Value.ToLowerInvariant()) : null;   // IMDb's doesn't say which
    }

    /// What a link leads to, as a pick that needs no search; an episode's leads to its show. Null when nobody has it.
    public async Task<Candidate?> Open(Link link)
    {
        if (s.TmdbKey != "")
        {
            var (kind, id) = (link.Kind, link.TmdbId);
            if (link.ImdbId is not null && await Tmdb("find/" + link.ImdbId, "&external_source=imdb_id") is { } found)
            {
                int? First(string list, string field) =>
                    found.TryGetProperty(list, out var hits) && hits.ValueKind == JsonValueKind.Array && hits.GetArrayLength() > 0
                    && hits[0].TryGetProperty(field, out var v) && v.TryGetInt32(out var n) ? n : null;
                id = First("movie_results", "id");
                if (id is null) (kind, id) = (MediaKind.Series, First("tv_results", "id") ?? First("tv_episode_results", "show_id"));
            }
            if (id is int known && await Tmdb((kind == MediaKind.Series ? "tv/" : "movie/") + known, "") is { } x) return Hit(kind, x);
        }
        if (link.ImdbId is null || s.OmdbKey == "") return null;
        var o = await Omdb("&i=" + link.ImdbId);
        if (o is { } part && Str(part, "Type") == "episode") o = NA(Str(part, "seriesID")) is { } show ? await Omdb("&i=" + Uri.EscapeDataString(show)) : null;
        return o is { } r && Str(r, "Type") is "movie" or "series"
            ? new(Str(r, "Type") == "series" ? MediaKind.Series : MediaKind.Movie, Str(r, "Title"), Str(r, "Title"), YearOf(Str(r, "Year")), null, Str(r, "imdbID"),
                  0, Web(Str(r, "Poster")), NA(Str(r, "Plot")) ?? "")
            : null;
    }

    // ---------- details ----------

    /// Whether the keys at hand can look this record up by its id.
    public bool Knows(Candidate c) => (c.TmdbId is not null && s.TmdbKey != "") || (c.ImdbId is { Length: > 0 } && s.OmdbKey != "");

    /// Everything about one title. Null when TMDb no longer has the record (it deletes duplicates now and then).
    public async Task<Meta?> Details(Candidate c)
    {
        var m = new Meta
        {
            Kind = c.Kind, Title = c.Title, OriginalTitle = c.OriginalTitle, Year = c.Year,
            Overview = c.Overview, TmdbId = c.TmdbId, ImdbId = c.ImdbId,
        };
        if (c.TmdbId is int id && s.TmdbKey != "" && !await FillTmdb(m, id)) return null;
        // Both only need the ids TMDb just filled in, so they run side by side; each locks m while writing.
        await Task.WhenAll(
            m.ImdbId is { Length: > 0 } && s.OmdbKey != "" ? Optional("OMDb", () => FillOmdb(m)) : Task.CompletedTask,
            s.FanartKey != "" ? Optional("Fanart.tv", () => FillFanart(m)) : Task.CompletedTask);
        if (c.PosterThumb is not null && m.Posters.Count == 0) m.Posters.Add(c.PosterThumb);
        return m;
    }

    /// A TMDb collection on its own, for refreshing a collection folder: name, poster and backdrop on a film's Meta
    /// (the shape DecorateCollection reads). Null when TMDb doesn't have it.
    public async Task<Meta?> Collection(int id)
    {
        if (s.TmdbKey == "" || await Tmdb($"collection/{id}", "") is not { } x) return null;
        var m = new Meta { CollectionId = id, CollectionName = NullIfEmpty(Str(x, "name")) };
        if (Str(x, "poster_path") is { Length: > 0 } p) m.CollectionPosters.Add(Img + "w780" + p);
        if (Str(x, "backdrop_path") is { Length: > 0 } b) m.CollectionBackdrops.Add(Img + "w1280" + b);
        return m.CollectionName is null ? null : m;
    }

    // ---------- key test ----------

    /// Settings' Test button: one real lookup of Inception with just this key, so a bad key shows before matching.
    /// Returns a line about what came back; throws with what went wrong (InvalidOperationException for a rejected key).
    public static async Task<string> Test(string service, string key)
    {
        if (key == "") throw new InvalidOperationException("önce anahtarı yaz");
        var svc = new MetadataService(new Settings { TmdbKey = key, OmdbKey = key, FanartKey = key });
        const string none = "yanıt boş geldi";
        switch (service)
        {
            case "TMDb":
                var t = await svc.Tmdb("movie/27205", "") ?? throw new InvalidOperationException(none);
                return $"{Str(t, "title")} ({YearOf(Str(t, "release_date"))}), TMDb puanı {t.GetProperty("vote_average").GetDouble():0.0}";
            case "OMDb":
                var o = await svc.Omdb("&i=tt1375666") ?? throw new InvalidOperationException(none);
                return $"{Str(o, "Title")} ({Str(o, "Year")}), IMDb {Str(o, "imdbRating")}, {Str(o, "Metascore")} Metascore";
            default:
                var f = await Get($"https://webservice.fanart.tv/v3/movies/27205?api_key={Uri.EscapeDataString(key)}") ?? throw new InvalidOperationException(none);
                int Count(string kind) => f.TryGetProperty(kind, out var a) ? a.GetArrayLength() : 0;
                return $"Inception için {Count("movieposter")} afiş, {Count("hdmovielogo")} logo, {Count("moviedisc")} disk görseli";
        }
    }

    private async Task Optional(string name, Func<Task> fill)
    {
        try { await fill(); }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or TaskCanceledException or JsonException)
        {
            Warnings[name] = e.Message;
        }
    }

    private async Task<bool> FillTmdb(Meta m, int id)
    {
        var tv = m.Kind == MediaKind.Series;
        var path = (tv ? "tv/" : "movie/") + id;
        var lang2 = s.Language[..2];
        var r = await Tmdb(path, $"&append_to_response=external_ids,credits,images,translations&include_image_language={lang2},en,null");
        if (r is not { } x) return false;

        m.Title = Str(x, tv ? "name" : "title") is { Length: > 0 } t ? t : m.Title;
        m.OriginalTitle = Str(x, tv ? "original_name" : "original_title");
        m.Year = YearOf(Str(x, tv ? "first_air_date" : "release_date")) ?? m.Year;
        m.Overview = Str(x, "overview");
        if (x.TryGetProperty("translations", out var tr) && tr.TryGetProperty("translations", out var trs))
            m.EnglishTitle = trs.EnumerateArray()
                .Where(t => Str(t, "iso_639_1") == "en" && t.TryGetProperty("data", out _))
                .Select(t => Str(t.GetProperty("data"), tv ? "name" : "title"))
                .FirstOrDefault(t => t.Length > 0) ?? "";
        m.Tagline = Str(x, "tagline");
        m.Genres = Names(x, "genres");
        if (tv)
        {
            m.Runtime = x.TryGetProperty("episode_run_time", out var rt) && rt.GetArrayLength() > 0 ? rt[0].GetInt32() : null;
            m.Directors = Names(x, "created_by");
            if (x.TryGetProperty("seasons", out var seasons))
                foreach (var se in seasons.EnumerateArray())
                {
                    var number = se.GetProperty("season_number").GetInt32();
                    if (se.TryGetProperty("episode_count", out var ec) && ec.TryGetInt32(out var count)) m.SeasonEpisodes[number] = count;
                    if (Str(se, "poster_path") is { Length: > 0 } sp) Add(m.SeasonPosters, number, Img + "w780" + sp);
                }
        }
        else
        {
            m.Runtime = x.TryGetProperty("runtime", out var rt) && rt.ValueKind == JsonValueKind.Number ? rt.GetInt32() : null;
            if (x.TryGetProperty("belongs_to_collection", out var col) && col.ValueKind == JsonValueKind.Object)
            {
                m.CollectionId = col.GetProperty("id").GetInt32();
                m.CollectionName = NullIfEmpty(Str(col, "name"));
                if (Str(col, "poster_path") is { Length: > 0 } cp) m.CollectionPosters.Add(Img + "w780" + cp);
                if (Str(col, "backdrop_path") is { Length: > 0 } cb) m.CollectionBackdrops.Add(Img + "w1280" + cb);
            }
            if (x.TryGetProperty("credits", out var cr) && cr.TryGetProperty("crew", out var crew))
                m.Directors = crew.EnumerateArray().Where(c => Str(c, "job") == "Director").Select(c => Str(c, "name")).ToList();
        }
        if (x.TryGetProperty("credits", out var credits) && credits.TryGetProperty("cast", out var cast))
            m.Cast = cast.EnumerateArray().Take(6).Select(c => Str(c, "name")).ToList();
        if (x.TryGetProperty("external_ids", out var ext))
        {
            m.ImdbId = NullIfEmpty(Str(ext, "imdb_id")) ?? m.ImdbId;
            if (ext.TryGetProperty("tvdb_id", out var tvdb) && tvdb.ValueKind == JsonValueKind.Number) m.TvdbId = tvdb.GetInt32();
        }
        if (x.TryGetProperty("vote_average", out var va) && va.GetDouble() > 0)
            m.Ratings.Add($"TMDb {va.GetDouble():0.0}/10");

        if (Str(x, "poster_path") is { Length: > 0 } poster) m.Posters.Add(Img + "w780" + poster);
        if (Str(x, "backdrop_path") is { Length: > 0 } bd) m.Backdrops.Add(Img + "w1280" + bd);
        if (x.TryGetProperty("images", out var imgs))
        {
            m.Posters.AddRange(Images(imgs, "posters", "w780", lang2).Except(m.Posters));
            m.Backdrops.AddRange(Images(imgs, "backdrops", "w1280", null).Except(m.Backdrops));
            m.Logos.AddRange(Images(imgs, "logos", "original", lang2));
        }

        // No Turkish overview on TMDb yet -> fall back to English rather than leave it empty.
        if (m.Overview == "" && !s.Language.StartsWith("en"))
            if (await Tmdb(path, "", "en-US") is { } en) m.Overview = Str(en, "overview");
        return true;
    }

    private async Task FillOmdb(Meta m)
    {
        if (await Omdb($"&i={Uri.EscapeDataString(m.ImdbId!)}&plot=full") is not { } x) return;

        lock (m)
        {
            // IMDb, Rotten Tomatoes, Metacritic go before TMDb's own score.
            if (x.TryGetProperty("Ratings", out var ratings))
                m.Ratings.InsertRange(0, ratings.EnumerateArray().Select(r =>
                    $"{(Str(r, "Source") == "Internet Movie Database" ? "IMDb" : Str(r, "Source"))} {Str(r, "Value")}"));
            m.Awards = NA(Str(x, "Awards")) ?? "";
            if (m.Overview == "") m.Overview = NA(Str(x, "Plot")) ?? "";
            if (m.Genres.Count == 0) m.Genres = Split(Str(x, "Genre"));
            if (m.Directors.Count == 0) m.Directors = Split(Str(x, "Director"));
            if (m.Cast.Count == 0) m.Cast = Split(Str(x, "Actors"));
            if (m.Runtime is null && int.TryParse(Str(x, "Runtime").Split(' ')[0], out var rt)) m.Runtime = rt;
            if (Web(Str(x, "Poster")) is { } p) m.Posters.Add(p.Replace("_SX300", "_SX1000"));
        }
    }

    private async Task FillFanart(Meta m)
    {
        var tv = m.Kind == MediaKind.Series;
        string? key = tv ? m.TvdbId?.ToString() : m.TmdbId?.ToString() ?? m.ImdbId;
        if (key is null) return;
        if (await Get($"https://webservice.fanart.tv/v3/{(tv ? "tv" : "movies")}/{Uri.EscapeDataString(key)}?api_key={Uri.EscapeDataString(s.FanartKey)}") is not { } x) return;

        lock (m)
        {
            // Fanart.tv posters go right after TMDb's main poster: usually higher resolution, same artwork pool.
            var posters = Fanart(x, tv ? "tvposter" : "movieposter");
            m.Posters.InsertRange(Math.Min(1, m.Posters.Count), posters.Except(m.Posters));
            m.Logos.InsertRange(0, Fanart(x, tv ? "hdtvlogo" : "hdmovielogo"));
            m.Backdrops.AddRange(Fanart(x, tv ? "showbackground" : "moviebackground"));
            if (!tv) m.Discs.AddRange(Fanart(x, "moviedisc"));
            if (tv && x.TryGetProperty("seasonposter", out var sp))
                foreach (var p in sp.EnumerateArray())
                    if (int.TryParse(Str(p, "season"), out var n) && Web(Str(p, "url")) is { } u) Add(m.SeasonPosters, n, u);
        }
    }

    // ---------- downloads ----------

    /// Tries each url in order and keeps the first real image. Returns false if none worked.
    public static async Task<bool> Download(IEnumerable<string> urls, string dest)
    {
        if (await Fetch(urls) is not { } bytes) return false;
        Organizer.WriteVisible(dest, f => File.WriteAllBytes(f, bytes));
        return true;
    }

    /// The first url that returns a real image, as bytes; null if none worked.
    public static async Task<byte[]?> Fetch(IEnumerable<string> urls)
    {
        foreach (var url in urls)
        {
            var cached = Path.Combine(Cache, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))));
            if (File.Exists(cached)) return await File.ReadAllBytesAsync(cached);
            try
            {
                using var res = await Http.GetAsync(url);
                if (!res.IsSuccessStatusCode || res.Content.Headers.ContentType?.MediaType?.StartsWith("image/") != true) continue;
                var bytes = await res.Content.ReadAsByteArrayAsync();
                // Served as image/* is not proof: an error page or a cut-off file would break the icon later.
                if (bytes.Length < 1024 || !await Task.Run(() => Organizer.Decodes(bytes))) continue;
                Remember(cached, bytes);
                return bytes;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }
        }
        return null;
    }

    // Matching downloads every preview image, Apply wants the same ones again: keep them on disk, not in memory,
    // so a big library doesn't hold hundreds of MB. Wiped on exit, and at startup in case the last exit was a crash.
    private static readonly string Cache = Path.Combine(Path.GetTempPath(), "Arsivci-cache");

    public static void ClearCache()
    {
        try { Directory.Delete(Cache, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// Keeps an image of our own beside the downloaded ones: its path, or null when the disk won't take it.
    internal static string? Store(byte[] bytes)
    {
        var path = Path.Combine(Cache, "ikon-" + Guid.NewGuid().ToString("N"));
        Remember(path, bytes);
        return File.Exists(path) ? path : null;
    }

    private static void Remember(string path, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Cache);
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";   // a parallel reader never sees half a file
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // only a cache
    }

    // ---------- http ----------

    private Task<JsonElement?> Tmdb(string path, string query, string? lang = null)
    {
        var bearer = s.TmdbKey.StartsWith("eyJ");   // v4 read token vs v3 api key
        var url = $"https://api.themoviedb.org/3/{path}?language={lang ?? s.Language}{query}"
                  + (bearer ? "" : "&api_key=" + Uri.EscapeDataString(s.TmdbKey));
        return Get(url, bearer ? s.TmdbKey : null);
    }

    private async Task<JsonElement?> Omdb(string query)
    {
        var r = await Get($"https://www.omdbapi.com/?apikey={Uri.EscapeDataString(s.OmdbKey)}{query}");
        return r is { } x && Str(x, "Response") == "True" ? x : null;
    }

    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    /// How long to wait before asking again: what the server says, else 2, 4, 8, 16 seconds.
    internal static TimeSpan RetryWait(HttpResponseMessage res, int attempt)
    {
        var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
        return wait < MaxWait ? wait : MaxWait;   // a server asking for an hour must not freeze the window that long
    }

    /// What an answer other than 200 means: true = no data for this title (404, or a question the server can't read), which
    /// is not an error. Anything else is trouble on the way there, and must not look like "Bulunamadı".
    internal static bool NoData(HttpStatusCode code) => code is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity;

    private static async Task<JsonElement?> Get(string url, string? bearer = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (bearer is not null) req.Headers.Authorization = new("Bearer", bearer);
            using var res = await Http.SendAsync(req);

            // too fast: up to four more tries. The server's own trouble is often over a moment later: one more.
            if (attempt < (res.StatusCode == HttpStatusCode.TooManyRequests ? 4 : (int)res.StatusCode >= 500 ? 1 : 0))
            {
                await Task.Delay(RetryWait(res, attempt));
                continue;
            }
            if (res.StatusCode == HttpStatusCode.Unauthorized)
                throw new InvalidOperationException(req.RequestUri!.Host.Contains("omdb")
                    ? OmdbRefusal(await res.Content.ReadAsStringAsync())
                    : $"{req.RequestUri.Host}: API anahtarı geçersiz");
            if (NoData(res.StatusCode)) return null;
            if (!res.IsSuccessStatusCode)
                throw new HttpRequestException($"{(req.RequestUri!.Host.Contains("themoviedb") ? "TMDb" : "sunucu")} şu anda yanıt vermiyor (HTTP {(int)res.StatusCode}), biraz sonra yeniden dene");

            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
            return doc.RootElement.Clone();
        }
    }

    /// Why OMDb said 401. A key it doesn't know gets that, and by all accounts (its own docs don't say) so does a good key
    /// whose 1,000 free requests a day are used up, with "Request limit reached!".
    internal static string OmdbRefusal(string body) => body.Contains("limit", StringComparison.OrdinalIgnoreCase)
        ? "günlük istek sınırı doldu (ücretsiz anahtarda 1.000), yarın yeniden dene"
        : "anahtar geçersiz ya da henüz etkinleştirilmemiş (OMDb e-postasındaki linke tıkla)";

    // ---------- json helpers ----------

    /// An address out of an API answer, https only (old http links are upgraded); null for anything else, "N/A" included.
    /// The window's Image bindings open whatever they are given, and a "\\server\share" path there would make Windows
    /// send this user's credentials to that server.
    internal static string? Web(string? url)
    {
        if (url is not null && url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[7..];
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? url : null;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static List<string> Names(JsonElement e, string name) =>
        e.TryGetProperty(name, out var arr) ? arr.EnumerateArray().Select(x => Str(x, "name")).ToList() : [];

    private static int? YearOf(string date) => date.Length >= 4 && int.TryParse(date[..4], out var y) ? y : null;
    private static string? NA(string v) => v is "" or "N/A" ? null : v;
    private static string? NullIfEmpty(string v) => v == "" ? null : v;
    private static List<string> Split(string v) => NA(v)?.Split(", ").ToList() ?? [];

    private static void Add(Dictionary<int, List<string>> d, int k, string v)
    {
        if (!d.TryGetValue(k, out var l)) d[k] = l = [];
        l.Add(v);
    }

    /// TMDb image list: preferred language first, then English, then textless; best voted first.
    private static IEnumerable<string> Images(JsonElement imgs, string kind, string size, string? lang) =>
        imgs.TryGetProperty(kind, out var arr)
            ? arr.EnumerateArray()
                .OrderBy(i => LangRank(i.TryGetProperty("iso_639_1", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null, lang))
                .ThenByDescending(i => i.GetProperty("vote_average").GetDouble())
                .Select(i => Img + size + Str(i, "file_path"))
            : [];

    private IEnumerable<string> Fanart(JsonElement x, string kind) =>
        x.TryGetProperty(kind, out var arr)
            ? arr.EnumerateArray()
                .OrderBy(i => LangRank(Str(i, "lang") is "00" or "" ? null : Str(i, "lang"), s.Language[..2]))
                .ThenByDescending(i => int.TryParse(Str(i, "likes"), out var n) ? n : 0)
                .Select(i => Web(Str(i, "url"))).OfType<string>()
            : [];

    private static int LangRank(string? lang, string? preferred) =>
        lang == preferred ? 0 : lang == "en" ? 1 : lang is null ? 2 : 3;
}
