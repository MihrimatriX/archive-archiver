using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Navigation;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;
using MessageBoxResult = Wpf.Ui.Controls.MessageBoxResult;

namespace ArchiveArchiver;

public partial class MainWindow : FluentWindow
{
    private const string Waiting = "Bekliyor", Matched = "Eşleşti", Unsure = "Kontrol et", Organized = "Zaten düzenli",
                         Moved = "Taşındı", NotFound = "Bulunamadı", Cancelled = "İptal edildi";

    private readonly Settings settings = Settings.Load();
    private readonly ObservableCollection<MediaItem> items = [];
    private readonly ObservableCollection<LogEntry> log = [];
    private readonly ICollectionView view;
    private bool busy;
    private bool writing;          // busy with files on disk: closing the window asks first
    private bool closeWhenDone;    // the answer was yes: close as soon as the running work has wound down
    private bool askingToClose, sessionEnding;
    private CancellationTokenSource? cts;
    private string chip = "";   // the filter chip's Tag: "", "unsure", "duplicate", "notfound", "error", "excluded", "moved"

    public MainWindow()
    {
        InitializeComponent();
        SystemThemeWatcher.Watch(this);
        // Both views share the default view of items: one filter, one sort, one selection.
        List.ItemsSource = Tiles.ItemsSource = items;
        view = CollectionViewSource.GetDefaultView(items);
        view.Filter = o => o is MediaItem it && Shows(it);
        items.CollectionChanged += (_, e) =>
        {
            foreach (MediaItem it in e.NewItems ?? Array.Empty<MediaItem>()) it.PropertyChanged += Item_PropertyChanged;
            ScheduleUi();
        };
        LogList.ItemsSource = log;
        SourceBox.Text = settings.SourcePath;
        LibraryBox.Text = settings.LibraryPath;
        SizeChanged += (_, _) => Responsive();
        Application.Current.SessionEnding += (_, _) => sessionEnding = true;   // Windows is shutting down: no questions
        Loaded += async (_, _) =>
        {
            Responsive();
            UpdateUi();
            if (settings.TmdbKey == "" && settings.OmdbKey == "") OpenSettings();
            if (settings.Notice is { } notice) Say("⚠ " + notice);
            await CheckForUpdate(asked: false);
        };
    }

    // ---------- 1. scan ----------

    private async void Scan_Click(object sender, RoutedEventArgs e) => await Scan();

    private async void PickAndScan_Click(object sender, RoutedEventArgs e)
    {
        if (Browse(SourceBox)) await Scan();
    }

    private async Task Scan()
    {
        var src = SourceBox.Text.Trim();
        if (!Directory.Exists(src)) { Say("Kaynak klasör bulunamadı. Bir klasör seç ya da pencereye sürükle."); SourceBox.Focus(); return; }
        SavePaths();

        await Run("Taranıyor…", async _ =>
        {
            var (found, discs, images) = await Task.Run(() =>
            {
                var videos = Directory
                    .EnumerateFiles(src, "*", new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,   // $RECYCLE.BIN etc.
                    })
                    .Where(Organizer.IsVideo)
                    .Select(f => (File: new FileInfo(f), Disc: Organizer.DiscFolder(f), Other: Organizer.IsOtherImage(f)))
                    .ToList();
                var folders = new Dictionary<string, Candidate?>(StringComparer.OrdinalIgnoreCase);
                Candidate? Known(string dir) => folders.TryGetValue(dir, out var k) ? k : folders[dir] = Sidecar.Known(dir);
                return (videos.Where(v => v is { Disc: null, Other: false } && !Organizer.IsSample(v.File))
                              .Select(v => v.File)
                              .OrderBy(f => f.FullName)
                              .Select(f =>
                              {
                                  var (parsed, known) = Library.Recognize(f.FullName, Known);
                                  return new MediaItem { SourcePath = f.FullName, Parsed = parsed, Known = known, Size = f.Length };
                              })
                              .ToList(),
                        videos.Select(v => v.Disc).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                        videos.Where(v => v is { Disc: null, Other: true }).Select(v => v.File.Name).ToList());
            });

            items.Clear();
            foreach (var it in found) items.Add(it);
            ChipAll.IsChecked = true;
            FilterBox.Text = "";
            foreach (var d in discs) Log($"⚠ Blu-ray/DVD klasörü olduğu gibi bırakıldı: {d}");
            if (images.Count > 0)
                Log($"⚠ Film diski olmayan {images.Count} .iso dosyası atlandı: {string.Join(", ", images.Take(5))}{(images.Count > 5 ? "…" : "")}");
            Say((found.Count == 0 ? "Hiç video bulunamadı." : $"{found.Count} video bulundu ({Organizer.FormatSize(found.Sum(f => f.Size))}). Sıradaki adım: Eşleştir.")
                + (discs.Count > 0 ? $" {discs.Count} Blu-ray/DVD klasörü atlandı (dosyaları ayrılırsa disk oynamaz)." : ""));
        });
    }

    // ---------- 2. match ----------

    private async void Match_Click(object sender, RoutedEventArgs e) => await Match();

    private async Task Match()
    {
        if (!HasKeys()) return;
        var groups = items.Where(i => i.Status != Moved && i.Meta is null).GroupBy(i => i.GroupKey).ToList();
        if (groups.Count == 0) { Say(items.Count == 0 ? "Önce bir klasör tara." : "Eşleşmemiş dosya kalmadı."); return; }

        var svc = new MetadataService(settings);
        var lib = LibraryRoot();
        await Run("Eşleştiriliyor…", async ct =>
        {
            var done = 0;
            Step(0, groups.Count);
            try
            {
                // ponytail: 8 parallel lookups stays under TMDb's ~40 req/s; a 429 still waits and retries in MetadataService.Get.
                await Parallel.ForEachAsync(groups, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (g, token) =>
                {
                    var group = g.ToList();
                    var first = group[0];
                    await MatchGroup(group, svc, lib);
                    var name = group.Count == 1 ? first.FileName : $"{first.Parsed.Title} ({group.Count} bölüm)";
                    Log($"{name}  →  {first.Meta?.Display ?? first.Status}", first.Status);
                    var n = Interlocked.Increment(ref done);
                    _ = Dispatcher.InvokeAsync(() => Step(n, groups.Count));   // don't hold the worker while the UI is busy
                });
            }
            catch (OperationCanceledException)
            {
                foreach (var it in items.Where(i => i.Status == "Aranıyor…" || (i.Meta is null && i.Status == Waiting))) it.Status = Waiting;
                Say("Eşleştirme durduruldu; kalanlar için yeniden Eşleştir'e bas.");
                await FindCopies();
                return;
            }
            Say("Taranıyor: kütüphanede aynı film ya da bölüm var mı…");
            await FindCopies();
            var unsure = items.Count(i => i.Status == Unsure);
            var copies = items.Count(i => i.HasNote);
            Say("Eşleştirme bitti, henüz hiçbir dosya taşınmadı."
                + (unsure > 0 ? $" {unsure} dosyayı kontrol et (sarı)." : "")
                + (copies > 0 ? $" {copies} dosyanın kopyası var." : "")
                + " Hazır olunca Uygula." + Warnings(svc));
        }, cancellable: true);
        if (List.SelectedItem is MediaItem shown) ShowKind(shown);   // its season may have been worked out just now
    }

    /// Looks a film or a whole show up and takes the best hit; what went wrong ends up in the files' status.
    private async Task MatchGroup(List<MediaItem> group, MetadataService svc, string lib)
    {
        var parsed = group[0].Parsed;
        try
        {
            foreach (var it in group) it.Status = "Aranıyor…";
            // Already in a folder Arşivci made: that says what it is. No search, and a match corrected by hand stays corrected.
            if (group[0].Known is { } known && svc.Knows(known) && await svc.Details(known) is { } record)
            {
                await ApplyMatch(group, [known], record, lib, settings.GroupCollections, _ => true);
                return;
            }
            var (read, candidates) = await svc.Find(group[0].Kind, parsed);
            if (read != parsed)
            {
                // a film that turns out to be an episode ("Band.of.Brothers.Part.01") is a group of its own
                foreach (var it in group) it.Parsed = read.IsEpisode == parsed.IsEpisode ? it.Parsed with { Title = read.Title, Year = read.Year } : read;
                parsed = read;
            }
            if (Matcher.PickBest(candidates, parsed) is not { } best)
            {
                foreach (var it in group) { it.Candidates = candidates; it.Status = NotFound; }
                return;
            }
            var sure = Matcher.Confident(best, parsed, candidates);
            await ApplyMatch(group, candidates, await Details(svc, best), lib, settings.GroupCollections,
                             it => sure && it.Parsed is { SeasonGuessed: false, TitleGuessed: false });
        }
        catch (Exception ex)
        {
            foreach (var it in group) it.Status = "Hata: " + ex.Message;
        }
    }

    private static string Warnings(MetadataService svc) =>
        svc.Warnings.IsEmpty ? "" : "   ⚠ " + string.Join("  ", svc.Warnings.Select(w => $"{w.Key}: {w.Value}, atlandı."));

    private static async Task<Meta> Details(MetadataService svc, Candidate pick) =>
        await svc.Details(pick) ?? throw new InvalidOperationException("TMDb bu kaydı artık vermiyor");

    /// sure: whether a file can go without "Kontrol et", as it does when the user picked the match in the detail pane.
    private static async Task ApplyMatch(List<MediaItem> group, List<Candidate> candidates, Meta meta, string lib, bool collections, Func<MediaItem, bool> sure)
    {
        foreach (var it in group)
        {
            it.Candidates = candidates;
            it.Meta = meta;
            // no season in the name: worked out from how many episodes each has. Still a guess, so it stays yellow
            if (it.Parsed is { SeasonGuessed: true, Episode: int said }) it.Parsed = it.Parsed with { Season = meta.Locate(said)?.Season ?? 1 };
            Place(it, lib, collections, sure(it));
        }
        await DrawIcons(group, meta);
    }

    /// Tiles swap the poster for the folder icon Apply will create: one per movie, one per season folder.
    private static async Task DrawIcons(IEnumerable<MediaItem> group, Meta meta)
    {
        foreach (var folder in group.GroupBy(i => i.Kind == MediaKind.Series ? i.Parsed.Season : null))
        {
            var icon = await Organizer.PreviewIcon(meta, folder.Key);
            foreach (var it in folder) it.Icon = icon;
        }
    }

    /// Where a matched file goes, and whether the user should look at it first.
    private static void Place(MediaItem it, string lib, bool collections, bool sure)
    {
        it.TargetPath = Organizer.Target(it, lib, collections);
        it.Sure = sure;
        it.Status = InPlace(it) ? Organized : sure ? Matched : Unsure;
    }

    /// The library or the collection setting changed after matching: the same matches, other folders. Nothing is looked up again.
    private async Task Retarget()
    {
        var lib = LibraryRoot();
        foreach (var it in items.Where(i => i.Meta is not null && i.Status != Moved))
            if (it.Status is Matched or Unsure or Organized) Place(it, lib, settings.GroupCollections, it.Sure);
            else it.TargetPath = Organizer.Target(it, lib, settings.GroupCollections);   // an error keeps its message
        await FindCopies();
    }

    /// The language changed after matching: the same titles again, in the new one. A title that can't be had keeps its old texts.
    private async Task Translate(CancellationToken ct)
    {
        var svc = new MetadataService(settings);
        var titles = items.Where(i => i.Meta is not null && i.Status != Moved).GroupBy(i => i.Meta!).ToList();
        int done = 0, translated = 0;
        Step(0, titles.Count);
        try
        {
            await Parallel.ForEachAsync(titles, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (g, token) =>
            {
                var old = g.Key;
                try
                {
                    if (await svc.Details(new Candidate(old.Kind, old.Title, old.OriginalTitle, old.Year, old.TmdbId, old.ImdbId, 0, null, "")) is { } meta)
                    {
                        meta.KeepPicked(old);
                        var files = g.ToList();
                        foreach (var it in files) it.Meta = meta;
                        await DrawIcons(files, meta);
                        Interlocked.Increment(ref translated);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    Log($"⚠ {old.Display}: yeni dildeki bilgileri alınamadı ({ex.Message}).");
                }
                var n = Interlocked.Increment(ref done);
                _ = Dispatcher.InvokeAsync(() => Step(n, titles.Count));
            });
        }
        catch (OperationCanceledException) { }
        await Retarget();   // a collection's folder is named in the language
        var left = titles.Count - translated;
        Say($"Ayarlar kaydedildi. {translated} yapımın bilgileri yeni dilde alındı."
            + (left > 0 ? $" ⚠ {left} yapım eski dilde kaldı." : "") + " Kütüphanedeki klasörler için: Kütüphane › İkonları ve sayfaları yenile." + Warnings(svc));
    }

    /// Already where it belongs: Uygula only redoes its folder's icon and pages.
    private static bool InPlace(MediaItem it) => string.Equals(it.TargetPath, it.SourcePath, StringComparison.OrdinalIgnoreCase);

    // ---------- duplicates ----------

    /// Marks files whose title (or episode) is already in the library, or more than once in this batch.
    /// Only a note on the tile and in the detail pane: both copies still move unless the user unticks one.
    private async Task FindCopies()
    {
        var pending = items.Where(i => i.Meta is not null && i.Status != Moved && i.TargetPath.Length > 0).ToList();
        var lib = LibraryRoot();
        // MediaInfo on the existing copies tells the user which one is the better release
        var inLibrary = await Task.Run(() =>
        {
            var batch = pending.Select(p => p.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return pending.ToDictionary(it => it, it =>
            {
                var existing = Library.Existing(it, lib).Where(f => !batch.Contains(f)).ToList();   // in this batch: counted below
                return existing.Count == 0 ? null
                    : "Kütüphanede zaten var: " + string.Join(";  ", existing.Take(2).Select(f => $"{Path.GetFileName(f)} ({SafeDescribe(f)})"));
            });
        });
        foreach (var it in pending) it.LibraryCopy = inLibrary[it];
        UpdateCopyNotes();
    }

    private static string SafeDescribe(string file)
    {
        try { return Organizer.Describe(file); }
        catch (Exception) { return Organizer.FormatSize(new FileInfo(file).Length); }
    }

    private bool copiesStale;

    /// The batch part of the note depends on which files are ticked, so it is recomputed whenever that changes: once for a
    /// whole batch of ticks (see ScheduleUi), as it looks at every file.
    private void UpdateCopyNotes()
    {
        var pending = items.Where(i => i.Meta is not null && i.Status != Moved && i.TargetPath.Length > 0).ToList();
        copiesStale = false;
        // "S01E01-E02" stands under both of its episodes
        var batch = pending.Where(i => i.Include)
            .SelectMany(i => i.Kind == MediaKind.Movie ? [(Item: i, Episode: -1)] : i.Parsed.Episodes.Select(e => (Item: i, Episode: i.Meta!.InSeason(i.Parsed.Season!.Value, e))))
            .GroupBy(x => (Path.GetDirectoryName(x.Item.TargetPath)!.ToLowerInvariant(), x.Episode), x => x.Item)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(i => (Item: i, Others: g.Where(o => o != i && !NameParser.OtherPart(o.FileName, i.FileName)).ToList())))
            .Where(x => x.Others.Count > 0)
            .GroupBy(x => x.Item)
            .ToDictionary(g => g.Key, g => g.SelectMany(x => x.Others).Distinct().ToList());
        foreach (var it in pending)
        {
            var notes = new List<string>();
            if (it.LibraryCopy is { } lib) notes.Add(lib);
            if (batch.TryGetValue(it, out var others))
                notes.Add($"Bu taramada aynı {(it.Kind == MediaKind.Series ? "bölüm" : "film")} için {others.Count + 1} dosya var: "
                          + string.Join(", ", others.Select(o => $"{o.FileName} ({o.SizeText})")));
            it.Note = notes.Count == 0 ? null : string.Join("\n", notes);
        }
    }

    // ---------- manual fix ----------

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Search_Click(sender, e);
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not MediaItem it || !HasKeys()) return;
        var text = SearchBox.Text.Trim();
        if (MetadataService.ReadLink(text) is { } link)
        {
            await TakeLink(it, link);
            return;
        }
        if (text.Contains("://")) { Say("Bu bağlantı bir film ya da dizi sayfası değil. TMDb ya da IMDb'deki sayfasının adresini yapıştır."); return; }
        // "Avatar 2009" -> title + year. The list must hold what the file is: a film's no shows
        var q = NameParser.ParseName(text) with { AsEpisode = null };
        await Run("Aranıyor…", async _ =>
        {
            it.Candidates = (await new MetadataService(settings).Find(it.Kind, q)).Found;
            Say(it.Candidates.Count == 0 ? "Sonuç yok, adı farklı yazmayı dene." : "Doğru olanı listeden seç.");
        });
    }

    private async void Candidate_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (CandidatesList.SelectedItem is not Candidate pick || List.SelectedItem is not MediaItem it || busy) return;
        var group = items.Where(i => i.GroupKey == it.GroupKey && i.Status != Moved).ToList();
        if (it.Meta is { } m && (m.TmdbId, m.ImdbId) == (pick.TmdbId, pick.ImdbId ?? m.ImdbId))
        {
            // the one it has already: the user says the yellow match is right
            var unsure = group.Where(i => i.Status == Unsure).ToList();
            foreach (var i in unsure) Place(i, LibraryRoot(), settings.GroupCollections, sure: true);
            if (unsure.Count > 0) Say($"{unsure.Count} dosyanın eşleşmesi onaylandı: {pick.Display}");
            return;
        }

        await Run("Bilgiler alınıyor…", _ => Take(group, it.Candidates, pick, new MetadataService(settings)));
        if (List.SelectedItem == it) ShowKind(it);
    }

    private async Task Take(List<MediaItem> group, List<Candidate> candidates, Candidate pick, MetadataService svc)
    {
        await ApplyMatch(group, candidates, await Details(svc, pick), LibraryRoot(), settings.GroupCollections, _ => true);
        await FindCopies();
        Say($"{group.Count} dosya '{pick.Display}' ile eşleştirildi.");
    }

    /// A link names one title, so there is nothing to pick from: the file gets it at once, and a show's other episodes too.
    private async Task TakeLink(MediaItem it, MetadataService.Link link)
    {
        if (it.Status == Moved) { Say(AlreadyMoved); return; }
        var group = items.Where(i => i.GroupKey == it.GroupKey && i.Status != Moved).ToList();
        await Run("Bağlantı açılıyor…", async _ =>
        {
            var svc = new MetadataService(settings);
            if (await Open(svc, link, it.Kind) is { } pick) await Take(group, [pick], pick, svc);
        });
        if (List.SelectedItem == it) ShowKind(it);
    }

    /// The title a link leads to, when it is what the file is. Otherwise says what is in the way.
    private async Task<Candidate?> Open(MetadataService svc, MetadataService.Link link, MediaKind kind)
    {
        if (link.TmdbId is not null && settings.TmdbKey == "") Say("TMDb bağlantısını açmak için Ayarlar'da TMDb anahtarı olmalı. IMDb bağlantısını yapıştırabilirsin.");
        else if (await svc.Open(link) is not { } pick) Say("Sonuç yok: bu bağlantıdaki film ya da dizi bulunamadı.");
        else if (pick.Kind == kind) return pick;
        else if (kind == MediaKind.Movie) Say($"⚠ {pick.Display} bir dizi. Bağlantı kutudayken Dizi'yi seç, sezon ve bölümü yazıp Düzelt'e bas.");
        else Say($"⚠ {pick.Display} bir film. Bağlantı kutudayken Film'i seçip Düzelt'e bas.");
        return null;
    }

    private const string AlreadyMoved = "Bu dosya taşındı. Değiştirmek için önce Kütüphane › Son Uygula'yı geri al.";

    // ---------- film or series ----------

    /// Fills "Film mi, dizi mi?" from what the file name was read as.
    private void ShowKind(MediaItem it)
    {
        KindSeries.IsChecked = it.Kind == MediaKind.Series;
        KindFilm.IsChecked = it.Kind == MediaKind.Movie;
        SeasonBox.Text = (it.Parsed.Season ?? 1).ToString(CultureInfo.InvariantCulture);
        EpisodeBox.Text = it.Episode?.ToString(CultureInfo.InvariantCulture) ?? "";
        KindHint.Text = it.Parsed.SeasonGuessed
            ? (it.Parsed.Episode is not null && it.Meta?.SeasonEpisodes.Count > 0
                  ? $"Dosya adında sezon yazmıyor; TMDb'deki bölüm sayılarına göre {it.Parsed.Season}. sezonun {it.Episode}. bölümü sayıldı." : "Dosya adında sezon yazmıyor, 1. sezon varsayıldı.")
              + " Yanlışsa doğrusunu yazıp Düzelt'e bas; dizinin aynı sezona konan, sezonu yazmayan öteki bölümlerine de uygulanır."
            : it.Parsed is { IsEpisode: true, TitleGuessed: true } ? "Dosyanın adı ya da klasörü, bunun bir dizi bölümü olduğunu düşündürdü. Değilse Film'i seçip Düzelt'e bas."
            : it.Parsed.TitleGuessed ? "Dosyanın adı filmi söylemiyor, o yüzden klasörün adıyla arandı. Yanlışsa doğru adı aşağıdan ara."
            : it.Parsed is { IsEpisode: true, Episode: null } ? "Dizi ve sezon klasörden alındı; dosya adında bölüm numarası yok. İstersen yazıp Düzelt'e bas."
            : "Bölüm film sanıldıysa ya da numarası yanlışsa burada düzelt; dosya yeniden eşleştirilir.";
    }

    /// The name was misread: the user says whether it is a film or an episode, and which one. A film that turns out to be
    /// an episode is matched again, under the name or the link in the search box; new numbers only move the file to another season.
    private async void Kind_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not MediaItem it) return;
        if (it.Status == Moved) { Say(AlreadyMoved); return; }
        var old = it.Parsed;
        var link = MetadataService.ReadLink(SearchBox.Text);
        var typed = NameParser.ParseName(link is null ? SearchBox.Text.Trim() : "");
        var title = typed.Title.Length > 0 ? typed.Title : old.Title;
        ParsedName now;
        if (KindSeries.IsChecked == true)
        {
            if (Number(SeasonBox.Text, 0, 99) is not int season || Number(EpisodeBox.Text, 0, 9999) is not int episode)
            {
                Say("Dizi için sezon ve bölüm numarasını yaz (ör. 1 ve 3).");
                return;
            }
            if (season == old.Season && episode == it.Episode) episode = old.Episode!.Value;   // nothing new: "97. Bölüm" stays 97
            now = old.IsEpisode ? old with { Season = season, Episode = episode, SeasonGuessed = false, LastEpisode = episode == old.Episode ? old.LastEpisode : null }
                : new(title, typed.Year, season, episode);
        }
        else now = old.IsEpisode ? new(title, typed.Year, null, null) : old;
        if (now == old && link is not null && HasKeys()) { await TakeLink(it, link); return; }
        if (now == old) { Say("Dosya zaten böyle okunmuş; değişen bir şey yok."); return; }

        var renumber = now.IsEpisode && old.IsEpisode && it.Meta is not null;
        if (!renumber && !HasKeys()) return;
        // the season was only assumed: what the user says holds for the show's other files put there the same way
        var group = !old.SeasonGuessed || !now.IsEpisode ? [it]
            : items.Where(i => i.GroupKey == it.GroupKey && i.Parsed.SeasonGuessed && i.Parsed.Season == old.Season && i.Status != Moved).ToList();

        await Run("Düzeltiliyor…", async _ =>
        {
            var svc = new MetadataService(settings);
            Candidate? linked = null;
            if (link is not null && !renumber)
            {
                linked = await Open(svc, link, now.IsEpisode ? MediaKind.Series : MediaKind.Movie);
                if (linked is null) return;
                now = now with { Title = linked.Title, Year = linked.Year };
            }
            foreach (var i in group) i.Parsed = i == it ? now : i.Parsed with { Season = now.Season, SeasonGuessed = false, Episode = now.Season == old.Season ? i.Parsed.Episode : i.Episode };
            var lib = LibraryRoot();
            var matched = renumber ? group.Where(i => i.Meta is not null).ToList() : [];
            if (matched.Count > 0)
            {
                var icon = await Organizer.PreviewIcon(it.Meta!, now.Season);
                foreach (var i in matched)
                {
                    Place(i, lib, settings.GroupCollections, sure: true);
                    i.Icon = icon;
                }
            }
            else
            {
                foreach (var i in group)
                {
                    i.Meta = null;
                    i.Icon = null;
                    i.TargetPath = "";
                    i.Note = i.LibraryCopy = null;
                    i.Known = linked;   // not what its folder says: the user just called that wrong
                }
                await MatchGroup(group, svc, lib);
            }
            await FindCopies();
            Say(it.Meta is null ? $"{it.FileName}: {it.Status}. Adı düzeltip Ara'ya bas."
                : $"{group.Count} dosya düzeltildi: {it.KindText}  →  {it.MatchText}");
        });
        if (List.SelectedItem == it && it.Parsed != old) ShowKind(it);
    }

    private static int? Number(string text, int min, int max) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n : null;

    // ---------- 3. apply ----------

    private async void Apply_Click(object sender, RoutedEventArgs e) => await Apply();

    private List<MediaItem> Ready() =>
        items.Where(i => i.Include && i.Meta is not null && i.Status != Moved && i.Status != NotFound).ToList();

    private async Task Apply()
    {
        var todo = Ready();
        if (todo.Count == 0)
        {
            Say(items.Any(i => i.Meta is not null && i.Status != Moved) ? "Dahil edilmiş, eşleşmiş dosya yok; kutucukları kontrol et." : "Uygulanacak eşleşmiş dosya yok.");
            return;
        }

        if (LibraryRoot().Length == 0) { Say("Önce Kütüphane klasörünü seç."); LibraryBox.Focus(); return; }
        var lib = LibraryRoot().TrimEnd('\\') + '\\';
        // Targets were computed at match time; if the library box changed since, they point to the old place.
        bool Stale() => todo.Any(i => !i.TargetPath.StartsWith(lib, StringComparison.OrdinalIgnoreCase));
        if (Stale())
        {
            await Run("Kütüphane değişmiş, hedef klasörler yeniden hesaplanıyor…", _ => Retarget());
            todo = Ready();
            if (todo.Count == 0 || Stale()) return;   // it failed, and Run said why
        }
        if (copiesStale) UpdateCopyNotes();   // a box ticked a moment ago

        var moving = todo.Where(i => !InPlace(i)).ToList();
        var unsure = moving.Count(i => i.Status == Unsure);
        var staying = todo.Count - moving.Count;
        var toOther = moving.Where(i => !FileMover.SameVolume(i.SourcePath, i.TargetPath)).ToList();
        var tooBig = toOther.Count(i => !FileMover.Holds(i.TargetPath, i.Size));
        var crossDrive = toOther.Sum(i => i.Size);
        var free = crossDrive > 0 ? FileMover.FreeSpace(lib) : null;
        var tight = free < crossDrive;   // false when free is unknown
        var copies = todo.Count(i => i.HasNote);
        var subtitles = settings.DownloadSubtitles && settings.OpenSubtitlesKey != "";
        var answer = await new MessageBox
        {
            Title = "Onay",
            Content = (moving.Count > 0 ? $"{moving.Count} dosya ({Organizer.FormatSize(moving.Sum(i => i.Size))}) şu klasöre taşınacak:\n{lib}\n\n" : "Taşınacak dosya yok.\n\n")
                      + (staying > 0 ? $"{staying} dosya zaten yerinde; yalnızca klasörlerinin ikonları ve sayfaları güncellenecek.\n\n" : "")
                      + (tight ? $"⚠ Yer yetmeyebilir: kopyalama için {Organizer.FormatSize(crossDrive)} gerekiyor, hedefte {Organizer.FormatSize(free!.Value)} boş. Sığmayan dosyalar hata verir ve kaynakta kalır.\n\n" : "")
                      + (crossDrive > 0 ? $"{Organizer.FormatSize(crossDrive)} başka bir sürücüye kopyalanacak; kaynak, kopya {(settings.VerifyHash ? "SHA-256 ile " : "")}doğrulandıktan sonra silinir. İstersen yarıda durdurabilirsin.\n\n" : "")
                      + (tooBig > 0 ? $"⚠ {tooBig} dosya taşınamayacak: hedef sürücü FAT32 ve 4 GB'tan büyük dosya almıyor. Bunlar hata verir ve kaynakta kalır. Sürücü exFAT ya da NTFS olmalı.\n\n" : "")
                      + (unsure > 0 ? $"⚠ {unsure} dosya hâlâ sarı (Kontrol et): eşleşmesi yanlış olabilir, o zaman yanlış klasöre gider. Vazgeç deyip önce bakabilirsin.\n\n" : "")
                      + (copies > 0 ? $"⚠ {copies} dosyanın kütüphanede ya da bu taramada kopyası var.\n\n" : "")
                      + "Afişler indirilecek; klasör ikonları, Bilgi.html sayfaları ve DVD/Blu-ray kapakları oluşturulacak"
                      + (subtitles ? ", eksik altyazılar indirilecek" : "") + ".\n"
                      + "Hiçbir dosyanın üzerine yazılmaz; her taşıma _arsivci_kayit.txt dosyasına yazılır ve Geri al ile döndürülebilir.",
            PrimaryButtonText = moving.Count == 0 ? "Devam et" : tight ? "Yine de taşı" : "Taşı",
            CloseButtonText = "Vazgeç",
        }.ShowDialogAsync();
        if (answer != MessageBoxResult.Primary) return;

        await Run("Uygulanıyor…", async ct =>
        {
            Directory.CreateDirectory(lib);
            var log = Path.Combine(lib, "_arsivci_kayit.txt");
            Organizer.StartRun(log);   // so Geri al knows which moves were this run
            var folders = new Dictionary<string, (Meta Meta, int? Season)>(StringComparer.OrdinalIgnoreCase);
            var collections = new Dictionary<string, Meta>(StringComparer.OrdinalIgnoreCase);
            var moved = new List<MediaItem>();
            int failed = 0;
            var meter = new TransferMeter(moving.Sum(i => i.Size));
            Step(0, 1000);
            var subtitleFiles = await Task.Run(() => Organizer.SubtitlesOf(moving.Select(i => i.SourcePath)));
            foreach (var it in moving) it.Subtitles = subtitleFiles[it.SourcePath];

            foreach (var it in todo)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    it.Status = "Taşınıyor…";
                    var lastPct = -1;
                    var progress = new Progress<long>(bytes =>
                    {
                        if (!it.Status.StartsWith("Taşınıyor")) return;   // a late report, after the file was done
                        meter.Progress(bytes);
                        var pct = it.Size == 0 ? 100 : (int)(bytes * 100 / it.Size);
                        if (pct != lastPct) it.Status = $"Taşınıyor… %{lastPct = pct}";
                        Transfer(meter);
                    });
                    foreach (var left in await Organizer.Move(it, log, settings.VerifyHash, progress, ct))
                        Log($"⚠ {it.FileName}: altyazı taşınamadı, kaynakta kaldı: {left}");
                    if (!InPlace(it)) meter.FileDone(it.Size);
                    it.Status = Moved;
                    moved.Add(it);
                    var dir = Path.GetDirectoryName(it.TargetPath)!;
                    if (it.Kind == MediaKind.Series)
                    {
                        folders[dir] = (it.Meta!, it.Parsed.Season);
                        folders[Path.GetDirectoryName(dir)!] = (it.Meta!, null);
                    }
                    else
                    {
                        folders[dir] = (it.Meta!, null);
                        var parent = Path.GetDirectoryName(dir)!;
                        if (!string.Equals(parent.TrimEnd('\\') + '\\', lib, StringComparison.OrdinalIgnoreCase)) collections[parent] = it.Meta!;
                    }
                }
                catch (OperationCanceledException)
                {
                    it.Status = Cancelled;
                    meter.Progress(0);
                }
                catch (Exception ex)
                {
                    it.Status = "Hata: " + ex.Message;
                    if (!InPlace(it)) meter.FileDone(it.Size);
                    failed++;
                }
                Log($"{it.FileName}  →  {(it.Status == Moved ? Path.GetDirectoryName(it.TargetPath) : it.Status)}", it.Status);
                Transfer(meter);
            }
            var stopped = ct.IsCancellationRequested;
            TransferText.Text = "";
            var movedFrom = moved.Where(i => !InPlace(i)).SelectMany(i => (i.Subtitles ?? []).Prepend(i.SourcePath)).ToList();
            foreach (var d in await Task.Run(() => Organizer.Tidy(movedFrom, lib))) Log($"⚠ Boşalan klasör temizlenemedi: {d}");

            if (subtitles && moved.Count > 0 && !stopped) await FetchSubtitles(moved, log, ct);
            CancelButton.Visibility = Visibility.Collapsed;   // from here on it's quick, and half-decorated folders help nobody

            Say("Afişler, ikonlar ve sayfalar hazırlanıyor…");
            var done = 0;
            var total = folders.Count + collections.Count;
            Step(0, total);
            // Several folders at once: their downloads overlap. Everything here resumes on the UI thread,
            // so done/failed need no locking and Decorate can still draw its icon.
            var gate = new SemaphoreSlim(6);
            async Task One(string dir, Func<Task> work)
            {
                await gate.WaitAsync();
                try { await work(); }
                catch (Exception ex) { failed++; Log($"Hata: {Path.GetFileName(dir)} afiş/ikon hazırlanamadı: {ex.Message}"); }
                finally { gate.Release(); }
                Step(++done, total);
            }
            // Roots first: a season folder draws its icon from the logo.png its show's root folder downloads.
            await Task.WhenAll(folders.Where(f => f.Value.Season is null).Select(f => One(f.Key, () => Organizer.Decorate(f.Key, f.Value.Meta, null)))
                .Concat(collections.Select(c => One(c.Key, () => Organizer.DecorateCollection(c.Key, c.Value)))));
            await Task.WhenAll(folders.Where(f => f.Value.Season is not null).Select(f => One(f.Key, () => Organizer.Decorate(f.Key, f.Value.Meta, f.Value.Season))));
            Organizer.RefreshShellIcons();
            await WriteLibraryPage(lib);
            UpdateCopyNotes();
            Say(stopped ? $"Durduruldu. {moved.Count(i => !InPlace(i))} dosya taşındı; kalanlar yerinde, istersen yeniden Uygula."
                : failed == 0 ? $"Bitti. {moved.Count} dosya düzenlendi." + (settings.LibraryPage ? " Kütüphane sayfası güncellendi." : "")
                : $"Bitti, {failed} hata var; kırmızı olanlara ve günlüğe bak.");
        }, cancellable: true, writes: true);
    }

    /// Durdur ends only the search for subtitles: the films have moved, and their folders are still finished.
    private async Task FetchSubtitles(List<MediaItem> moved, string log, CancellationToken ct)
    {
        var langs = SubtitleService.ParseLanguages(settings.SubtitleLanguages);
        if (langs.Count == 0) return;
        var svc = new SubtitleService(settings.OpenSubtitlesKey, langs);
        var got = 0;
        Say("Eksik altyazılar aranıyor…");
        Step(0, moved.Count);
        for (var i = 0; i < moved.Count; i++)
        {
            var it = moved[i];
            try
            {
                ct.ThrowIfCancellationRequested();
                var present = await Task.Run(() => Organizer.SubtitleLanguages(it.TargetPath, langs));
                if (await svc.Fetch(it.TargetPath, it.Meta!, it.Parsed, present, ct) is { } sub)
                {
                    Organizer.LogMade(log, sub);
                    got++;
                    Log($"{it.FileName}  →  altyazı indirildi: {Path.GetFileName(sub)}", "ok");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Log($"⚠ Altyazı araması durduruldu; {moved.Count - i} video için bakılmadı.");
                break;
            }
            catch (SubtitleStopException ex)
            {
                Log($"⚠ {ex.Message}; kalan videolar için altyazı aranmadı.");
                break;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                Log($"⚠ {it.FileName}: altyazı alınamadı ({ex.Message}).");
            }
            Step(i + 1, moved.Count);
        }
        if (got > 0) Log($"{got} altyazı indirildi.", "ok");
    }

    private void Transfer(TransferMeter meter)
    {
        Progress.IsIndeterminate = false;
        Progress.Maximum = 1000;
        Progress.Value = meter.Total == 0 ? 0 : 1000.0 * meter.Done / meter.Total;
        TransferText.Text = meter.Text();
    }

    /// On the pool: it looks into every folder of the library, which takes a while when that is big or on a NAS.
    private async Task WriteLibraryPage(string lib)
    {
        if (!settings.LibraryPage) return;
        try { await Task.Run(() => Library.WritePage(lib)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log($"⚠ Kütüphane sayfası yazılamadı: {ex.Message}"); }
    }

    // ---------- the next step ----------

    private enum Stage { Scan, Match, Apply, Done }

    private Stage Current() =>
        items.Count == 0 ? Stage.Scan
        : items.Any(i => i.Meta is null && i.Status == Waiting) ? Stage.Match
        : Ready().Count > 0 ? Stage.Apply
        : Stage.Done;

    private async void Next_Click(object sender, RoutedEventArgs e) => await Next();

    private Task Next() => Current() switch
    {
        Stage.Scan => Directory.Exists(SourceBox.Text.Trim()) ? Scan() : PickThenScan(),
        Stage.Match => Match(),
        Stage.Apply => Apply(),
        _ => Scan(),
    };

    private async Task PickThenScan()
    {
        if (Browse(SourceBox)) await Scan();
    }

    // ---------- undo ----------

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        var lib = LibraryRoot();
        var log = Path.Combine(lib, "_arsivci_kayit.txt");
        if (Organizer.LastRun(log) is not var (id, moves, created, retry)) { Say("Bu kütüphanede geri alınacak bir Uygula yok."); return; }
        // Count videos like Uygula does; their subtitles ride along
        var videos = moves.Count(m => Organizer.IsVideo(m.To));
        var downloaded = created.Count(f => File.Exists(Organizer.Here(f, lib)));

        var answer = await new MessageBox
        {
            Title = "Geri al",
            Content = (retry ? $"Geçen sefer geri taşınamayan {moves.Count} dosya (altyazılar dahil) yeniden denenecek"
                             : $"Son Uygula'da taşınan {videos} video (altyazılarıyla) eski yerine geri taşınacak")
                      + (downloaded > 0 ? $", indirilen {downloaded} altyazı silinecek" : "") + ".\n\n"
                      + "Eski yerinde aynı isimde dosya varsa o dosya olduğu yerde kalır. Boşalan klasörlerin afiş, ikon ve Bilgi.html dosyaları silinir."
                      + (retry ? "\n\nBu dosyalar kütüphanede kalsın istersen Bırak'ı seç; Geri al o zaman bir önceki Uygula'ya geçer." : ""),
            PrimaryButtonText = "Geri al",
            SecondaryButtonText = retry ? "Bırak" : "",
            CloseButtonText = "Vazgeç",
        }.ShowDialogAsync();
        if (retry && answer == MessageBoxResult.Secondary)
        {
            Organizer.Forget(log, id);
            Say($"{moves.Count} dosya kütüphanede bırakıldı.");
            return;
        }
        if (answer != MessageBoxResult.Primary) return;

        await Run("Geri alınıyor…", async ct =>
        {
            TransferMeter? meter = null;
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                if (!writing) return;   // a late report, after it was done
                meter ??= new(p.Total);
                meter.Progress(p.Done);
                Transfer(meter);
            });
            var (moved, skipped, failed, leftover, stopped) = await Organizer.Undo(log, lib, id, moves, created, progress, ct);
            CancelButton.Visibility = Visibility.Collapsed;
            foreach (var s in skipped) Log($"⚠ Atlandı (yerinde yok, bu kütüphanenin dışında ya da eski yerde aynı isimde dosya var): {s}");
            foreach (var (file, why) in failed) Log($"Hata: {file} geri taşınamadı: {why}");
            foreach (var d in leftover) Log($"⚠ Klasör temizlenemedi: {d}");
            Organizer.RefreshShellIcons();
            await WriteLibraryPage(lib);
            items.Clear();   // the list's paths and statuses describe the state before the undo
            var back = moved.Count(Organizer.IsVideo);
            Say(stopped ? $"Durduruldu. {back} video geri taşındı; kalanlar için yeniden Geri al de."
                : moved.Count == 0 && failed.Count == 0
                ? "Hiçbir dosya geri taşınamadı ⚠ (nedeni günlükte). Geri al hakkın duruyor: sürücüyü ya da eski yerleri düzeltip yeniden dene."
                : failed.Count > 0
                ? $"Bitti, {failed.Count} hata var; {back} video geri taşındı. Kalanlar için dosyayı kullanan programı kapatıp ya da sürücüyü takıp yeniden Geri al de."
                : skipped.Count > 0 ? $"Bitti, {back} video geri taşındı; {skipped.Count} dosya ⚠ atlandı, günlüğe bak."
                : $"Bitti. {back} video geri taşındı.");
        }, cancellable: true, writes: true);
    }

    // ---------- refresh ----------

    /// Redraws icons, Bilgi.html, the DVD and Blu-ray covers and the sidecars for folders Arşivci made earlier, e.g.
    /// after adding a Fanart.tv key. Folders from older versions get Bilgi.html in place of their Bilgi.txt. Videos stay put.
    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (settings.TmdbKey == "") { OpenSettings(); Say("İkonları yenilemek için TMDb anahtarı gerekli."); return; }
        var lib = LibraryRoot();
        List<string> folders = [], collections = [];
        await Run("Kütüphaneye bakılıyor…", async _ =>
        {
            // one without a video is left over from a film that is gone: nothing to redraw
            folders = await Task.Run(() => Library.TitleFolders(lib).Where(Organizer.HasVideo).ToList());
            collections = await Task.Run(() => Directory.Exists(lib) ? Directory.EnumerateDirectories(lib).Where(d => Library.IsCollection(d) && Organizer.HasVideo(d)).ToList() : []);
            Say(folders.Count == 0 ? "Kütüphanede Arşivci'nin düzenlediği klasör yok." : $"Kütüphanede {folders.Count} klasör var.");
        });
        if (folders.Count == 0) return;

        var answer = await new MessageBox
        {
            Title = "İkonları ve sayfaları yenile",
            Content = $"{lib} içindeki {folders.Count} klasörün afişleri, ikonları, Bilgi.html sayfaları ve DVD/Blu-ray kapakları yeniden oluşturulacak.\n\n" +
                      "Videolara dokunulmaz. İndirilemeyen bir resim yerine eskisi kalır.",
            PrimaryButtonText = "Yenile",
            CloseButtonText = "Vazgeç",
        }.ShowDialogAsync();
        if (answer != MessageBoxResult.Primary) return;

        await Run("İkonlar yenileniyor…", async ct =>
        {
            var svc = new MetadataService(settings);
            int done = 0, failed = 0;
            var total = folders.Count + collections.Count;
            Step(0, total);
            // A few folders at once, like Uygula: their downloads overlap; the drawing still happens on the UI thread.
            var gate = new SemaphoreSlim(4);
            async Task One(string dir)
            {
                await gate.WaitAsync();
                var name = Path.GetFileName(dir);
                try
                {
                    if (ct.IsCancellationRequested) return;
                    if (Sidecar.Read(dir) is { Kind: "collection", TmdbId: int cid })
                    {
                        if (await svc.Collection(cid) is { } c) await Organizer.DecorateCollection(dir, c, refresh: true);
                        return;
                    }
                    if (Sidecar.TmdbIdOf(dir) is not var (kind, id))
                        Log($"⚠ {name}: bilgi dosyasında TMDb bağlantısı yok, atlandı.");
                    else if (await svc.Details(new Candidate(kind, "", "", null, id, null, 0, null, "")) is not { Title.Length: > 0 } meta)
                        Log($"⚠ {name}: TMDb bu kaydı vermedi, eski hâli kaldı.");   // never write a nameless page over a good one
                    else
                    {
                        var show = Organizer.Decorate(dir, meta, null, refresh: true);
                        await Task.WhenAny(show);   // failed or not, the seasons get theirs; it is reported below
                        foreach (var season in Directory.EnumerateDirectories(dir, "Season *"))
                            if (int.TryParse(Path.GetFileName(season)["Season ".Length..], out var n))
                                await Organizer.Decorate(season, meta, n, refresh: true);
                        await show;
                        Log($"{name}  →  yenilendi");
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    Log($"Hata: {name}: {ex.Message}");
                }
                finally
                {
                    gate.Release();
                    Step(++done, total);
                }
            }
            await Task.WhenAll(folders.Concat(collections).Select(One));
            Organizer.RefreshShellIcons();
            await WriteLibraryPage(lib);
            Say(ct.IsCancellationRequested ? $"Durduruldu; {done} klasör işlendi."
                : failed == 0 ? $"Bitti. {folders.Count} klasör yenilendi." + Warnings(svc) : $"Bitti, {failed} hata var; günlüğe bak.");
        }, cancellable: true, writes: true);
    }

    // ---------- library menu ----------

    private void LibraryMenu_Click(object sender, RoutedEventArgs e)
    {
        LibraryMenu.PlacementTarget = LibraryMenuButton;
        LibraryMenu.IsOpen = true;
    }

    private async void OpenLibraryPage_Click(object sender, RoutedEventArgs e)
    {
        var lib = LibraryRoot();
        if (!Directory.Exists(lib)) { Say("Kütüphane klasörü yok."); return; }
        await Run("Kütüphane sayfası hazırlanıyor…", async _ =>
        {
            // rebuilt on the spot: it only reads the folders' sidecars, no network
            if (await Task.Run(() => Library.WritePage(lib)) is { } page)
            {
                Shell(page);
                Say("Kütüphane sayfası tarayıcıda açıldı.");
            }
            else Say("Kütüphanede Arşivci'nin düzenlediği klasör yok; önce Uygula.");
        });
    }

    private void OpenLibraryFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(LibraryRoot())) Shell(LibraryRoot());
        else Say("Kütüphane klasörü yok.");
    }

    // ---------- artwork choice ----------

    private void PrevArt_Click(object sender, RoutedEventArgs e) => CycleArt(back: true);
    private void NextArt_Click(object sender, RoutedEventArgs e) => CycleArt(back: false);

    /// Image lists are ordered best-first and both the preview and Apply take the first one that downloads,
    /// so rotating the list in place is the whole "choice". Picked is only for when the title is fetched again (Translate).
    private async void CycleArt(bool back)
    {
        if (List.SelectedItem is not MediaItem { Meta: { } m } it) return;
        int? season = it.Kind == MediaKind.Series ? it.Parsed.Season : null;
        var list = m.Art(season);
        if (list.Count < 2) { Say("Bunun için başka resim yok."); return; }

        await Run("Resim değiştiriliyor…", async _ =>
        {
            if (back) { list.Insert(0, list[^1]); list.RemoveAt(list.Count - 1); }
            else { list.Add(list[0]); list.RemoveAt(0); }
            m.Picked[season ?? -1] = list[0];
            var icon = await Organizer.PreviewIcon(m, season);
            foreach (var i in items.Where(i => i.Meta == m && (i.Kind == MediaKind.Series ? i.Parsed.Season : null) == season))
            {
                i.Icon = icon;
                i.PostersChanged();
            }
            Say("İkon resmi değişti; Uygula bunu kullanacak.");
        });
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not MediaItem it) return;
        var path = File.Exists(it.SourcePath) ? it.SourcePath : it.TargetPath;
        if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void OpenTmdb_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is MediaItem { Meta: { TmdbId: int id } m })
            Shell($"https://www.themoviedb.org/{(m.Kind == MediaKind.Series ? "tv" : "movie")}/{id}");
        else Say("Bu dosya henüz TMDb'deki bir kayıtla eşleşmedi.");
    }

    // ---------- disc ----------

    private async void Disc_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Diske yazılacak klasörü seç (içindeki film klasörleri diskin kökü olacak)",
            InitialDirectory = Directory.Exists(LibraryRoot()) ? LibraryRoot() : null,
        };
        if (dlg.ShowDialog(this) != true) return;

        await Run("Disk hazırlanıyor…", async _ =>
        {
            var result = await Task.Run(() => Organizer.PrepareDisc(dlg.FolderName));
            Say(result);
            await new MessageBox
            {
                Title = "Disk hazır",
                Content = result + "\n\nBu klasörün İÇİNDEKİLERİ diskin köküne yaz (klasörün kendisini değil). " +
                          "Disk takılınca Otomatik Kullan penceresinde oynatma seçeneği çıkar.",
                CloseButtonText = "Tamam",
            }.ShowDialogAsync();
        }, writes: true);
    }

    // ---------- settings ----------

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void OpenSettings()
    {
        TmdbBox.Password = settings.TmdbKey;
        OmdbBox.Password = settings.OmdbKey;
        FanartBox.Password = settings.FanartKey;
        OpenSubtitlesBox.Password = settings.OpenSubtitlesKey;
        LanguageBox.SelectedValue = settings.Language;
        SubtitlesSwitch.IsChecked = settings.DownloadSubtitles;
        SubtitleLanguagesBox.Text = settings.SubtitleLanguages;
        CollectionsSwitch.IsChecked = settings.GroupCollections;
        LibraryPageSwitch.IsChecked = settings.LibraryPage;
        VerifySwitch.IsChecked = settings.VerifyHash;
        UpdatesSwitch.IsChecked = settings.CheckUpdates;
        VersionText.Text = $"Arşivci  ·  {Updates.CurrentText}";
        UpdateResult.Text = "";
        TmdbResult.Text = OmdbResult.Text = FanartResult.Text = OpenSubtitlesResult.Text = "";
        SettingsOverlay.Visibility = Visibility.Visible;
        TmdbBox.Focus();
    }

    private async void SettingsSave_Click(object sender, RoutedEventArgs e)
    {
        var langs = SubtitleService.ParseLanguages(SubtitleLanguagesBox.Text);
        if (SubtitlesSwitch.IsChecked == true && (OpenSubtitlesBox.Password.Trim() == "" || langs.Count == 0))
        {
            OpenSubtitlesResult.Text = "✗ Altyazı indirmek için OpenSubtitles anahtarı ve en az bir dil kodu (ör. tr) gerekli.";
            OpenSubtitlesResult.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
            return;
        }
        var regroup = settings.GroupCollections != (CollectionsSwitch.IsChecked == true);
        settings.TmdbKey = TmdbBox.Password.Trim();
        settings.OmdbKey = OmdbBox.Password.Trim();
        settings.FanartKey = FanartBox.Password.Trim();
        settings.OpenSubtitlesKey = OpenSubtitlesBox.Password.Trim();
        var language = LanguageBox.SelectedValue as string ?? "tr-TR";
        var translate = settings.Language != language && settings.TmdbKey != "" && items.Any(i => i.Meta is not null && i.Status != Moved);   // OMDb has English only
        settings.Language = language;
        settings.DownloadSubtitles = SubtitlesSwitch.IsChecked == true;
        settings.SubtitleLanguages = string.Join(", ", langs.DefaultIfEmpty("tr"));
        settings.GroupCollections = CollectionsSwitch.IsChecked == true;
        settings.LibraryPage = LibraryPageSwitch.IsChecked == true;
        settings.VerifyHash = VerifySwitch.IsChecked == true;
        settings.CheckUpdates = UpdatesSwitch.IsChecked == true;
        var saved = TrySave();
        SettingsOverlay.Visibility = Visibility.Collapsed;
        // collection folders change the targets of matches made before
        if (translate) await Run("Bilgiler yeni dilde alınıyor…", Translate, cancellable: true);
        else if (regroup && items.Any(i => i.Meta is not null && i.Status != Moved))
            await Run("Hedef klasörler yeniden hesaplanıyor…", _ => Retarget());
        if (saved && !translate) Say("Ayarlar kaydedildi.");
    }

    /// The new settings hold for this session either way; when the disk refuses them the user should know.
    private bool TrySave()
    {
        try
        {
            settings.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"⚠ Ayarlar diske yazılamadı, yalnızca bu oturumda geçerli: {ex.Message}");
            return false;
        }
    }

    private void SettingsCancel_Click(object sender, RoutedEventArgs e) => SettingsOverlay.Visibility = Visibility.Collapsed;

    /// Tries the key as typed, before Kaydet, and says under its box what came back.
    private async void TestKey_Click(object sender, RoutedEventArgs e)
    {
        var service = (string)((FrameworkElement)sender).Tag;
        var (box, result) = service switch
        {
            "TMDb" => (TmdbBox, TmdbResult),
            "OMDb" => (OmdbBox, OmdbResult),
            "OpenSubtitles" => (OpenSubtitlesBox, OpenSubtitlesResult),
            _ => (FanartBox, FanartResult),
        };
        ((UIElement)sender).IsEnabled = false;
        result.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        result.Text = "Deneniyor…";
        try
        {
            var key = box.Password.Trim();
            result.Text = "✓ Çalışıyor: " + (service == "OpenSubtitles" ? await SubtitleService.Test(key) : await MetadataService.Test(service, key));
            result.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush");
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            result.Text = "✗ " + (ex is TaskCanceledException ? "zaman aşımı, internet bağlantısını kontrol et" : ex.Message);
            result.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        }
        finally { ((UIElement)sender).IsEnabled = true; }
    }

    private void Link_Navigate(object sender, RequestNavigateEventArgs e) => Shell(e.Uri.AbsoluteUri);

    // ---------- about and updates ----------

    /// asked: the button in Ayarlar, always answers. Otherwise at most once a day, and only speaks up when there is one.
    private async Task CheckForUpdate(bool asked)
    {
        if (!asked)
        {
            if (!settings.CheckUpdates || Updates.IsDev) return;
            if ((DateTime.UtcNow - settings.UpdateCheckedUtc).Duration() < TimeSpan.FromHours(20))
            {
                ShowUpdate(Updates.Parse(settings.LatestVersion));
                return;
            }
        }
        try
        {
            var latest = await Updates.Latest();
            settings.LatestVersion = latest?.ToString() ?? "";
            settings.UpdateCheckedUtc = DateTime.UtcNow;
            TrySave();
            ShowUpdate(latest);
            if (asked)
                UpdateResult.Text = latest is null ? "✗ Son sürüm okunamadı."
                    : Updates.IsNewer(latest) ? $"Yeni sürüm var: {latest}. Alttaki çubuktan indirme sayfasını açabilirsin."
                    : Updates.IsDev ? $"Bu bir geliştirme derlemesi; yayımlanan son sürüm {latest}."
                    : "✓ Son sürümü kullanıyorsun.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // unasked: offline is normal for a tool that works from a disc or a NAS, so not a word
            if (asked) UpdateResult.Text = "✗ GitHub'a ulaşılamadı: " + (ex is TaskCanceledException ? "zaman aşımı" : ex.Message);
        }
    }

    private void ShowUpdate(Version? latest)
    {
        UpdateButton.Visibility = Updates.IsNewer(latest) ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.Content = $"Yeni sürüm: {latest}";
    }

    private void Update_Click(object sender, RoutedEventArgs e) => Shell(Updates.LatestPage);

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateResult.Text = "Bakılıyor…";
        await CheckForUpdate(asked: true);
        CheckUpdateButton.IsEnabled = true;
    }

    /// The licence texts travel inside the exe; shown as a text file so they can be searched and saved.
    private void Licences_Click(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(Path.GetTempPath(), "Arsivci-lisanslar.txt");
        File.WriteAllText(path, Licences(), new UTF8Encoding(true));
        Shell(path);
    }

    internal static string Licences()
    {
        static string Read(string name)
        {
            using var s = typeof(MainWindow).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
            return new StreamReader(s).ReadToEnd().ReplaceLineEndings();
        }
        return "ARŞİVCİ" + Environment.NewLine + Environment.NewLine + Read("LICENSE") + Environment.NewLine + Environment.NewLine + Read("THIRD-PARTY-NOTICES.md");
    }

    private static void Shell(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    // ---------- drag and drop ----------

    /// A folder dropped anywhere becomes the source and is scanned; a dropped file stands for its folder.
    private static string? DroppedFolder(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths
            ? Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0])
            : null;

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (busy || DroppedFolder(e) is not { } folder) return;
        DropText.Text = $"Bırak: {Path.GetFileName(folder.TrimEnd('\\'))} taransın";
        DropOverlay.Visibility = Visibility.Visible;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !busy && DroppedFolder(e) is not null ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        // DragLeave also fires when moving between child elements; only hide when the pointer leaves the window
        var p = e.GetPosition(this);
        if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight) DropOverlay.Visibility = Visibility.Collapsed;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (busy || DroppedFolder(e) is not { } folder) return;
        e.Handled = true;
        SourceBox.Text = folder;
        await Scan();
    }

    // ---------- keyboard ----------

    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.Key == Key.Escape)
        {
            if (SettingsOverlay.IsVisible) SettingsOverlay.Visibility = Visibility.Collapsed;
            else if (cts is { IsCancellationRequested: false } && CancelButton.IsVisible) Cancel_Click(this, e);
            else return;
            e.Handled = true;
            return;
        }
        if (SettingsOverlay.IsVisible || busy) return;
        switch (e.Key)
        {
            case Key.F5: e.Handled = true; await Scan(); break;
            case Key.F6: e.Handled = true; await Match(); break;
            case Key.Enter when ctrl: e.Handled = true; await Next(); break;
            case Key.F when ctrl: e.Handled = true; FilterBox.Focus(); FilterBox.SelectAll(); break;
            case Key.L when ctrl: e.Handled = true; LogToggle_Click(this, e); break;
            case Key.OemComma when ctrl: e.Handled = true; OpenSettings(); break;
        }
    }

    /// Space ticks or unticks the selected file, Delete unticks it; the list keeps the focus.
    private void Items_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase or CheckBox) return;
        if (List.SelectedItem is not MediaItem it) return;
        if (e.Key == Key.Space) { it.Include = !it.Include; e.Handled = true; }
        else if (e.Key == Key.Delete) { it.Include = false; e.Handled = true; }
    }

    // ---------- filter ----------

    private bool Shows(MediaItem it)
    {
        var ok = chip switch
        {
            "unsure" => it.Status == Unsure,
            "duplicate" => it.HasNote,
            "notfound" => it.Status == NotFound,
            "error" => it.Tone == "error",
            "excluded" => !it.Include,
            "moved" => it.Status == Moved,
            _ => true,
        };
        if (!ok) return false;
        var q = FilterBox?.Text.Trim() ?? "";
        if (q.Length == 0) return true;
        var hay = Matcher.Norm($"{it.FileName} {it.Title} {it.Meta?.OriginalTitle} {it.Status}");
        return Matcher.Norm(q).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(hay.Contains);
    }

    private void Chip_Checked(object sender, RoutedEventArgs e)
    {
        chip = (string)((FrameworkElement)sender).Tag;
        RefreshView();
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshView();

    private void RefreshView()
    {
        if (view is null) return;   // fires while InitializeComponent is still building the window
        try { view.Refresh(); }
        catch (InvalidOperationException) { }   // the table is mid-edit; the next change refreshes it
        UpdateUi();
    }

    private void IncludeAll_Click(object sender, RoutedEventArgs e)
    {
        // from "some ticked" a click ticks all, like the header box of a mail client
        var shown = view.Cast<MediaItem>().Where(i => i.Status != Moved).ToList();
        var on = !shown.All(i => i.Include);
        foreach (var it in shown) it.Include = on;
        IncludeAll.IsChecked = on;
    }

    // ---------- helpers ----------

    private void BrowseSource_Click(object sender, RoutedEventArgs e) => Browse(SourceBox);
    private void BrowseLibrary_Click(object sender, RoutedEventArgs e) => Browse(LibraryBox);

    private bool Browse(System.Windows.Controls.TextBox box)
    {
        var dlg = new OpenFolderDialog { InitialDirectory = Directory.Exists(box.Text) ? box.Text : null };
        if (dlg.ShowDialog(this) != true) return false;
        box.Text = dlg.FolderName;
        SavePaths();
        return true;
    }

    /// In full, so the targets under it compare equal to the paths Tara found; "" when neither box is filled in.
    private string LibraryRoot() =>
        (LibraryBox.Text.Trim() is { Length: > 0 } l ? l : SourceBox.Text.Trim()) is { Length: > 0 } path ? Path.GetFullPath(path) : "";

    private void SavePaths()
    {
        settings.SourcePath = SourceBox.Text.Trim();
        settings.LibraryPath = LibraryBox.Text.Trim();
        TrySave();
    }

    private bool HasKeys()
    {
        if (settings.TmdbKey != "" || settings.OmdbKey != "") return true;
        OpenSettings();
        Say("Önce en az bir API anahtarı gir (TMDb ya da OMDb).");
        return false;
    }

    /// Runs one command with the window locked. cancellable: shows Durdur and hands work a token it fires.
    /// writes: it changes files, so the window won't close under it without asking.
    private async Task Run(string label, Func<CancellationToken, Task> work, bool cancellable = false, bool writes = false)
    {
        if (busy) return;
        busy = true;
        writing = writes;
        cts = new CancellationTokenSource();
        Commands.IsEnabled = DetailBody.IsEnabled = FilterBar.IsEnabled = EmptyHint.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        CancelButton.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = true;
        Say(label);
        try { await work(cts.Token); }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
            Say("Hata: " + ex.Message);
        }
        finally
        {
            busy = writing = false;
            cts.Dispose();
            cts = null;
            Commands.IsEnabled = DetailBody.IsEnabled = FilterBar.IsEnabled = EmptyHint.IsEnabled = true;
            Progress.Visibility = CancelButton.Visibility = Visibility.Collapsed;
            TransferText.Text = "";
            RefreshView();
            if (closeWhenDone) Close();
        }
    }

    // ---------- closing ----------

    /// Closing in the middle of a move would leave half a copy behind and the moved films without their folder art.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!writing || sessionEnding || e.Cancel) return;
        e.Cancel = true;
        if (!askingToClose && !closeWhenDone) _ = Dispatcher.InvokeAsync(AskToClose);   // a window can't open a dialog while it is closing
    }

    private async Task AskToClose()
    {
        askingToClose = true;
        var canStop = CancelButton.IsVisible;
        var answer = await new MessageBox
        {
            Title = "İş sürüyor",
            Content = canStop
                ? "Arşivci şu anda dosyalarla çalışıyor. Durdurup kapatayım mı?\n\nYarım kalan kopya silinir, kaynağı yerinde kalır. Taşınmış filmlerin klasörleri tamamlanınca pencere kendiliğinden kapanır."
                : "Arşivci şu anda dosyalarla çalışıyor ve bu iş yarıda bırakılamaz. Bitince kapatayım mı?",
            PrimaryButtonText = canStop ? "Durdur ve kapat" : "Bitince kapat",
            CloseButtonText = "Vazgeç",
        }.ShowDialogAsync();
        askingToClose = false;
        if (answer != MessageBoxResult.Primary) return;
        closeWhenDone = true;
        if (!writing) Close();   // it finished while the question was open
        else if (CancelButton is { IsVisible: true, IsEnabled: true }) Cancel_Click(this, new RoutedEventArgs());
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (cts is null) return;
        cts.Cancel();
        CancelButton.IsEnabled = false;
        StatusText.Text = "Durduruluyor… (yarım kalan kopya silinecek)";
    }

    private void Step(int done, int total)
    {
        Progress.IsIndeterminate = false;
        Progress.Maximum = Math.Max(total, 1);
        Progress.Value = done;
    }

    private void Say(string text)
    {
        StatusText.Text = text;
        Log(text);
    }

    /// Callable from any thread: matching runs on the thread pool. Queued, so workers never wait for the UI.
    private void Log(string text, string? status = null) => Dispatcher.InvokeAsync(() =>
    {
        var entry = new LogEntry(DateTime.Now.ToString("HH:mm:ss"), text, MediaItem.ToneOf(status ?? text));
        log.Add(entry);
        LogList.ScrollIntoView(entry);
    });

    private void LogToggle_Click(object sender, RoutedEventArgs e) =>
        LogPanel.Visibility = LogPanel.IsVisible ? Visibility.Collapsed : Visibility.Visible;

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        if (List is null) return;   // fires while InitializeComponent is still building the window
        var grid = GridViewButton.IsChecked == true;
        Tiles.Visibility = grid ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = grid ? Visibility.Collapsed : Visibility.Visible;
    }

    // Both views show the same items; the detail pane and the search follow List.SelectedItem.
    private void Tiles_SelectionChanged(object sender, SelectionChangedEventArgs e) => List.SelectedItem = Tiles.SelectedItem;

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var it = List.SelectedItem as MediaItem;
        Tiles.SelectedItem = it;
        if (it is not null) Tiles.ScrollIntoView(it);
        DetailBody.Visibility = it is null ? Visibility.Collapsed : Visibility.Visible;
        Responsive(wideFor ?? ActualWidth);
        DetailHint.Visibility = it is null ? Visibility.Visible : Visibility.Collapsed;
        if (it is null) return;
        SearchBox.Text = it.Parsed.Year is null ? it.Parsed.Title : $"{it.Parsed.Title} {it.Parsed.Year}";
        ShowKind(it);
    }

    private int uiQueued;

    /// Status and Include change on many items at once (and from worker threads while matching): coalesce into one update.
    private void ScheduleUi()
    {
        if (Interlocked.Exchange(ref uiQueued, 1) == 1) return;
        Dispatcher.InvokeAsync(() =>
        {
            uiQueued = 0;
            if (copiesStale) UpdateCopyNotes();
            UpdateUi();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MediaItem.Include))
        {
            copiesStale = true;   // unticking one copy clears the other's note
            ScheduleUi();
        }
        else if (e.PropertyName == nameof(MediaItem.Status)) ScheduleUi();
    }

    /// Steps, the next-step button, chip counts and the empty states, all from the items' current state.
    private void UpdateUi()
    {
        if (!IsInitialized) return;
        var stage = Current();
        string StepTag(Stage s) => stage == Stage.Done || s < stage ? "done" : s == stage ? "current" : "todo";
        Step1.Tag = StepTag(Stage.Scan);
        Step2.Tag = StepTag(Stage.Match);
        Step3.Tag = StepTag(Stage.Apply);
        Step1Mark.Text = (string)Step1.Tag == "done" ? "✓" : "1";
        Step2Mark.Text = (string)Step2.Tag == "done" ? "✓" : "2";
        Step3Mark.Text = (string)Step3.Tag == "done" ? "✓" : "3";

        int Count(Func<MediaItem, bool> f) => items.Count(f);
        var matched = Count(i => i.Status is Matched or Organized or Moved || (i.Meta is not null && i.Status == Unsure));
        var unsure = Count(i => i.Status == Unsure);
        var notFound = Count(i => i.Status == NotFound);
        var ready = Ready();
        var toMove = ready.Where(i => !InPlace(i)).ToList();
        var moved = Count(i => i.Status == Moved);
        Step1Note.Text = items.Count == 0 ? "videoları bul" : $"{items.Count} video · {Organizer.FormatSize(items.Sum(i => i.Size))}";
        Step2Note.Text = matched + notFound == 0 ? "bilgileri getir"
            : $"{matched} eşleşti" + (unsure > 0 ? $" · {unsure} kontrol" : "") + (notFound > 0 ? $" · {notFound} yok" : "");
        Step3Note.Text = toMove.Count > 0 ? $"{toMove.Count} dosya hazır · {Organizer.FormatSize(toMove.Sum(i => i.Size))}"
            : ready.Count > 0 ? $"{ready.Count} dosya zaten yerinde"
            : moved > 0 ? $"{moved} dosya taşındı" : "taşı ve süsle";

        (NextButton.Content, NextButton.Icon) = stage switch
        {
            Stage.Scan => ("Tara", new SymbolIcon(SymbolRegular.Search24)),
            Stage.Match => ($"Eşleştir ({items.Count(i => i.Meta is null && i.Status == Waiting)})", new SymbolIcon(SymbolRegular.CloudArrowDown24)),
            Stage.Apply => (toMove.Count > 0 ? $"Uygula ({toMove.Count})" : "Uygula", new SymbolIcon(SymbolRegular.CheckmarkCircle24)),
            _ => ("Yeniden tara", new SymbolIcon(SymbolRegular.ArrowSync24)),
        };

        void ChipText(RadioButton c, string label, int n)
        {
            c.Content = $"{label}  {n}";
            c.Visibility = n > 0 || c.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }
        ChipAll.Content = $"Tümü  {items.Count}";
        ChipText(ChipUnsure, "Kontrol et", unsure);
        ChipText(ChipDuplicate, "Kopya", Count(i => i.HasNote));
        ChipText(ChipNotFound, "Bulunamadı", notFound);
        ChipText(ChipError, "Hata", Count(i => i.Tone == "error"));
        ChipText(ChipExcluded, "Dahil değil", Count(i => !i.Include));
        ChipText(ChipMoved, "Taşındı", moved);

        var visible = view.Cast<object>().Any();
        FilterBar.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilterEmpty.Visibility = items.Count > 0 && !visible ? Visibility.Visible : Visibility.Collapsed;
        var shown = view.Cast<MediaItem>().Where(i => i.Status != Moved).ToList();
        IncludeAll.IsChecked = shown.Count == 0 ? false : shown.All(i => i.Include) ? true : shown.Any(i => i.Include) ? null : false;
    }

    // ---------- self-test hooks ----------

    internal void LoadSample(IEnumerable<MediaItem> sample, string status)
    {
        items.Clear();
        foreach (var it in sample) items.Add(it);
        UpdateCopyNotes();
        UpdateUi();
        Say(status);
    }

    internal void SelectForTest(int index) => List.SelectedItem = items[index];
    internal void ListViewForTest() => ListViewButton.IsChecked = true;
    internal void ShowSettingsForTest() => OpenSettings();
    internal void HideSettingsForTest() => SettingsOverlay.Visibility = Visibility.Collapsed;
    internal void ScrollToEndForTest()
    {
        SettingsScroll.ScrollToEnd();
        DetailBody.ScrollToEnd();
    }
    private double? wideFor;
    /// Screenshots are drawn at a fixed size whatever the build machine's screen allows the window to be.
    internal void LayoutForTest(double width)
    {
        wideFor = width;
        Responsive(width);
    }

    /// Wide: details on the right, poster above text. Narrow: details below the list, poster beside text.
    private void Responsive() => Responsive(ActualWidth);

    private void Responsive(double w)
    {
        PathsGrid.Columns = w >= 900 ? 2 : 1;
        FilterBox.Width = w >= 1100 ? 260 : 180;
        TargetColumn.Visibility = w >= 1050 ? Visibility.Visible : Visibility.Collapsed;

        var wide = w >= 1100;
        Grid.SetRow(Detail, wide ? 0 : 1);
        Grid.SetColumn(Detail, wide ? 1 : 0);
        Detail.Width = wide ? 390 : double.NaN;
        Detail.MaxHeight = wide ? double.PositiveInfinity : 300;
        // below the list there is no room to spare: the pane only shows up once a file is selected
        Detail.Visibility = wide || List.SelectedItem is not null ? Visibility.Visible : Visibility.Collapsed;
        Detail.Margin = wide ? new Thickness(12, 0, 0, 0) : new Thickness(0, 12, 0, 0);

        Grid.SetRow(DetailInfo, wide ? 1 : 0);
        Grid.SetColumn(DetailInfo, wide ? 0 : 1);
        Grid.SetColumnSpan(DetailInfo, wide ? 2 : 1);
        DetailPoster.Margin = wide ? new Thickness(0, 0, 0, 14) : new Thickness(0, 0, 16, 0);
        DetailPoster.VerticalAlignment = VerticalAlignment.Top;
    }
}
