# Arşivci

[Türkçe](README.md) · **English**

**A Windows app that turns scattered movie and TV files into a tidy archive with poster folder icons.**

Arşivci ("archivist") recognizes files like `Deadpool.2016.1080p.BluRay.x264-SPARKS.mkv` and looks them up on TMDb, OMDb and Fanart.tv. It then:

- moves the file into a `Deadpool (2016)` folder
- turns the film's artwork into an icon for that folder
- writes genre, cast, ratings, audio and subtitle languages and more into `Bilgi.html` ("info"), a one-page, Netflix-style page
- draws printable inserts for the clear sleeve of a DVD and a Blu-ray case (`kapak-dvd.jpg`, `kapak-bluray.jpg`; "kapak" means cover)

**[⬇ Download the latest release](https://github.com/MihrimatriX/archive-archiver/releases/latest)**: no installer, a single `.exe`, no .NET install needed. · **[Project page](https://mihrimatrix.github.io/archive-archiver/)**

> The app's interface is in Turkish. This README names its buttons in Turkish, with the English meaning in brackets. Movie and show details can be fetched in Turkish or English.

![Arşivci: after matching, every file is shown with the folder icon it will get](docs/screenshot.png)

## Before / after

```
E:\Downloads\
├── Deadpool.2016.1080p.BluRay.x264-SPARKS.mkv
├── Deadpool.2016.1080p.BluRay.x264-SPARKS.tr.srt
├── Breaking.Bad.S01E01.720p.HDTV.mkv
└── Breaking.Bad.S01E02.720p.HDTV.mkv
```

```
E:\Archive\
├── _arsivci_kayit.txt
├── Kütüphane.html
├── Deadpool (2016)\
│   ├── Deadpool.2016.1080p.BluRay.x264-SPARKS.mkv
│   ├── Deadpool.2016.1080p.BluRay.x264-SPARKS.tr.srt
│   ├── Bilgi.html
│   ├── kapak-dvd.jpg
│   └── kapak-bluray.jpg
└── Breaking Bad (2008)\
    ├── Bilgi.html
    ├── kapak-dvd.jpg
    ├── kapak-bluray.jpg
    └── Season 01\
        ├── Breaking.Bad.S01E01.720p.HDTV.mkv
        ├── Breaking.Bad.S01E02.720p.HDTV.mkv
        ├── Bilgi.html
        ├── kapak-dvd.jpg
        └── kapak-bluray.jpg
```

Each folder also gets hidden `folder.ico`, `folder.jpg`, `fanart.jpg`, `logo.png`, `disc.png`, `desktop.ini` and `.arsivci.json` files. They make Explorer show the folder with its poster icon, and show the plot summary when you hover over it.

## Features

- **Understands release names.** Strips tags like `1080p`, `BluRay`, `x265`, `WEB-DL` and `TR Dublaj`, and extracts the year and the episode: `S01E02`, `1x02`, `Season 1 Episode 3`, `Season 1 Ep 3`, `2nd Season - 05`, two episodes in one file (`S01E01-E02`), `[SubsPlease] Frieren - 05`, and the Turkish `1. Sezon 3. Bölüm` and `S01B03`. The year may come first (`(2010) Inception`, `2010 - Inception`) or in square brackets (`Fight Club [1999]`); a list number in front (`01. Iron Man`) and a `CD1` at the end are dropped. When nothing fits the number it took for a year, it tries that number as part of the title (`Wonder Woman 1984`), and a name in two languages (`Fight Club - Dövüş Kulübü (1999)`) is searched one title at a time. If a file is just `S01E01.mkv` or `3. Bölüm.mp4`, the show name and season come from the parent folder (`Breaking Bad\Season 1\`); inside a season folder even `03.mkv` or `Episode 3.mp4` is enough. Folders that don't name the title, like `Disc 1`, `1080p`, `Episodes` or `Specials`, are passed over for the one above. For a name that says nothing, like `film.mkv`, the film's title comes from the folder.
- **Lets you correct a misread name.** **Film mi, dizi mi?** (Film or series?) in the side panel changes whether a file is a film or an episode, and its season and episode number. For an episode without a season in its name (`Kurtlar Vadisi 97. Bölüm`, `Dark.203`), the season is worked out from TMDb's episode counts and the file is flagged **Kontrol et** (Check); without those counts it is taken as season 1. Correcting one also corrects the show's other such episodes that were put in the same season. A name that could be a film or an episode (`Band.of.Brothers.Part.01`, `Leyla ile Mecnun 103`, `The.Daily.Show.2024.03.12`) is looked up as a film first, and as a show when no film fits exactly.
- **Picks the right match.** Weighs title similarity, year and popularity, so a `12 Monkeys` file matches the 1995 film rather than a 2026 short. If a match is wrong, search for the right one in the side panel, or paste the title's TMDb or IMDb link into the search box to match it directly; for a show, the fix applies to every episode. Two shows of the same name are told apart by the year in the file name.
- **Remembers your corrections.** When you scan the library again, a file in a folder Arşivci made is identified by that folder's own record, so a film you corrected by hand doesn't go back to the wrong place. When the corrected film moves, the old folder Arşivci made is cleaned up: its artwork, icon and pages are deleted, and the folder goes too if nothing else is in it. Folders of your own are left alone.
- **Guides you step by step.** The *1 Tara › 2 Eşleştir › 3 Uygula* (Scan › Match › Apply) bar at the top shows where you are, and the blue button always does the next step. Dropping a folder on the window makes it the source and scans it.
- **Filters.** Chips above the list separate the files to check, copies, not found, errors, unticked and moved ones, with counts; the search box filters by name. *Hepsini dahil et* (Include all) ticks or unticks every file shown.
- **Says when it isn't sure.** If the year disagrees (`Dune 1984` → the 2021 film), the title isn't an exact fit, or several well-known titles share the name (`Dune.mkv`: 1984 or 2021?), the file is flagged yellow **Kontrol et** (Check), so you only look at those. If a yellow match is right, pick it in the side panel's list to clear the flag. The *Uygula* (Apply) confirmation also counts the yellow files that are left.
- **Preview first.** Nothing moves until you press *Uygula* (Apply).
  - The **grid** view shows each file with the folder icon it will get.
  - The **list** view shows each file's full target path.
- **Log.** The bottom panel lists every step and the result for each file (what it matched, where it moved, which error occurred), color-coded. The *Günlük* (Log) button in the status bar shows or hides it.
- **Safe with your files.**
  - Never overwrites a file.
  - Logs every move to `_arsivci_kayit.txt`; a file whose move can't be logged isn't moved.
  - Moves across drives write a `.arsivci-part` copy first, compare its size (and, if you ask, its SHA-256) with the source, and only then delete the source. If the move is interrupted or you press *Durdur* (Stop), the partial copy is removed and the source stays.
  - Big moves show progress, speed and time left in the status bar.
  - The *Uygula* (Apply) confirmation says so when the target drive is short of space, or is FAT32 and won't take files over 4 GB.
  - Closing the window during a move asks first; if you stop, the partial copy is cleaned up before it closes.
- **Spots copies.** If the same film (or the same episode of a show) is already in the library, or more than one file of it is in this scan, the card is flagged **Kopya** (Copy); the side panel shows resolution, HDR, audio and size of both. Untick the one you don't want. `CD1` and `CD2` of one film don't count as copies.
- **Keeps file names.** Only the folder is decided; the video keeps its own name. Subtitles named after the video (`.srt`, `.ass`, `.sub/.idx`, `.vtt`…) move with it; so do those in a `Subs` folder beside it, when it is clear which video they belong to.
- **Readable folder names.** The original title is used when it is in Latin script (`Le Fabuleux Destin d'Amélie Poulain`); otherwise the English title, so a Korean or Hindi title stays readable.
- **3D-looking poster folder icons.** The folder's front flap falls open toward you: paper peeks out of it, light comes from above, the flap has thickness and casts a shadow. The film's wide backdrop is on the front flap. The logo sits right-aligned and sticks out over the folder's top edge; without a logo, the title is written instead. Season folders also get an `S01` badge. Don't like the picture? Select the file and use the **Klasör ikonu** (folder icon) arrows in the right panel to pick another image; *Uygula* (Apply) uses that one.
- **Bilgi.html** is a one-page, Netflix-style page that opens in your browser:
  - on top, the film's backdrop, logo, year, runtime, genre, `1080p` / `HDR10` / `5.1` badges, tagline and plot
  - the poster, IMDb / Rotten Tomatoes / Metacritic / TMDb rating cards, director, cast, original title, awards, IMDb and TMDb links
  - per video: resolution, codec, HDR, audio languages and channels, embedded and external subtitles (via MediaInfo)
  - a spinning disc image and previews of the DVD and Blu-ray covers

  Its images are the files in the folder, so it works offline and from a burned disc too.
- **DVD and Blu-ray covers.** The paper insert for the case's clear sleeve, at 300 dpi; print at actual size and cut:
  - `kapak-dvd.jpg`: DVD case, 273 × 183 mm, with a black "DVD VIDEO" band
  - `kapak-bluray.jpg`: Blu-ray case, 269 × 148 mm, with a blue "BLU-RAY DISC" band

  The format band runs across the top of the front, and the format's name also heads the spine (plain text, not the licensed logos). The front has the high-resolution poster, the spine the logo and year (season for shows), the back a backdrop, tagline, plot, three stills, credits, technical badges and ratings. No free service offers scanned covers, so it is drawn from the artwork and details TMDb, OMDb and Fanart.tv provide.
- **Library page.** Writes `Kütüphane.html` ("library") at the library's root: every film and show with its poster, rating and badges; search by title, cast or director, genre and collection filters, sorting by recently added / title / year / rating / size, and a "watched" mark kept in the browser. Works offline, from a NAS or a disc. Also opens from the *Kütüphane* menu.
- **Collection folders (optional).** Films that belong to a TMDb collection go into a shared folder with its own poster icon: `Yüzüklerin Efendisi Serisi\The Lord of the Rings - The Fellowship of the Ring (2001)\`.
- **Missing subtitles (optional).** On Apply, downloads a subtitle from OpenSubtitles for videos that have none in your languages (e.g. `tr, en`) and saves it next to the video as `Film.tr.srt`. A subtitle timed for that exact release (matching file hash) wins; machine translations are skipped. A file with two episodes (`S01E01-E02`) only gets a subtitle made for that very file, as one for a single episode would end halfway. Embedded subtitles count, and an untagged `Film.srt` is left alone. If it takes long, **Durdur** (Stop) ends only the subtitle search; the folders are still finished. Undo deletes what was downloaded.
- **Disc prep.** Prepares a folder for burning to CD/DVD/Blu-ray (details below).

## Usage

1. **Download and run.** The exe is unsigned, so Windows may show "Windows protected your PC": click **More info → Run anyway**.
2. Enter your API keys under **Ayarlar** (Settings). See the table below. **Test et** (Test) next to each key fetches a sample movie with it and says right below whether it works, even before you save.
3. Choose your folders:
   - **Kaynak** (Source): the folder with the scattered files.
   - **Kütüphane** (Library): where the organized archive should go. If left empty, the source folder is organized in place.
4. **1 Tara** (Scan, F5) finds the videos (`.mkv`, `.mp4`, `.avi`, `.ts`, `.rmvb`, `.vob`, `.iso` and the like); dropping the folder on the window does the same. Hidden/system files and `sample` files under 300 MB are skipped. Blu-rays and DVDs copied as folders (`BDMV`, `VIDEO_TS`) are left as they are, since they stop playing when their files are split up. `.iso` files without a DVD or Blu-ray inside (installers, games) are skipped.
5. **2 Eşleştir** (Match, F6) fetches the details and shows the folder icons on the cards.
   - Select a wrongly matched file and fix it in the side panel.
   - Untick the files you don't want moved (Space toggles the selected one).
   - The yellow **Kontrol et** (Check) and **Kopya** (Copy) chips list only the files worth a look.
   - Switch to the **list** view (top right) to see the target paths.
6. **3 Uygula** (Apply, Ctrl+Enter) asks for confirmation, then moves the files, downloads the artwork and creates the icons, `Bilgi.html` pages, DVD/Blu-ray covers and `Kütüphane.html`. While it moves, **Durdur** (Stop, Esc) stops before the next file.
7. **Kütüphane › Son Uygula'yı geri al** (Library › Undo last Apply) reverts the library's last Apply: files go back, downloaded subtitles and emptied folders are removed. A file whose old place is taken stays where it is. If a file can't go back (open in a player, old drive not plugged in), the others still do, and the next Undo tries only what is left. You can stop a long one with **Durdur** (Stop) and undo the rest later. If an external drive got another letter, the files are found under the new one; if nothing could go back, the undo stays available.

Shortcuts: F5 scan · F6 match · Ctrl+Enter next step · Ctrl+F filter · Space include/exclude · Ctrl+L log · Ctrl+, settings · Esc stop/close.

**Kütüphane › İkonları ve sayfaları yenile** (Library › Refresh icons and pages) rebuilds the artwork, icons, `Bilgi.html` pages and DVD/Blu-ray covers of folders already organized in the library. A `Bilgi.txt` or `kapak.jpg` written by an older version is replaced by the new files along the way.

## API keys

All keys are free. At least **TMDb** or **OMDb** is required; all three together give the best results.

| Service | Provides | Key |
|---|---|---|
| [TMDb](https://www.themoviedb.org/settings/api) | Search, localized title and plot, poster, backdrop, logo, cast | v3 API key or v4 read access token; both work |
| [OMDb](https://www.omdbapi.com/apikey.aspx) | IMDb, Rotten Tomatoes, Metacritic ratings, awards | Sent by email; it only works after you click the activation link in that email |
| [Fanart.tv](https://fanart.tv/get-an-api-key/) | HD logos, high-resolution posters, season posters, disc art | Optional |
| [OpenSubtitles.com](https://www.opensubtitles.com/consumers) | Missing subtitles | Optional; only used with *Eksik altyazıyı indir* (Download missing subtitles) on. Downloads per day are limited; when they run out, Arşivci stops looking for the rest of the run |

With **Bilgi dili** (Info language) set to *Türkçe*, titles without a Turkish plot summary fall back to the English one. If you change the language after matching, the details of the titles in the list are fetched again; for folders already in the library, use *İkonları ve sayfaları yenile* (refresh icons and pages). Settings are stored in `%APPDATA%\ArchiveArchiver\settings.json`; API keys are encrypted for your Windows user (DPAPI). Plain-text keys from older versions are read and encrypted on the next save. Moved to another PC, the file's keys must be entered again.

If the settings file gets damaged (a power cut, say), Arşivci falls back to the previous save (`settings.yedek.json`) and tells you.

**Update notice:** on start, at most once a day, Arşivci asks GitHub for the latest version number and shows it in the status bar if it is newer. It downloads nothing by itself and sends nothing about your files. Turn it off under **Ayarlar › Hakkında** (Settings › About).

## Disc prep

When you pick a folder with **Disk hazırla** (Prepare disc), Arşivci:

- adds `autorun.inf` and a disc icon
- if the folder has a single video, sets the disc to play it when inserted; with more than one, a poster menu (`menu.hta`) opens instead, with a card for every film folder and for every video lying in the folder itself (a season's episodes, say)
- tells you which disc the total size fits on: CD, DVD, DVD DL, BD-25 or BD-50

Burn the folder's **contents**, not the folder itself, to the root of the disc.

## Notes

- **Folders show as "read-only".** Windows only shows a custom folder icon when this flag is set. The files inside are not affected.
- **Log file:** each line of `_arsivci_kayit.txt` holds `date ⇥ from ⇥ to`; downloaded subtitles are written as `#made ⇥ path`. *Geri al* (Undo) reads it, but whatever the log says it only touches videos and subtitles inside this library.
- **`.arsivci.json`:** a hidden file in each film/show folder with its TMDb id, details and badges. *Eşleştir* (Match) reads from it what an organized file is, *İkonları yenile* (Refresh) and `Kütüphane.html` read the details. Folders from older versions get one on their first refresh.
- **Only one window at a time.** Two windows could share the settings and try to move the same files.
- **Unexpected errors** go to `%APPDATA%\ArchiveArchiver\hata.txt`. The file stays on your PC; before attaching it to a bug report, check the folder and file names in it.
- **Verifying the exe:** from v1.5.0 on, every exe has a signed record that it was built in this repository: `gh attestation verify Arsivci-1.5.0-win-x64.exe --repo MihrimatriX/archive-archiver`. To report a vulnerability, see [SECURITY.md](SECURITY.md).

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet publish -c Release -o publish
```

This produces `publish\ArchiveArchiver.exe`, a single file with .NET, WPF and MediaInfo inside. Without a version number it counts as a development build and doesn't look for updates; add `-p:Version=1.4.0` to try that. The build stops if a package has a known high or critical vulnerability (NuGet audit, `NU1903` / `NU1904`).

### Self-test

```powershell
# name parsing and matching tests (exit code 0 = passed)
(Start-Process .\publish\ArchiveArchiver.exe '--selftest' -Wait -PassThru).ExitCode

# + move, icon, Bilgi.html, DVD/Blu-ray cover and disc tests; runs in a temp folder, no network
(Start-Process .\publish\ArchiveArchiver.exe '--selftest','C:\path\sample.mp4' -Wait -PassThru).ExitCode

# screenshots of the window in a few states (made-up posters, no network)
(Start-Process .\publish\ArchiveArchiver.exe '--screenshot','C:\path\shots' -Wait -PassThru).ExitCode
```

### Sandbox mode

```powershell
.\publish\ArchiveArchiver.exe --deneme
```

Try the whole window without touching your real files. It builds a fake downloads folder and an empty library under `%TEMP%\arsivci-deneme` (fresh on every start) and uses its own `settings.json`; your API keys are only read from the real settings. Scan, Match, Apply and Undo are all safe here.

### Releasing

Every push to `main` publishes a new release, unless it only changes files outside the exe (the web page, READMEs, the issue form). The [release workflow](.github/workflows/release.yml) builds the exe and runs the self-tests (including the file tests, on a 2-second test video); if they all pass it tags the next patch after the last `v*` tag (`v1.3.0` → `v1.3.1`), creates the release and attaches `Arsivci-1.3.1-win-x64.exe`. The release notes are made from the commit messages. If a test fails, nothing is released.

In the commit message (the PR title, for a squash merge):

| Write | Result |
|---|---|
| nothing | patch: `v1.3.0` → `v1.3.1` |
| `#minor` | `v1.3.0` → `v1.4.0` |
| `#major` | `v1.3.0` → `v2.0.0` |
| `[skip release]` | built and tested, no release |

For an exact version number, push the tag yourself:

```powershell
git tag v1.5.0
git push origin v1.5.0
```

Pull requests and manual runs get the same build and tests without a release; the exe and screenshots of the window are kept as artifacts on the Actions page.

[Dependabot](.github/dependabot.yml) opens weekly pull requests for package and action updates; merging a NuGet one publishes a new release, merging an action one doesn't. [CodeQL](.github/workflows/codeql.yml) scans the code for vulnerabilities on every push and once a week.

## Built with

[WPF-UI](https://github.com/lepoco/wpfui) · [MediaInfo](https://mediaarea.net/MediaInfo) · [TMDb](https://www.themoviedb.org) · [OMDb](https://www.omdbapi.com) · [Fanart.tv](https://fanart.tv) · [OpenSubtitles](https://www.opensubtitles.com)

## License

[MIT](LICENSE). Licenses of the libraries inside the exe: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

<sub>This product uses the TMDB API but is not endorsed or certified by TMDB.</sub>
