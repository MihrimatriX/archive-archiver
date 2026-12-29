using System.IO;
using System.Text.RegularExpressions;

namespace ArchiveArchiver;

/// SeasonGuessed: the name has an episode but no season ("12. Bölüm"), so Season is only an assumption (1).
/// TitleGuessed: the file is only called "film" and its folder has no year, so the folder's name is a guess at the title.
/// A season without an episode: a file in a season folder whose name doesn't say which episode it is.
/// Episode is the number the file gives, which may count on through the seasons ("Kurtlar Vadisi 97. Bölüm"): see Meta.Locate.
/// LastEpisode: the file holds more than one ("S01E01-E02"); Episode is the first of them.
public record ParsedName(string Title, int? Year, int? Season, int? Episode, bool SeasonGuessed = false, bool TitleGuessed = false, int? LastEpisode = null)
{
    public bool IsEpisode => Season is not null;

    /// Every episode in the file; none for a film or when the name doesn't say.
    public IEnumerable<int> Episodes => Episode is int e ? Enumerable.Range(e, (LastEpisode ?? e) - e + 1) : [];

    /// Set on what reads as a film but may well be an episode ("Band.of.Brothers.Part.01", "The.Daily.Show.2024.03.12",
    /// "Leyla ile Mecnun 103"): that reading.
    public ParsedName? AsEpisode { get; init; }

    /// Other ways to read the name, for when nothing fits the first: the year belongs to the title ("Wonder Woman 1984",
    /// "2001 - A Space Odyssey"), the film has a number in somebody's list ("1. Iron Man (2008)"), the title stands there in two
    /// languages ("Fight Club - Dövüş Kulübü", "Se7en (Yedi)"), its last word is a release tag ("Avatar 3D"), or it is no film
    /// but an episode. Half a title only counts together with the year; what is in brackets may be a remark, so there the part
    /// before them does without.
    public IEnumerable<ParsedName> Others()
    {
        if (Title.Length == 0) yield break;
        if (Year is int y)
        {
            yield return this with { Title = $"{Title} {y}", Year = null };
            yield return this with { Title = $"{y} {Title}", Year = null };
            if (NameParser.ListedRx().Match(Title) is { Success: true } listed) yield return this with { Title = listed.Groups["title"].Value };
            if (Title.Split(" - ") is [var one, var two])
            {
                yield return this with { Title = one.Trim() };
                yield return this with { Title = two.Trim() };
            }
        }
        if (NameParser.TwoTitlesRx().Match(Title) is { Success: true } both)
        {
            yield return this with { Title = both.Groups["title"].Value };
            if (Year is not null) yield return this with { Title = both.Groups["other"].Value };
        }
        if (NameParser.WithoutLastTag(Title) is { } bare) yield return this with { Title = bare };
        if (AsEpisode is { Title.Length: > 0 }) yield return AsEpisode;
    }
}

public static partial class NameParser
{
    private const string Sep = "[ ._-]*", SeasonWord = "(?:sezon|season)", EpisodeWord = "(?:b[öo]l[üu]m|episode)";
    private const string NoYear = @"(?!(?:19|20)\d{2}\b)", Nth = "(?:st|nd|rd|th)?";
    private const RegexOptions AnyCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // S01E02, s1e2, S01.E02, S01xE02, S01Ep02, S01B02 (Sezon/Bölüm), "S01 3. Bölüm", and with more than one: S01E01-E02, S01E01E02,
    // S01E01-02; 1x02, S01x02; "1. Sezon 3. Bölüm", "Season 1 Episode 3", "2nd Season Episode 3", "Season 1 Ep 3"; "3. Bölüm 1. Sezon".
    // In "24 Season 1 Episode 3" the number before the word is the show's name.
    [GeneratedRegex(@"\bS(?<s>\d{1,2})" + Sep + "(?:x[ ._-]?)?(?:(?:[EB]|(?:EP|" + EpisodeWord + @")[ ._-]?)(?<e>\d{1,4})(?:[ ._&+-]{0,3}EP?(?<last>\d{1,4})|-(?<last>\d{1,3})\b)*"
            + @"|(?<e>\d{1,4})" + Sep + EpisodeWord + @"\b)"
        + @"|\bS(?<s>\d{1,2})x(?<e>\d{1,3})\b|\b(?<s>\d{1,2})x(?<e>\d{2,3})\b(?:-(?:\d{1,2}x)?(?<last>\d{2,3})\b)?"
        + @"|(?:\b(?<s>\d{1,2})" + Nth + Sep + "(?:sezon|season(?!" + Sep + @"\d{1,2}(?!\d)" + Sep + "(?:" + EpisodeWord + "|EP?)?" + Sep + @"\d{1,3}\b))"
            + @"|\b" + SeasonWord + Sep + @"(?<s>\d{1,2})(?!\d))" + Sep
            + @"(?:(?<e>\d{1,4})" + Sep + EpisodeWord + @"\b|(?:" + EpisodeWord + "|EP?)" + Sep + @"(?<e>\d{1,4})\b)"
        + @"|\b(?:" + NoYear + @"(?<e>\d{1,4})" + Sep + EpisodeWord + "|" + EpisodeWord + Sep + @"(?<e>\d{1,4}))" + Sep
            + @"(?:(?<s>\d{1,2})" + Sep + SeasonWord + @"\b|" + SeasonWord + Sep + @"(?<s>\d{1,2})\b)", AnyCase)]
    private static partial Regex EpisodeRx();

    // "Gibi 1.Sezon 3", "Breaking Bad - Season 1 - 03", "Dark S2 - 05", "Jujutsu Kaisen 2nd Season - 05", "Attack on Titan S4 Part 2 - 05".
    // Not the sound in "Open Season 2 5.1", nor the picture in "Dark.S02.720".
    [GeneratedRegex(@"(?:\b(?<s>\d{1,2})" + Sep + @"sezon|\b(?<s>\d{1,2})(?:st|nd|rd|th)[ ._-]?season|\bS(?<s>\d{1,2})|\b" + SeasonWord + Sep + @"(?<s>\d{1,2})(?!\d))"
        + @"(?:[ ._-]+(?:part|cour)[ ._-]?\d)?[ ._-]+" + NoYear + @"(?!(?:480|576|720|1080|2160)\b|1[02][ ._-]bit)(?<e>\d{1,4})(?:v\d)?\b(?![ .]\d\b)", AnyCase)]
    private static partial Regex SeasonNumberRx();

    // Episodes of a short series, or a film in parts: "Band.of.Brothers.Part.01", "Planet Earth 01 of 11". Only a guess (AsEpisode).
    [GeneratedRegex(@"\bpart[ ._-]*(?<e>0\d|1\d)\b|\b(?<e>\d{1,2})[ ._-]?of[ ._-]?(?:[3-9]|[1-9]\d)\b", AnyCase)]
    private static partial Regex PartOfRx();

    // Daily shows go by their date: "The.Daily.Show.2024.03.12", "Haberler 12.03.2024".
    [GeneratedRegex(@"(?<!\d)(?:(?:19|20)\d{2}[ ._-](?:0[1-9]|1[0-2])[ ._-](?:0[1-9]|[12]\d|3[01])|(?:0[1-9]|[12]\d|3[01])[ ._-](?:0[1-9]|1[0-2])[ ._-](?:19|20)\d{2})(?!\w)")]
    private static partial Regex AirDateRx();

    // "Lost - 1.03 - Tabula Rasa", "Dark 1.01". Only a guess too.
    [GeneratedRegex(@"(?<=\p{L}[ ._-]{1,3})(?<s>\d{1,2})\.(?<e>\d{2})(?=$|[ ._-])")]
    private static partial Regex DottedEpisodeRx();

    // What is left of the name ends in a number: "One Piece - 1001", "Kara Sevda 12", "Dark 101", "Naruto - Episode 135", or is one
    // ("1001", "Bölüm 3"). An episode when no film is called that. One digit is a sequel: "Recep Ivedik 7", "Star Wars Episode 4".
    [GeneratedRegex(@"^(?:(?<title>.*?\p{L}.*?)[ -]+(?:" + EpisodeWord + " )?" + NoYear + @"(?<e>\d{2,4})|" + NoYear + @"(?<e>\d{2,4})|" + EpisodeWord + @" (?<e>\d{1,4}))$", AnyCase)]
    private static partial Regex NumberedRx();

    // "Lost.1x1", after a name only; "4x4" is a car.
    [GeneratedRegex(@"(?<=[\p{L}\d][ ._-]{1,3})(?!4x4)(?<s>\d{1,2})x(?<e>\d)\b", AnyCase)]
    private static partial Regex ShortEpisodeRx();

    // An episode without its season: "12. Bölüm", "1001. Bölüm", "E03", "Ep 03". Not "Bölüm 2" or "Episode 4": films are named
    // that way ("Harry Potter ve Ölüm Yadigarları: Bölüm 2", "Star Wars: Episode IV"). Nor the year in "2011 Bölüm 1".
    [GeneratedRegex(@"\b" + NoYear + @"(?<e>\d{1,4})" + Sep + @"b[öo]l[üu]m\b|\b(?:E|EP" + Sep + @")" + NoYear + @"(?<e>\d{2,4})\b", AnyCase)]
    private static partial Regex EpisodeOnlyRx();

    // Anime releases start with the group's name, and only then is a bare number an episode: "[SubsPlease] Frieren - 05",
    // "[Group] Mushoku Tensei S2 - 05v2". "Ocean's - 11" could be a film.
    [GeneratedRegex(@"^\s*\[(?!\s*(?:19|20)\d{2}\s*\])")]
    private static partial Regex GroupRx();

    [GeneratedRegex(@"(?: S(?<s>\d{1,2}))? - " + NoYear + @"(?<e>\d{2,4})(?:v\d)?(?=$|[ (])", AnyCase)]
    private static partial Regex AnimeEpisodeRx();

    // A season folder: "Season 1", "S2", "2. Sezon", "2nd Season", "Leyla ile Mecnun 2. Sezon", "Breaking.Bad.S01.1080p".
    // What stands before the match is the show's name.
    [GeneratedRegex(@"^S\s*(?<s>\d{1,2})$|\bS(?<s>\d{2})\b|\b(?<s>\d{1,2})" + Nth + Sep + SeasonWord + @"\b|\b" + SeasonWord + Sep + @"(?<s>\d{1,2})\b", AnyCase)]
    private static partial Regex SeasonFolderRx();

    // A folder of all seasons is none: "Friends 1-10 Sezon", "Friends S01-S10", "Seasons 1-5", "Gibi Tüm Sezonlar", "Friends The Complete Series".
    [GeneratedRegex(@"\bS(?<from>\d{1,2})(?:[ ._]?-[ ._]?S|-)(?<to>\d{1,2})\b|\b" + SeasonWord + @"(?:lar|s)?[ ._]*(?<from>\d{1,2})-(?<to>\d{1,2})\b"
        + @"|(?<![\d-])\b(?<from>\d{1,2})-(?<to>\d{1,2})[ ._]*" + SeasonWord + @"(?:lar|s)?\b"
        + @"|\bt[üu]m[ ._](?:sezonlar|b[öo]l[üu]mler)\b|\ball[ ._](?:seasons|episodes)\b|\b(?:the[ ._])?complete[ ._](?:series|seasons)\b", AnyCase)]
    private static partial Regex AllSeasonsRx();

    // Folders that say what is in them, not whose it is: "Breaking Bad\Specials". As Matcher.Norm writes them.
    private static readonly HashSet<string> Inside = ["specials", "ozel bolumler", "bolumler", "episodes", "extras", "ekstralar", "bonus", "video", "videos", "hd", "sd", "dvd", "bd"];
    // ...unless they lie right under one of these: "Diziler\Extras\S01E01.mkv" is the show Extras.
    private static readonly HashSet<string> Shelves = ["", "diziler", "dizi", "yerli diziler", "yabanci diziler", "filmler", "film", "sinema", "tv", "tv shows", "tv series", "series", "shows",
        "movies", "films", "video", "videos", "videolar", "anime", "animeler", "belgesel", "belgeseller", "download", "downloads", "indirilenler", "media", "medya", "arsiv", "archive"];

    // Only looked for in a season folder, where a bare number can't be a film: "03", "3 - Pilot", "Bölüm 3", "Episode 03", "E3".
    [GeneratedRegex(@"^(?:" + EpisodeWord + @"|EP?)?" + Sep + @"(?<e>\d{1,3})(?=$|[ ._-])", AnyCase)]
    private static partial Regex BareEpisodeRx();

    // In a season folder too: "1x3", "1.03 - Ad". It counts when the first number is the folder's season.
    [GeneratedRegex(@"^(?<s>\d{1,2})(?:x(?<e>\d{1,3})|\.(?<e>\d{2,3}))(?=$|[ ._-])", AnyCase)]
    private static partial Regex SeasonAndEpisodeRx();

    // Names that say nothing about the film: "film.mkv", "movie.mp4", "CD1.avi", MakeMKV's "title_t00.mkv", a disc's "00800.m2ts".
    [GeneratedRegex(@"^(?:film|movie|main movie|video|feature|title ?t?\d{1,2}|vts \d\d \d|(?:cd|dis[ck]|dvd) ?\d|\d{5})$", AnyCase)]
    private static partial Regex GenericRx();

    [GeneratedRegex(@"(?<!\d)(19\d{2}|20\d{2})(?!\d)")]
    private static partial Regex YearRx();

    // "Fight Club [1999]": what else is in square brackets is noise, a year isn't.
    [GeneratedRegex(@"[\[{]\s*((?:19|20)\d{2})\s*[\]}]")]
    private static partial Regex BracketYearRx();

    // "(2010) Inception", "2010 - Inception". Not "2001 A Space Odyssey", where nothing sets the number apart.
    [GeneratedRegex(@"^(?:\((?<y>(?:19|20)\d{2})\)[ .-]*|(?<y>(?:19|20)\d{2}) +- +(?=\S))")]
    private static partial Regex LeadingYearRx();

    // Its place in somebody's list: "01. Iron Man". Only with the zero: "7. Koğuştaki Mucize" and "12 Monkeys" are titles.
    [GeneratedRegex(@"^0\d{1,2}[ )-]+(?=[\p{L}\d])")]
    private static partial Regex ListNumberRx();

    // The same without the zero, "1 - Iron Man": only another way to read it.
    [GeneratedRegex(@"^\d{1,3}(?: ?[-)] ?| )(?<title>.*\p{L}.*)$")]
    internal static partial Regex ListedRx();

    // "Se7en (Yedi)", "Leon (Uzun Versiyon)"
    [GeneratedRegex(@"^(?<title>.+?) ?\((?<other>[^()]+)\)$")]
    internal static partial Regex TwoTitlesRx();

    // "www.site.com - Yol 1982"
    [GeneratedRegex(@"^\s*[\[(]?\s*www\.[^\s\])]+[\])]?[ -]+(?=\S)", AnyCase)]
    private static partial Regex SiteRx();

    // One film in more than one file: "Gladyator.CD1.avi", "Gladyator.CD2.avi".
    [GeneratedRegex(@"\b(?:cd|dis[ck]|dvd)[ ._-]?(?<n>[1-9])\b", AnyCase)]
    private static partial Regex PartRx();

    // Everything from the first release tag onwards is noise.
    [GeneratedRegex(@"\b(m?(?:2160|1080|720|576|480)p(?:\d{2})?|1080i|\d{2,3}[ ._-]?fps|\d{3,4}x\d{3,4}|4k|uhd|full[ ._-]?hd|hdr|hdr10(?:plus|\+)?|dovi|dolby[ ._-]?vision|1[02][ ._-]?bit"
        + @"|(?:cd|dis[ck]|dvd)[ ._-]?[1-9]|3d[ ._-]{1,3}(?:(?:half|full|h)[ ._-]?)?(?:sbs|ou|tab)|(?:(?:half|full|h)[ ._-]?)?sbs|half[ ._-]?ou"
        + @"|blu[ ._-]?ray|brrip|bdrip|webrip|web[ ._-]?dl|hdrip|dvdrip|dvdscr|hdtv(?:rip)?|pdtv|dvb(?:rip)?|tv-?rip|sat-?rip|vhs-?rip|hdcam|hdts|camrip|telesync"
        + @"|[xh][ ._-]?26[45]|hevc|avc|av1|vp9|xvid|divx|aac|(?:e-?)?ac-?3|dts(?:-?(?:hd|x))?|truehd|atmos|flac|(?:aac|e?ac3|dts|truehd|flac|opus|ddp?|dd\+)[ ._-]?[1-9][ .][0-2]"
        + @"|(?:bd|br|uhd)?remux|repack|rerip|remastered|extended|unrated|uncensored|director['’]?s[ ._-]?cut|theatrical[ ._-]?(?:cut|version)|(?:the[ ._-])?final[ ._-]?cut"
        + @"|(?:special|ultimate|collector['’]?s|anniversary|deluxe|limited)[ ._-]?edition"
        + @"|tr[ ._-]?(?:dublaj|dub|dubbed|dual)|tr[ ._+&-]{1,3}eng?|eng?[ ._+&-]{1,3}tr|dublaj|türkçe|turkce|altyaz[ıi]l?[ıi]?|sans[üu]rs[üu]z|or[iİ]?j[iİ]nal[ ._-]?(?:d[iİ]l|ses)"
        + @"|(?:yerl[iİ]|yabanc[ıi])[ ._-]?(?:f[iİ]lm|d[iİ]z[iİ])|full[ ._-]?(?:[iİ]zle|f[iİ]lm)|tek[ ._-]?par[çc]a|vostfr|subfrench|truefrench|multi-?subs?|korsub)(?!\w)", AnyCase)]   // else "HDRIP" is missed when built on a Turkish Windows
    private static partial Regex TagRx();

    // Tags that are words or parts of titles too ("Madame Web", "The Dual"). Written in capitals after a name that isn't
    // ("Joker.NF.WEB"), they are tags...
    [GeneratedRegex(@"\b(?:WEB|DV|NF|AMZN|DSNP|HMAX|ATVP|HULU|MUBI|BLUTV|EXXEN|DUAL|MULTI|PROPER|IMAX|INTERNAL|LIMITED|UNCUT|FESTIVAL|COMPLETE|OPUS|TR|TUR|EN|ENG|HD|FHD|SD|HQ|BD|DVD|TS|CAM|HOU"
        + @"|SUB|SUBBED|DUB|DUBBED|FRENCH|GERMAN|ITALIAN|SPANISH|RUSSIAN|ITA|GER|RUS|KOR|JPN)\b")]
    private static partial Regex CapitalTagRx();

    // ...and so are most of them at the very end.
    [GeneratedRegex(@"[ ._-]+(?:nf|amzn|dsnp|hmax|atvp|dual|multi|proper|imax|tr|turkish|hd|fhd|hq|bd|dvd|[iİ]zle)[ ._-]*$", AnyCase)]
    private static partial Regex LastTagRx();

    // These end titles as well ("Saw 3D", "Mr. Holland's Opus", "The Darjeeling Limited"): only another way to read it.
    [GeneratedRegex(@"[ -]+(?:3d|uncut|limited|opus|restored|imax|web|complete|theatrical)$", AnyCase)]
    private static partial Regex MaybeTagRx();

    // Windows' name for a second copy: "Avatar - Kopya", "Avatar - Copy (2)".
    [GeneratedRegex(@"[ ._]-[ ._](?:kopya|copy)(?:[ ._]?\(\d{1,2}\))?$", AnyCase)]
    private static partial Regex CopyRx();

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

        // the nearest folder that is more than a season's, a disc's or "1080p": the show's, or the film's own
        ParsedName? show = null;
        int? season = null;
        var onlySeason = false;   // the folder is called "Season 1" and nothing else
        var dir = Path.GetDirectoryName(path);
        for (; dir is not null && show is null; dir = Path.GetDirectoryName(dir))
        {
            var folder = Path.GetFileName(dir);
            var all = AllSeasonsRx().Match(folder);
            if (all.Groups["from"].Success && int.Parse(all.Groups["from"].Value) >= int.Parse(all.Groups["to"].Value)) all = Match.Empty;   // "24-1. Sezon"
            var one = all.Success ? Match.Empty : SeasonFolderRx().Match(folder);
            if (!all.Success && !one.Success)
            {
                if (OnlyTags(folder)) continue;
                // with a season folder in it, it is the show's: "Diziler\Episodes\Season 1"
                if (season is null && Inside.Contains(Matcher.Norm(folder)) && !Shelves.Contains(Matcher.Norm(Path.GetFileName(Path.GetDirectoryName(dir)) ?? "")))
                {
                    if (Matcher.Norm(folder) is "specials" or "ozel bolumler") season = 0;   // where TMDb has them
                    continue;
                }
            }
            var name = all.Success || one.Success ? folder[..(all.Success ? all : one).Index].Trim(' ', '.', '_', '-', '(', '[') : folder;
            if (one.Success && season is null) (season, onlySeason) = (int.Parse(one.Groups["s"].Value), name.Length == 0);
            if (name.Length == 0 ? !all.Success && !one.Success : !OnlyTags(name)) show = ParseName(name);
        }
        // "Heat (1995)\Heat\Heat.mkv": the folder above has the year
        if (show is { Year: null, Title.Length: > 0 } && dir is not null && ParseName(Path.GetFileName(dir)) is { Year: not null } above && Matcher.Norm(above.Title) == Matcher.Norm(show.Title))
            show = show with { Year = above.Year };
        var owner = show ?? new ParsedName("", null, null, null);
        if (parsed.AsEpisode is { Title.Length: 0 } nameless)   // "Band of Brothers\Part 01.mkv"
            // no show is called "Filmler", and "300 (2006)\300.mkv" is no episode 300
            parsed = parsed with { AsEpisode = Shelves.Contains(Matcher.Norm(owner.Title)) || Matcher.Norm(owner.Title) == Matcher.Norm(parsed.Title) ? null
                                               : nameless with { Title = owner.Title, Year = nameless.Year ?? owner.Year } };

        if (!parsed.IsEpisode && season is not null && owner.Title.Length > 0)
        {
            // "Area 51.mkv" in there is an episode's name, not number 51
            var said = parsed.AsEpisode is { } a && (PartOfRx().IsMatch(stem) || Matcher.Norm(a.Title) == Matcher.Norm(owner.Title)) ? a.Episode : null;
            var here = new ParsedName(owner.Title, owner.Year, season, BareEpisode(stem, owner.Title, season.Value) ?? said);
            // "Game of Thrones\Season 1\Winter Is Coming.mkv" doesn't say which episode it is, but it is one. A film among them has its year.
            if (here.Episode is not null || (onlySeason && (parsed.Year is null || parsed.AsEpisode is not null))) return here;
            // "Open Season 2 (2008)\Open Season 2.mkv" is no season: a film first, and the folder has its year
            var film = ParseName(Path.GetFileName(Path.GetDirectoryName(path))!);
            var year = Matcher.Norm(film.Title) == Matcher.Norm(parsed.Title) ? film.Year : null;
            parsed = parsed with { Year = parsed.Year ?? year, AsEpisode = here with { TitleGuessed = true } };
        }
        if (parsed.SeasonGuessed && season is not null) parsed = parsed with { Season = season, SeasonGuessed = false };
        if (parsed.Title.Length == 0) return parsed with { Title = owner.Title, Year = parsed.Year ?? owner.Year };
        if (!parsed.IsEpisode && owner.Title.Length > 0 && (GenericRx().IsMatch(parsed.Title) || OnlyTags(parsed.Title)))
            return parsed with { Title = owner.Title, Year = parsed.Year ?? owner.Year, TitleGuessed = owner.Year is null };
        if (owner.Year is null) return parsed;
        var folderSays = Matcher.Norm(owner.Title);
        // "1- Iron Man (2008)\Iron Man.mkv" and "Fight Club - Dövüş Kulübü (1999)\Fight Club.mkv" too
        if (parsed.Year is null)
            return owner.Others().Prepend(owner).Any(o => o.Year == owner.Year && Matcher.Norm(o.Title) == Matcher.Norm(parsed.Title)) ? parsed with { Year = owner.Year } : parsed;
        // "Wonder Woman 1984 (2020)\Wonder Woman 1984.mkv": the folder tells that 1984 is no year here
        return parsed.Others().FirstOrDefault(o => o.Year is null && Matcher.Norm(o.Title) == folderSays) is { } whole ? whole with { Year = owner.Year } : parsed;
    }

    /// The episode in "03", "Bölüm 3" or, after the show's own name, "Gibi 03 - Pilot". "24.mkv" of the show 24 is episode 24.
    private static int? BareEpisode(string stem, string show, int season)
    {
        stem = BracketRx().Replace(stem, " ").Replace('_', ' ').Trim(' ', '-', '.');
        var rest = stem.Replace('.', ' ').StartsWith(show, StringComparison.OrdinalIgnoreCase) ? stem[show.Length..].Trim(' ', '-', '.') : stem;
        foreach (var s in new[] { rest, stem })
        {
            if (SeasonAndEpisodeRx().Match(s) is { Success: true } both && int.Parse(both.Groups["s"].Value) == season) return Episode(both);
            if (BareEpisodeRx().Match(s) is { Success: true } bare) return Episode(bare);
        }
        return null;
    }

    private static int Episode(Match m) => int.Parse(m.Groups["e"].Value);

    /// The years in a name. "Blade Runner 2049": nothing has been filmed that late yet.
    private static List<Match> Years(string name) => YearRx().Matches(name).Where(m => int.Parse(m.Value) <= DateTime.Now.Year + 2).ToList();

    /// Whether there is a title in what stands before a tag: "The" alone isn't one, so in "The Dual" the tag is the title.
    private static bool Says(string start) => start.Trim(' ', '.', '-', '(', ')').ToLowerInvariant() is not ("" or "the" or "a" or "an" or "bir");

    /// Two parts of one film ("CD1" and "CD2") are not two copies of it.
    public static bool OtherPart(string file, string other) =>
        PartRx().Match(Path.GetFileNameWithoutExtension(file)) is { Success: true } a && PartRx().Match(Path.GetFileNameWithoutExtension(other)) is { Success: true } b
        && a.Groups["n"].Value != b.Groups["n"].Value;

    /// "1080p", "[BluRay x265]", "Türkçe Dublaj": a name of release tags only.
    private static bool OnlyTags(string name) =>
        name.Any(char.IsLetterOrDigit) && !CapitalTagRx().Replace(TagRx().Replace(name.Replace('_', ' '), " "), " ").Any(char.IsLetterOrDigit);

    /// "Avatar 3D" without the 3D; null when the last word is no such tag, or there would be no title left.
    internal static string? WithoutLastTag(string title) =>
        MaybeTagRx().Match(title) is { Success: true } tag && Says(title[..tag.Index]) ? title[..tag.Index] : null;

    /// What reads as a film, read as an episode: a numbered part, or a show that goes by its date. Its season is a guess.
    private static ParsedName? MaybeEpisode(string name)
    {
        var part = PartOfRx().Match(name);
        var m = part.Success ? part : AirDateRx().Match(name);
        if (!m.Success && DottedEpisodeRx().Match(name) is { Success: true } dotted)
            return ParseName(name[..dotted.Index]) with { Season = int.Parse(dotted.Groups["s"].Value), Episode = Episode(dotted), TitleGuessed = true, AsEpisode = null };
        if (!m.Success) return null;
        var show = ParseName(name[..m.Index]);
        return new(show.Title, show.Year, 1, part.Success ? Episode(part) : null, SeasonGuessed: true);
    }

    /// The same for a title with a number at its end: "Kara Sevda 12".
    private static ParsedName? Numbered(string title) =>
        NumberedRx().Match(title) is { Success: true } m ? new(m.Groups["title"].Value, null, 1, Episode(m), SeasonGuessed: true) : null;

    /// Without the brackets a cut left open: "Avatar (" is Avatar, "Leon (Uzun" Leon. "Se7en (Yedi)" and "(500) Days of Summer" stay whole.
    private static string Closed(string name)
    {
        while (true)
        {
            name = name.Trim(' ', '-', '[', ']');
            int open = name.Count(c => c == '('), shut = name.Count(c => c == ')');
            if (open > shut) name = name.LastIndexOf('(') is > 0 and var at ? name[..at] : name[1..];
            else if (shut > open) name = name.Remove(name.LastIndexOf(')'), 1);
            else if (name.StartsWith('(') && name.IndexOf(')') == name.Length - 1) name = name[1..^1];
            else return name;
        }
    }

    public static ParsedName ParseName(string name)
    {
        name = CopyRx().Replace(SiteRx().Replace(name.Replace('_', ' '), ""), "");
        var anime = GroupRx().IsMatch(name);
        var plain = BracketRx().Replace(name, " ");
        var dated = Years(plain).Count > 0;
        // a year in brackets counts when no other follows the title: "1917 [2019]", but not "Nosferatu (1922) [2019]"
        if (!Years(plain).Any(m => plain[..m.Index].Any(char.IsLetterOrDigit))) name = BracketYearRx().Replace(name, " ($1) ");
        name = BracketRx().Replace(name, " ").Trim();
        int? season = null, episode = null, lastEpisode = null, year = null;

        var ep = EpisodeRx().Match(name);
        if (!ep.Success) ep = SeasonNumberRx().Match(name);
        if (!ep.Success && anime) ep = AnimeEpisodeRx().Match(name);
        if (!ep.Success && !dated) ep = ShortEpisodeRx().Match(name);
        if (!ep.Success)
        {
            ep = EpisodeOnlyRx().Match(name);
            // With a year in the name "1. Bölüm" is more likely a two-part film than an episode; "E01" and "12. Bölüm" aren't.
            if (ep.Success && dated && char.IsDigit(ep.Value[0]) && Episode(ep) < 10) ep = Match.Empty;
        }
        var guessed = ep.Success && !ep.Groups["s"].Success;
        var asEpisode = ep.Success ? null : MaybeEpisode(name);
        if (ep.Success)
        {
            season = guessed ? 1 : int.Parse(ep.Groups["s"].Value);
            episode = Episode(ep);
            if (ep.Groups["last"] is { Success: true } end && int.Parse(end.Value) is var number && number > episode && number < episode + 10) lastEpisode = number;
            name = name[..ep.Index];
        }

        int? late = null;   // "Matrix Türkçe Dublaj 1999": a year behind the tags, for a name without one before them
        if (TagRx().Matches(name).FirstOrDefault(m => Says(name[..m.Index])) is { } tag)
        {
            if (Years(name[tag.Index..]).Find(m => !name[(tag.Index + m.Index + 4)..].StartsWith('x')) is { } behind) late = int.Parse(behind.Value);
            name = name[..tag.Index];
        }

        // The last year with a title before it: "2012.2009" -> title "2012", year 2009. Else the one the name starts with.
        if (Years(name).FindLast(m => name[..m.Index].Any(char.IsLetterOrDigit)) is { } last)
        {
            year = int.Parse(last.Value);
            name = name[..last.Index];
        }
        if (LeadingYearRx().Match(name) is { Success: true } lead && int.Parse(lead.Groups["y"].Value) is var first && (year ?? first) == first)
        {
            year = first;
            name = name[lead.Length..];
        }

        if (CapitalTagRx().Matches(name).FirstOrDefault(m => name[..m.Index].Any(char.IsLower) && Says(name[..m.Index])) is { } capital) name = name[..capital.Index];
        while (year is null && LastTagRx().Match(name) is { Success: true } end && Says(name[..end.Index])) name = name[..end.Index];
        year ??= late;

        var title = ListNumberRx().Replace(SpacesRx().Replace(Closed(name.Replace('.', ' ')), " "), "");
        if (!ep.Success && year is null) asEpisode ??= Numbered(title);
        return new ParsedName(title, year, season, episode, guessed, LastEpisode: lastEpisode) { AsEpisode = asEpisode };
    }

    /// Run with: ArchiveArchiver.exe --selftest   (exit code 0 = ok)
    public static void SelfTest()
    {
        void Same(string input, ParsedName p, ParsedName want)
        {
            if (p != want) throw new Exception($"'{input}' -> {p}, beklenen {want}");
        }
        void Check(string input, string title, int? year, int? s = null, int? e = null, bool guessed = false, int? last = null) =>
            Same(input, ParseName(input) with { AsEpisode = null }, new ParsedName(title, year, s, e, guessed, LastEpisode: last));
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
        Check("Breaking Bad s01ep03", "Breaking Bad", null, 1, 3);
        Check("Breaking.Bad.S01.Ep.03.720p", "Breaking Bad", null, 1, 3);
        Check("Breaking Bad Season 1 Ep 3", "Breaking Bad", null, 1, 3);
        Check("Breaking Bad - Season 1 - 03", "Breaking Bad", null, 1, 3);
        Check("24 Season 1 Episode 3", "24", null, 1, 3);
        Check("Gibi 1.Sezon 3", "Gibi", null, 1, 3);
        Check("Gibi 3.Bölüm 1.Sezon", "Gibi", null, 1, 3);
        Check("Gibi Bölüm 3 Sezon 2", "Gibi", null, 2, 3);
        Check("Gibi S02 3. Bölüm", "Gibi", null, 2, 3);
        Check("Open Season 2 5.1", "Open Season 2 5 1", null);
        Check("Open Season 2 1080p", "Open Season 2", null);
        Check("Open.Season.3.2010", "Open Season 3", 2010);
        // more than one episode in a file
        Check("Friends.S01E01-E02.720p", "Friends", null, 1, 1, last: 2);
        Check("Friends.S01E01E02E03", "Friends", null, 1, 1, last: 3);
        Check("Friends S01E16-17", "Friends", null, 1, 16, last: 17);
        Check("Friends 1x05-06", "Friends", null, 1, 5, last: 6);
        Check("Friends.S01E05-1080p", "Friends", null, 1, 5);
        Check("Friends S01E05 - 99 Problems", "Friends", null, 1, 5);
        // no season in the name: 1, marked as a guess
        Check("Kurtlar Vadisi 12. Bölüm 720p", "Kurtlar Vadisi", null, 1, 12, true);
        Check("Chernobyl.E03.1080p", "Chernobyl", null, 1, 3, true);
        Check("One Piece 1001. Bölüm", "One Piece", null, 1, 1001, true);
        Check("One.Piece.S21E1001.1080p", "One Piece", null, 21, 1001);
        // a year doesn't turn these into films; the season is still a guess
        Check("Chernobyl.2019.E01.1080p", "Chernobyl", 2019, 1, 1, true);
        Check("Ezel 12. Bölüm [2009]", "Ezel", null, 1, 12, true);
        Check("Lost.1x1", "Lost", null, 1, 1);
        Check("Araba 4x4", "Araba 4x4", null);
        // a bare number is an episode only in an anime release
        Check("[SubsPlease] Frieren - 05 (1080p) [ABCD1234]", "Frieren", null, 1, 5, true);
        Check("[Grup] Mushoku Tensei S2 - 05v2", "Mushoku Tensei", null, 2, 5);
        // the season before a number, the way anime releases write it
        Check("[Grup] Jujutsu Kaisen 2nd Season - 05 (1080p)", "Jujutsu Kaisen", null, 2, 5);
        Check("Jujutsu Kaisen 2nd Season - 05", "Jujutsu Kaisen", null, 2, 5);
        Check("Attack on Titan S4 Part 2 - 05", "Attack on Titan", null, 4, 5);
        Check("Dark S01xE02", "Dark", null, 1, 2);
        Check("Dark S01x02", "Dark", null, 1, 2);
        Check("Dark.S02.720p.BluRay", "Dark S02", null);
        Check("Dark.S02.720.BluRay", "Dark S02 720", null);
        Check("Naruto - 135", "Naruto - 135", null);
        // films in parts stay films
        Check("Harry Potter ve Ölüm Yadigarları Bölüm 2", "Harry Potter ve Ölüm Yadigarları Bölüm 2", null);
        Check("Alacakaranlık Şafak Vakti 1. Bölüm 2011 720p", "Alacakaranlık Şafak Vakti 1 Bölüm", 2011);
        Check("Star Wars Episode 4", "Star Wars Episode 4", null);

        // where the year can be, and what only looks like one
        Check("(2010) Inception", "Inception", 2010);
        Check("[2010] Inception 1080p", "Inception", 2010);
        Check("2010 - Inception", "Inception", 2010);
        Check("2010 - Inception (2010)", "Inception", 2010);
        Check("2001 - A Space Odyssey (1968)", "2001 - A Space Odyssey", 1968);
        Check("2001 A Space Odyssey", "2001 A Space Odyssey", null);
        Check("Fight Club [1999] [1080p]", "Fight Club", 1999);
        Check("1917 [2019]", "1917", 2019);
        Check("Nosferatu (1922) [2019]", "Nosferatu", 1922);
        Check("Blade.Runner.2049", "Blade Runner 2049", null);
        Check("1917.2019.1080p", "1917", 2019);
        Check("Film.1920x1080", "Film", null);
        // tags that are words of titles too
        Check("The Dual", "The Dual", null);
        Check("The.Dual.2022.1080p", "The Dual", 2022);
        Check("Joker.DUAL.1080p", "Joker", null);
        Check("Joker.NF.WEB-DL.1080p", "Joker", null);
        Check("Joker.WEB.1080p", "Joker", null);
        Check("Joker 10bit", "Joker", null);
        foreach (var tag in new[] { "TR", "TR.EN", "TR-EN.DUAL", "TRDUAL", "TRdub", "Turkish", "HD", "Full HD izle", "izle", "m1080p", "HDCAM", "TS", "BDRemux", "Remastered", "Full Film", "(TR)" })
            Check($"Inception {tag} 1080p", "Inception", null);
        foreach (var tag in new[] { "3D HSBS", "3D.Half-OU", "HSBS", "60fps", "2160p60", "AV1", "OPUS", "Opus 5.1", "TrueHD Atmos 7.1", "DoVi", "Dolby Vision", "EAC3", "H.264", "LIMITED", "TVRip", "SATRip", "VHSRip",
                                    "DVD", "DVD1", "BD", "HQ", "UNCUT", "Sansürsüz", "Orjinal Dil", "ORİJİNAL DİL", "Yerli Film", "YERLİ FİLM", "Theatrical Cut", "The Final Cut", "Special Edition", "VOSTFR", "- Kopya", "- Copy (2)" })
            Check($"Inception {tag}", "Inception", null);
        Check("The Final Cut", "The Final Cut", null);
        Check("Saw 3D", "Saw 3D", null);
        Check("The Darjeeling Limited", "The Darjeeling Limited", null);
        Check("Mr. Holland's Opus", "Mr Holland's Opus", null);
        Check("Uncut Gems", "Uncut Gems", null);
        Check("Matrix Türkçe Dublaj 1999", "Matrix", 1999);
        Check("Matrix tr 1080p 1999", "Matrix", 1999);
        Check("Matrix.720p.1920x1080", "Matrix", null);
        Check("Son Tren", "Son Tren", null);
        Check("Son.Tren.1080p", "Son Tren", null);
        Check("Full Metal Jacket", "Full Metal Jacket", null);
        Check("Turkish Delight 1973", "Turkish Delight", 1973);
        Check("Madame Web", "Madame Web", null);
        Check("Madame.Web.2024.WEB.1080p", "Madame Web", 2024);
        Check("gladiator.imax.2000", "gladiator imax", 2000);
        Check("Gladiator.IMAX.2000", "Gladiator", 2000);
        // round brackets: a cut leaves none open, those of the title stay
        Check("Se7en (Yedi) 1995", "Se7en (Yedi)", 1995);
        Check("Yedi (Se7en) (1995) [1080p]", "Yedi (Se7en)", 1995);
        Check("Leon (Director's Cut) 1994", "Leon", 1994);
        Check("Leon (1994) (Director's Cut)", "Leon", 1994);
        Check("(500) Days of Summer (2009)", "(500) Days of Summer", 2009);
        Check("The Office (US) S01E02", "The Office (US)", null, 1, 2);
        // numbers and addresses around the title
        Check("01. Iron Man (2008)", "Iron Man", 2008);
        Check("7. Koğuştaki Mucize 2013", "7 Koğuştaki Mucize", 2013);
        Check("12 Monkeys", "12 Monkeys", null);
        Check("Gladyator.CD1", "Gladyator", null);
        Check("www.site.com - Yol 1982", "Yol", 1982);
        // a film first, but it may be an episode
        void Maybe(string path, string film, int? year, ParsedName? episode)
        {
            var p = Parse(path);
            Same(path, p with { AsEpisode = null }, new ParsedName(film, year, null, null));
            if (p.AsEpisode != episode) throw new Exception($"'{path}' bölüm olarak -> {p.AsEpisode}, beklenen {episode}");
        }
        Maybe(@"D:\Band.of.Brothers.Part.01.1080p.mkv", "Band of Brothers Part 01", null, new("Band of Brothers", null, 1, 1, SeasonGuessed: true));
        Maybe(@"D:\Planet Earth (2006) 03 of 11.mkv", "Planet Earth", 2006, new("Planet Earth", 2006, 1, 3, SeasonGuessed: true));
        Maybe(@"D:\Band of Brothers\Part 02.mkv", "Part 02", null, new("Band of Brothers", null, 1, 2, SeasonGuessed: true));
        Maybe(@"D:\The.Daily.Show.2024.03.12.720p.mkv", "The Daily Show", 2024, new("The Daily Show", null, 1, null, SeasonGuessed: true));
        Maybe(@"D:\Open Season 2 (2008)\Open Season 2.mkv", "Open Season 2", 2008, new("Open", null, 2, null, TitleGuessed: true));
        Maybe(@"D:\Leyla ile Mecnun 3. Sezon\Veda.mkv", "Veda", null, new("Leyla ile Mecnun", null, 3, null, TitleGuessed: true));
        Maybe(@"D:\Dune.Part.1.mkv", "Dune Part 1", null, null);
        // a number at the end, when no film is called that
        Maybe(@"D:\One Piece - 1001.mkv", "One Piece - 1001", null, new("One Piece", null, 1, 1001, SeasonGuessed: true));
        Maybe(@"D:\Naruto Shippuuden - Episode 135.mkv", "Naruto Shippuuden - Episode 135", null, new("Naruto Shippuuden", null, 1, 135, SeasonGuessed: true));
        Maybe(@"D:\Leyla ile Mecnun 103.720p.mkv", "Leyla ile Mecnun 103", null, new("Leyla ile Mecnun", null, 1, 103, SeasonGuessed: true));
        Maybe(@"D:\Dark.101.mkv", "Dark 101", null, new("Dark", null, 1, 101, SeasonGuessed: true));
        Maybe(@"D:\Dark 1.01.mkv", "Dark 1 01", null, new("Dark", null, 1, 1, TitleGuessed: true));
        Maybe(@"D:\Diziler\Gibi\Bölüm 3.mp4", "Bölüm 3", null, new("Gibi", null, 1, 3, SeasonGuessed: true));
        Maybe(@"D:\Filmler\300.mkv", "300", null, null);
        Maybe(@"D:\Filmler\300 (2006)\300.mkv", "300", 2006, null);
        Maybe(@"D:\Diziler\Friends 1-10 Sezon\12.avi", "12", null, new("Friends", null, 1, 12, SeasonGuessed: true));
        foreach (var film in new[] { "Recep Ivedik 7", "Star Wars Episode 4", "Blade Runner 2049", "12 Monkeys" }) Maybe($@"D:\{film}.mkv", film, null, null);
        Maybe(@"D:\Kill.Bill.1of2.avi", "Kill Bill 1of2", null, null);
        if (!OtherPart("Gladyator.CD1.avi", "Gladyator.CD2.avi") || OtherPart("Gladyator.CD1.avi", "Gladyator.1080p.mkv")) throw new Exception("filmin iki parçası kopya sayıldı");

        void InFolder(string path, string title, int? year, int s, int? e, bool guessed = false) =>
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
        InFolder(@"D:\Diziler\Lost\Season 1\1x3.mkv", "Lost", null, 1, 3);
        InFolder(@"D:\Diziler\Lost\Season 1\Lost - 1.03 - Tabula Rasa.mkv", "Lost", null, 1, 3);
        InFolder(@"D:\Diziler\Lost\Season 2\03.720p.mkv", "Lost", null, 2, 3);
        InFolder(@"D:\Diziler\Dark (2017)\Dark.S01E02.mkv", "Dark", 2017, 1, 2);
        InFolder(@"D:\Diziler\Band of Brothers\Season 1\Part 04.mkv", "Band of Brothers", null, 1, 4);
        // folders that say nothing about the show are passed over
        InFolder(@"D:\Diziler\Breaking Bad\Season 1\Disc 1\S01E01.mkv", "Breaking Bad", null, 1, 1);
        InFolder(@"D:\Diziler\Breaking Bad\Season 1\1080p\03.mkv", "Breaking Bad", null, 1, 3);
        InFolder(@"D:\Diziler\Breaking Bad\[1080p BluRay x265]\S01E02.mkv", "Breaking Bad", null, 1, 2);
        InFolder(@"D:\Diziler\Breaking Bad\Specials\S00E01.mkv", "Breaking Bad", null, 0, 1);
        InFolder(@"D:\Diziler\Breaking Bad\Specials\03.mkv", "Breaking Bad", null, 0, 3);
        InFolder(@"D:\Diziler\Gibi\Bölümler\3. Bölüm.mp4", "Gibi", null, 1, 3, true);
        InFolder(@"D:\Diziler\Friends 1-10 Sezon\5. Sezon\12.avi", "Friends", null, 5, 12);
        InFolder(@"D:\Diziler\Friends S01-S10\Friends S05\12.avi", "Friends", null, 5, 12);
        InFolder(@"D:\Diziler\Jujutsu Kaisen 2nd Season\05.mkv", "Jujutsu Kaisen", null, 2, 5);
        InFolder(@"D:\Diziler\Battlestar Galactica (2003)\Battlestar Galactica\S01E01.mkv", "Battlestar Galactica", 2003, 1, 1);
        // ...but these are shows
        InFolder(@"D:\Diziler\Extras\S01E01.mkv", "Extras", null, 1, 1);
        InFolder(@"D:\Diziler\Episodes\Season 1\S01E01.mkv", "Episodes", null, 1, 1);
        InFolder(@"D:\Diziler\24-1. Sezon\03.mkv", "24", null, 1, 3);
        // an episode's name isn't its number
        InFolder(@"D:\Diziler\Lost\Season 1\Area 51.mkv", "Lost", null, 1, null);
        // without a number it still belongs to the season
        InFolder(@"D:\Diziler\Game of Thrones\Season 1\Winter Is Coming.mkv", "Game of Thrones", null, 1, null);
        InFolder(@"D:\Diziler\Gibi\1. Sezon\Kamera Arkası.mp4", "Gibi", null, 1, null);
        InFolder(@"D:\Diziler\The Daily Show\Season 29\The.Daily.Show.2024.03.12.mkv", "The Daily Show", null, 29, null);

        void Film(string path, string title, int? year, bool guessed = false) =>
            Same(path, Parse(path) with { AsEpisode = null }, new ParsedName(title, year, null, null, TitleGuessed: guessed));
        Film(@"D:\Filmler\Bölüm 3.mp4", "Bölüm 3", null);                       // no season folder: could be a film
        Film(@"D:\Filmler\300.mkv", "300", null);
        Film(@"D:\Filmler\Gladiator (2000)\film.mkv", "Gladiator", 2000);       // a name that says nothing: the folder's
        Film(@"D:\Filmler\Gladiator.2000.1080p\title_t00.mkv", "Gladiator", 2000);
        Film(@"D:\İndirilenler\movie.1080p.mkv", "İndirilenler", null, true);   // and only a guess when it has no year
        Film(@"D:\Filmler\Heat (1995)\1080p\film.mkv", "Heat", 1995);
        Film(@"D:\Filmler\Heat (1995)\1080p.BluRay.mkv", "Heat", 1995);
        Film(@"D:\Filmler\Heat (1995)\Heat\Heat.mkv", "Heat", 1995);
        Film(@"D:\Filmler\Heat (1995)\Disc 1\title_t00.mkv", "Heat", 1995);
        Film(@"D:\Filmler\Dune (1984)\Dune.mkv", "Dune", 1984);
        Film(@"D:\Filmler\Bilim Kurgu (2020)\Dune.mkv", "Dune", null);
        Film(@"D:\Filmler\Wonder Woman 1984 (2020)\Wonder Woman 1984.mkv", "Wonder Woman 1984", 2020);
        Film(@"D:\Filmler\Gladiator (2000)\CD1.avi", "Gladiator", 2000);
        Film(@"D:\Filmler\(2010) Inception.mkv", "Inception", 2010);
        Film(@"D:\Marvel\1- Iron Man (2008)\Iron Man.mkv", "Iron Man", 2008);
        Film(@"D:\Filmler\Fight Club - Dövüş Kulübü (1999)\Dövüş Kulübü.mkv", "Dövüş Kulübü", 1999);
        Maybe(@"D:\Diziler\Firefly\Season 1\Serenity (2005).mkv", "Serenity", 2005, new("Firefly", null, 1, null, TitleGuessed: true));
    }
}
