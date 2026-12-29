using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ArchiveArchiver;

/// ArchiveArchiver.exe --selftest [sample-video]   -> exit code 0 = ok. Runs offline in a temp folder.
public static class SelfTest
{
    public static async Task Run(string? sampleVideo)
    {
        NameParser.SelfTest();
        MatcherTest();
        SeasonTest();
        LinkTest();
        Check(MediaItem.ToneOf("Eşleşti") == "ok" && MediaItem.ToneOf("Hata: zaman aşımı") == "error" && MediaItem.ToneOf("Bulunamadı") == "warn"
              && MediaItem.ToneOf("Taşınıyor…") == "busy" && MediaItem.ToneOf("Bitti, 2 hata var; Durum sütununa bak.") == "error", "durum renkleri");
        // native libmediainfo.dll must load from inside the single exe; Version stays empty if it didn't
        Check(!string.IsNullOrEmpty(new MediaInfo.MediaInfoWrapper(Environment.ProcessPath!, null).Version), "MediaInfo yüklenemedi");
        // an error page or a cut-off download served as image/* must be skipped, not drawn
        Check(!Organizer.Decodes(new byte[4096]) && !Organizer.Decodes("<html>503</html>"u8.ToArray()), "bozuk resim kabul edildi");
        // scope films are letterboxed (1920x800 is still a 1080p release), HDV is narrow (1440x1080), DVDs are 720 wide
        string[] res = [Organizer.Resolution(3840, 2160), Organizer.Resolution(3840, 1600), Organizer.Resolution(1920, 1080), Organizer.Resolution(1920, 800),
                        Organizer.Resolution(1440, 1080), Organizer.Resolution(1280, 534), Organizer.Resolution(720, 576)];
        Check(res.SequenceEqual(["4K", "4K", "1080p", "1080p", "1080p", "720p", "SD"]), "çözünürlük rozetleri: " + string.Join(", ", res));
        Check(Organizer.TmdbIdFrom("TMDb        : https://www.themoviedb.org/tv/1396\n") == (MediaKind.Series, 1396)   // Bilgi.txt of older versions
              && Organizer.TmdbIdFrom("IMDb        : https://www.imdb.com/title/tt0110912/") is null, "Bilgi.txt'den TMDb kimliği okunamadı");
        // API keys: encrypted for this user, plain text from older versions still read, foreign blobs come back empty
        Check(Settings.Unprotect(Settings.Protect("abc123")) == "abc123" && Settings.Protect("abc123").StartsWith("dpapi:")
              && Settings.Unprotect("abc123") == "abc123" && Settings.Unprotect("dpapi:AAAA") == "" && Settings.Protect("") == "", "DPAPI anahtar saklama");
        Check(Library.Score(["IMDb 8.6/10", "TMDb 8.5/10"]) == 8.6 && Library.Score(["Rotten Tomatoes 79%"]) == 7.9 && Library.Score(["Metacritic 74/100"]) == 7.4
              && Library.Score([]) is null, "kütüphane puanı");
        // a server in trouble is an error, not "no such film"
        Check(MetadataService.NoData(System.Net.HttpStatusCode.NotFound) && !MetadataService.NoData(System.Net.HttpStatusCode.ServiceUnavailable)
              && !MetadataService.NoData(System.Net.HttpStatusCode.TooManyRequests) && !MetadataService.NoData(System.Net.HttpStatusCode.Forbidden), "sunucu hatası 'bulunamadı' sayılıyor");
        // the daily limit isn't a bad key
        Check(MetadataService.OmdbRefusal("{\"Response\":\"False\",\"Error\":\"Request limit reached!\"}").Contains("sınırı")
              && MetadataService.OmdbRefusal("{\"Response\":\"False\",\"Error\":\"Invalid API key!\"}").Contains("geçersiz"), "OMDb'nin günlük sınırı anahtar hatası sayılıyor");
        // a tile's icon goes to disk and back: as transparent as it was
        var drawn = Organizer.SampleIcon(FakeArt("Deneme", 2020, 0.3), "Deneme", null);
        static byte[] Alpha(BitmapSource image)
        {
            var pixels = new byte[256 * 256 * 4];
            new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, 256 * 4, 0);
            return pixels.Where((_, i) => i % 4 == 3).ToArray();
        }
        Check(Organizer.Load(Organizer.Png(drawn), 256) is { PixelWidth: 256, PixelHeight: 256 } tile && Alpha(tile).SequenceEqual(Alpha(drawn)), "klasör ikonu önizlemesi diskten bozuk döndü");
        // without a logo the season's badge stays off the title, which is in the lower part
        static byte[] Below(BitmapSource image)
        {
            var pixels = new byte[256 * 108 * 4];
            image.CopyPixels(new Int32Rect(0, 148, 256, 108), pixels, 256 * 4, 0);
            return pixels;
        }
        var art = FakeArt("Deneme", 2020, 0.3);
        Check(Below(Organizer.SampleIcon(art, "Breaking Bad", 1)).SequenceEqual(Below(Organizer.SampleIcon(art, "Breaking Bad", null))), "sezon rozeti dizinin adını kapatıyor");
        Check(Organizer.DiscFolder(@"D:\Filmler\Heat (1995)\BDMV\STREAM\00001.m2ts") == @"D:\Filmler\Heat (1995)" && Organizer.DiscFolder(@"D:\Filmler\Heat.m2ts") is null, "Blu-ray klasörü tanınmadı");
        Check(SubtitleService.ImdbNumber("tt0110912") == "110912" && string.Join(",", SubtitleService.ParseLanguages("tr, EN ,tr")) == "tr,en", "altyazı parametreleri");
        // what an API answer may not decide: the kind of file written to disk, and where an image is loaded from
        Check(SubtitleService.Extension("Film.eng.ASS") == ".ass" && SubtitleService.Extension("Film.hta") == ".srt" && SubtitleService.Extension("Film.srt.exe") == ".srt"
              && SubtitleService.Extension(null) == ".srt", "indirilen altyazının uzantısı");
        Check(MetadataService.Web("http://assets.fanart.tv/a.jpg") == "https://assets.fanart.tv/a.jpg" && MetadataService.Web("https://x.org/a.jpg") == "https://x.org/a.jpg"
              && MetadataService.Web(@"\\sunucu\pay\a.jpg") is null && MetadataService.Web("file:///C:/a.jpg") is null && MetadataService.Web("N/A") is null, "resim adresi süzgeci");
        Check(Organizer.FolderName(new Meta { Title = "???", OriginalTitle = "...", TmdbId = 7 }) == "TMDb 7", "adı boş kalan klasör");
        Check(Updates.Parse("v1.10.2") == new Version(1, 10, 2) && Updates.Parse("v1.5.0-beta") is null && Updates.Parse(null) is null
              && !Updates.IsNewer(null), "sürüm etiketi okunamadı");
        Check(MainWindow.Licences() is var licences && licences.Contains("Ahmet Faruk Uzunkaya") && licences.Contains("MediaInfoLib"), "lisans metinleri exe'nin içinde değil");
        Check(Organizer.Above(@"E:\Dizi (2005)\Season 01\a.mkv", "E:").SequenceEqual([@"E:\Dizi (2005)\Season 01", @"E:\Dizi (2005)"])
              && !Organizer.Above(@"E:\Baska\a.mkv", @"E:\Arşiv").Any(), "temizlenecek klasörler: sürücünün kökü ya da kütüphane dışı");
        SettingsTest();
        await UndoGuardTest();
        await UndoRetryTest();
        await UndoMovedLibraryTest();
        KnownFolderTest();
        await TidyTest();
        DiscImageTest();
        DiscMenuTest();
        await NoIconTest();
        await SubtitleFilesTest();
        await MoverTest();
        UiSmokeTest();
        if (sampleVideo is null) return;

        var root = Path.Combine(Path.GetTempPath(), "arsivci-test-" + Guid.NewGuid().ToString("N")[..6]);
        var src = Directory.CreateDirectory(Path.Combine(root, "indirilenler")).FullName;
        var lib = Path.Combine(root, "arsiv");
        try
        {
            var video = Path.Combine(src, "Deadpool.2016.1080p.BluRay.mp4");
            File.Copy(sampleVideo, video);
            File.WriteAllText(Path.Combine(src, "Deadpool.2016.1080p.BluRay.tr.srt"), "1\n00:00:01,000 --> 00:00:02,000\nMerhaba\n");

            var meta = new Meta { Title = "Deadpool", OriginalTitle = "Deadpool", Year = 2016, Overview = "Çılgın paralı asker ğüşiöç <x>.", Genres = ["Aksiyon"], TmdbId = 293660 };
            var it = new MediaItem { SourcePath = video, Parsed = NameParser.Parse(video), Meta = meta };
            it.TargetPath = Organizer.Target(it, lib);
            var log = Path.Combine(root, "log.txt");

            // move: video + subtitle go into the folder with their names untouched, source gone, logged
            await Organizer.Move(it, log);
            var dir = Path.Combine(lib, "Deadpool (2016)");
            Check(File.Exists(Path.Combine(dir, "Deadpool.2016.1080p.BluRay.mp4")), "video taşınmadı ya da adı değişti");
            Check(File.Exists(Path.Combine(dir, "Deadpool.2016.1080p.BluRay.tr.srt")), "altyazı taşınmadı ya da adı değişti");
            Check(!File.Exists(video), "kaynak hâlâ duruyor");
            Check(File.ReadAllLines(log).Length == 2, "kayıt dosyası eksik");

            // never overwrite
            File.Copy(sampleVideo, video);
            var dup = new MediaItem { SourcePath = video, Parsed = it.Parsed, Meta = meta, TargetPath = it.TargetPath };
            var threw = false;
            try { await Organizer.Move(dup, log); } catch (IOException) { threw = true; }
            Check(threw && File.Exists(video), "var olan dosyanın üzerine yazdı");

            // decorate: icon, desktop.ini, Bilgi.html with MediaInfo data, the printable DVD and Blu-ray covers
            FakePoster(Path.Combine(dir, "folder.jpg"));
            Check(Organizer.Decodes(File.ReadAllBytes(Path.Combine(dir, "folder.jpg"))), "sağlam resim reddedildi");
            await Organizer.Decorate(dir, meta, null);
            var ico = File.ReadAllBytes(Path.Combine(dir, "folder.ico"));
            Check(ico[0] == 0 && ico[2] == 1 && ico[4] == 6, "ico başlığı bozuk");
            Check(File.GetAttributes(Path.Combine(dir, "desktop.ini")).HasFlag(FileAttributes.System), "desktop.ini sistem değil");
            Check(File.ReadAllText(Path.Combine(dir, "desktop.ini")).Contains("IconResource=folder.ico"), "desktop.ini ikon satırı yok");
            Check(File.GetAttributes(dir).HasFlag(FileAttributes.ReadOnly), "klasör salt okunur değil");
            var info = File.ReadAllText(Path.Combine(dir, "Bilgi.html"));
            Check(info.Contains("<dt>Video</dt>") && info.Contains("ğüşiöç") && info.Contains("tr.srt") && info.Contains("kapak-dvd.jpg") && info.Contains("kapak-bluray.jpg"), "Bilgi.html eksik:\n" + info);
            Check(info.Contains("&lt;x&gt;") && !info.Contains("<x>"), "Bilgi.html API metnini kaçışsız yazdı");
            Check(Organizer.TmdbIdFrom(info) == (MediaKind.Movie, 293660), "İkonları yenile Bilgi.html'den TMDb kimliğini okuyamaz");
            // 273x183 mm and 269x148 mm at 300 dpi
            foreach (var (file, w, h) in new[] { ("kapak-dvd.jpg", 3224, 2161), ("kapak-bluray.jpg", 3177, 1748) })
            {
                var cover = BitmapFrame.Create(new MemoryStream(File.ReadAllBytes(Path.Combine(dir, file))));
                Check(cover.PixelWidth == w && cover.PixelHeight == h && Math.Round(cover.DpiX) == 300,
                      $"{file} {w}x{h} / 300 dpi değil: {cover.PixelWidth}x{cover.PixelHeight} {cover.DpiX} dpi");
            }
            await Organizer.Decorate(dir, meta, null);   // second run must overwrite its own hidden files fine
            Check(Sidecar.Read(dir) is { TmdbId: 293660, Kind: "movie" } sc && sc.Badges.Count > 0
                  && File.GetAttributes(Path.Combine(dir, Sidecar.FileName)).HasFlag(FileAttributes.Hidden), "gizli .arsivci.json yazılmadı");
            Check(Sidecar.TmdbIdOf(dir) == (MediaKind.Movie, 293660), "İkonları yenile kimliği .arsivci.json'dan okuyamıyor");
            var page = File.ReadAllText(Library.WritePage(lib)!);
            Check(page.Contains("Deadpool") && page.Contains("ğüşiöç") && !page.Contains("<x>") && page.Contains("Deadpool%20%282016%29/folder.jpg"), "Kütüphane.html:\n" + page[..Math.Min(page.Length, 400)]);
            Check(Library.Existing(dir, it.Parsed).Count == 1, "kütüphanedeki kopya bulunamadı");

            // collections: a film of a TMDb collection goes one folder deeper, only when asked
            var lotr = new MediaItem { SourcePath = @"C:\x\LOTR.2001.mkv", Parsed = NameParser.ParseName("LOTR.2001"),
                                       Meta = new Meta { Title = "Yüzük Kardeşliği", OriginalTitle = "The Lord of the Rings: The Fellowship of the Ring", Year = 2001, CollectionName = "Yüzüklerin Efendisi Serisi" } };
            Check(Organizer.Target(lotr, @"D:\Arşiv", collections: true) == @"D:\Arşiv\Yüzüklerin Efendisi Serisi\The Lord of the Rings - The Fellowship of the Ring (2001)\LOTR.2001.mkv"
                  && Organizer.Target(lotr, @"D:\Arşiv") == @"D:\Arşiv\The Lord of the Rings - The Fellowship of the Ring (2001)\LOTR.2001.mkv", "koleksiyon klasörü: " + Organizer.Target(lotr, @"D:\Arşiv", true));

            // disc with one movie: play it directly
            Organizer.PrepareDisc(lib);
            var inf = File.ReadAllText(Path.Combine(lib, "autorun.inf"));
            Check(inf.Contains("shellexecute=\"Deadpool (2016)\\Deadpool.2016.1080p.BluRay.mp4\"") && inf.Contains("icon=autorun.ico"), "autorun.inf:\n" + inf);

            // disc with two movies: poster menu
            var second = Directory.CreateDirectory(Path.Combine(lib, "Avatar (2009)")).FullName;
            File.Copy(sampleVideo, Path.Combine(second, "Avatar (2009).mp4"));
            Organizer.PrepareDisc(lib);
            Check(File.ReadAllText(Path.Combine(lib, "autorun.inf")).Contains("shellexecute=\"menu.hta\""), "menü autorun'a yazılmadı");
            Check(File.ReadAllText(Path.Combine(lib, "menu.hta")).Contains("Avatar (2009)"), "menüde film yok");

            // undo: the last run goes back, the folder Decorate made goes away, and the run can't be undone twice
            var src2 = Directory.CreateDirectory(Path.Combine(root, "geri")).FullName;
            var lib2 = Path.Combine(root, "arsiv2");
            var ulog = Path.Combine(root, "geri.txt");
            File.WriteAllText(ulog, "2020-01-01 10:00\tC:\\eski\\a.mkv\tC:\\yeni\\a.mkv\n");   // from before runs were marked: never undone
            var back = Path.Combine(src2, "Deadpool.2016.mp4");
            File.Copy(sampleVideo, back);
            var ui = new MediaItem { SourcePath = back, Parsed = NameParser.Parse(back), Meta = meta };
            ui.TargetPath = Organizer.Target(ui, lib2);
            Organizer.StartRun(ulog);
            await Organizer.Move(ui, ulog);
            var udir = Path.GetDirectoryName(ui.TargetPath)!;
            var downloaded = Path.Combine(udir, "Deadpool.2016.tr.srt");   // as if OpenSubtitles had delivered it
            File.WriteAllText(downloaded, "1\n00:00:01,000 --> 00:00:02,000\nMerhaba\n");
            Organizer.LogMade(ulog, downloaded);
            Check(Organizer.SubtitleLanguages(ui.TargetPath, ["tr", "en"]).SetEquals(["tr"]), "Türkçe altyazı dosyası tanınmadı");
            FakePoster(Path.Combine(udir, "folder.jpg"));
            await Organizer.Decorate(udir, meta, null);
            var run = Organizer.LastRun(ulog);
            Check(run is { Moves.Count: 1, Created.Count: 1 }, "son çalıştırma kayıttan okunamadı");
            var undo = await Organizer.Undo(ulog, lib2, run!.Value.Id, run.Value.Moves, run.Value.Created);
            Check(undo is { Skipped.Count: 0, Failed.Count: 0, Leftover.Count: 0 } && File.Exists(back) && !Directory.Exists(udir), "geri alma dosyayı döndürmedi ya da klasörü silmedi");
            Check(Organizer.LastRun(ulog) is null, "aynı çalıştırma iki kez geri alınabiliyor");
        }
        finally { Wipe(root); }
    }

    /// ArchiveArchiver.exe --deneme   -> the real window on a throwaway setup: its own settings.json (API keys copied from
    /// the real one, which is only read), source and library under %TEMP%\arsivci-deneme, rebuilt on every start.
    /// Uygula / Geri al / Disk hazırla only ever see these copies.
    public static void Sandbox()
    {
        var real = Settings.Load();
        var root = Path.Combine(Path.GetTempPath(), "arsivci-deneme");
        if (Directory.Exists(root)) Wipe(root);
        var src = Directory.CreateDirectory(Path.Combine(root, "indirilenler")).FullName;
        foreach (var name in SandboxFiles)
        {
            var path = Path.Combine(src, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!Organizer.IsVideo(path)) File.WriteAllText(path, "1\n00:00:01,000 --> 00:00:02,000\nMerhaba\n");
            else if (File.Exists(SampleVideo)) File.Copy(SampleVideo, path);
            else File.WriteAllBytes(path, new byte[4096]);   // still a "video" to the scanner, MediaInfo just finds nothing
        }
        Settings.FilePath = Path.Combine(root, "settings.json");
        new Settings
        {
            TmdbKey = real.TmdbKey, OmdbKey = real.OmdbKey, FanartKey = real.FanartKey, Language = real.Language,
            SourcePath = src, LibraryPath = Path.Combine(root, "arsiv"),
        }.Save();
    }

    private const string SampleVideo = @"C:\WINDOWS\SystemApps\Microsoft.Windows.CloudExperienceHost_cw5n1h2txyewy\media\oobe-intro.mp4";

    // One file per case worth seeing in the window. Paths are relative to the fake Downloads folder.
    private static readonly string[] SandboxFiles =
    [
        "Inception.2010.1080p.BluRay.x264.mkv",                     // clean match -> Eşleşti
        "Inception.2010.1080p.BluRay.x264.tr.srt",                  // subtitle travels with its video
        "Dune 1984.mp4",                                            // remake, year decides -> Kontrol et if it picks 2021
        "Breaking.Bad.S01E01.720p.mkv",                             // series episode -> Show/Season 01
        "Breaking.Bad.S01E02.720p.mkv",                             // second episode shares the match
        @"Filmler\12 Monkeys\12.Monkeys.1995.DVDRip.avi",           // nested folder, number in title
        "Asdfghjkl Qwerty 2031.mp4",                                // nothing on TMDb -> Bulunamadı
        "Avatar.mkv",                                               // no year, sequels exist -> still the 2009 film
        "Avatar.sample.mkv",                                        // small "sample" file -> Tara skips it
        "Breaking.Bad.S02E05.720p.mkv",                             // other season -> Season 02 next to Season 01
        "Yeşil.Yol.1999.mkv",                                       // Turkish title (The Green Mile), ş in the name
        "Kurtlar Vadisi Irak 2006.avi",                             // Turkish film, dotless ı
        "Dune.mkv",                                                 // 1984 or 2021? -> Kontrol et; and the next one's subtitle isn't its own
        "Dune.Part.Two.2024.mkv",
        "Dune.Part.Two.2024.tr.srt",
        @"Arrival.2016.1080p\Arrival.2016.1080p.mkv",               // subtitles in a Subs folder go along
        @"Arrival.2016.1080p\Subs\2_English.srt",
        "Leyla ile Mecnun 1.Sezon 3.Bölüm.mp4",                      // Turkish episode name -> Season 01
        "Kurtlar Vadisi 12. Bölüm.mp4",                              // no season in the name -> worked out from TMDb's counts, Kontrol et
        "Kurtlar Vadisi 97. Bölüm.mp4",                              // ...so this one is not in season 1
        "Dark.203.mkv",                                             // reads as a film -> season 2, Kontrol et
        "Avatar.3D.2009.HSBS.mkv",                                  // the tag is left out when no film is called that
        @"Breaking Bad\Season 3\Disc 1\S03E01.mkv",                // "Disc 1" and "1080p" are no shows
        @"Heat (1995)\1080p\film.mkv",
        "Battlestar.Galactica.1978.S01E01.mkv",                     // two shows of the same name
        "Battlestar.Galactica.2003.S01E01.mkv",
        @"Gibi\1. Sezon\Bölüm 3.mp4",                               // a bare number in a season folder is an episode
        @"Gladiator (2000)\film.mkv",                               // the folder knows the title
        @"Heat (1995)\BDMV\STREAM\00001.m2ts",                      // a Blu-ray copied as folders -> left alone
        "Wonder Woman 1984.mkv",                                    // the year is part of the title
        "(2010) Inception.720p.mkv",                                // the year comes first; also a copy of the first file
        "Fight Club - Dövüş Kulübü (1999).mkv",                     // the title in two languages
        "Lost.1x1.avi",
        "Se7en (Yedi) 1995.mkv",                                    // the other language in brackets
        "Band.of.Brothers.Part.01.mkv",                             // reads as a film, is a series -> Kontrol et
        "Friends.S01E01-E02.mkv",                                   // two episodes in a file; one of them is there twice -> Kopya
        "Friends.S01E02.mkv",
        @"Game of Thrones\Season 1\Winter Is Coming.mkv",           // an episode by its folder only
        "Gladyator.2000.CD1.avi",                                   // two parts of one film -> no Kopya
        "Gladyator.2000.CD2.avi",
        "Kurulum.iso",                                              // not a film disc -> skipped, the log says so
    ];

    /// Decorate marks folders read-only and desktop.ini system/hidden; clear that or Delete refuses.
    private static void Wipe(string root)
    {
        foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)) File.SetAttributes(d, FileAttributes.Directory);
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    /// Real TMDb results (tr-TR) for files that the first version matched wrongly.
    private static void MatcherTest()
    {
        Candidate C(string t, string o, int y, double pop) => new(MediaKind.Movie, t, o, y, 1, null, pop, null, "");
        string Pick(string file, params Candidate[] cs) => Matcher.PickBest(cs, NameParser.ParseName(file))!.OriginalTitle;

        Check(Pick("12 Monkeys", C("Short cuts : L'Armée des 12 singes", "Short cuts : L'Armée des 12 singes", 2026, 0.9),
                                 C("12 Maymun", "Twelve Monkeys", 1995, 20.6)) == "Twelve Monkeys", "12 Monkeys");
        Check(Pick("101 Dalmatians", C("101 Dalmatians Christmas", "101 Dalmatians Christmas", 1998, 1.6),
                                     C("101 Dalmaçyalı", "101 Dalmatians", 1996, 18.2)) == "101 Dalmatians", "101 Dalmatians");
        Check(Pick("6 Super Kahraman", C("Büyük Kahraman", "Big Hero", 2010, 50),
                                       C("6 Süper Kahraman", "Big Hero 6", 2014, 39.6)) == "Big Hero 6", "Süper ~ Super");
        Check(Pick("Avatar.2009.1080p", C("Avatar: Suyun Yolu", "Avatar: The Way of Water", 2022, 300),
                                        C("Avatar", "Avatar", 2009, 100)) == "Avatar", "yıl popülerliği yenmeli");

        bool Sure(string file, Candidate c) => Matcher.Confident(c, NameParser.ParseName(file));
        Check(Sure("Inception", C("Başlangıç", "Inception", 2010, 30)), "yılsız tam ad güvenilir olmalı");
        Check(Sure("Amelie 2001", C("Amelie", "Le Fabuleux Destin d'Amélie Poulain", 2001, 20)), "aynı yıl güvenilir olmalı");
        Check(!Sure("Dune 1984", C("Dune: Çöl Gezegeni", "Dune", 2021, 90)), "yeniden çevrim (yıl tutmuyor) işaretlenmeli");
        Check(!Sure("Avatar", C("Avatar: Suyun Yolu", "Avatar: The Way of Water", 2022, 300)), "yılsız devam filmi işaretlenmeli");

        // namesakes: without a year nobody can tell, with one there is nothing to ask; unheard-of shorts don't count
        Candidate V(string t, int y, double pop, int votes) => C(t, t, y, pop) with { TmdbId = y, Votes = votes };
        Candidate[] dune = [V("Dune", 2021, 60, 13000), V("Dune", 1984, 12, 3200), V("Dune", 2020, 0.4, 3)];
        bool Clear(string file, params Candidate[] all) => Matcher.Confident(Matcher.PickBest(all, NameParser.ParseName(file))!, NameParser.ParseName(file), all);
        Check(!Clear("Dune", dune), "aynı adlı iki filmden biri sorulmadan seçildi");
        Check(Clear("Dune 1984", dune) && Clear("Dune 2021", dune), "yılı yazan film boşuna işaretlendi");
        Check(Clear("Dune", dune[0], dune[2]), "bilinmeyen bir kısa film yüzünden işaretlendi");
        Check(!Clear("Dune", C("Dune", "Dune", 2021, 0), C("Dune", "Dune", 1984, 0) with { TmdbId = 2 }), "OMDb'de aynı adlı film işaretlenmedi");

        // a year that belongs to the title, a title in two languages
        bool Else(string file, Candidate c) => NameParser.ParseName(file).Others().Any(o => o.IsEpisode == (c.Kind == MediaKind.Series) && Matcher.Fits(c, o));
        Check(Else("Wonder Woman 1984", C("Wonder Woman 1984", "Wonder Woman 1984", 2020, 50)) && Else("2001 - A Space Odyssey", C("2001: Uzay Macerası", "2001: A Space Odyssey", 1968, 40))
              && Else("Fight Club - Dövüş Kulübü (1999)", C("Dövüş Kulübü", "Fight Club", 1999, 60)), "başlıktaki yıl ya da iki dilli ad tanınmadı");
        Check(!Else("Fight Club - Dövüş Kulübü (1999)", C("Dövüş Kulübü", "Fight Club", 2020, 1)) && !Else("Batman - Başlangıç", C("Batman", "Batman", 1989, 40)), "adın yarısı yeterli sayıldı");

        Check(Else("Se7en (Yedi) 1995", C("Yedi", "Se7en", 1995, 60)) && Else("Leon (Uzun Versiyon)", C("Leon", "Léon", 1994, 60)) && Else("1. Iron Man (2008)", C("Demir Adam", "Iron Man", 2008, 60))
              && Else("Band.of.Brothers.Part.01", C("Band of Brothers", "Band of Brothers", 2001, 60) with { Kind = MediaKind.Series }), "parantezli, sıra numaralı ya da bölüm olan ad tanınmadı");
        Check(!Else("12 Monkeys", C("Monkeys", "Monkeys", 2010, 1)) && !Else("Batman (Başlangıç)", C("Başlangıç", "Inception", 2010, 60)), "yılı olmayan adın bir parçası yeterli sayıldı");

        string Key(string file) => new MediaItem { SourcePath = file, Parsed = NameParser.ParseName(file) }.GroupKey;
        Check(Key("Battlestar.Galactica.1978.S01E01") != Key("Battlestar.Galactica.2003.S01E01") && Key("Battlestar.Galactica.2003.S01E01") == Key("Battlestar.Galactica.2003.S02E05"),
              "aynı adlı iki dizi tek eşleşmeye düştü");
    }

    /// Episodes whose files don't name the season, and what stays picked when a title is fetched again.
    private static void SeasonTest()
    {
        var show = new Meta { Kind = MediaKind.Series, Title = "Kurtlar Vadisi", SeasonEpisodes = new() { [0] = 4, [1] = 55, [2] = 28, [3] = 14, [4] = 0 } };
        Check(show.Locate(1) == (1, 1) && show.Locate(55) == (1, 55) && show.Locate(56) == (2, 1) && show.Locate(97) == (3, 14), "bölüm sayısından sezon bulunamadı");
        Check(show.Locate(99) == (3, 16), "TMDb'de henüz olmayan bölüm son sezona gitmedi: " + show.Locate(99));
        var dark = new Meta { SeasonEpisodes = new() { [1] = 10, [2] = 8, [3] = 8 } };
        Check(dark.Locate(101) == (1, 1) && dark.Locate(203) == (2, 3) && dark.Locate(26) == (3, 8), "203, 2. sezonun 3. bölümü sayılmadı");
        Check(new Meta().Locate(5) is null, "bölüm sayısı bilinmeden sezon uyduruldu");
        Check(show.InSeason(3, 97) == 14 && show.InSeason(3, 5) == 5 && dark.InSeason(2, 203) == 3 && new Meta().InSeason(1, 7) == 7, "altyazı için sezon içi bölüm numarası");

        MediaItem Of(string file, int season) => new() { SourcePath = file, Parsed = NameParser.ParseName(file) with { Season = season }, Meta = show };
        Check(Of("Kurtlar Vadisi 97. Bölüm", 3).KindText == "Dizi · S03E14" && Of("Kurtlar Vadisi S02E01-E02", 2).KindText == "Dizi · S02E01-E02", "sezon içi bölüm yazısı: " + Of("Kurtlar Vadisi 97. Bölüm", 3).KindText);

        var old = new Meta { Backdrops = ["b1", "b2"], SeasonPosters = new() { [1] = ["s1", "s2"] } };
        old.Picked[-1] = "b2";
        old.Picked[1] = "s2";
        var again = new Meta { Backdrops = ["b1", "b2"], SeasonPosters = new() { [1] = ["s1", "s2"] } };
        again.KeepPicked(old);
        Check(again.Art(null).SequenceEqual(["b2", "b1"]) && again.Art(1).SequenceEqual(["s2", "s1"]), "dil değişince seçilen ikon resmi unutuldu");

        // a subtitle for one episode ends halfway through a file with two
        using var answer = System.Text.Json.JsonDocument.Parse("""
            {"data":[{"attributes":{"language":"tr","download_count":900,"files":[{"file_id":1}]}},
                     {"attributes":{"language":"tr","download_count":3,"moviehash_match":true,"files":[{"file_id":2}]}},
                     {"attributes":{"language":"en","download_count":9,"files":[{"file_id":3}]}}]}
            """);
        Check(SubtitleService.Pick(answer.RootElement, ["tr", "en"], exact: true) == (2, "tr") && SubtitleService.Pick(answer.RootElement, ["en"], exact: true) is null
              && SubtitleService.Pick(answer.RootElement, ["en"]) == (3, "en"), "iki bölümlük dosyaya tek bölümün altyazısı seçildi");

        const long gb = 1L << 30;
        Check(FileMover.Holds(4 * gb - 1, "FAT32") && !FileMover.Holds(4 * gb, "FAT32") && FileMover.Holds(50 * gb, "NTFS") && FileMover.Holds(50 * gb, "exFAT"), "FAT32'nin 4 GB sınırı");
    }

    /// What may be pasted into the search box in place of a name.
    private static void LinkTest()
    {
        MetadataService.Link Film(int id) => new(MediaKind.Movie, id, null);
        foreach (var (text, want) in new (string, MetadataService.Link?)[]
        {
            ("https://www.themoviedb.org/movie/27205-inception?language=tr-TR", Film(27205)),
            ("  themoviedb.org/movie/27205  ", Film(27205)),
            ("https://www.themoviedb.org/tv/1396-breaking-bad/season/2", new(MediaKind.Series, 1396, null)),
            ("https://www.imdb.com/title/tt1375666/?ref_=nv_sr_1", new(MediaKind.Movie, null, "tt1375666")),
            ("https://m.imdb.com/tr/title/tt1375666", new(MediaKind.Movie, null, "tt1375666")),
            ("tt1375666", new(MediaKind.Movie, null, "tt1375666")),
            ("Avatar 2009", null), ("tt12", null), ("https://www.themoviedb.org/collection/86311", null), ("https://www.imdb.com/name/nm0634240/", null),
        })
            Check(MetadataService.ReadLink(text) == want, $"bağlantı yanlış okundu: {text}");
    }

    /// Cross-drive moves without a second drive: force the copy path, then check bytes, progress, cancel and no-overwrite.
    private static async Task MoverTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-tasi-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        FileMover.AlwaysCopy = true;
        try
        {
            var data = new byte[40 << 20];
            new Random(1).NextBytes(data);
            var src = Path.Combine(root, "a.mkv");
            File.WriteAllBytes(src, data);
            var dst = Path.Combine(root, "hedef", "a.mkv");
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            var reports = new List<long>();
            await FileMover.Move(src, dst, verifyHash: true, progress: new Sync(reports.Add));
            Check(!File.Exists(src) && File.ReadAllBytes(dst).AsSpan().SequenceEqual(data) && !File.Exists(dst + FileMover.PartSuffix), "kopyalayarak taşıma bozuk");
            Check(reports.Count >= 2 && reports[^1] == data.Length, "taşıma ilerlemesi bildirilmedi");

            File.WriteAllBytes(src, [1, 2, 3]);
            var threw = false;
            try { await FileMover.Move(src, dst); } catch (IOException) { threw = true; }
            Check(threw && File.Exists(src) && new FileInfo(dst).Length == data.Length, "kopyalarken üzerine yazdı");

            // a read-only source (copied off a disc) moves too, past the half-copy an earlier crash left behind
            var ro = Path.Combine(root, "r.mkv");
            var roDst = Path.Combine(root, "hedef", "r.mkv");
            File.WriteAllBytes(ro, [1, 2, 3]);
            File.SetAttributes(ro, FileAttributes.ReadOnly);
            File.WriteAllBytes(roDst + FileMover.PartSuffix, [9]);
            await FileMover.Move(ro, roDst);
            Check(!File.Exists(ro) && File.ReadAllBytes(roDst).AsSpan().SequenceEqual(new byte[] { 1, 2, 3 }) && !File.Exists(roDst + FileMover.PartSuffix), "salt okunur kaynak taşınamadı");

            // a source that can't be deleted (open in a player): one file stays, not two
            var held = Path.Combine(root, "h.mkv");
            File.WriteAllBytes(held, [1, 2, 3]);
            threw = false;
            using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
                try { await FileMover.Move(held, Path.Combine(root, "hedef", "h.mkv")); } catch (IOException) { threw = true; }
            Check(threw && File.Exists(held) && !File.Exists(Path.Combine(root, "hedef", "h.mkv")), "silinemeyen kaynak iki kopya bıraktı");

            var big = Path.Combine(root, "b.mkv");
            File.WriteAllBytes(big, new byte[96 << 20]);
            var cts = new CancellationTokenSource();
            var cancelled = false;
            try { await FileMover.Move(big, Path.Combine(root, "hedef", "b.mkv"), progress: new Sync(b => { if (b < 96 << 20) cts.Cancel(); }), ct: cts.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && File.Exists(big) && !File.Exists(Path.Combine(root, "hedef", "b.mkv")) && !File.Exists(Path.Combine(root, "hedef", "b.mkv" + FileMover.PartSuffix)),
                  "durdurunca kaynak kalmalı, yarım kopya silinmeli");

            var zeros = Path.Combine(root, "z.mkv");
            File.WriteAllBytes(zeros, new byte[131072]);
            Check(SubtitleService.MovieHash(zeros) == "0000000000020000", "OpenSubtitles özeti: " + SubtitleService.MovieHash(zeros));
        }
        finally
        {
            FileMover.AlwaysCopy = false;
            Wipe(root);
        }
    }

    /// A log written by someone else must not make Geri al delete or move anything but this library's videos and subtitles.
    private static async Task UndoGuardTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-geri-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            var lib = Directory.CreateDirectory(Path.Combine(root, "arsiv")).FullName;
            string Make(string rel) { var p = Path.Combine(root, rel); File.WriteAllText(p, "x"); return p; }
            var outside = Make("disarida.srt");          // a subtitle, but not in the library
            var notes = Make(@"arsiv\notlar.txt");       // in the library, but not a subtitle
            var video = Make("ozel.mp4");                // a video, but not in the library
            var tool = Make(@"arsiv\arac.exe");          // in the library, but not a video
            var mine = Make(@"arsiv\Film.tr.srt");
            var skipped = (await Organizer.Undo(Path.Combine(root, "log.txt"), lib, "x",
                [(Path.Combine(root, "calinan.mp4"), video), (Path.Combine(root, "calisan.exe"), tool), (Path.Combine(root, "b.mp4"), Path.Combine(lib, "..", "ozel.mp4"))],
                [outside, notes, mine])).Skipped;
            Check(skipped.Count == 5 && File.Exists(outside) && File.Exists(notes) && File.Exists(video) && File.Exists(tool) && !File.Exists(mine),
                  "geri alma kütüphane dışına dokundu: " + string.Join(", ", skipped));
        }
        finally { Wipe(root); }
    }

    /// One file that can't go back (open in a player) must neither stop the others nor use up the undo.
    private static async Task UndoRetryTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-tekrar-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            var lib = Path.Combine(root, "arsiv");
            var log = Path.Combine(root, "log.txt");
            string Old(string name) => Path.Combine(root, "eski", name);
            string New(string name) => Path.Combine(lib, Path.GetFileNameWithoutExtension(name), name);
            void Moved(string name)   // as Uygula leaves it: the file in the library, a line in the log
            {
                Directory.CreateDirectory(Path.GetDirectoryName(New(name))!);
                File.WriteAllText(New(name), name);
                File.AppendAllText(log, $"2026-01-01 10:00\t{Old(name)}\t{New(name)}{Environment.NewLine}");
            }
            async Task<Organizer.UndoResult> Undo()
            {
                var r = Organizer.LastRun(log)!.Value;
                return await Organizer.Undo(log, lib, r.Id, r.Moves, r.Created);
            }

            Organizer.StartRun(log);
            Moved("once.mkv");
            Organizer.StartRun(log);
            foreach (var n in new[] { "a.mkv", "b.mkv", "c.mkv" }) Moved(n);
            using (new FileStream(New("b.mkv"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var first = await Undo();
                Check(first is { Failed.Count: 1, Skipped.Count: 0 } && File.Exists(Old("a.mkv")) && File.Exists(Old("c.mkv")) && File.Exists(New("b.mkv")),
                      "açık bir dosya öteki dosyaların geri alınmasını engelledi");
            }
            Check(Organizer.LastRun(log) is { Retry: true, Moves: [var left] } && left.To == New("b.mkv"), "geri alınamayan dosya yeniden denenemiyor");
            Check(await Undo() is { Failed.Count: 0 } && File.Exists(Old("b.mkv")) && !Directory.Exists(Path.GetDirectoryName(New("b.mkv"))), "ikinci geri alma dosyayı döndürmedi");
            Check(Organizer.LastRun(log) is { Retry: false, Moves: [var before] } && before.To == New("once.mkv"), "geri alma bir önceki çalıştırmaya geçmedi");
            Organizer.Forget(log, Organizer.LastRun(log)!.Value.Id);
            Check(Organizer.LastRun(log) is null && File.Exists(New("once.mkv")), "bırakılan çalıştırma hâlâ geri alınmak isteniyor");
        }
        finally { Wipe(root); }
    }

    /// The library's drive has another letter than when the log was written; and an undo that moves nothing, or is stopped
    /// before it starts, isn't used up.
    private static async Task UndoMovedLibraryTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-surucu-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            var lib = Path.Combine(root, "arsiv");
            var log = Path.Combine(root, "log.txt");
            var film = Path.Combine(lib, "Dune (1984)", "Dune.mkv");
            var sub = Path.Combine(lib, "Dune (1984)", "Dune.tr.srt");
            Directory.CreateDirectory(Path.GetDirectoryName(film)!);
            File.WriteAllText(film, "film");
            File.WriteAllText(sub, "indirilen");
            var old = Path.Combine(root, "eski", "Dune.mkv");

            // a letter this PC doesn't use stands for the one the drive had then
            var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
            var letter = "QXYWVUTSRPONMLKJIHGFED".First(c => !used.Contains(c));
            string Then(string path) => letter + path[1..];
            Organizer.StartRun(log);
            File.AppendAllText(log, $"2026-01-01 10:00\t{Then(old)}\t{Then(film)}{Environment.NewLine}");
            Organizer.LogMade(log, Then(sub));

            async Task<Organizer.UndoResult> Undo(string library, CancellationToken ct = default)
            {
                var r = Organizer.LastRun(log)!.Value;
                return await Organizer.Undo(log, library, r.Id, r.Moves, r.Created, null, ct);
            }
            var elsewhere = Directory.CreateDirectory(Path.Combine(root, "baska")).FullName;   // none of the run's files are here
            Check(await Undo(elsewhere) is { Back.Count: 0, Stopped: false } && Organizer.LastRun(log) is { Retry: true, Moves.Count: 1 }, "hiçbir dosya dönmediği hâlde geri alma hakkı bitti");
            Check(await Undo(lib, new CancellationToken(true)) is { Back.Count: 0, Stopped: true } && File.Exists(film) && Organizer.LastRun(log) is not null, "durdurulan geri alma kayboldu");

            File.WriteAllText(sub, "indirilen");
            var done = await Undo(lib);
            Check(done is { Back.Count: 1, Skipped.Count: 0, Failed.Count: 0 } && File.Exists(old) && !File.Exists(sub) && !Directory.Exists(Path.GetDirectoryName(film)),
                  "sürücü harfi değişince geri alma çalışmadı: " + string.Join(", ", done.Skipped.Concat(done.Failed.Select(f => f.Why))));
            Check(Organizer.LastRun(log) is null, "biten geri alma yeniden sunuluyor");
        }
        finally { Wipe(root); }
    }

    /// Scanning a library that is already in order: its folders say what the files are, not only the files' names.
    private static void KnownFolderTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-bilinen-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            void Folder(string name, Meta m) => Sidecar.Update(Directory.CreateDirectory(Path.Combine(root, name)).FullName, m, [], season: false);
            Folder("Dune (1984)", new Meta { Title = "Dune", OriginalTitle = "Dune", Year = 1984, TmdbId = 841 });
            Folder("The Office (2005)", new Meta { Kind = MediaKind.Series, Title = "The Office", OriginalTitle = "The Office", Year = 2005, TmdbId = 2316 });
            (ParsedName Parsed, Candidate? Known) See(string rel) => Library.Recognize(Path.Combine(root, rel), Sidecar.Known);

            Check(See(@"Dune (1984)\Dune.mkv") is { Known: { TmdbId: 841, Kind: MediaKind.Movie }, Parsed: { Title: "Dune", Year: 1984, IsEpisode: false } }, "düzeltilmiş film yeniden taramada unutuldu");
            Check(See(@"Dune (1984)\Dune.1x05.mkv") is { Known.TmdbId: 841, Parsed.IsEpisode: false }, "film klasöründeki dosya dizi sayıldı");
            Check(See(@"The Office (2005)\Season 02\The.Office.S01E05.mkv") is { Known.TmdbId: 2316, Parsed: { Season: 2, Episode: 5 } }, "düzeltilmiş sezon unutuldu");
            var pilot = See(@"The Office (2005)\Season 01\Pilot.mkv");
            Check(pilot is { Known.TmdbId: 2316, Parsed: { Season: 1, Episode: null } }, "bölüm numarası olmayan dizi dosyası film sayıldı");
            Check(See(@"Yeni\Dune.mkv") is { Known: null, Parsed.Title: "Dune" }, "düzenlenmemiş klasör tanındı");

            // both stay where they are
            foreach (var (rel, title, year) in new[] { (@"Dune (1984)\Dune.mkv", "Dune", 1984), (@"The Office (2005)\Season 01\Pilot.mkv", "The Office", 2005) })
            {
                var (parsed, known) = See(rel);
                var it = new MediaItem { SourcePath = Path.Combine(root, rel), Parsed = parsed, Known = known, Meta = new Meta { Kind = known!.Kind, Title = title, OriginalTitle = title, Year = year } };
                Check(Organizer.Target(it, root) == it.SourcePath, "düzenli dosya başka yere gidiyor: " + Organizer.Target(it, root));
            }
            Check(new MediaItem { SourcePath = "Pilot.mkv", Parsed = pilot.Parsed }.KindText == "Dizi · S01", "bölümsüz dizi yazısı");

            // sorted before "Koleksiyon klasörleri" was switched on: the copy outside the collection's folder still counts
            var film = new MediaItem { SourcePath = Path.Combine(root, "Yeni", "Dune.2160p.mkv"), Parsed = NameParser.ParseName("Dune.2160p"),
                                       Meta = new Meta { Title = "Dune", OriginalTitle = "Dune", Year = 1984, CollectionName = "Dune Serisi" } };
            film.TargetPath = Organizer.Target(film, root, collections: true);
            File.WriteAllText(Path.Combine(root, "Dune (1984)", "Dune.mkv"), "x");
            Check(Library.Existing(film, root).Count == 1, "koleksiyon ayarı değişince kopya bulunamadı");

            // the library page finds a film by its cast
            Sidecar.Update(Path.Combine(root, "Dune (1984)"), new Meta { Title = "Dune", Year = 1984, TmdbId = 841, Directors = ["David Lynch"], Cast = ["Kyle MacLachlan"] }, [], season: false);
            var page = File.ReadAllText(Library.WritePage(root)!);
            Check(page.Contains("David Lynch") && page.Contains("Kyle MacLachlan"), "kütüphane sayfasında oyuncu ve yönetmen yok");
        }
        finally { Wipe(root); }
    }

    /// A film put right in the library leaves no empty folder of its old match behind, and a log nobody can write to stops the move.
    private static async Task TidyTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-bosalan-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            var lib = Path.Combine(root, "arsiv");
            var log = Path.Combine(root, "log.txt");
            string Make(string rel)
            {
                var p = Path.Combine(lib, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllText(p, "x");
                return p;
            }
            MediaItem Item(string video, string title, int year)
            {
                var it = new MediaItem { SourcePath = video, Parsed = NameParser.Parse(video), Meta = new Meta { Title = title, OriginalTitle = title, Year = year } };
                it.TargetPath = Organizer.Target(it, lib);
                return it;
            }

            // Arşivci's folder of the wrong match, as Uygula left it, and a folder of the user's own with a folder.jpg in it
            var dune = Item(Make(@"Dune (2021)\Dune.mkv"), "Dune", 1984);
            Make(@"Dune (2021)\Subs\2_English.srt");
            foreach (var f in new[] { "folder.jpg", "folder.ico", "desktop.ini", "Bilgi.html", "kapak-dvd.jpg" }) Make(@"Dune (2021)\" + f);
            var wrong = Path.GetDirectoryName(dune.SourcePath)!;
            Sidecar.Update(wrong, new Meta { Title = "Yanlış Film", Year = 2021, TmdbId = 438631 }, [], season: false);
            File.SetAttributes(wrong, File.GetAttributes(wrong) | FileAttributes.ReadOnly);
            var arrival = Item(Make(@"Benim\Arrival.mkv"), "Arrival", 2016);
            var mine = Make(@"Benim\folder.jpg");

            Organizer.StartRun(log);
            var from = new List<string>();
            foreach (var it in new[] { dune, arrival })
            {
                it.Subtitles = Organizer.SubtitlesOf(it.SourcePath);
                from.AddRange([it.SourcePath, .. it.Subtitles]);
                await Organizer.Move(it, log);
            }
            Check(from.Count == 3, "taşınacak dosyalar: " + from.Count);
            Sidecar.Update(Path.GetDirectoryName(dune.TargetPath)!, new Meta { Title = "Doğru Film", Year = 1984, TmdbId = 841 }, [], season: false);
            Check(File.ReadAllText(Library.WritePage(lib)!) is var page && page.Contains("Doğru Film") && !page.Contains("Yanlış Film"), "videosu olmayan klasör kütüphane sayfasında");
            Check(Organizer.Tidy(from, lib).Count == 0 && !Directory.Exists(wrong), "düzeltilen filmin eski klasörü kaldı");
            Check(File.Exists(mine) && File.Exists(dune.TargetPath), "temizlik kullanıcının klasörüne ya da taşınan filme dokundu");

            var run = Organizer.LastRun(log)!.Value;
            var undo = await Organizer.Undo(log, lib, run.Id, run.Moves, run.Created);
            Check(undo is { Failed.Count: 0, Skipped.Count: 0 } && File.Exists(dune.SourcePath) && File.Exists(arrival.SourcePath), "temizlenen klasöre geri alma çalışmadı");

            // the log is held by another program: nothing moves; a move that fails leaves no line
            var lines = File.ReadAllLines(log).Length;
            var said = "";
            using (new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.None))
                try { await Organizer.Move(arrival, log); } catch (IOException e) { said = e.Message; }
            Check(said.Contains("kayıt") && File.Exists(arrival.SourcePath) && !Directory.Exists(Path.GetDirectoryName(arrival.TargetPath)), "kayıt yazılamadığı hâlde dosya taşındı");
            using (new FileStream(arrival.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                try { await Organizer.Move(arrival, log); } catch (IOException) { said = ""; }
            Check(said == "" && File.ReadAllLines(log).Length == lines, "taşınamayan dosya kayıtta kaldı");
        }
        finally { Wipe(root); }
    }

    /// The disc menu lists the videos in the folder itself too, not only its subfolders.
    private static void DiscMenuTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-menu-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            string Menu(params string[] files)
            {
                var disc = Path.Combine(root, "disk" + files.Length);
                foreach (var f in files.Select(f => Path.Combine(disc, f)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                    File.WriteAllText(f, "x");
                }
                Organizer.PrepareDisc(disc);
                return File.ReadAllText(Path.Combine(disc, "menu.hta"));
            }
            static int Cards(string menu) => menu.Split("class=\"card\"").Length - 1;
            var season = Menu("Gibi.S01E01.mkv", "Gibi.S01E02.mkv", "folder.jpg", "folder.ico");
            Check(Cards(season) == 2 && season.Contains("go(\"Gibi.S01E02.mkv\")") && season.Contains("src=\"folder.jpg\"") && season.Contains("Gibi S01E02"), "sezon klasörünün disk menüsü:\n" + season);
            Check(File.Exists(Path.Combine(root, "disk4", "autorun.ico")), "seçilen klasörün kendi ikonu diske konmadı");
            var mixed = Menu(@"Heat (1995)\Heat.mkv", @"Heat (1995)\folder.jpg", "Dune.mkv");
            Check(Cards(mixed) == 2 && mixed.Contains("Heat%20%281995%29/folder.jpg") && mixed.Contains("go(\"Dune.mkv\")"), "karışık klasörün disk menüsü:\n" + mixed);
        }
        finally { Wipe(root); }
    }

    /// A folder that won't take an icon still gets its info page and record, and the error is told.
    private static async Task NoIconTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-ikonsuz-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "Heat.mkv"), "x");
            FakePoster(Path.Combine(root, "folder.jpg"));
            Directory.CreateDirectory(Path.Combine(root, "folder.ico"));   // in the icon's way
            var said = false;
            try { await Organizer.Decorate(root, new Meta { Title = "Heat", OriginalTitle = "Heat", Year = 1995, TmdbId = 949 }, null); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { said = true; }
            Check(said && File.Exists(Path.Combine(root, "Bilgi.html")) && Sidecar.Read(root) is { TmdbId: 949 }, "ikon konamayınca bilgi sayfası da yazılmadı");
        }
        finally { Wipe(root); }
    }

    /// Which .iso and .vob files are films of their own.
    private static void DiscImageTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-imaj-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            string Make(string name, string text)
            {
                var p = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllBytes(p, [.. new byte[40000], .. System.Text.Encoding.ASCII.GetBytes(text), .. new byte[5000]]);
                return p;
            }
            Check(!Organizer.IsOtherImage(Make("Heat.iso", "VIDEO_TS")) && !Organizer.IsOtherImage(Make("Dune.ISO", "BDMV")) && Organizer.IsOtherImage(Make("Kurulum.iso", "SETUP.EXE")),
                  "film diski ile kurulum diski ayrılamadı");
            var part = Make(@"Heat\VTS_01_1.VOB", "x");
            Check(Organizer.DiscFolder(part) is null, "tek başına .vob disk klasörü sayıldı");
            Make(@"Heat\VTS_01_0.IFO", "x");
            Check(Organizer.DiscFolder(part) == Path.GetDirectoryName(part), "VIDEO_TS klasörü olmayan DVD tanınmadı");
        }
        finally { Wipe(root); }
    }

    /// Which subtitles go with which video, where they end up, and that Geri al brings them back.
    private static async Task SubtitleFilesTest()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-altyazi-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        try
        {
            var lib = Path.Combine(root, "arsiv");
            var log = Path.Combine(root, "log.txt");
            string Make(string rel)
            {
                var p = Path.Combine(root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllText(p, "x");
                return p;
            }
            string Names(string video) => string.Join("|", Organizer.SubtitlesOf(video).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            MediaItem Item(string video, string title, int year)
            {
                var parsed = NameParser.Parse(video);
                var it = new MediaItem { SourcePath = video, Parsed = parsed, Meta = new Meta { Kind = parsed.IsEpisode ? MediaKind.Series : MediaKind.Movie, Title = title, OriginalTitle = title, Year = year } };
                it.TargetPath = Organizer.Target(it, lib);
                return it;
            }

            // one film's name is the start of another's
            var dune = Make(@"karisik\Dune.mkv");
            var two = Make(@"karisik\Dune.Part.Two.mkv");
            foreach (var s in new[] { "Dune.tr.srt", "Dune.srt", "Dune.Part.Two.tr.srt", "Baska.srt" }) Make(@"karisik\" + s);
            Make(@"karisik\Subs\English.srt");   // two films: nobody knows whose
            Check(Names(dune) == "Dune.srt|Dune.tr.srt" && Names(two) == "Dune.Part.Two.tr.srt", $"altyazı yanlış filme gitti: {Names(dune)} / {Names(two)}");

            // a film in its own folder with a Subs folder; the sample beside it doesn't count as a second film
            var film = Make(@"Arrival.2016\Arrival.2016.mkv");
            Make(@"Arrival.2016\arrival-sample.mkv");
            Make(@"Arrival.2016\Subs\2_English.srt");
            Make(@"Arrival.2016\Subs\3_Turkish.srt");
            var it = Item(film, "Arrival", 2016);
            Organizer.StartRun(log);
            Check((await Organizer.Move(it, log)).Count == 0, "altyazı taşınamadı");
            var dir = Path.GetDirectoryName(it.TargetPath)!;
            Check(File.Exists(Path.Combine(dir, "Subs", "2_English.srt")) && File.Exists(Path.Combine(dir, "Subs", "3_Turkish.srt")), "Subs klasörü filmle gitmedi");
            Check(Organizer.SubtitleLanguages(it.TargetPath, ["tr", "en", "de"]).SetEquals(["tr", "en"]), "Subs klasöründeki diller tanınmadı");
            var run = Organizer.LastRun(log)!.Value;
            var undo = await Organizer.Undo(log, lib, run.Id, run.Moves, run.Created);
            Check(undo is { Failed.Count: 0, Skipped.Count: 0 } && File.Exists(Path.Combine(root, @"Arrival.2016\Subs\3_Turkish.srt")) && !Directory.Exists(dir), "Subs klasörü geri gelmedi");

            // a season pack, and single episodes that would all bring a Subs\English.srt into one season folder
            var e1 = Make(@"dizi\Show.S01E01.mkv");
            var e2 = Make(@"dizi\Show.S01E02.mkv");
            Make(@"dizi\Subs\Show.S01E01\2_English.srt");
            Make(@"dizi\Subs\Show.S01E02.tr.srt");
            Check(Names(e1) == "2_English.srt" && Names(e2) == "Show.S01E02.tr.srt", $"bölüm altyazıları karıştı: {Names(e1)} / {Names(e2)}");
            foreach (var n in new[] { "Tek.S01E03", "Tek.S01E04" })
            {
                var video = Make($@"{n}\{n}.mkv");
                Make($@"{n}\Subs\English.srt");
                var ep = Item(video, "Tek", 2020);
                await Organizer.Move(ep, log);
                Check(File.Exists(Path.Combine(Path.GetDirectoryName(ep.TargetPath)!, "Subs", n, "English.srt")), "bölümün Subs altyazısı kendi klasörüne gitmedi: " + n);
            }

            // a move that fails leaves no empty folder behind
            var held = Item(dune, "Dune", 2021);
            var threw = false;
            using (new FileStream(dune, FileMode.Open, FileAccess.Read, FileShare.Read))
                try { await Organizer.Move(held, log); } catch (IOException) { threw = true; }
            Check(threw && File.Exists(dune) && !Directory.Exists(Path.GetDirectoryName(held.TargetPath)), "taşınamayan film boş klasör bıraktı");

            // the copy warning knows the season from the folder when the file name doesn't say it
            Make(@"arsiv\Gibi (2021)\Season 02\4. Bölüm.mp4");
            var gibi = Path.Combine(lib, @"Gibi (2021)\Season 02");
            int Copies(int? episode, int? last = null) => Library.Existing(gibi, new("Gibi", 2021, 2, episode, LastEpisode: last)).Count;
            Check(Copies(4) == 1 && Copies(5) == 0 && Copies(null) == 0 && Copies(3, last: 4) == 1, "kütüphanedeki kopya bulunamadı");
            Check(FileMover.FreeSpace(Path.Combine(root, "henuz", "yok")) > 0, "boş yer okunamadı");
        }
        finally { Wipe(root); }
    }

    /// A settings.json cut short by a power failure: the previous save takes over; without one the damaged file is kept aside.
    private static void SettingsTest()
    {
        var old = Settings.FilePath;
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-ayar-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        Settings.FilePath = Path.Combine(root, "settings.json");
        try
        {
            Check(Settings.Load() is { Notice: null, TmdbKey: "" }, "ilk açılışta ayar uyarısı çıktı");
            new Settings { TmdbKey = "bir" }.Save();
            new Settings { TmdbKey = "iki" }.Save();
            Check(Settings.Load() is { Notice: null, TmdbKey: "iki" }, "ayarlar geri okunamadı");
            File.WriteAllBytes(Settings.FilePath, new byte[200]);
            Check(Settings.Load() is { Notice: not null, TmdbKey: "bir" }, "bozuk ayar dosyası yedekten geri gelmedi");
            foreach (var f in Directory.GetFiles(root)) File.WriteAllText(f, "{ yarım");
            Check(Settings.Load() is { Notice: not null, TmdbKey: "" } && File.Exists(Path.Combine(root, "settings.bozuk.json")), "bozuk ayar dosyası saklanmadı");
        }
        finally
        {
            Settings.FilePath = old;
            Wipe(root);
        }
    }

    private sealed class Sync(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    /// Builds the main window from its XAML: a missing resource or a bad symbol name fails here, not at a user's.
    private static void UiSmokeTest()
    {
        var old = Settings.FilePath;
        Settings.FilePath = Path.Combine(Path.GetTempPath(), "arsivci-ui-" + Guid.NewGuid().ToString("N")[..6] + ".json");
        try
        {
            var w = new MainWindow();
            w.LoadSample(SampleItems(Path.GetTempPath(), withArt: false), "deneme");
            w.ShowSettingsForTest();
            w.TmdbBox.Password = "anahtar";
            Check(w.TmdbBox.Password == "anahtar", "Ayarlar'daki şifre kutusu değeri tutmuyor");
            w.SelectForTest(1);   // Breaking.Bad.S01E01
            Check(w.KindSeries.IsChecked == true && w.SeasonBox.Text == "1" && w.EpisodeBox.Text == "1", "sezon ve bölüm kutuları dolmadı");
            w.SelectForTest(0);
            Check(w.KindFilm.IsChecked == true && w.EpisodeBox.Text == "", "film seçilince tür kutusu değişmedi");
            w.Close();
        }
        finally
        {
            File.Delete(Settings.FilePath);
            Settings.FilePath = old;
        }
    }

    /// ArchiveArchiver.exe --screenshot <folder>: the window in a few states as PNGs, with made-up posters and no network.
    /// CI uploads them, so a change to the XAML can be looked at without a Windows machine.
    public static async Task Screenshots(string folder)
    {
        Directory.CreateDirectory(folder);
        var art = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arsivci-shot")).FullName;
        Settings.FilePath = Path.Combine(art, "settings.json");
        new Settings { TmdbKey = "x", SourcePath = @"E:\İndirilenler", LibraryPath = @"E:\Arşiv", DownloadSubtitles = true, OpenSubtitlesKey = "x", SubtitleLanguages = "tr, en" }.Save();

        // Never shown: a shown window can't be wider than the build machine's screen, an unshown one is laid out at
        // whatever size Snap asks for.
        var w = new MainWindow { Width = 1360, Height = 860 };
        // WPF never finishes sharing out the table's star columns in a window that isn't shown: they get their widths here
        var stars = w.List.Columns.Where(c => c.Width.IsStar).ToDictionary(c => c, c => c.Width.Value);
        foreach (var c in stars.Keys) c.Width = 100;
        void Columns()
        {
            var shown = w.List.Columns.Where(c => c.Visibility == Visibility.Visible).ToLookup(stars.ContainsKey);
            var free = w.List.ActualWidth - 24 - shown[false].Sum(c => c.ActualWidth);   // 24: the scroll bar and the edges
            foreach (var c in shown[true]) c.Width = free * stars[c] / shown[true].Sum(o => stars[o]);
        }

        w.LayoutForTest(1360);
        await Settle();
        Snap(w, Path.Combine(folder, "1-bos.png"));

        w.LoadSample(SampleItems(art, withArt: true), "Eşleştirme bitti, henüz hiçbir dosya taşınmadı. 1 dosyayı kontrol et (sarı). 3 dosyanın kopyası var. Hazır olunca Uygula.");
        await Settle();
        Snap(w, Path.Combine(folder, "2-izgara.png"));
        w.SelectForTest(3);
        await Settle();
        Snap(w, Path.Combine(folder, "3-secili.png"));
        w.ScrollToEndForTest();
        await Settle();
        Snap(w, Path.Combine(folder, "3b-duzelt.png"));
        w.ListViewForTest();
        await Settle();
        Snap(w, Path.Combine(folder, "4-liste.png"), laidOut: Columns);
        w.ShowSettingsForTest();
        await Settle();
        Snap(w, Path.Combine(folder, "5-ayarlar.png"));
        w.ScrollToEndForTest();
        await Settle();
        Snap(w, Path.Combine(folder, "5b-hakkinda.png"));
        w.Width = 900;
        w.HideSettingsForTest();
        w.LayoutForTest(900);
        await Settle();
        Snap(w, Path.Combine(folder, "6-dar.png"), 900, 860, Columns);
        w.Close();
        try { Wipe(art); }
        catch (IOException) { }   // the window's images may still hold their files; it's %TEMP%
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 5; i++) await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// width/height: the window itself can't grow past the build machine's small screen, so its content is laid out
    /// and drawn at this size directly. laidOut: what is left to put right once the sizes are known.
    private static void Snap(Window w, string path, int width = 1360, int height = 860, Action? laidOut = null)
    {
        var root = (FrameworkElement)w.Content;
        // an unshown window has no layout pass of its own: texts changed since the last Snap would keep their old size
        static void Invalidate(DependencyObject d)
        {
            if (d is UIElement e) e.InvalidateMeasure();
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Invalidate(VisualTreeHelper.GetChild(d, i));
        }
        Invalidate(root);
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        laidOut?.Invoke();
        root.UpdateLayout();
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Application.Current.TryFindResource("ApplicationBackgroundBrush") as Brush ?? Brushes.Black, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, width, height));
        }
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
        Console.WriteLine(path);
    }

    /// The states worth seeing: matched, unsure, not found, a copy, moved, an error, unticked.
    private static List<MediaItem> SampleItems(string art, bool withArt)
    {
        (string File, string Title, string Orig, int Year, string Status, bool Include)[] rows =
        [
            ("Inception.2010.1080p.BluRay.x264.mkv", "Başlangıç", "Inception", 2010, "Eşleşti", true),
            ("Breaking.Bad.S01E01.720p.mkv", "Breaking Bad", "Breaking Bad", 2008, "Eşleşti", true),
            ("Breaking.Bad.S01E02.720p.mkv", "Breaking Bad", "Breaking Bad", 2008, "Eşleşti", false),
            ("Dune 1984.mp4", "Dune: Çöl Gezegeni", "Dune", 2021, "Kontrol et", true),
            ("Yeşil.Yol.1999.mkv", "Yeşil Yol", "The Green Mile", 1999, "Taşındı", true),
            ("Avatar.2009.2160p.HDR.mkv", "Avatar", "Avatar", 2009, "Eşleşti", true),
            ("Avatar.2009.720p.mkv", "Avatar", "Avatar", 2009, "Eşleşti", true),
            ("12.Monkeys.1995.DVDRip.avi", "12 Maymun", "Twelve Monkeys", 1995, "Taşınıyor… %42", true),
            ("Kurtlar Vadisi Irak 2006.avi", "Kurtlar Vadisi: Irak", "Kurtlar Vadisi: Irak", 2006, "Hata: Hedefte aynı isimde dosya var", true),
            ("Asdfghjkl Qwerty 2031.mp4", "", "", 0, "Bulunamadı", true),
        ];
        var list = new List<MediaItem>();
        var hue = 0.0;
        foreach (var r in rows)
        {
            var parsed = NameParser.ParseName(Path.GetFileNameWithoutExtension(r.File));
            var it = new MediaItem { SourcePath = Path.Combine(@"E:\İndirilenler", r.File), Parsed = parsed, Size = (long)(1.2e9 + r.File.Length * 3.1e8) };
            if (r.Title.Length > 0)
            {
                var poster = Path.Combine(art, Organizer.Safe(r.File) + ".jpg");
                var m = new Meta { Kind = it.Kind, Title = r.Title, OriginalTitle = r.Orig, Year = r.Year, Genres = ["Bilim Kurgu", "Macera"], Runtime = 148,
                                   Ratings = ["IMDb 8.8/10", "Rotten Tomatoes 87%", "TMDb 8.4/10"], TmdbId = 27205,
                                   Overview = "Rüyaların içine girip fikir çalan usta bir hırsıza, bu kez bir fikri yerleştirme görevi verilir. Başarırsa geçmişi silinecektir." };
                if (withArt)
                {
                    var bmp = FakeArt(r.Title, r.Year, hue += 0.13);
                    using (var fs = File.Create(poster))
                    {
                        var enc = new JpegBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(bmp));
                        enc.Save(fs);
                    }
                    m.Posters.Add(poster);
                    it.Icon = new IconPreview(Organizer.SampleIcon(bmp, Organizer.FolderTitle(m), it.Kind == MediaKind.Series ? parsed.Season : null));
                }
                it.Meta = m;
                it.TargetPath = Organizer.Target(it, @"E:\Arşiv");
            }
            it.Status = r.Status;
            it.Include = r.Include;
            list.Add(it);
        }
        list[0].LibraryCopy = "Kütüphanede zaten var: Inception.2010.720p.mkv (720p · Stereo · 1,40 GB)";   // Avatar's two copies are found by LoadSample
        return list;
    }

    /// A made-up poster: a gradient, a few rings and the title, so screenshots show artwork without the network.
    private static BitmapSource FakeArt(string title, int year, double hue)
    {
        static Color Hsv(double h, double s, double v)
        {
            h = (h % 1 + 1) % 1 * 6;
            var i = (int)h; var f = h - i;
            double p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
            var (r, g, b) = i switch { 0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t), 3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q) };
            return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Hsv(hue, .55, .6), Hsv(hue + .12, .7, .12), 90), null, new Rect(0, 0, 400, 600));
            var rnd = new Random((int)(hue * 1000));
            for (var i = 0; i < 6; i++)
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(Hsv(hue, .35, .9)) { Opacity = .6 }, 3),
                    new Point(rnd.Next(0, 400), rnd.Next(0, 400)), rnd.Next(40, 160), rnd.Next(40, 160));
            var ft = new FormattedText(title, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 38, Brushes.White, 1.0)
            { MaxTextWidth = 344 };
            dc.DrawText(ft, new Point(28, 520 - ft.Height));
            dc.DrawText(new FormattedText(year.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 24, new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x6E)), 1.0), new Point(28, 530));
        }
        var rtb = new RenderTargetBitmap(400, 600, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void FakePoster(string path)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(Brushes.DarkRed, null, new Rect(0, 0, 400, 600));
        var rtb = new RenderTargetBitmap(400, 600, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new JpegBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
