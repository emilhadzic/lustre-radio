using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace LustreKolektor;

/// <summary>Jedan snimak koji izvor nudi (pre preuzimanja).</summary>
public sealed record CandidateTrack
{
    public required string Source { get; init; }
    public required string SourceId { get; init; }
    public required string ReleaseId { get; init; }
    public required string DownloadUrl { get; init; }
    public string Extension { get; init; } = ".mp3";
    public string Artist { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Release { get; init; } = string.Empty;
    public string Tags { get; init; } = string.Empty;

    /// <summary>Izdavac (netlabel) na izvoru, ako je poznat.</summary>
    public string Publisher { get; init; } = string.Empty;

    public string LicenseUrl { get; init; } = string.Empty;
    public string Page { get; init; } = string.Empty;
    public double? Seconds { get; init; }
    public int? Kbps { get; init; }
    public bool Lossless { get; init; }
    public long SizeBytes { get; init; }
}

/// <summary>Izvor muzike. Samo zvanicni javni nacini pretrage i preuzimanja.</summary>
public interface ICatalogSource
{
    string Name { get; }

    /// <summary>Kandidati, redom po prednosti. Izdanja koja je kolektor vec obradio se preskacu.</summary>
    IAsyncEnumerable<CandidateTrack> Candidates(Func<string, bool> releaseDone, CancellationToken ct);

    /// <summary>Preuzima jedan fajl. Vraca false ako izvor odbije preuzimanje (tada se izvor iskljucuje do sledeceg pokretanja).</summary>
    Task<bool> Download(CandidateTrack track, string targetPath, CancellationToken ct);
}

/// <summary>Zajednicki HTTP klijent kolektora (jedini mrezni kod u celom sistemu Lustre osim najava).</summary>
public static class Http
{
    public static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LustreKolektor/1.0 (+https://github.com/emilhadzic/lustre-radio; Caffe Lustre)");
        return c;
    }

    public static async Task<JsonDocument?> Json(string url, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var response = await Client.GetAsync(url, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                    {
                        return null;
                    }

                    throw new HttpRequestException("HTTP " + (int)response.StatusCode);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
            {
                if (attempt == 3)
                {
                    Log.Line($"  mreza: {url[..Math.Min(url.Length, 90)]}: {ex.Message}");
                    return null;
                }

                await Task.Delay(TimeSpan.FromSeconds(3 * attempt), ct).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <summary>Preuzimanje u fajl. Vraca false na 403 (izvor ne dozvoljava). Ostale greske bacaju izuzetak.</summary>
    public static async Task<bool> File(string url, string target, long maxBytes, CancellationToken ct)
    {
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        var buffer = new byte[1 << 16];
        long total = 0;
        int n;
        while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += n;
            if (total > maxBytes)
            {
                throw new InvalidDataException("fajl je veci od dozvoljenog");
            }

            await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
        }

        return true;
    }

    public static string Text(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
        {
            return string.Empty;
        }

        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? string.Empty,
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.Array => string.Join(" ", v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText())),
            _ => string.Empty,
        };
    }

    public static double? Seconds(string s)
    {
        s = s.Trim();
        if (s.Length == 0)
        {
            return null;
        }

        if (s.Contains(':', StringComparison.Ordinal))
        {
            double total = 0;
            foreach (var part in s.Split(':'))
            {
                if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
                {
                    return null;
                }

                total = (total * 60) + p;
            }

            return total;
        }

        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}

/// <summary>
/// Internet Archive, zbirka "netlabels": zvanicni javni API za pretragu (scrape) i metapodatke,
/// fajlovi se preuzimaju sa archive.org/download, kako sajt nudi.
/// </summary>
public sealed class InternetArchiveSource : ICatalogSource
{
    private const string Query =
        "collection:netlabels AND mediatype:audio AND subject:(\"deep house\" OR deephouse OR lounge OR chillout OR \"chill out\" OR downtempo OR \"trip hop\" OR \"nu jazz\" OR jazz OR \"organic house\" OR \"melodic house\" OR bossa)";

    private static readonly Dictionary<string, (string Kind, bool Lossless)> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VBR MP3"] = ("MP3", false), ["MP3"] = ("MP3", false), ["320Kbps MP3"] = ("MP3", false), ["256Kbps MP3"] = ("MP3", false),
        ["192Kbps MP3"] = ("MP3", false), ["160Kbps MP3"] = ("MP3", false), ["128Kbps MP3"] = ("MP3", false), ["64Kbps MP3"] = ("MP3", false),
        ["Flac"] = ("FLAC", true), ["24bit Flac"] = ("FLAC", true), ["Ogg Vorbis"] = ("OGG", false), ["WAVE"] = ("WAV", true),
    };

    public string Name => "Internet Archive";

    public int MaxReleases { get; init; } = 3000;

    public async IAsyncEnumerable<CandidateTrack> Candidates(Func<string, bool> releaseDone, [EnumeratorCancellation] CancellationToken ct)
    {
        var items = new List<(string Id, string Title, string Creator, string Subject, string License, double Downloads, string Publisher)>();
        string? cursor = null;
        do
        {
            var url = "https://archive.org/services/search/v1/scrape?fields=identifier,title,creator,subject,licenseurl,downloads,collection&count=1000&q="
                + Uri.EscapeDataString(Query) + (cursor is null ? string.Empty : "&cursor=" + Uri.EscapeDataString(cursor));
            using var doc = await Http.Json(url, ct).ConfigureAwait(false);
            if (doc is null)
            {
                break;
            }

            foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                _ = double.TryParse(Http.Text(it, "downloads"), NumberStyles.Float, CultureInfo.InvariantCulture, out var downloads);
                items.Add((Http.Text(it, "identifier"), Http.Text(it, "title"), Http.Text(it, "creator"), Http.Text(it, "subject"), Http.Text(it, "licenseurl"), downloads, PublisherOf(it)));
            }

            cursor = doc.RootElement.TryGetProperty("cursor", out var c) ? c.GetString() : null;
        }
        while (cursor is not null && items.Count < 20000);

        Log.Line($"Internet Archive: {items.Count} izdanja u pretrazi (to nisu pesme).");

        // popularnija izdanja prvo, ali ne uvek ista (lagano mesanje u grupama od po 50),
        // i naizmenicno po grupama zanra, da biblioteka ne bude samo jedan stil
        var rng = new Random(DateTime.Now.DayOfYear);
        var queues = items.Where(i => i.Id.Length > 0 && !releaseDone("ia:" + i.Id) && Rules.GenreOf(i.Subject) is not null)
            .OrderByDescending(i => i.Downloads)
            .Select((i, n) => (Item: i, Rank: (n / 50) + rng.NextDouble()))
            .OrderBy(x => x.Rank)
            .Select(x => x.Item)
            .GroupBy(i => Rules.GroupOf(Rules.GenreOf(i.Subject)!))
            .Select(g => new Queue<(string Id, string Title, string Creator, string Subject, string License, double Downloads, string Publisher)>(g))
            .ToList();
        var ordered = new List<(string Id, string Title, string Creator, string Subject, string License, double Downloads, string Publisher)>();
        while (ordered.Count < MaxReleases && queues.Any(q => q.Count > 0))
        {
            foreach (var q in queues.Where(q => q.Count > 0))
            {
                ordered.Add(q.Dequeue());
            }
        }

        foreach (var item in ordered)
        {
            ct.ThrowIfCancellationRequested();
            var tags = item.Subject + " " + item.Title;
            if (Rules.GenreOf(item.Subject) is null || Rules.IsExperimental(tags) || Rules.IsDjMix(tags))
            {
                yield return Skip(item.Id);
                continue;
            }

            using var md = await Http.Json("https://archive.org/metadata/" + Uri.EscapeDataString(item.Id), ct).ConfigureAwait(false);
            if (md is null || !md.RootElement.TryGetProperty("files", out var files))
            {
                yield return Skip(item.Id);
                continue;
            }

            var meta = md.RootElement.TryGetProperty("metadata", out var m) ? m : default;
            var license = meta.ValueKind == JsonValueKind.Object ? Http.Text(meta, "licenseurl") : string.Empty;
            if (license.Length == 0)
            {
                license = item.License;
            }

            var releaseTitle = meta.ValueKind == JsonValueKind.Object ? Http.Text(meta, "title") : item.Title;
            var groups = new Dictionary<string, List<(string Kind, bool Lossless, JsonElement File)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files.EnumerateArray())
            {
                if (!Formats.TryGetValue(Http.Text(f, "format"), out var fmt))
                {
                    continue;
                }

                var name = Http.Text(f, "name");
                var key = Path.GetFileNameWithoutExtension(name.Split('/')[^1]);
                if (!groups.TryGetValue(key, out var list))
                {
                    groups[key] = list = [];
                }

                list.Add((fmt.Kind, fmt.Lossless, f));
            }

            foreach (var (_, list) in groups)
            {
                var length = list.Select(x => Http.Seconds(Http.Text(x.File, "length"))).FirstOrDefault(x => x is > 0);
                var choice = Choose(list, length);
                if (choice is null)
                {
                    continue;
                }

                var (kind, lossless, file, kbps) = choice.Value;
                var name = Http.Text(file, "name");
                var artist = FirstNonEmpty(Http.Text(file, "creator"), Http.Text(file, "artist"), meta.ValueKind == JsonValueKind.Object ? Http.Text(meta, "creator") : string.Empty, item.Creator);
                var title = Rules.CleanTitle(FirstNonEmpty(Http.Text(file, "title"), Path.GetFileNameWithoutExtension(name)), artist);
                _ = long.TryParse(Http.Text(file, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size);
                yield return new CandidateTrack
                {
                    Source = Name,
                    SourceId = "ia:" + item.Id + "/" + name,
                    ReleaseId = "ia:" + item.Id,
                    DownloadUrl = "https://archive.org/download/" + Uri.EscapeDataString(item.Id) + "/" + string.Join('/', name.Split('/').Select(Uri.EscapeDataString)),
                    Extension = "." + kind.ToLowerInvariant(),
                    Artist = artist,
                    Title = title,
                    Release = releaseTitle,
                    Tags = item.Subject + " " + Http.Text(file, "genre"),
                    Publisher = item.Publisher,
                    LicenseUrl = license,
                    Page = "https://archive.org/details/" + item.Id,
                    Seconds = length,
                    Kbps = kbps,
                    Lossless = lossless,
                    SizeBytes = size,
                };
            }

            yield return Skip(item.Id);
        }
    }

    public Task<bool> Download(CandidateTrack track, string targetPath, CancellationToken ct) =>
        Http.File(track.DownloadUrl, targetPath, 150L * 1024 * 1024, ct);

    /// <summary>Oznaka da je izdanje pregledano (kolektor ga posle oznacava kao obradjeno).</summary>
    private static CandidateTrack Skip(string id) => new() { Source = "Internet Archive", SourceId = string.Empty, ReleaseId = "ia:" + id, DownloadUrl = string.Empty };

    /// <summary>MP3 od najmanje 192 kbps ima prednost (manje mesta na disku mini racunara); inace lossless; inace OGG.</summary>
    private static (string Kind, bool Lossless, JsonElement File, int? Kbps)? Choose(List<(string Kind, bool Lossless, JsonElement File)> list, double? length)
    {
        int? Kbps(JsonElement f) =>
            length is > 0 && long.TryParse(Http.Text(f, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) && size > 0
                ? (int)Math.Round(size * 8 / length.Value / 1000)
                : null;

        foreach (var (kind, lossless, file) in list.Where(x => x.Kind == "MP3"))
        {
            var k = Kbps(file);
            if (k is null || k >= Rules.MinKbps - Rules.KbpsTolerance)
            {
                return (kind, lossless, file, k);
            }
        }

        var ll = list.FirstOrDefault(x => x.Lossless);
        if (ll.Kind is not null)
        {
            return (ll.Kind, true, ll.File, null);
        }

        foreach (var (kind, lossless, file) in list.Where(x => x.Kind == "OGG"))
        {
            var k = Kbps(file);
            if (k is null || k >= Rules.MinKbps - Rules.KbpsTolerance)
            {
                return (kind, lossless, file, k);
            }
        }

        return null;
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;

    /// <summary>Prva zbirka izdanja koja nije opsta ("netlabels") = izdavac.</summary>
    private static string PublisherOf(JsonElement item)
    {
        if (!item.TryGetProperty("collection", out var c))
        {
            return string.Empty;
        }

        IEnumerable<string> all = c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().Select(x => x.GetString() ?? string.Empty) : [c.GetString() ?? string.Empty];
        return all.FirstOrDefault(x => x.Length > 0 && !x.Equals("netlabels", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
    }
}

/// <summary>
/// ccMixter: javni Query API. Ako sajt odbije preuzimanje fajla (403), izvor se iskljucuje
/// do sledeceg pokretanja; ogranicenje se ne zaobilazi.
/// </summary>
public sealed class CcMixterSource : ICatalogSource
{
    private static readonly string[] Tags = ["lounge", "chill", "downtempo", "jazz", "deep_house", "nu_jazz", "trip_hop", "bossa_nova"];

    public string Name => "ccMixter";

    public async IAsyncEnumerable<CandidateTrack> Candidates(Func<string, bool> releaseDone, [EnumeratorCancellation] CancellationToken ct)
    {
        var seen = new HashSet<string>();
        foreach (var tag in Tags)
        {
            for (var offset = 0; offset < 600; offset += 100)
            {
                using var doc = await Http.Json($"https://ccmixter.org/api/query?f=json&tags={tag}&sort=rank&limit=100&offset={offset}", ct).ConfigureAwait(false);
                if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                {
                    break;
                }

                foreach (var r in doc.RootElement.EnumerateArray())
                {
                    var id = Http.Text(r, "upload_id");
                    if (id.Length == 0 || !seen.Add(id) || releaseDone("cc:" + id))
                    {
                        continue;
                    }

                    if (!r.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    var audio = files.EnumerateArray().FirstOrDefault(f =>
                        f.TryGetProperty("file_format_info", out var info) && Http.Text(info, "media-type") == "audio");
                    if (audio.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var info = audio.GetProperty("file_format_info");
                    var ext = "." + FirstNonEmpty(Http.Text(info, "default-ext"), "mp3").ToLowerInvariant();
                    yield return new CandidateTrack
                    {
                        Source = Name,
                        SourceId = "cc:" + id,
                        ReleaseId = "cc:" + id,
                        DownloadUrl = Http.Text(audio, "download_url"),
                        Extension = ext,
                        Artist = FirstNonEmpty(Http.Text(r, "user_real_name"), Http.Text(r, "user_name")),
                        Title = Rules.CleanTitle(Http.Text(r, "upload_name"), FirstNonEmpty(Http.Text(r, "user_real_name"), Http.Text(r, "user_name"))),
                        Publisher = "ccMixter: " + Http.Text(r, "user_name"),
                        Tags = Http.Text(r, "upload_tags"),
                        LicenseUrl = Http.Text(r, "license_url"),
                        Page = FirstNonEmpty(Http.Text(r, "file_page_url"), "https://ccmixter.org/files/" + Http.Text(r, "user_name") + "/" + id),
                        Seconds = Http.Seconds(Http.Text(info, "ps")),
                        Lossless = ext is ".flac" or ".wav",
                    };
                }

                await Task.Delay(500, ct).ConfigureAwait(false);
            }
        }
    }

    public Task<bool> Download(CandidateTrack track, string targetPath, CancellationToken ct) =>
        Http.File(track.DownloadUrl, targetPath, 150L * 1024 * 1024, ct);

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;
}
