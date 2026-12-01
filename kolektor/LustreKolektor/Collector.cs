using System.Diagnostics;
using System.Globalization;
using System.Text;
using LustreRadio.Library;

namespace LustreKolektor;

public sealed record CollectorOptions
{
    /// <summary>Glavni folder kolektora (npr. C:\LustreKolektor). Biblioteka je u podfolderu Test.</summary>
    public required string BaseFolder { get; init; }

    /// <summary>Koliko preuzetih pesama treba da bude u testnoj biblioteci; posle toga kolektor staje.</summary>
    public int Target { get; init; } = 100;

    /// <summary>Najduze trajanje jednog pokretanja (0 = bez ogranicenja).</summary>
    public int MaxMinutes { get; init; }

    public int MinScore { get; init; } = Rules.MinScore;

    /// <summary>Najvise pesama iz istog izdanja u jednom pokretanju (raznovrsnost).</summary>
    public int PerRelease { get; init; } = 2;

    /// <summary>Najvise pesama istog izvodjaca u biblioteci.</summary>
    public int PerArtist { get; init; } = 4;

    /// <summary>Kolektor staje kad na disku ostane manje slobodnog prostora od ovoga (GB).</summary>
    public double MinFreeDiskGb { get; init; } = 5;

    /// <summary>Pauza izmedju dva preuzimanja, da se ne opterecuju serveri izvora.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(1);
}

public sealed record RunSummary
{
    public int Added { get; set; }
    public int FromInbox { get; set; }
    public int Downloaded { get; set; }
    public int Removed { get; set; }
    public Dictionary<string, int> Rejected { get; } = [];
    public List<string> AddedSongs { get; } = [];
    public List<string> Notes { get; } = [];

    public void Reject(string reason) => Rejected[reason] = Rejected.GetValueOrDefault(reason) + 1;
}

/// <summary>
/// LUSTRE MUSIC COLLECTOR. Redosled: (1) sta je vlasnik izbacio, (2) folder Ulaz, (3) preuzimanje
/// iz izvora do cilja, (4) evidencija i izvestaj. Radi samo u svom folderu; radio ne dira.
/// </summary>
public sealed class Collector(CollectorOptions options, IReadOnlyList<ICatalogSource> sources)
{
    public const string InboxSource = "Ulaz (rucno)";

    private readonly Dictionary<string, int> _perRelease = [];

    public string Library => Path.Combine(options.BaseFolder, "Test");

    public string Inbox => Path.Combine(options.BaseFolder, "Ulaz");

    public string RemoveFolder => Path.Combine(options.BaseFolder, "Izbaci");

    private string Temp => Path.Combine(options.BaseFolder, "Privremeno");

    private string InboxRejected => Path.Combine(Inbox, "_odbijeno");

    public async Task<RunSummary> RunAsync(CancellationToken ct)
    {
        foreach (var f in new[] { Library, Inbox, RemoveFolder, Temp })
        {
            Directory.CreateDirectory(f);
        }

        Log.To(Path.Combine(options.BaseFolder, "log"));
        Log.Line($"LUSTRE MUSIC COLLECTOR: folder {options.BaseFolder}, cilj {options.Target} preuzetih pesama.");
        var summary = new RunSummary();
        using var store = new Store(Path.Combine(options.BaseFolder, "kolektor.db"));
        try
        {
            SyncRemovals(store, summary);
            ProcessInbox(store, summary);
            await CollectAsync(store, summary, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            summary.Notes.Add("Prekinuto (Ctrl+C ili zatvoren prozor). Sve sto je dodato je sacuvano; sledece pokretanje nastavlja.");
        }
        finally
        {
            foreach (var leftover in Directory.EnumerateFiles(Temp))
            {
                TryDelete(leftover);
            }

            WriteReports(store, summary);
        }

        return summary;
    }

    /// <summary>Pesme u folderu Izbaci, ili obrisane iz biblioteke, trajno se pamte kao izbacene.</summary>
    private static void SyncRemovals(Store store, RunSummary summary, string removeFolder, string library)
    {
        foreach (var file in LibraryFiles.Enumerate([removeFolder]))
        {
            var hash = TrackScanner.HashFile(file);
            if (store.MarkRemovedByHash(hash, "vlasnik: folder Izbaci"))
            {
                summary.Removed++;
            }
            else if (store.StatusOfHash(hash) is null)
            {
                store.Add(new SongRow { Hash = hash, Status = SongStatus.Removed, Reason = "vlasnik: folder Izbaci", Source = "Izbaci", Title = Path.GetFileNameWithoutExtension(file) });
                summary.Removed++;
            }
        }

        var moved = 0;
        foreach (var row in store.InLibrary())
        {
            if (row.Path.Length == 0 || File.Exists(row.Path))
            {
                continue;
            }

            // ceo folder kolektora premesten (npr. na eksterni disk): ista pesma na istom mestu u novoj biblioteci
            var i = row.Path.IndexOf(Path.DirectorySeparatorChar + "Test" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (i >= 0)
            {
                var relocated = Path.Combine(library, row.Path[(i + 6)..]);
                if (!relocated.Equals(row.Path, StringComparison.OrdinalIgnoreCase) && File.Exists(relocated))
                {
                    store.UpdatePath(row.Path, relocated);
                    moved++;
                    continue;
                }
            }

            if (row.Path.StartsWith(library, StringComparison.OrdinalIgnoreCase))
            {
                store.MarkRemovedByPath(row.Path, "vlasnik: fajl obrisan");
                summary.Removed++;
            }
        }

        if (moved > 0)
        {
            Log.Line($"Biblioteka je premestena: azurirano {moved} putanja (pesme se ne preuzimaju ponovo).");
        }

        if (summary.Removed > 0)
        {
            Log.Line($"Izbaceno od strane vlasnika: {summary.Removed} (vise se nece preuzimati).");
        }
    }

    private void SyncRemovals(Store store, RunSummary summary) => SyncRemovals(store, summary, RemoveFolder, Library);

    /// <summary>Muzika koju je vlasnik sam nabavio: ulazi bez ocene ukusa, samo uz proveru zvuka i duplikata.</summary>
    private void ProcessInbox(Store store, RunSummary summary)
    {
        var files = LibraryFiles.Enumerate([Inbox]).Where(f => !f.StartsWith(InboxRejected, StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0)
        {
            return;
        }

        var note = ReadSourceNote();
        Log.Line($"Ulaz: {files.Count} fajlova.");
        foreach (var file in files)
        {
            var (scan, facts) = SoundCheck.Check(file);
            if (!scan.DecodeOk || facts is null)
            {
                MoveToInboxRejected(file, summary, "radio ne moze da procita fajl: " + scan.DecodeError);
                continue;
            }

            if (store.StatusOfHash(scan.ContentHash) is { } st)
            {
                MoveToInboxRejected(file, summary, st == SongStatus.Removed ? "ranije izbacena" : "duplikat");
                continue;
            }

            var artist = scan.Artist.Length > 0 ? scan.Artist : "Nepoznat izvodjac";
            var key = Rules.DuplicateKey(artist, scan.Title, scan.DurationSeconds);
            if (scan.Artist.Length > 0 && store.StatusOfKey(key) is { } st2)
            {
                MoveToInboxRejected(file, summary, st2 == SongStatus.Removed ? "ranije izbacena" : "duplikat");
                continue;
            }

            var genre = Rules.GenreOf(string.Join(' ', scan.Genres) + " " + scan.Album) ?? string.Empty;
            var mood = Rules.MoodOf(genre.Length > 0 ? genre : null, facts.Bpm);
            var target = UniquePath(Path.Combine(Library, mood, Rules.SafeName(artist)), Path.GetFileName(file));
            File.Move(file, target);
            store.Add(new SongRow
            {
                Hash = scan.ContentHash,
                Key = key,
                Status = SongStatus.InLibrary,
                Source = note.Length > 0 ? InboxSource + ": " + note : InboxSource,
                License = "po izjavi vlasnika",
                Artist = artist,
                Title = scan.Title,
                Release = scan.Album ?? string.Empty,
                Genre = genre,
                Mood = mood,
                Bpm = facts.Bpm,
                Lufs = facts.Lufs,
                Seconds = scan.DurationSeconds,
                Path = target,
                Labels = Rules.IsRemix(scan.Title) ? "remiks" : string.Empty,
            });
            summary.Added++;
            summary.FromInbox++;
            summary.AddedSongs.Add($"{artist} - {scan.Title} (Ulaz)");
            Log.Line($"  + Ulaz: {artist} - {scan.Title} -> {mood}");
        }
    }

    private async Task CollectAsync(Store store, RunSummary summary, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var downloadedInLibrary = store.CountInLibrary() - store.All().Count(r => r.Status == SongStatus.InLibrary && r.Source.StartsWith(InboxSource, StringComparison.Ordinal));
        if (downloadedInLibrary >= options.Target)
        {
            Log.Line($"Cilj je vec dostignut ({downloadedInLibrary} preuzetih pesama u biblioteci). Za vise pesama pokrenite sa vecim ciljem.");
            return;
        }

        var (badReleases, badPublishers) = store.Learned();
        if (badReleases.Count + badPublishers.Count > 0)
        {
            Log.Line($"Naucio iz izbacenih pesama: preskacem {badReleases.Count} izdanja i {badPublishers.Count} izdavaca.");
        }

        foreach (var source in sources)
        {
            var errors = 0;
            Log.Line($"Izvor: {source.Name}");
            await foreach (var c in source.Candidates(store.ReleaseDone, ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                if (downloadedInLibrary >= options.Target || (options.MaxMinutes > 0 && clock.Elapsed.TotalMinutes >= options.MaxMinutes))
                {
                    break;
                }

                if (c.SourceId.Length == 0)
                {
                    store.MarkRelease(c.ReleaseId);
                    continue;
                }

                if (FreeDiskGb() is { } free && free < options.MinFreeDiskGb)
                {
                    summary.Notes.Add($"Na disku je ostalo samo {free:0.0} GB. Kolektor je stao da ne bi napunio disk (granica {options.MinFreeDiskGb:0} GB).");
                    Log.Line($"Malo mesta na disku ({free:0.0} GB): kolektor staje.");
                    return;
                }

                if (store.KnownSourceId(c.SourceId))
                {
                    continue;
                }

                var genre = Rules.GenreOf(c.Tags) ?? Rules.GenreOf(c.Title);
                var preReject = PreFilter(c, genre);
                if (preReject is not null)
                {
                    Reject(store, summary, c, preReject);
                    continue;
                }

                if (badReleases.Contains(c.ReleaseId))
                {
                    Reject(store, summary, c, "izdanje iz kog je vlasnik izbacio pesmu");
                    continue;
                }

                if (c.Publisher.Length > 0 && badPublishers.Contains(c.Publisher))
                {
                    Reject(store, summary, c, "izdavac cije je pesme vlasnik vise puta izbacio");
                    continue;
                }

                if (_perRelease.GetValueOrDefault(c.ReleaseId) >= options.PerRelease)
                {
                    continue;
                }

                var group = Rules.GroupOf(genre!);
                if (DownloadedInGroup(store, group) >= Rules.GroupCap(group, options.Target))
                {
                    continue; // ova grupa zanra je popunjena; mesto ostaje za ostale
                }

                var tokens = Rules.ArtistTokens(c.Artist);
                if (store.ArtistCount(tokens) >= options.PerArtist)
                {
                    Reject(store, summary, c, "izvodjac vec ima dovoljno pesama");
                    continue;
                }

                var temp = Path.Combine(Temp, "preuzimanje" + c.Extension);
                try
                {
                    if (!await source.Download(c, temp, ct).ConfigureAwait(false))
                    {
                        summary.Notes.Add($"{source.Name} ne dozvoljava automatsko preuzimanje fajlova (403). Izvor je preskocen; ogranicenje se ne zaobilazi.");
                        Log.Line($"  {source.Name} je odbio preuzimanje (403): izvor se preskace.");
                        break;
                    }

                    summary.Downloaded++;
                    errors = 0;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    TryDelete(temp);
                    Log.Line($"  greska pri preuzimanju {c.Artist} - {c.Title}: {ex.Message}");
                    if (++errors >= 10)
                    {
                        summary.Notes.Add($"{source.Name}: 10 gresaka zaredom pri preuzimanju (internet?). Izvor je preskocen u ovom pokretanju.");
                        break;
                    }

                    continue;
                }

                if (Accept(store, summary, c, genre!, temp))
                {
                    downloadedInLibrary++;
                    _perRelease[c.ReleaseId] = _perRelease.GetValueOrDefault(c.ReleaseId) + 1;
                    Log.Line($"  [{downloadedInLibrary}/{options.Target}] + {c.Artist} - {c.Title}");
                    summary.AddedSongs.Add($"{c.Artist} - {c.Title} ({genre}, {c.Source})");
                }

                TryDelete(temp);
                await Task.Delay(options.Pause, ct).ConfigureAwait(false);
            }

            if (downloadedInLibrary >= options.Target)
            {
                break;
            }
        }
    }

    private double? FreeDiskGb()
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(options.BaseFolder));
            return root is null ? null : new DriveInfo(root).AvailableFreeSpace / 1024.0 / 1024 / 1024;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static int DownloadedInGroup(Store store, string group) =>
        store.InLibrary().Count(r => !r.Source.StartsWith(InboxSource, StringComparison.Ordinal) && r.Genre.Length > 0 && Rules.GroupOf(r.Genre) == group);

    /// <summary>Provere pre preuzimanja (bez trosenja interneta).</summary>
    private static string? PreFilter(CandidateTrack c, string? genre)
    {
        var text = c.Title + " " + c.Tags;
        if (c.Seconds is { } s && (s < Rules.MinSeconds || s > Rules.MaxSeconds))
        {
            return "trajanje van 2:30-10:00";
        }

        if (Rules.IsPartial(c.Title + " " + c.Tags))
        {
            return "deo pesme (vokal, semplovi, loop, intro...)";
        }

        if (Rules.IsDjMix(text))
        {
            return "DJ miks";
        }

        if (Rules.IsExperimental(text))
        {
            return "eksperimentalne oznake";
        }

        if (Rules.BadArtist(c.Artist, c.Title))
        {
            return "izvodjac bez imena";
        }

        if (!c.Lossless && c.Kbps is { } k && k < Rules.MinKbps - Rules.KbpsTolerance)
        {
            return "kompresovano ispod 192 kbps";
        }

        return genre is null ? "zanr van koncepta" : null;
    }

    private bool Accept(Store store, RunSummary summary, CandidateTrack c, string genre, string temp)
    {
        var (scan, facts) = SoundCheck.Check(temp);
        if (!scan.DecodeOk || facts is null)
        {
            Reject(store, summary, c, "radio ne moze da procita fajl");
            return false;
        }

        if (scan.DurationSeconds < Rules.MinSeconds || scan.DurationSeconds > Rules.MaxSeconds)
        {
            Reject(store, summary, c, "trajanje van 2:30-10:00");
            return false;
        }

        if (store.StatusOfHash(scan.ContentHash) is not null)
        {
            Reject(store, summary, c, "duplikat");
            return false;
        }

        var key = Rules.DuplicateKey(c.Artist, c.Title, scan.DurationSeconds);
        if (store.StatusOfKey(key) is not null)
        {
            Reject(store, summary, c, "duplikat");
            return false;
        }

        var (score, reasons) = Rules.Fit(genre, facts);
        if (score < options.MinScore)
        {
            Reject(store, summary, c, "zvuk ne odgovara profilu: " + Short(reasons), score, facts);
            return false;
        }

        var license = Rules.LicenseLabel(c.LicenseUrl);
        var labels = new List<string>();
        if (license == "licenca nepoznata")
        {
            labels.Add("licenca nepoznata");
        }

        if (Rules.IsRemix(c.Title))
        {
            labels.Add("remiks");
        }

        var mood = Rules.MoodOf(genre, facts.Bpm);
        WriteTags(temp, c, genre, license);
        var target = UniquePath(Path.Combine(Library, mood, Rules.SafeName(c.Artist)), Rules.SafeName(c.Artist + " - " + c.Title, 120) + c.Extension);
        File.Move(temp, target);

        // zavrsna provera istim skenerom koji koristi radio: radio mora da prepozna gotov fajl
        var final = TrackScanner.Scan(target);
        if (!final.DecodeOk)
        {
            TryDelete(target);
            Reject(store, summary, c, "radio ne moze da procita fajl posle upisa oznaka");
            return false;
        }

        store.Add(new SongRow
        {
            Hash = final.ContentHash,
            OriginalHash = scan.ContentHash,
            Key = key,
            Status = SongStatus.InLibrary,
            Source = c.Source,
            SourceId = c.SourceId,
            Page = c.Page,
            License = license,
            LicenseUrl = c.LicenseUrl,
            Artist = c.Artist,
            Title = c.Title,
            Release = c.Release,
            Genre = genre,
            Mood = mood,
            Bpm = facts.Bpm,
            Lufs = facts.Lufs,
            Seconds = scan.DurationSeconds,
            Score = score,
            Path = target,
            Labels = string.Join(", ", labels),
            Publisher = c.Publisher,
            ReleaseId = c.ReleaseId,
        });
        summary.Added++;
        return true;
    }

    private static void Reject(Store store, RunSummary summary, CandidateTrack c, string reason, int score = 0, SoundFacts? facts = null)
    {
        var group = reason.StartsWith("zvuk ne odgovara", StringComparison.Ordinal) ? "zvuk ne odgovara profilu" : reason;
        summary.Reject(group);
        store.Add(new SongRow
        {
            Status = SongStatus.Rejected,
            Reason = reason,
            Source = c.Source,
            SourceId = c.SourceId,
            Page = c.Page,
            License = Rules.LicenseLabel(c.LicenseUrl),
            LicenseUrl = c.LicenseUrl,
            Artist = c.Artist,
            Title = c.Title,
            Release = c.Release,
            Bpm = facts?.Bpm,
            Lufs = facts?.Lufs,
            Seconds = c.Seconds ?? 0,
            Score = score,
            Publisher = c.Publisher,
            ReleaseId = c.ReleaseId,
        });
    }

    private static void WriteTags(string path, CandidateTrack c, string genre, string license)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            file.Tag.Title = c.Title;
            file.Tag.Performers = [c.Artist];
            if (c.Release.Length > 0)
            {
                file.Tag.Album = c.Release;
            }

            file.Tag.Genres = [genre];
            file.Tag.Comment = $"LUSTRE Kolektor | {c.Source} | {license} | {c.Page}";
            file.Save();
        }
        catch (Exception ex)
        {
            // oznake nisu obavezne; radio tada prikazuje naziv fajla
            Log.Line($"  oznake nisu upisane ({ex.GetType().Name}); fajl ostaje bez njih");
        }
    }

    private void WriteReports(Store store, RunSummary summary)
    {
        var library = store.InLibrary();
        var csv = new StringBuilder();
        csv.AppendLine("izvodjac;naslov;zanr;atmosfera;bpm;trajanje;licenca;oznake;izvor;stranica;dodato;fajl");
        foreach (var r in library)
        {
            csv.AppendLine(string.Join(';', new[]
            {
                r.Artist, r.Title, r.Genre, r.Mood, r.Bpm?.ToString("0", CultureInfo.InvariantCulture) ?? string.Empty,
                TimeSpan.FromSeconds(r.Seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture), r.License, r.Labels, r.Source, r.Page, r.Added, r.Path,
            }.Select(Csv)));
        }

        File.WriteAllText(Path.Combine(options.BaseFolder, "evidencija.csv"), csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var t = new StringBuilder();
        t.AppendLine("LUSTRE MUSIC COLLECTOR - izvestaj");
        t.AppendLine("Vreme: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture));
        t.AppendLine();
        t.AppendLine($"Ovo pokretanje: dodato {summary.Added} (iz foldera Ulaz {summary.FromInbox}), preuzeto i provereno {summary.Downloaded}, izbaceno od vlasnika {summary.Removed}.");
        if (summary.Rejected.Count > 0)
        {
            t.AppendLine("Odbijeno:");
            foreach (var (reason, n) in summary.Rejected.OrderByDescending(x => x.Value))
            {
                t.AppendLine($"  {n,5}  {reason}");
            }
        }

        foreach (var n in summary.Notes)
        {
            t.AppendLine("Napomena: " + n);
        }

        if (summary.AddedSongs.Count > 0)
        {
            t.AppendLine("Dodato:");
            foreach (var song in summary.AddedSongs)
            {
                t.AppendLine("  + " + song);
            }
        }

        t.AppendLine();
        t.AppendLine($"U testnoj biblioteci ukupno: {library.Count} pesama ({Library})");
        foreach (var g in library.GroupBy(r => r.Mood).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            t.AppendLine($"  {g.Key}: {g.Count()}");
        }

        foreach (var g in library.GroupBy(r => r.Genre.Length > 0 ? r.Genre : "bez zanra").OrderByDescending(g => g.Count()))
        {
            t.AppendLine($"  zanr {g.Key}: {g.Count()}");
        }

        var unknown = library.Count(r => r.Labels.Contains("licenca nepoznata", StringComparison.Ordinal));
        var remixes = library.Count(r => r.Labels.Contains("remiks", StringComparison.Ordinal));
        t.AppendLine($"  sa oznakom 'licenca nepoznata': {unknown}; sa oznakom 'remiks': {remixes}");
        t.AppendLine();
        t.AppendLine("Evidencija svih pesama (izvor, licenca, autor): evidencija.csv (otvara se u Excel-u).");
        File.WriteAllText(Path.Combine(options.BaseFolder, "izvestaj.txt"), t.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var history = Path.Combine(options.BaseFolder, "log", "izvestaj-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".txt");
        File.WriteAllText(history, t.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Log.Line(t.ToString());
    }

    private string ReadSourceNote()
    {
        var note = Path.Combine(Inbox, "izvor.txt");
        if (!File.Exists(note))
        {
            return string.Empty;
        }

        return File.ReadLines(note).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? string.Empty;
    }

    private void MoveToInboxRejected(string file, RunSummary summary, string reason)
    {
        Directory.CreateDirectory(InboxRejected);
        var target = UniquePath(InboxRejected, Path.GetFileName(file));
        File.Move(file, target);
        File.AppendAllText(Path.Combine(InboxRejected, "razlozi.txt"), $"{Path.GetFileName(target)}: {reason}{Environment.NewLine}");
        summary.Reject("Ulaz: " + reason.Split(':')[0]);
        Log.Line($"  - Ulaz: {Path.GetFileName(file)}: {reason}");
    }

    private static string UniquePath(string folder, string fileName)
    {
        Directory.CreateDirectory(folder);
        var name = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var path = Path.Combine(folder, fileName);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name} ({i}){ext}");
        }

        return path;
    }

    private static string Short(IReadOnlyList<string> reasons) => reasons.Count == 0 ? "-" : string.Join(", ", reasons);

    private static string Csv(string s) =>
        s.Contains(';', StringComparison.Ordinal) || s.Contains('"', StringComparison.Ordinal) || s.Contains('\n', StringComparison.Ordinal)
            ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : s;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
