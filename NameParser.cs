using System.IO;
using System.Text.RegularExpressions;

namespace ArchiveArchiver;

/// SeasonGuessed: the name has an episode but no season ("12. Bölüm"), so Season is only an assumption (1).
/// TitleGuessed: the file is only called "film" and its folder has no year, so the folder's name is a guess at the title.
/// A season without an episode: a file in one of Arşivci's season folders whose name doesn't say which episode it is.
public record ParsedName(string Title, int? Year, int? Season, int? Episode, bool SeasonGuessed = false, bool TitleGuessed = false)
{
    public bool IsEpisode => Season is not null;
}

public static partial class NameParser
{
    private const string Sep = "[ ._-]*", SeasonWord = "(?:sezon|season)", EpisodeWord = "(?:b[öo]l[üu]m|episode)";
    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // S01E02, s1e2, S01.E02, S01B02 (Sezon/Bölüm), 1x02, "1. Sezon 3. Bölüm", "Season 1 Episode 3"
    [GeneratedRegex(@"\bS(?<s>\d{1,2})" + Sep + @"[EB](?<e>\d{1,3})"
        + @"|\b(?<s>\d{1,2})x(?<e>\d{2,3})\b"
        + @"|(?:\b(?<s>\d{1,2})" + Sep + SeasonWord + @"|\b" + SeasonWord + Sep + @"(?<s>\d{1,2})(?!\d))" + Sep
        + @"(?:(?<e>\d{1,3})" + Sep + EpisodeWord + @"\b|" + EpisodeWord + Sep + @"(?<e>\d{1,3})\b)", AnyCase)]
    private static partial Regex EpisodeRx();

    // An episode without its season: "12. Bölüm", "E03", "Ep 03". Not "Bölüm 2" or "Episode 4": films are named that way
    // ("Harry Potter ve Ölüm Yadigarları: Bölüm 2", "Star Wars: Episode IV").
    [GeneratedRegex(@"\b(?<e>\d{1,3})" + Sep + @"b[öo]l[üu]m\b|\b(?:E|EP" + Sep + @")(?<e>\d{2,3})\b", AnyCase)]
    private static partial Regex EpisodeOnlyRx();

    // A season folder: "Season 1", "S2", "2. Sezon", "Leyla ile Mecnun 2. Sezon", "Breaking.Bad.S01.1080p".
    // What stands before the match is the show's name.
    [GeneratedRegex(@"^S\s*(?<s>\d{1,2})$|\bS(?<s>\d{2})\b|\b(?<s>\d{1,2})" + Sep + SeasonWord + @"\b|\b" + SeasonWord + Sep + @"(?<s>\d{1,2})\b", AnyCase)]
    private static partial Regex SeasonFolderRx();

    // Only looked for in a season folder, where a bare number can't be a film: "03", "3 - Pilot", "Bölüm 3", "Episode 03", "E3".
    [GeneratedRegex(@"^(?:" + EpisodeWord + @"|EP?)?" + Sep + @"(?<e>\d{1,3})(?=$|[ ._-])", AnyCase)]
    private static partial Regex BareEpisodeRx();

    // Names that say nothing about the film: "film.mkv", "movie.mp4", MakeMKV's "title_t00.mkv", a disc's "00800.m2ts".
    [GeneratedRegex(@"^(?:film|movie|main movie|video|feature|title ?t?\d{1,2}|vts \d\d \d|\d{5})$", AnyCase)]
    private static partial Regex GenericRx();

    [GeneratedRegex(@"(?<!\d)(19\d{2}|20\d{2})(?!\d)")]
    private static partial Regex YearRx();

    // Everything from the first release tag onwards is noise.
    [GeneratedRegex(@"\b(2160p|1080p|1080i|720p|576p|480p|4k|uhd|hdr|bluray|blu-ray|brrip|bdrip|webrip|web-dl|webdl|hdrip|dvdrip|dvdscr|hdtv|x264|x265|h264|h265|hevc|avc|xvid|divx|aac|ac3|dts|ddp?5\.1|remux|proper|repack|extended|unrated|directors\.?cut|imax|tr[ ._-]?dublaj|dublaj|türkçe|turkce|altyaz[ıi]l?[ıi]?|multi|dual)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]   // else "HDRIP" is missed when built on a Turkish Windows
    private static partial Regex TagRx();

    [GeneratedRegex(@"\[[^\]]*\]|\{[^}]*\}")]
    private static partial Regex BracketRx();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex SpacesRx();

    /// The file's name, and what its folders add to it: "S01E01.mkv" and "03.mkv" inside "Breaking Bad\Season 1\" get the
    /// show (and the season), "Gladiator (2000)\film.mkv" its title, "Dune (1984)\Dune.mkv" its year.
    public static ParsedName Parse(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var parsed = ParseName(stem);

        // the nearest folder that is more than a season's: the show's, or the film's own
        ParsedName? show = null;
        int? season = null;
        for (var dir = Path.GetDirectoryName(path); dir is not null && show is null; dir = Path.GetDirectoryName(dir))
        {
            var folder = Path.GetFileName(dir);
            var m = SeasonFolderRx().Match(folder);
            if (m.Success) season ??= int.Parse(m.Groups["s"].Value);
            var name = m.Success ? folder[..m.Index].Trim(' ', '.', '_', '-', '(', '[') : folder;
            if (name.Length > 0 || !m.Success) show = ParseName(name);
        }
        var owner = show ?? new ParsedName("", null, null, null);

        if (!parsed.IsEpisode && season is not null && owner.Title.Length > 0 && BareEpisode(stem, owner.Title) is int episode)
            return new(owner.Title, owner.Year, season, episode);
        if (parsed.SeasonGuessed && season is not null) parsed = parsed with { Season = season, SeasonGuessed = false };
        if (parsed.Title.Length == 0) return parsed with { Title = owner.Title, Year = parsed.Year ?? owner.Year };
        if (!parsed.IsEpisode && owner.Title.Length > 0 && GenericRx().IsMatch(parsed.Title))
            return parsed with { Title = owner.Title, Year = parsed.Year ?? owner.Year, TitleGuessed = owner.Year is null };
        return parsed.Year is null && owner.Year is not null && Matcher.Norm(parsed.Title) == Matcher.Norm(owner.Title)
            ? parsed with { Year = owner.Year } : parsed;
    }

    /// The episode in "03", "Bölüm 3" or, after the show's own name, "Gibi 03 - Pilot". "24.mkv" of the show 24 is episode 24.
    private static int? BareEpisode(string stem, string show)
    {
        stem = BracketRx().Replace(stem, " ").Replace('_', ' ').Replace('.', ' ').Trim(' ', '-');
        var rest = stem.StartsWith(show, StringComparison.OrdinalIgnoreCase) ? stem[show.Length..].Trim(' ', '-') : stem;
        return new[] { rest, stem }.Select(s => BareEpisodeRx().Match(s)).FirstOrDefault(m => m.Success) is { } m
            ? int.Parse(m.Groups["e"].Value) : null;
    }

    public static ParsedName ParseName(string name)
    {
        name = BracketRx().Replace(name, " ").Replace('_', ' ');
        int? season = null, episode = null, year = null;

        var ep = EpisodeRx().Match(name);
        var guessed = false;
        // With a year in the name "1. Bölüm" is more likely a two-part film than an episode.
        if (!ep.Success && !YearRx().IsMatch(name))
        {
            ep = EpisodeOnlyRx().Match(name);
            guessed = ep.Success;
        }
        if (ep.Success)
        {
            season = guessed ? 1 : int.Parse(ep.Groups["s"].Value);
            episode = int.Parse(ep.Groups["e"].Value);
            name = name[..ep.Index];
        }

        var tag = TagRx().Match(name);
        if (tag.Success && tag.Index > 0) name = name[..tag.Index];

        // The last year that is not the very start of the name: "2012.2009" -> title "2012", year 2009.
        var years = YearRx().Matches(name).Where(m => m.Index > 0).ToList();
        if (years.Count > 0)
        {
            var last = years[^1];
            year = int.Parse(last.Value);
            name = name[..last.Index];
        }

        name = name.Replace('.', ' ').Trim(' ', '-', '(', ')', '[', ']');
        return new ParsedName(SpacesRx().Replace(name, " "), year, season, episode, guessed);
    }

    /// Run with: ArchiveArchiver.exe --selftest   (exit code 0 = ok)
    public static void SelfTest()
    {
        void Same(string input, ParsedName p, ParsedName want)
        {
            if (p != want) throw new Exception($"'{input}' -> {p}, beklenen {want}");
        }
        void Check(string input, string title, int? year, int? s = null, int? e = null, bool guessed = false) =>
            Same(input, ParseName(input), new ParsedName(title, year, s, e, guessed));
        Check("deadpool", "deadpool", null);
        Check("Deadpool.2016.1080p.BluRay.x264-SPARKS", "Deadpool", 2016);
        Check("Avatar (2009) [1080p]", "Avatar", 2009);
        Check("2012.2009.720p.BrRip", "2012", 2009);
        Check("Blade.Runner.2049.2017.2160p.UHD", "Blade Runner 2049", 2017);
        Check("Breaking.Bad.S01E02.720p.HDTV", "Breaking Bad", null, 1, 2);
        Check("the_office_2x05", "the office", null, 2, 5);
        Check("Dark.2017.S03E08.WEB-DL", "Dark", 2017, 3, 8);
        Check("Recep Ivedik 7 TR Dublaj 1080p", "Recep Ivedik 7", null);

        // the ways Turkish files name an episode
        Check("Leyla ile Mecnun 1.Sezon 3.Bölüm", "Leyla ile Mecnun", null, 1, 3);
        Check("Gibi 2. Sezon 4. Bolum 1080p WEB-DL", "Gibi", null, 2, 4);
        Check("Behzat Ç. Sezon 3 - Bölüm 12", "Behzat Ç", null, 3, 12);
        Check("GİBİ.1.SEZON.10.BÖLÜM", "GİBİ", null, 1, 10);
        Check("Ezel S01B05", "Ezel", null, 1, 5);
        Check("Breaking Bad Season 1 Episode 2", "Breaking Bad", null, 1, 2);
        // no season in the name: 1, marked as a guess
        Check("Kurtlar Vadisi 12. Bölüm 720p", "Kurtlar Vadisi", null, 1, 12, true);
        Check("Chernobyl.E03.1080p", "Chernobyl", null, 1, 3, true);
        // films in parts stay films
        Check("Harry Potter ve Ölüm Yadigarları Bölüm 2", "Harry Potter ve Ölüm Yadigarları Bölüm 2", null);
        Check("Alacakaranlık Şafak Vakti 1. Bölüm 2011 720p", "Alacakaranlık Şafak Vakti 1 Bölüm", 2011);
        Check("Star Wars Episode 4", "Star Wars Episode 4", null);

        void InFolder(string path, string title, int? year, int s, int e, bool guessed = false) =>
            Same(path, Parse(path), new ParsedName(title, year, s, e, guessed));
        InFolder(@"D:\Diziler\Breaking Bad\Season 1\S01E01.mkv", "Breaking Bad", null, 1, 1);
        InFolder(@"D:\Diziler\Breaking.Bad.S02.1080p\S02E03.mkv", "Breaking Bad", null, 2, 3);
        InFolder(@"D:\Diziler\Gibi (2021)\2. Sezon\4. Bölüm.mp4", "Gibi", 2021, 2, 4);
        InFolder(@"D:\Diziler\Leyla ile Mecnun 3. Sezon\05. Bölüm.mp4", "Leyla ile Mecnun", null, 3, 5);
        InFolder(@"D:\Diziler\Ezel\Ezel 7. Bölüm.mp4", "Ezel", null, 1, 7, true);
        // in a season folder a number is enough
        InFolder(@"D:\Diziler\Breaking Bad\Season 1\03.mkv", "Breaking Bad", null, 1, 3);
        InFolder(@"D:\Diziler\Breaking Bad\Season 1\03 - Pilot.720p.mkv", "Breaking Bad", null, 1, 3);
        InFolder(@"D:\Diziler\Gibi (2021)\1. Sezon\Bölüm 3.mp4", "Gibi", 2021, 1, 3);
        InFolder(@"D:\Diziler\Gibi (2021)\1. Sezon\Gibi 04.mp4", "Gibi", 2021, 1, 4);
        InFolder(@"D:\Diziler\Friends\Season 2\Episode 12.avi", "Friends", null, 2, 12);
        InFolder(@"D:\Diziler\24\Season 1\24.mkv", "24", null, 1, 24);
        InFolder(@"D:\Diziler\Dark (2017)\Dark.S01E02.mkv", "Dark", 2017, 1, 2);

        void Film(string path, string title, int? year, bool guessed = false) =>
            Same(path, Parse(path), new ParsedName(title, year, null, null, TitleGuessed: guessed));
        Film(@"D:\Filmler\Bölüm 3.mp4", "Bölüm 3", null);                       // no season folder: could be a film
        Film(@"D:\Filmler\300.mkv", "300", null);
        Film(@"D:\Diziler\Gibi\1. Sezon\Kamera Arkası.mp4", "Kamera Arkası", null);
        Film(@"D:\Filmler\Gladiator (2000)\film.mkv", "Gladiator", 2000);       // a name that says nothing: the folder's
        Film(@"D:\Filmler\Gladiator.2000.1080p\title_t00.mkv", "Gladiator", 2000);
        Film(@"D:\İndirilenler\movie.1080p.mkv", "İndirilenler", null, true);   // and only a guess when it has no year
        Film(@"D:\Filmler\Dune (1984)\Dune.mkv", "Dune", 1984);
        Film(@"D:\Filmler\Bilim Kurgu (2020)\Dune.mkv", "Dune", null);
    }
}
