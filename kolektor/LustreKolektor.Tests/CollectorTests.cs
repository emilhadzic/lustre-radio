using System.Runtime.CompilerServices;
using LustreKolektor;
using LustreRadio.Library;
using Xunit;

namespace LustreKolektor.Tests;

public sealed class CollectorTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "lustre-kolektor-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_base))
        {
            Directory.Delete(_base, recursive: true);
        }
    }

    private static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "audio", file);

    private Collector New(params ICatalogSource[] sources) =>
        new(new CollectorOptions { BaseFolder = _base, Target = 5, MinScore = 0, Pause = TimeSpan.Zero }, sources);

    [Fact]
    public async Task Inbox_files_go_to_test_library_and_radio_scanner_reads_them()
    {
        var c = New();
        Directory.CreateDirectory(c.Inbox);
        File.Copy(Fixture("chirp_44k_stereo.flac"), Path.Combine(c.Inbox, "a.flac"));
        File.Copy(Fixture("chirp_44k_stereo_cbr.mp3"), Path.Combine(c.Inbox, "b.mp3"));

        var summary = await c.RunAsync(CancellationToken.None);

        Assert.Equal(2, summary.FromInbox);
        Assert.Empty(LibraryFiles.Enumerate([c.Inbox]));
        var inLibrary = LibraryFiles.Enumerate([c.Library]);
        Assert.Equal(2, inLibrary.Count);
        Assert.All(inLibrary, f => Assert.True(TrackScanner.Scan(f).DecodeOk, f));
        Assert.Equal(3, File.ReadAllLines(Path.Combine(_base, "evidencija.csv")).Length);
        Assert.True(File.Exists(Path.Combine(_base, "izvestaj.txt")));
    }

    [Fact]
    public async Task Duplicate_and_removed_songs_do_not_come_back()
    {
        var c = New();
        Directory.CreateDirectory(c.Inbox);
        File.Copy(Fixture("chirp_44k_stereo.flac"), Path.Combine(c.Inbox, "a.flac"));
        await c.RunAsync(CancellationToken.None);

        // isti fajl ponovo u Ulaz: duplikat
        File.Copy(Fixture("chirp_44k_stereo.flac"), Path.Combine(c.Inbox, "a-kopija.flac"));
        await c.RunAsync(CancellationToken.None);
        Assert.Contains("duplikat", File.ReadAllText(Path.Combine(c.Inbox, "_odbijeno", "razlozi.txt")), StringComparison.Ordinal);

        // vlasnik izbaci pesmu, pa je ponovo stavi u Ulaz: ostaje izbacena
        var song = LibraryFiles.Enumerate([c.Library]).Single();
        Directory.CreateDirectory(c.RemoveFolder);
        File.Move(song, Path.Combine(c.RemoveFolder, Path.GetFileName(song)));
        var removed = await c.RunAsync(CancellationToken.None);
        Assert.Equal(1, removed.Removed);

        File.Copy(Fixture("chirp_44k_stereo.flac"), Path.Combine(c.Inbox, "opet.flac"));
        await c.RunAsync(CancellationToken.None);
        Assert.Empty(LibraryFiles.Enumerate([c.Library]));
        Assert.Contains("ranije izbacena", File.ReadAllText(Path.Combine(c.Inbox, "_odbijeno", "razlozi.txt")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Downloaded_song_is_checked_tagged_filed_and_never_downloaded_twice()
    {
        var wav = Path.Combine(_base, "izvor.wav");
        Directory.CreateDirectory(_base);
        TestAudio.WriteBeat(wav, seconds: 160, bpm: 122);
        var source = new FakeSource(
            new CandidateTrack { Source = "Proba", SourceId = "p:1", ReleaseId = "p:r1", DownloadUrl = wav, Extension = ".wav", Artist = "Test Artist", Title = "Song One", Tags = "deep house", LicenseUrl = "http://creativecommons.org/licenses/by-nc/3.0/" },
            new CandidateTrack { Source = "Proba", SourceId = "p:2", ReleaseId = "p:r2", DownloadUrl = wav, Extension = ".wav", Artist = "Test Artist", Title = "Song One", Tags = "deep house" },
            new CandidateTrack { Source = "Proba", SourceId = "p:3", ReleaseId = "p:r3", DownloadUrl = wav, Extension = ".wav", Artist = "Other", Title = "Song One (Intro)", Tags = "deep house" });

        var first = await New(source).RunAsync(CancellationToken.None);

        Assert.Equal(1, first.Added);
        Assert.Equal(1, first.Rejected["duplikat"]);
        Assert.Equal(1, first.Rejected["deo pesme (vokal, semplovi, loop, intro...)"]);
        var file = Assert.Single(LibraryFiles.Enumerate([Path.Combine(_base, "Test", Moods.Evening)]));
        Assert.True(TrackScanner.Scan(file).DecodeOk);
        var csv = File.ReadAllText(Path.Combine(_base, "evidencija.csv"));
        Assert.Contains("CC BY-NC", csv, StringComparison.Ordinal);
        Assert.Contains("Proba", csv, StringComparison.Ordinal);

        source.Downloads = 0;
        var second = await New(source).RunAsync(CancellationToken.None);
        Assert.Equal(0, second.Added);
        Assert.Equal(0, source.Downloads);
    }

    [Fact]
    public async Task Source_that_forbids_downloads_is_skipped_not_bypassed()
    {
        var source = new FakeSource(new CandidateTrack { Source = "Proba", SourceId = "p:9", ReleaseId = "p:r9", DownloadUrl = "x", Artist = "A Artist", Title = "Track", Tags = "lounge" }) { Forbid = true };

        var summary = await New(source).RunAsync(CancellationToken.None);

        Assert.Equal(0, summary.Added);
        Assert.Contains(summary.Notes, n => n.Contains("403", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Removed_song_teaches_collector_to_skip_that_release()
    {
        var wav = Path.Combine(_base, "izvor.wav");
        Directory.CreateDirectory(_base);
        TestAudio.WriteBeat(wav, seconds: 160, bpm: 122);
        var first = new FakeSource(new CandidateTrack { Source = "Proba", SourceId = "ia:r1/a.wav", ReleaseId = "ia:r1", DownloadUrl = wav, Extension = ".wav", Artist = "Prvi Izvodjac", Title = "Jedna", Tags = "deep house", Publisher = "labela" });
        await New(first).RunAsync(CancellationToken.None);
        File.Delete(Assert.Single(LibraryFiles.Enumerate([Path.Combine(_base, "Test")])));

        var second = new FakeSource(new CandidateTrack { Source = "Proba", SourceId = "ia:r1/b.wav", ReleaseId = "ia:r1", DownloadUrl = wav, Extension = ".wav", Artist = "Drugi Izvodjac", Title = "Druga", Tags = "deep house", Publisher = "labela" });
        var summary = await New(second).RunAsync(CancellationToken.None);

        Assert.Equal(1, summary.Removed);
        Assert.Equal(0, second.Downloads);
        Assert.Equal(1, summary.Rejected["izdanje iz kog je vlasnik izbacio pesmu"]);
    }

    [Fact]
    public async Task Library_moved_to_another_disk_is_recognised_not_removed()
    {
        var c = New();
        Directory.CreateDirectory(c.Inbox);
        File.Copy(Fixture("chirp_44k_stereo.flac"), Path.Combine(c.Inbox, "a.flac"));
        await c.RunAsync(CancellationToken.None);

        var moved = _base + "-novi-disk";
        Directory.Move(_base, moved);
        try
        {
            var after = new Collector(new CollectorOptions { BaseFolder = moved, Target = 5, MinScore = 0, Pause = TimeSpan.Zero }, []);
            var summary = await after.RunAsync(CancellationToken.None);

            Assert.Equal(0, summary.Removed);
            using var store = new Store(Path.Combine(moved, "kolektor.db"));
            var row = Assert.Single(store.InLibrary());
            Assert.StartsWith(moved, row.Path, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(row.Path));
        }
        finally
        {
            Directory.Delete(moved, recursive: true);
        }
    }

    [Fact]
    public async Task Collector_stops_before_the_disk_is_full()
    {
        var source = new FakeSource(new CandidateTrack { Source = "Proba", SourceId = "p:d", ReleaseId = "p:rd", DownloadUrl = "x", Artist = "A Artist", Title = "Track", Tags = "lounge" });
        var c = new Collector(new CollectorOptions { BaseFolder = _base, Target = 5, MinScore = 0, Pause = TimeSpan.Zero, MinFreeDiskGb = 1e9 }, [source]);

        var summary = await c.RunAsync(CancellationToken.None);

        Assert.Equal(0, source.Downloads);
        Assert.Contains(summary.Notes, n => n.Contains("disku", StringComparison.Ordinal));
    }

    [Fact]
    public void Database_from_phase_2_gets_new_columns_and_keeps_its_songs()
    {
        Directory.CreateDirectory(_base);
        var path = Path.Combine(_base, "kolektor.db");
        using (var old = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + path + ";Pooling=False"))
        {
            old.Open();
            using var cmd = old.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE pesme(id INTEGER PRIMARY KEY, hash TEXT NOT NULL DEFAULT '', hash_izvor TEXT NOT NULL DEFAULT '', kljuc TEXT NOT NULL DEFAULT '', status TEXT NOT NULL, razlog TEXT NOT NULL DEFAULT '',
                  izvor TEXT NOT NULL DEFAULT '', izvor_id TEXT NOT NULL DEFAULT '', stranica TEXT NOT NULL DEFAULT '', licenca TEXT NOT NULL DEFAULT '', licenca_url TEXT NOT NULL DEFAULT '',
                  izvodjac TEXT NOT NULL DEFAULT '', naslov TEXT NOT NULL DEFAULT '', izdanje TEXT NOT NULL DEFAULT '', zanr TEXT NOT NULL DEFAULT '', atmosfera TEXT NOT NULL DEFAULT '', bpm REAL, lufs REAL,
                  sekundi REAL NOT NULL DEFAULT 0, ocena INTEGER NOT NULL DEFAULT 0, putanja TEXT NOT NULL DEFAULT '', oznake TEXT NOT NULL DEFAULT '', dodato TEXT NOT NULL DEFAULT '');
                INSERT INTO pesme(status, izvor, izvor_id, izvodjac, naslov) VALUES('u_biblioteci', 'Internet Archive', 'ia:staro/x.mp3', 'Stari', 'Pesma');
                """;
            cmd.ExecuteNonQuery();
        }

        using var store = new Store(path);
        var row = Assert.Single(store.InLibrary());
        Assert.Equal("Stari", row.Artist);
        Assert.Equal(string.Empty, row.Publisher);
        Assert.True(store.KnownSourceId("ia:staro/x.mp3"));
    }

    private sealed class FakeSource(params CandidateTrack[] tracks) : ICatalogSource
    {
        public bool Forbid { get; init; }

        public int Downloads { get; set; }

        public string Name => "Proba";

        public async IAsyncEnumerable<CandidateTrack> Candidates(Func<string, bool> releaseDone, [EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var t in tracks)
            {
                await Task.Yield();
                yield return t;
            }
        }

        public Task<bool> Download(CandidateTrack track, string targetPath, CancellationToken ct)
        {
            if (Forbid)
            {
                return Task.FromResult(false);
            }

            Downloads++;
            File.Copy(track.DownloadUrl, targetPath, overwrite: true);
            return Task.FromResult(true);
        }
    }
}

internal static class TestAudio
{
    /// <summary>WAV, 44,1 kHz, stereo, 16 bita: udarac na svaki takt + tihi sum (da tempo moze da se izmeri).</summary>
    public static void WriteBeat(string path, int seconds, double bpm)
    {
        const int rate = 44100;
        var frames = seconds * rate;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + (frames * 4));
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(rate);
        w.Write(rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(frames * 4);
        var period = rate * 60 / bpm;
        var rng = new Random(7);
        for (var i = 0; i < frames; i++)
        {
            var sinceBeat = i % period;
            var kick = sinceBeat < 4000 ? Math.Sin(2 * Math.PI * 60 * sinceBeat / rate) * Math.Exp(-sinceBeat / 800.0) * 0.6 : 0;
            var pad = Math.Sin(2 * Math.PI * 220 * i / rate) * 0.05;
            var noise = (rng.NextDouble() - 0.5) * 0.02;
            var s = (short)Math.Clamp((kick + pad + noise) * short.MaxValue, short.MinValue, short.MaxValue);
            w.Write(s);
            w.Write(s);
        }
    }
}
