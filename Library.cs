using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace ArchiveArchiver;

/// What Arşivci knows about one folder it made, kept next to it as a hidden ".arsivci.json".
/// Bilgi.html is for people; this is for Arşivci itself: İkonları yenile reads the TMDb id from it, and the
/// library page (Kütüphane.html) is built from these files without asking any API again.
public record SidecarData
{
    public int Version { get; init; } = 1;
    public string Kind { get; init; } = "movie";   // "movie", "tv" or "collection"
    public int? TmdbId { get; init; }
    public string? ImdbId { get; init; }
    public string Title { get; init; } = "";
    public string OriginalTitle { get; init; } = "";
    public int? Year { get; init; }
    public List<string> Genres { get; init; } = [];
    public int? Runtime { get; init; }
    public List<string> Ratings { get; init; } = [];
    public string Overview { get; init; } = "";
    public List<string> Directors { get; init; } = [];
    public List<string> Cast { get; init; } = [];
    /// "1080p", "HDR10", "5.1": from every video in the folder (and its season folders)
    public List<string> Badges { get; init; } = [];
    public string? Collection { get; init; }
    /// When Arşivci first made the folder; kept across refreshes so "Son eklenenler" means something.
    public DateTime Added { get; init; } = DateTime.Now;
}

public static class Sidecar
{
    public const string FileName = ".arsivci.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),   // "Yeşil Yol", not "Yeşil Yol"
    };

    public static SidecarData? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        try { return File.Exists(path) ? JsonSerializer.Deserialize<SidecarData>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Write(string folder, SidecarData data)
    {
        var path = Path.Combine(folder, FileName);
        Organizer.WriteVisible(path, f => File.WriteAllText(f, JsonSerializer.Serialize(data, Json), new UTF8Encoding(false)));
        File.SetAttributes(path, FileAttributes.Hidden);
    }

    /// The title folder's record from its Meta. A season folder only adds its badges to its show's record;
    /// the first-added date and collection survive a refresh.
    public static void Update(string titleFolder, Meta m, IEnumerable<string> badges, bool season, string? collection = null)
    {
        var old = Read(titleFolder);
        if (season && old is not null)
        {
            Write(titleFolder, old with { Badges = old.Badges.Union(badges).ToList() });
            return;
        }
        Write(titleFolder, new SidecarData
        {
            Kind = m.Kind == MediaKind.Series ? "tv" : "movie",
            TmdbId = m.TmdbId, ImdbId = m.ImdbId,
            Title = m.Title, OriginalTitle = m.OriginalTitle, Year = m.Year,
            Genres = m.Genres, Runtime = m.Runtime, Ratings = m.Ratings, Overview = m.Overview,
            Directors = m.Directors, Cast = m.Cast,
            // a refresh re-reads every video, so its badges replace the old ones; seasons add theirs right after
            Badges = badges.Distinct().ToList(),
            Collection = collection ?? old?.Collection,
            Added = old?.Added ?? DateTime.Now,
        });
    }

    /// İkonları yenile: which TMDb record this folder is. The sidecar first, then the link in Bilgi.html / Bilgi.txt
    /// for folders from before sidecars existed.
    public static (MediaKind Kind, int Id)? TmdbIdOf(string folder)
    {
        if (Read(folder) is { TmdbId: int id, Kind: "movie" or "tv" } d)
            return (d.Kind == "tv" ? MediaKind.Series : MediaKind.Movie, id);
        return Organizer.InfoFile(folder) is { } info ? Organizer.TmdbIdFrom(File.ReadAllText(info)) : null;
    }

    /// The film or show a folder Arşivci made is for, as a pick that needs no search; null for any other folder.
    public static Candidate? Known(string folder)
    {
        try
        {
            if (Read(folder) is { Kind: "movie" or "tv" } d && (d.TmdbId is not null || d.ImdbId is { Length: > 0 }))
                return new(d.Kind == "tv" ? MediaKind.Series : MediaKind.Movie, d.Title ?? "", d.OriginalTitle ?? "", d.Year, d.TmdbId, d.ImdbId, 0, null, d.Overview ?? "");
            if (TmdbIdOf(folder) is not var (kind, id)) return null;
            var name = NameParser.ParseName(Path.GetFileName(folder));
            return new(kind, name.Title, name.Title, name.Year, id, null, 0, null, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

public static class Library
{
    public const string PageName = "Kütüphane.html";

    /// Every movie or show folder Arşivci made under the library: top-level ones, and those inside a collection folder.
    public static List<string> TitleFolders(string library)
    {
        if (!Directory.Exists(library)) return [];
        var list = new List<string>();
        foreach (var d in Directory.EnumerateDirectories(library))
        {
            if (IsCollection(d)) list.AddRange(Directory.EnumerateDirectories(d).Where(IsTitle));
            else if (IsTitle(d)) list.Add(d);
        }
        return list.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool IsCollection(string dir) => Sidecar.Read(dir) is { Kind: "collection" };
    private static bool IsTitle(string dir) => Organizer.InfoFile(dir) is not null || Sidecar.Read(dir) is { Kind: "movie" or "tv" };

    // ---------- files already sorted ----------

    /// What a video is, by its name and by the folder it sits in. A folder Arşivci made knows better than the name: a match the
    /// user corrected ("Dune.mkv" in "Dune (1984)"), a season or a film taken for an episode stays the way it was put right.
    /// known looks a folder up (Sidecar.Known, with a memory: the files of a folder share the answer).
    public static (ParsedName Parsed, Candidate? Known) Recognize(string video, Func<string, Candidate?> known)
    {
        var p = NameParser.Parse(video);
        if (Path.GetDirectoryName(video) is not { } dir) return (p, null);
        if (SeasonOf(dir) is int season && Path.GetDirectoryName(dir) is { } show && known(show) is { Kind: MediaKind.Series } tv)
            return (new(p.IsEpisode && p.Title.Length > 0 ? p.Title : tv.Title, p.Year ?? tv.Year, season, p.Episode, LastEpisode: p.LastEpisode), tv);
        if (known(dir) is { Kind: MediaKind.Movie } film)
            return (p.IsEpisode || p.Title.Length == 0 ? new(film.Title, film.Year, null, null) : p with { TitleGuessed = false }, film);
        return (p, null);
    }

    /// 2 for "...\Season 02", the way Target names season folders.
    private static int? SeasonOf(string dir) =>
        Path.GetFileName(dir) is { } name && name.StartsWith("Season ", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(name["Season ".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    // ---------- duplicates ----------

    /// Videos already in the library that are the same film or the same episode as this file. Shown before Apply so the user
    /// can keep the better copy. A film is also looked for where it would be with "Koleksiyon klasörleri" switched the other
    /// way: the library may have been sorted before that setting changed.
    public static List<string> Existing(MediaItem it, string library)
    {
        string[] places = it.Kind == MediaKind.Series ? [it.TargetPath]
            : [it.TargetPath, Organizer.Target(it, library, collections: true), Organizer.Target(it, library)];
        return places.Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(p => Existing(Path.GetDirectoryName(p)!, it.Parsed, it.Meta))
            .Where(f => !string.Equals(f, it.SourcePath, StringComparison.OrdinalIgnoreCase) && !NameParser.OtherPart(f, it.SourcePath)).ToList();
    }

    /// The films in dir, or its files with one of wanted's episodes. With meta, "97. Bölüm" is the same as "S03E14".
    internal static List<string> Existing(string dir, ParsedName wanted, Meta? meta = null)
    {
        IEnumerable<int> Numbers(ParsedName p) => p.Episodes.Select(e => meta?.InSeason(p.Season!.Value, e) ?? e);
        if (!Directory.Exists(dir) || (wanted.IsEpisode && wanted.Episode is null)) return [];
        return Directory.EnumerateFiles(dir).Where(Organizer.IsVideo)
            .Where(f => !wanted.IsEpisode || NameParser.Parse(f) is var p   // with its folder: "Season 02\4. Bölüm.mp4"
                        && p.Season == wanted.Season && Numbers(p).Intersect(Numbers(wanted)).Any())
            .ToList();
    }

    // ---------- Kütüphane.html ----------

    /// One page at the library's root listing every title with its poster: search, filters, sorting, and a
    /// "watched" mark kept in the browser. Data is embedded, images are the folders' own files: works offline,
    /// from a NAS or a burned disc. Returns the page's path, or null when there is nothing to list.
    public static string? WritePage(string library)
    {
        var titles = TitleFolders(library).Select(d => Entry(library, d)).OfType<Dictionary<string, object?>>().ToList();
        var page = Path.Combine(library, PageName);
        if (titles.Count == 0)
        {
            if (File.Exists(page)) File.Delete(page);   // after Geri al emptied the library
            return null;
        }
        File.WriteAllText(page, Html(titles), new UTF8Encoding(true));
        return page;
    }

    /// Null for a folder without a video: its film was deleted, or moved out by hand.
    private static Dictionary<string, object?>? Entry(string library, string dir)
    {
        var d = Sidecar.Read(dir) ?? Legacy(dir);
        if (d is null) return null;
        var videos = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(Organizer.IsVideo).Select(f => new FileInfo(f)).ToList();
        if (videos.Count == 0) return null;
        var seasons = Directory.EnumerateDirectories(dir, "Season *").Count();
        var rel = Path.GetRelativePath(library, dir);
        string? Url(string file) => File.Exists(Path.Combine(dir, file)) ? UrlOf(Path.Combine(rel, file)) : null;
        return new()
        {
            ["id"] = rel.Replace('\\', '/'),
            ["kind"] = d.Kind,
            ["title"] = d.Title.Length > 0 ? d.Title : Path.GetFileName(dir),
            ["original"] = d.OriginalTitle != d.Title ? d.OriginalTitle : "",
            ["year"] = d.Year,
            ["genres"] = d.Genres,
            ["runtime"] = d.Runtime,
            ["ratings"] = d.Ratings,
            ["score"] = Score(d.Ratings),
            ["overview"] = d.Overview,
            ["people"] = (d.Directors ?? []).Concat(d.Cast ?? []).Distinct().ToList(),   // only searched
            ["badges"] = d.Badges,
            ["collection"] = d.Collection ?? (Path.GetDirectoryName(rel) is { Length: > 0 } parent ? Path.GetFileName(parent) : null),
            ["added"] = d.Added.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["size"] = videos.Sum(v => v.Length),
            ["sizeText"] = Organizer.FormatSize(videos.Sum(v => v.Length)),
            ["files"] = videos.Count,
            ["seasons"] = seasons,
            ["poster"] = Url("folder.jpg"),
            ["info"] = Url("Bilgi.html"),
        };
    }

    /// Folders from before sidecars: the name and year from the folder, the rest unknown.
    private static SidecarData? Legacy(string dir)
    {
        if (Organizer.InfoFile(dir) is null) return null;
        var p = NameParser.ParseName(Path.GetFileName(dir));
        return new SidecarData
        {
            Kind = Directory.EnumerateDirectories(dir, "Season *").Any() ? "tv" : "movie",
            Title = p.Title, Year = p.Year, Added = Directory.GetCreationTime(dir),
        };
    }

    /// A 0-10 score for sorting: IMDb's if there is one, else TMDb's, else Rotten Tomatoes / Metacritic scaled.
    internal static double? Score(IEnumerable<string> ratings)
    {
        double? best = null;
        foreach (var r in ratings)
        {
            var m = Regex.Match(r, @"([\d.,]+)\s*(/\s*(100|10)|%)");   // 100 first: "10" would match the start of "74/100"
            if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
            var score = m.Groups[3].Value == "10" ? v : v / 10;
            if (r.StartsWith("IMDb")) return Math.Round(score, 1, MidpointRounding.AwayFromZero);
            best ??= Math.Round(score, 1, MidpointRounding.AwayFromZero);
        }
        return best;
    }

    /// "Yeşil Yol (1999)/folder.jpg" -> "Ye%C5%9Fil%20Yol%20(1999)/folder.jpg": safe in src and href, on file:// too.
    private static string UrlOf(string rel) => string.Join("/", rel.Split('\\', '/').Select(Uri.EscapeDataString));

    private static string Html(List<Dictionary<string, object?>> titles)
    {
        // The default encoders always escape < > & ' so nothing in a title can close the script tag.
        var data = JsonSerializer.Serialize(titles, new JsonSerializerOptions { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) });
        return """
            <!DOCTYPE html>
            <html lang="tr"><head>
            <meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Arşivim</title>
            <style>
              :root { --bg: #0e0e11; --card: #17171c; --card2: #1f1f26; --fg: #f2f2f2; --dim: #a1a1ab; --line: rgba(255,255,255,.12); --accent: #f2ae45; --ok: #4fd18b; }
              * { box-sizing: border-box; }
              body { margin: 0; background: var(--bg); color: var(--fg); font: 15px/1.5 "Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif; }
              header { position: sticky; top: 0; z-index: 5; background: rgba(14,14,17,.92); backdrop-filter: blur(14px); border-bottom: 1px solid var(--line); padding: 18px 4vw 14px; }
              .top { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 18px; margin-bottom: 14px; }
              h1 { margin: 0; font-size: 26px; font-weight: 600; letter-spacing: -.01em; }
              .stats { color: var(--dim); }
              .bar { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
              input[type=search], select { background: var(--card); color: var(--fg); border: 1px solid var(--line); border-radius: 8px; padding: 8px 12px; font: inherit; }
              input[type=search] { flex: 1 1 260px; min-width: 200px; }
              input[type=search]:focus, select:focus { outline: 2px solid var(--accent); outline-offset: -1px; }
              .seg { display: inline-flex; border: 1px solid var(--line); border-radius: 8px; overflow: hidden; }
              .seg button { background: var(--card); color: var(--dim); border: 0; padding: 8px 14px; font: inherit; cursor: pointer; }
              .seg button + button { border-left: 1px solid var(--line); }
              .seg button[aria-pressed=true] { background: var(--card2); color: var(--fg); box-shadow: inset 0 -2px var(--accent); }
              label.chk { display: inline-flex; gap: 6px; align-items: center; color: var(--dim); cursor: pointer; user-select: none; }
              main { padding: 22px 4vw 60px; }
              .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(168px, 1fr)); gap: 26px 20px; }
              .card { position: relative; display: block; color: inherit; text-decoration: none; }
              .poster { position: relative; aspect-ratio: 2 / 3; border-radius: 10px; overflow: hidden; background: var(--card); box-shadow: 0 10px 28px rgba(0,0,0,.45); transition: transform .25s ease, box-shadow .25s ease; }
              .poster img { width: 100%; height: 100%; object-fit: cover; display: block; }
              .poster .none { position: absolute; inset: 0; display: grid; place-items: center; padding: 16px; text-align: center; color: var(--dim); font-weight: 600; }
              .over { position: absolute; inset: 0; padding: 14px; display: flex; flex-direction: column; justify-content: flex-end; gap: 8px;
                      background: linear-gradient(0deg, rgba(0,0,0,.92) 0%, rgba(0,0,0,.65) 55%, rgba(0,0,0,0) 100%); opacity: 0; transition: opacity .2s ease; font-size: 13px; }
              .over p { margin: 0; display: -webkit-box; -webkit-line-clamp: 7; -webkit-box-orient: vertical; overflow: hidden; }
              .card:hover .poster, .card:focus-visible .poster { transform: translateY(-4px); box-shadow: 0 18px 36px rgba(0,0,0,.6); }
              .card:hover .over, .card:focus-visible .over { opacity: 1; }
              .card:focus-visible { outline: none; }
              .card:focus-visible .poster { outline: 2px solid var(--accent); outline-offset: 3px; }
              .score { position: absolute; top: 8px; left: 8px; background: rgba(0,0,0,.72); border-radius: 6px; padding: 1px 7px; font-size: 12px; font-weight: 600; color: var(--accent); }
              .watch { position: absolute; top: 6px; right: 6px; width: 30px; height: 30px; border-radius: 50%; border: 0; cursor: pointer;
                       background: rgba(0,0,0,.66); color: #fff; font-size: 15px; line-height: 30px; opacity: 0; transition: opacity .2s; }
              .card:hover .watch, .watch:focus-visible, .watch.on { opacity: 1; }
              .watch:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
              .watch.on { background: var(--ok); color: #06140c; }
              .card.seen .poster img { filter: saturate(.35) brightness(.75); }
              .t { margin: 10px 2px 0; font-weight: 600; line-height: 1.3; display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
              .s { margin: 2px 2px 0; color: var(--dim); font-size: 13px; }
              .badges { display: flex; flex-wrap: wrap; gap: 4px; }
              .badges span { border: 1px solid rgba(255,255,255,.5); border-radius: 4px; padding: 0 5px; font-size: 11px; font-weight: 600; letter-spacing: .03em; }
              .empty { color: var(--dim); text-align: center; padding: 80px 0; }
              footer { color: var(--dim); font-size: 12px; padding: 0 4vw 28px; }
              @media (max-width: 600px) { header { position: static; } .grid { grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); gap: 20px 14px; } }
              @media (prefers-reduced-motion: reduce) { .poster, .over, .watch { transition: none; } }
            </style></head><body>
            <header>
              <div class="top"><h1>Arşivim</h1><span class="stats" id="stats"></span></div>
              <div class="bar">
                <input type="search" id="q" placeholder="Ad, oyuncu, yönetmen ara…  ( / )" autocomplete="off">
                <div class="seg" id="kind" role="group" aria-label="Tür">
                  <button data-v="" aria-pressed="true">Tümü</button><button data-v="movie" aria-pressed="false">Film</button><button data-v="tv" aria-pressed="false">Dizi</button>
                </div>
                <select id="genre" aria-label="Tür"><option value="">Bütün türler</option></select>
                <select id="coll" aria-label="Koleksiyon" hidden><option value="">Bütün koleksiyonlar</option></select>
                <select id="sort" aria-label="Sıralama">
                  <option value="added">Son eklenen</option><option value="title">Ada göre</option><option value="year">Yeniden eskiye</option>
                  <option value="score">Puana göre</option><option value="size">Boyuta göre</option>
                </select>
                <label class="chk"><input type="checkbox" id="unseen"> İzlenmeyenler</label>
              </div>
            </header>
            <main><div class="grid" id="grid"></div><p class="empty" id="empty" hidden>Aramaya uyan bir şey yok.</p></main>
            <footer>Arşivci ile düzenlendi · bilgiler TMDb, OMDb ve Fanart.tv'den · “İzlendi” işaretleri bu tarayıcıda saklanır</footer>
            <script id="data" type="application/json">
            """ + data + """
            </script>
            <script>
            (function () {
              var all = JSON.parse(document.getElementById("data").textContent);
              var KEY = "arsivci-izlendi", seen = {};
              try { seen = JSON.parse(localStorage.getItem(KEY) || "{}"); } catch (e) {}
              function save() { try { localStorage.setItem(KEY, JSON.stringify(seen)); } catch (e) {} }
              var $ = function (id) { return document.getElementById(id); };
              var state = { q: "", kind: "", genre: "", coll: "", sort: "added", unseen: false };
              var collator = new Intl.Collator("tr", { sensitivity: "base", numeric: true });
              function norm(s) { return (s || "").toLocaleLowerCase("tr").normalize("NFD").replace(/[̀-ͯ]/g, "").replace(/ı/g, "i"); }
              all.forEach(function (t) { t.hay = norm([t.title, t.original, t.year, (t.people || []).join(" "), (t.genres || []).join(" "), t.overview, t.collection].join(" ")); });

              var genres = {}, colls = {};
              all.forEach(function (t) { (t.genres || []).forEach(function (g) { genres[g] = 1; }); if (t.collection) colls[t.collection] = 1; });
              Object.keys(genres).sort(collator.compare).forEach(function (g) { $("genre").add(new Option(g, g)); });
              Object.keys(colls).sort(collator.compare).forEach(function (c) { $("coll").add(new Option(c, c)); });
              if (Object.keys(colls).length) $("coll").hidden = false;

              var movies = all.filter(function (t) { return t.kind === "movie"; }).length;
              var bytes = all.reduce(function (s, t) { return s + t.size; }, 0);
              function num(v, d) { return v.toLocaleString("tr-TR", { minimumFractionDigits: d, maximumFractionDigits: d }); }
              $("stats").textContent = movies + " film · " + (all.length - movies) + " dizi · " + (bytes >= 1099511627776 ? num(bytes / 1099511627776, 2) + " TB" : num(bytes / 1073741824, 1) + " GB");

              function el(tag, cls, text) { var e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
              function card(t) {
                var a = el("a", "card" + (seen[t.id] ? " seen" : ""));
                if (t.info) a.href = t.info;
                var p = el("div", "poster");
                if (t.poster) { var img = el("img"); img.loading = "lazy"; img.alt = ""; img.src = t.poster; p.appendChild(img); }
                else p.appendChild(el("div", "none", t.title));
                if (t.score != null) p.appendChild(el("span", "score", "★ " + num(t.score, 1)));
                var over = el("div", "over");
                if (t.badges && t.badges.length) { var b = el("div", "badges"); t.badges.forEach(function (x) { b.appendChild(el("span", null, x)); }); over.appendChild(b); }
                if (t.overview) over.appendChild(el("p", null, t.overview));
                p.appendChild(over);
                var w = el("button", "watch" + (seen[t.id] ? " on" : ""), "✓");
                w.title = seen[t.id] ? "İzlendi işaretini kaldır" : "İzlendi olarak işaretle";
                w.onclick = function (e) {
                  e.preventDefault(); e.stopPropagation();
                  if (seen[t.id]) delete seen[t.id]; else seen[t.id] = 1;
                  save(); render();
                };
                p.appendChild(w);
                a.appendChild(p);
                a.appendChild(el("div", "t", t.title));
                var sub = [t.year, t.kind === "tv" ? (t.seasons ? t.seasons + " sezon" : "Dizi") + (t.files ? " · " + t.files + " bölüm" : "") : (t.runtime ? t.runtime + " dk" : null), t.sizeText];
                a.appendChild(el("div", "s", sub.filter(Boolean).join(" · ")));
                return a;
              }
              var sorts = {
                added: function (a, b) { return a.added < b.added ? 1 : a.added > b.added ? -1 : collator.compare(a.title, b.title); },
                title: function (a, b) { return collator.compare(a.title, b.title); },
                year: function (a, b) { return (b.year || 0) - (a.year || 0) || collator.compare(a.title, b.title); },
                score: function (a, b) { return (b.score || 0) - (a.score || 0) || collator.compare(a.title, b.title); },
                size: function (a, b) { return b.size - a.size; }
              };
              function render() {
                var words = norm(state.q).split(/\s+/).filter(Boolean);
                var list = all.filter(function (t) {
                  return (!state.kind || t.kind === state.kind)
                    && (!state.genre || (t.genres || []).indexOf(state.genre) >= 0)
                    && (!state.coll || t.collection === state.coll)
                    && (!state.unseen || !seen[t.id])
                    && words.every(function (w) { return t.hay.indexOf(w) >= 0; });
                }).sort(sorts[state.sort]);
                var g = $("grid"); g.textContent = "";
                list.forEach(function (t) { g.appendChild(card(t)); });
                $("empty").hidden = list.length > 0;
              }
              $("q").oninput = function () { state.q = this.value; render(); };
              $("genre").onchange = function () { state.genre = this.value; render(); };
              $("coll").onchange = function () { state.coll = this.value; render(); };
              $("sort").onchange = function () { state.sort = this.value; render(); };
              $("unseen").onchange = function () { state.unseen = this.checked; render(); };
              Array.prototype.forEach.call($("kind").children, function (b) {
                b.onclick = function () {
                  state.kind = b.getAttribute("data-v");
                  Array.prototype.forEach.call($("kind").children, function (x) { x.setAttribute("aria-pressed", x === b); });
                  render();
                };
              });
              document.addEventListener("keydown", function (e) {
                if (e.key === "/" && document.activeElement !== $("q")) { e.preventDefault(); $("q").focus(); }
              });
              render();
            })();
            </script>
            </body></html>
            """;
    }
}
