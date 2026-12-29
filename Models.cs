using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArchiveArchiver;

public enum MediaKind { Movie, Series }

/// One search hit from TMDb or OMDb; enough to show in a picker and to fetch full details later. Votes: TMDb only.
public record Candidate(
    MediaKind Kind, string Title, string OriginalTitle, int? Year,
    int? TmdbId, string? ImdbId, double Popularity, string? PosterThumb, string Overview, int? Votes = null)
{
    public string Display => Year is null ? Title : $"{Title} ({Year})";
}

/// Everything collected from all APIs for one movie or show.
public class Meta
{
    public MediaKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string OriginalTitle { get; set; } = "";
    public string EnglishTitle { get; set; } = "";
    public int? Year { get; set; }
    public string Overview { get; set; } = "";
    public string Tagline { get; set; } = "";
    public List<string> Genres { get; set; } = [];
    public int? Runtime { get; set; }
    public List<string> Directors { get; set; } = [];
    public List<string> Cast { get; set; } = [];
    public List<string> Ratings { get; set; } = [];
    public string Awards { get; set; } = "";
    public int? TmdbId { get; set; }
    public string? ImdbId { get; set; }
    public int? TvdbId { get; set; }
    // Ordered best-first; the downloader takes the first one that works.
    public List<string> Posters { get; set; } = [];
    public List<string> Backdrops { get; set; } = [];
    public List<string> Logos { get; set; } = [];
    public List<string> Discs { get; set; } = [];
    public Dictionary<int, List<string>> SeasonPosters { get; set; } = [];
    /// How many episodes each season has (0: specials). TMDb only.
    public Dictionary<int, int> SeasonEpisodes { get; set; } = [];
    // TMDb collection the film belongs to ("Yüzüklerin Efendisi Serisi"); used when collection folders are on.
    public int? CollectionId { get; set; }
    public string? CollectionName { get; set; }
    public List<string> CollectionPosters { get; set; } = [];
    public List<string> CollectionBackdrops { get; set; } = [];

    public string Display => Year is null ? Title : $"{Title} ({Year})";
    public string RatingsText => string.Join("  ·  ", Ratings);
    public string GenresText => string.Join(", ", Genres) + (Runtime is > 0 ? $"  ·  {Runtime} dk" : "");

    /// Where an episode belongs whose file doesn't name the season, counted through the seasons: "97. Bölüm" of a show with 55
    /// episodes in its first is in the second. One just past the end is so new that TMDb doesn't have it yet: the last season.
    /// "203" of a show that has far fewer is season 2, episode 3. Null when nobody knows how many there are.
    public (int Season, int Episode)? Locate(int said)
    {
        var seasons = SeasonEpisodes.Where(s => s is { Key: > 0, Value: > 0 }).OrderBy(s => s.Key).ToList();
        if (seasons.Count == 0) return null;
        var left = said;
        foreach (var (season, count) in seasons)
        {
            if (left <= count) return (season, left);
            left -= count;
        }
        if (left > 5 && said is > 100 and < 1000 && said % 100 > 0 && said % 100 <= SeasonEpisodes.GetValueOrDefault(said / 100)) return (said / 100, said % 100);
        return (seasons[^1].Key, left + seasons[^1].Value);
    }

    /// The episode's number within its season, for a file that counts on through the seasons ("Season 02\97. Bölüm.mp4").
    public int InSeason(int season, int said) =>
        !SeasonEpisodes.TryGetValue(season, out var count) || said <= count ? said
        : Locate(said) is var (s, e) && s == season ? e
        : said / 100 == season && said % 100 > 0 && said % 100 <= count ? said % 100   // "Lost 103.mkv"
        : said;

    /// The images a folder icon is drawn from, best first, in the order Decorate looks for them.
    public List<string> Art(int? season) =>
        season is int n && SeasonPosters.GetValueOrDefault(n) is { Count: > 0 } posters ? posters : season is null && Backdrops.Count > 0 ? Backdrops : Posters;

    /// The images picked with the detail pane's arrows, by season (-1: the title's own folder).
    public Dictionary<int, string> Picked { get; } = [];

    /// The same title fetched again: what was picked for its icons stays picked.
    public void KeepPicked(Meta old)
    {
        foreach (var (season, url) in old.Picked)
        {
            var art = Art(season < 0 ? null : season);
            art.Remove(url);
            art.Insert(0, url);
            Picked[season] = url;
        }
    }
}

public class MediaItem : INotifyPropertyChanged
{
    public required string SourcePath { get; init; }
    /// What the file name says; the detail pane's "Film mi, dizi mi?" replaces it when the name was misread.
    public required ParsedName Parsed { get; set { Set(ref field, value); OnPropertyChanged(nameof(KindText)); OnPropertyChanged(nameof(Title)); } }
    /// What the folder it sits in already says it is, when Arşivci made that folder: Eşleştir takes it without a search.
    public Candidate? Known { get; set; }
    public long Size { get; init; }
    /// The subtitle files that go along, found by Uygula before the first file moves.
    public List<string>? Subtitles { get; set; }

    public string FileName => Path.GetFileName(SourcePath);
    public string SizeText => Organizer.FormatSize(Size);
    public MediaKind Kind => Parsed.IsEpisode ? MediaKind.Series : MediaKind.Movie;
    public string KindText => !Parsed.IsEpisode ? "Film" : $"Dizi · S{Parsed.Season:00}" + (Episode is int e ? $"E{e:00}" : "") + (Parsed.LastEpisode is int l ? $"-E{l - Parsed.Episode + Episode:00}" : "");
    /// Its number within the season: 14 for "97. Bölüm" in the third. Parsed keeps the file's own.
    public int? Episode => Parsed is { Season: int season, Episode: int said } ? Meta?.InSeason(season, said) ?? said : null;
    // Episodes of the same show share one match. The year tells namesakes apart (Battlestar Galactica 1978 and 2003).
    public string GroupKey => Kind == MediaKind.Movie ? "movie:" + SourcePath
        : Known is { } k ? $"tv#{k.TmdbId}/{k.ImdbId}" : $"tv:{Parsed.Title.ToLowerInvariant()}|{Parsed.Year}";

    public List<Candidate> Candidates { get; set => Set(ref field, value); } = [];
    public Meta? Meta { get; set { Set(ref field, value); OnPropertyChanged(nameof(MatchText)); OnPropertyChanged(nameof(KindText)); OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(PosterThumb)); OnPropertyChanged(nameof(PosterLarge)); } }
    public string? PosterLarge => Meta?.Posters.FirstOrDefault();
    /// Meta's image lists were reordered in place; the poster bindings don't notice that on their own.
    public void PostersChanged()
    {
        OnPropertyChanged(nameof(PosterLarge));
        OnPropertyChanged(nameof(PosterThumb));
    }
    // Small versions for the list: TMDb serves any width, Fanart.tv has /preview/.
    public string? PosterThumb => PosterLarge?.Replace("/t/p/w780/", "/t/p/w185/").Replace("/fanart/", "/preview/");
    public string MatchText => Meta?.Display ?? "—";
    // Preview of the folder.ico Apply will create; set after matching.
    public IconPreview? Icon { get; set { Set(ref field, value); OnPropertyChanged(nameof(FolderIcon)); } }
    public ImageSource? FolderIcon => Icon?.Image;
    // Tile caption: the match once there is one, the parsed name before that.
    public string Title => Meta?.Display ?? Parsed.Title;
    public string TargetPath { get; set => Set(ref field, value); } = "";
    public string Status { get; set { Set(ref field, value); OnPropertyChanged(nameof(Tone)); } } = "Bekliyor";
    /// The match needs no "Kontrol et"; kept so the status can be worked out again when only the target folder changes.
    public bool Sure { get; set; }
    public string Tone => ToneOf(Status);
    public bool Include { get; set => Set(ref field, value); } = true;
    /// Something to look at besides the match: "Kütüphanede zaten var: Film.2160p.mkv (4K · HDR10 · 52,30 GB)".
    public string? Note { get; set { Set(ref field, value); OnPropertyChanged(nameof(HasNote)); } }
    public bool HasNote => Note is not null;
    /// The part of Note about copies already in the library; found once after matching (it reads those files).
    public string? LibraryCopy { get; set; }

    /// Colors the status dot on tiles, in the table and in the log: "ok", "warn", "error", "busy" or "" (grey).
    /// Gets item statuses ("Eşleşti", "Hata: …", "Aranıyor…") and the window's log messages ("Bitti, 2 hata var…").
    public static string ToneOf(string status) => status switch
    {
        "Eşleşti" or "Zaten düzenli" or "Taşındı" => "ok",
        _ when status.StartsWith("Hata") || status.Contains(" hata var") => "error",
        // fixable by the user: no match, stale library path, a step skipped, an optional API left out
        _ when status.Contains("bulunamadı", StringComparison.OrdinalIgnoreCase) || status.Contains('⚠') || status == "Kontrol et"
            || status.StartsWith("Kütüphane") || status.StartsWith("Önce") || status.StartsWith("Sonuç yok") => "warn",
        _ when status.EndsWith('…') || status.StartsWith("Taşınıyor") => "busy",   // "Aranıyor…", "Taşınıyor… %42"
        _ when status.StartsWith("İptal") => "warn",
        _ when status.StartsWith("Bitti") || status.StartsWith("Eşleştirme bitti") || status.Contains("eşleştirildi") => "ok",
        _ => "",
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new(n));
    private void Set<T>(ref T f, T v, [CallerMemberName] string? n = null)
    {
        if (EqualityComparer<T>.Default.Equals(f, v)) return;
        f = v;
        OnPropertyChanged(n);
    }
}

/// The folder icon a tile shows. Drawn, it takes 256 KB, and a big library has thousands of them: it is kept as a file among the
/// cached images and is in memory only while a tile on the screen shows it (or for good, when the disk won't take it).
public sealed class IconPreview
{
    private readonly string? file;
    private readonly BitmapSource? kept;
    private readonly WeakReference<BitmapSource> shown;

    public IconPreview(BitmapSource drawn)
    {
        shown = new(drawn);
        file = MetadataService.Store(Organizer.Png(drawn));
        if (file is null) kept = drawn;
    }

    public BitmapSource? Image
    {
        get
        {
            if (kept is not null) return kept;
            if (shown.TryGetTarget(out var image)) return image;
            try { image = Organizer.Load(File.ReadAllBytes(file!), 256); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException) { return null; }   // %TEMP% was emptied: the tile shows the poster
            shown.SetTarget(image);
            return image;
        }
    }
}

public record LogEntry(string Time, string Text, string Tone);

public class Settings
{
    public string TmdbKey { get; set; } = "";
    public string OmdbKey { get; set; } = "";
    public string FanartKey { get; set; } = "";
    public string OpenSubtitlesKey { get; set; } = "";
    public string Language { get; set; } = "tr-TR";
    public string SourcePath { get; set; } = "";
    public string LibraryPath { get; set; } = "";

    /// Across drives, also compare SHA-256 of copy and source before the source is deleted (reads the copy once more).
    public bool VerifyHash { get; set; }
    /// Films of a TMDb collection go into a shared folder: "Yüzüklerin Efendisi Serisi\The Lord of the Rings (2001)".
    public bool GroupCollections { get; set; }
    /// Kütüphane.html at the library's root, rewritten after Uygula, Geri al and İkonları yenile.
    public bool LibraryPage { get; set; } = true;
    /// On Uygula, fetch a subtitle from OpenSubtitles for videos that have none in SubtitleLanguages.
    public bool DownloadSubtitles { get; set; }
    /// ISO 639-1 codes in order of preference, comma separated: "tr,en".
    public string SubtitleLanguages { get; set; } = "tr";
    /// Ask GitHub once a day whether there is a newer release. Only a notice: nothing is downloaded.
    public bool CheckUpdates { get; set; } = true;
    public DateTime UpdateCheckedUtc { get; set; }
    public string LatestVersion { get; set; } = "";

    /// Set by Load when the file was damaged: what the window tells the user about it.
    [JsonIgnore] public string? Notice { get; private set; }

    // --deneme points this at a throwaway copy
    public static string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ArchiveArchiver", "settings.json");

    /// The settings before the last save; Load falls back to them.
    private static string BackupPath => Path.ChangeExtension(FilePath, ".yedek.json");
    private static string DamagedPath => Path.ChangeExtension(FilePath, ".bozuk.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const string Protected = "dpapi:";

    /// API keys are stored encrypted for this Windows user (DPAPI); settings.json from older versions held them as
    /// plain text and is read as before, then encrypted on the next save. A file copied from another user or PC
    /// can't be decrypted: those keys come back empty and Ayarlar asks for them again.
    /// A damaged file (power cut, disk error) is replaced by the previous save; if that is no good either, it is set
    /// aside as settings.bozuk.json rather than overwritten by the next save. Notice says which of the two happened.
    public static Settings Load()
    {
        if (!File.Exists(FilePath) && !File.Exists(BackupPath)) return new();   // first start
        try { return Read(FilePath); }
        catch (Exception) { }   // whatever is wrong with it, the backup is next
        try
        {
            var s = Read(BackupPath);
            s.Notice = "Ayar dosyası okunamadı; ayarlar önceki kayıttan geri yüklendi. Ayarlar'a bir göz at.";
            return s;
        }
        catch (Exception) { }
        try { if (File.Exists(FilePath)) File.Copy(FilePath, DamagedPath, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new() { Notice = "Ayar dosyası bozulmuş ve yedeği de okunamadı; API anahtarlarını yeniden girmen gerekiyor." };
    }

    private static Settings Read(string path)
    {
        var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? throw new JsonException("boş ayar dosyası");
        s.TmdbKey = Unprotect(s.TmdbKey);
        s.OmdbKey = Unprotect(s.OmdbKey);
        s.FanartKey = Unprotect(s.FanartKey);
        s.OpenSubtitlesKey = Unprotect(s.OpenSubtitlesKey);
        return s;
    }

    /// Written next to the old file and swapped in, so a crash or power cut leaves the old settings or the new ones,
    /// never half a file. The old file becomes the backup.
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var onDisk = (Settings)MemberwiseClone();
        onDisk.TmdbKey = Protect(TmdbKey);
        onDisk.OmdbKey = Protect(OmdbKey);
        onDisk.FanartKey = Protect(FanartKey);
        onDisk.OpenSubtitlesKey = Protect(OpenSubtitlesKey);
        var tmp = FilePath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(fs, onDisk, Json);
            fs.Flush(true);   // on the disk before it takes the old file's place
        }
        if (File.Exists(FilePath)) File.Replace(tmp, FilePath, BackupPath, ignoreMetadataErrors: true);
        else File.Move(tmp, FilePath);
    }

    private static readonly byte[] Entropy = "ArchiveArchiver.Settings"u8.ToArray();

    internal static string Protect(string key) => key.Length == 0 ? "" :
        Protected + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser));

    internal static string Unprotect(string stored)
    {
        if (!stored.StartsWith(Protected)) return stored;   // plain text from an older version
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored[Protected.Length..]), Entropy, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; }
    }
}
