using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LustreKolektor;

/// <summary>Zanrovi koncepta Lustre, redom po prednosti kad pesma ima vise oznaka.</summary>
public static class Genres
{
    public const string DeepHouse = "deep house";
    public const string OrganicHouse = "organic house";
    public const string MelodicHouse = "melodic house";
    public const string Lounge = "lounge";
    public const string Jazz = "jazz";
    public const string Chillout = "chillout";
    public const string Downtempo = "downtempo";

    public static readonly IReadOnlyList<(string Genre, string[] Keys)> Keywords =
    [
        (DeepHouse, ["deep house", "deephouse", "deep-house"]),
        (OrganicHouse, ["organic house", "afro house"]),
        (MelodicHouse, ["melodic house", "progressive house"]),
        (Lounge, ["lounge", "bossa nova", "bossa"]),
        (Jazz, ["nu jazz", "nu-jazz", "acid jazz", "jazzy", "jazz"]),
        (Chillout, ["chillout", "chill out", "chill-out", "chill", "balearic"]),
        (Downtempo, ["downtempo", "down tempo", "trip hop", "trip-hop", "triphop"]),
    ];
}

/// <summary>Atmosfera = podfolder u testnoj biblioteci.</summary>
public static class Moods
{
    public const string Morning = "Jutro";
    public const string Day = "Dan";
    public const string Evening = "Vece";
}

/// <summary>Profil zvuka po zanru: opseg tempa i najveca ostrina (spektralni centroid).</summary>
public sealed record GenreProfile(double MinBpm, double MaxBpm, double MaxCentroidHz);

/// <summary>Izmereni zvuk jedne pesme (iz skenera radija i dodatne provere kolektora).</summary>
public sealed record SoundFacts(
    double? Bpm,
    bool TempoStable,
    double? Lufs,
    double? CentroidHz,
    double? CutoffHz,
    double ClipRatio,
    int InnerSilences);

/// <summary>Pravila izbora. Sva su ovde da bi se lako videla i testirala.</summary>
public static partial class Rules
{
    public const double MinSeconds = 150;
    public const double MaxSeconds = 600;
    public const int MinKbps = 192;
    public const int KbpsTolerance = 8;
    public const int MinScore = 60;

    public static readonly IReadOnlyDictionary<string, GenreProfile> Profiles = new Dictionary<string, GenreProfile>
    {
        [Genres.Lounge] = new(80, 122, 2800),
        [Genres.DeepHouse] = new(115, 126, 3000),
        [Genres.OrganicHouse] = new(110, 124, 3000),
        [Genres.MelodicHouse] = new(115, 126, 3200),
        [Genres.Chillout] = new(70, 115, 2800),
        [Genres.Downtempo] = new(70, 112, 2800),
        [Genres.Jazz] = new(60, 130, 3000),
    };

    /// <summary>Delovi pesama, a ne kompletne kompozicije.</summary>
    private static readonly string[] Partial =
    [
        "acapella", "a cappella", "acappella", "a capella", "pells", "stem", "stems", "sample", "samples",
        "sample pack", "loop", "loops", "intro", "outro", "interlude", "skit", "jingle", "snippet", "preview",
        "sketch", "rough", "demo", "drum track", "vocals only", "vocal only", "beat only",
    ];

    /// <summary>Oznake koje ne odgovaraju atmosferi kafica.</summary>
    private static readonly string[] Experimental =
    [
        "improv", "avant", "free jazz", "spoken word", "poetry", "poem", "noise", "harsh", "drone", "glitch",
        "industrial", "dark ambient", "experimental", "metal", "punk", "breakcore", "gabber", "hardcore",
        "psytrance", "dubstep", "speedcore", "field recording",
    ];

    private static readonly string[] DjMix =
        ["mix0", "medley", "dj mix", "discomixer", "continuous mix", "ssrdj", "megamix", "mixtape"];

    private static readonly string[] Remix = ["remix", "rmx", "bootleg", "rework", "re-edit"];

    /// <summary>Grupa zanra za ravnotezu biblioteke (deep, organic i melodic house su jedna grupa).</summary>
    public static string GroupOf(string genre) => genre is Genres.DeepHouse or Genres.OrganicHouse or Genres.MelodicHouse ? "house" : genre;

    /// <summary>Udeo svake grupe u biblioteci. Zbir je 100%; kolektor dozvoljava 10% vise po grupi.</summary>
    public static readonly IReadOnlyDictionary<string, double> GroupShares = new Dictionary<string, double>
    {
        ["house"] = 0.30,
        [Genres.Lounge] = 0.20,
        [Genres.Jazz] = 0.20,
        [Genres.Chillout] = 0.15,
        [Genres.Downtempo] = 0.15,
    };

    /// <summary>Najvise pesama jedne grupe za dati cilj.</summary>
    public static int GroupCap(string group, int target) =>
        (int)Math.Ceiling(target * GroupShares.GetValueOrDefault(group, 0.15) * 1.1);

    /// <summary>Naziv licence za evidenciju. Vlasnik je odlucio (22.11.2026.) da se nista ne preskace zbog licence.</summary>
    public static string LicenseLabel(string? url)
    {
        var u = (url ?? string.Empty).Trim().ToLowerInvariant();
        if (u.Length == 0)
        {
            return "licenca nepoznata";
        }

        if (u.Contains("publicdomain/zero", StringComparison.Ordinal))
        {
            return "CC0";
        }

        if (u.Contains("publicdomain", StringComparison.Ordinal))
        {
            return "javno dobro";
        }

        var m = LicenseCode().Match(u);
        return m.Success ? "CC " + m.Groups[1].Value.ToUpperInvariant() : "druga licenca: " + u;
    }

    public static bool IsPartial(string text) => ContainsWord(text, Partial);

    public static bool IsExperimental(string tags) => tags.Length > 0 && Experimental.Any(k => tags.Contains(k, StringComparison.OrdinalIgnoreCase));

    public static bool IsDjMix(string text) => DjMix.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

    public static bool IsRemix(string title) => Remix.Any(k => title.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>Prvi zanr koncepta koji se nalazi u oznakama, ili null.</summary>
    public static string? GenreOf(string tags)
    {
        foreach (var (genre, keys) in Genres.Keywords)
        {
            if (ContainsWord(tags, keys))
            {
                return genre;
            }
        }

        return null;
    }

    /// <summary>Atmosfera iz zanra i tempa.</summary>
    public static string MoodOf(string? genre, double? bpm) => genre switch
    {
        Genres.DeepHouse or Genres.OrganicHouse or Genres.MelodicHouse => Moods.Evening,
        Genres.Jazz => Moods.Morning,
        Genres.Downtempo when bpm is < 85 => Moods.Morning,
        Genres.Lounge or Genres.Chillout or Genres.Downtempo => Moods.Day,
        _ when bpm is >= 115 => Moods.Evening,
        _ when bpm is > 0 and < 90 => Moods.Morning,
        _ => Moods.Day,
    };

    /// <summary>Izvodjac je prazan, "nepoznat" ili sa pokvarenim slovima (pogresno kodiranje).</summary>
    public static bool BadArtist(string artist, string title)
    {
        var a = Normalize(artist);
        if (a.Length == 0 || a is "unknown artist" or "unknown" or "various artists" or "va")
        {
            return true;
        }

        var letters = (artist + title).Where(char.IsLetter).ToArray();
        if (letters.Length == 0)
        {
            return true;
        }

        var broken = letters.Count(c => c is >= 'À' and <= 'ÿ');
        return broken / (double)letters.Length > 0.3;
    }

    /// <summary>Kljuc za prepoznavanje istog snimka: izvodjac, naslov i trajanje (u koracima od 4 s).</summary>
    public static string DuplicateKey(string artist, string title, double seconds) =>
        Normalize(artist) + "|" + Normalize(title) + "|" + ((int)(seconds / 4)).ToString(CultureInfo.InvariantCulture);

    /// <summary>Delovi imena izvodjaca, da se prepozna isti izvodjac i u saradnjama ("A & B", "A aka B").</summary>
    public static IReadOnlySet<string> ArtistTokens(string artist)
    {
        var stop = new HashSet<string> { "music", "band", "project", "trio", "quartet", "quintet", "orchestra", "the", "and", "aka", "feat", "sound", "sounds", "collective", "ensemble", "records", "various", "artists" };
        var result = new HashSet<string>();
        foreach (var part in ArtistSplit().Split(" " + artist.ToLowerInvariant() + " "))
        {
            var n = AkaPrefix().Replace(Normalize(part), string.Empty);
            if (n.Length == 0)
            {
                continue;
            }

            result.Add(n);
            result.Add(n.Replace(" ", string.Empty, StringComparison.Ordinal));
            foreach (var w in n.Split(' '))
            {
                if (w.Length >= 4 && !stop.Contains(w))
                {
                    result.Add(w);
                }
            }
        }

        return result;
    }

    /// <summary>Ocena 0-100 koliko zvuk odgovara profilu zanra, i razlozi za nizu ocenu.</summary>
    public static (int Score, IReadOnlyList<string> Reasons) Fit(string genre, SoundFacts s)
    {
        var profile = Profiles.TryGetValue(genre, out var p) ? p : Profiles[Genres.Chillout];
        double score = 100;
        var why = new List<string>();
        if (s.Bpm is { } bpm and > 0)
        {
            // spori zanrovi: tempo se cesto meri kao polovina ili dvostruko
            var best = new[] { bpm, bpm / 2, bpm * 2 }.MinBy(b => Distance(b, profile));
            var d = Distance(best, profile);
            if (d > 0)
            {
                score -= Math.Min(40, d * 2);
                why.Add($"tempo {best:0} van {profile.MinBpm:0}-{profile.MaxBpm:0}");
            }
        }
        else
        {
            score -= 15;
            why.Add("tempo nije izmeren");
        }

        if (s.CentroidHz is { } c && c > profile.MaxCentroidHz)
        {
            score -= Math.Min(30, (c - profile.MaxCentroidHz) / 40);
            why.Add("ostriji zvuk");
        }

        if (s.Lufs is { } l)
        {
            if (l < -19)
            {
                score -= 25;
                why.Add("tih snimak");
            }
            else if (l > -6)
            {
                score -= 15;
                why.Add("preglasno");
            }
        }

        if (s.CutoffHz is { } cut and > 0 and < 15000)
        {
            score -= 25;
            why.Add($"zvuk sece na {cut / 1000:0.0} kHz");
        }

        if (s.ClipRatio > 0.001)
        {
            score -= 20;
            why.Add("klipovanje");
        }

        if (s.InnerSilences > 0)
        {
            score -= 30;
            why.Add("tisina usred pesme");
        }

        if (genre is Genres.DeepHouse or Genres.MelodicHouse or Genres.OrganicHouse && !s.TempoStable)
        {
            score -= 20;
            why.Add("neravnomeran ritam");
        }

        return ((int)Math.Max(0, Math.Round(score)), why);
    }

    /// <summary>
    /// Naslov bez broja numere i ponovljenog imena izvodjaca:
    /// "01 - Monochromatic - Immobility-" (izvodjac MonoChromatic) -> "Immobility".
    /// </summary>
    public static string CleanTitle(string title, string artist)
    {
        var t = title.Trim();
        for (var pass = 0; pass < 2; pass++)
        {
            t = TrackNumber().Replace(t, string.Empty).Trim();
            if (artist.Length > 0 && t.StartsWith(artist + " - ", StringComparison.OrdinalIgnoreCase))
            {
                t = t[(artist.Length + 3)..].Trim();
            }
        }

        t = t.TrimEnd('-', '_', ' ');
        return t.Length == 0 ? title.Trim() : t;
    }

    public static string Normalize(string? s)
    {
        var text = (s ?? string.Empty).Normalize(NormalizationForm.FormKD);
        var ascii = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                ascii.Append(char.ToLowerInvariant(ch));
            }
        }

        var t = Brackets().Replace(ascii.ToString(), " ");
        t = LeadingNumber().Replace(t.Trim(), string.Empty);
        return NonWord().Replace(t, " ").Trim();
    }

    /// <summary>Naziv bezbedan za Windows folder ili fajl.</summary>
    public static string SafeName(string s, int max = 80)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(s.Select(ch => invalid.Contains(ch) || ch < ' ' ? '_' : ch).ToArray()).Trim(' ', '.');
        if (clean.Length > max)
        {
            clean = clean[..max].Trim(' ', '.');
        }

        return clean.Length == 0 ? "nepoznato" : clean;
    }

    private static double Distance(double bpm, GenreProfile p) =>
        bpm >= p.MinBpm && bpm <= p.MaxBpm ? 0 : Math.Min(Math.Abs(bpm - p.MinBpm), Math.Abs(bpm - p.MaxBpm));

    private static bool ContainsWord(string text, IEnumerable<string> keys)
    {
        var t = " " + Separators().Replace(text.ToLowerInvariant(), " ") + " ";
        foreach (var k in keys)
        {
            var i = t.IndexOf(k, StringComparison.Ordinal);
            while (i >= 0)
            {
                var before = t[i - 1];
                var afterIndex = i + k.Length;
                var after = afterIndex < t.Length ? t[afterIndex] : ' ';
                if (!char.IsLetter(before) && !char.IsLetter(after))
                {
                    return true;
                }

                i = t.IndexOf(k, i + 1, StringComparison.Ordinal);
            }
        }

        return false;
    }

    [GeneratedRegex(@"licenses/([a-z\-+]+)/")]
    private static partial Regex LicenseCode();

    [GeneratedRegex(@"[_/,;|()\[\]\-]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"\s*(?:&|,|\+| aka | a\.k\.a\.? | feat\.? | ft\.? | vs\.? | and | x | with )\s*")]
    private static partial Regex ArtistSplit();

    [GeneratedRegex(@"^(aka|a k a) ")]
    private static partial Regex AkaPrefix();

    [GeneratedRegex(@"\(.*?\)|\[.*?\]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"^\d+\s*[-_.]\s*")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"^\d{1,3}\s*[-_.)]\s*")]
    private static partial Regex TrackNumber();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonWord();
}
