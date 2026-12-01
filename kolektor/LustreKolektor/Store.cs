using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LustreKolektor;

public static class SongStatus
{
    /// <summary>U testnoj biblioteci.</summary>
    public const string InLibrary = "u_biblioteci";

    /// <summary>Kolektor je odbio (razlog upisan); ne preuzima se ponovo.</summary>
    public const string Rejected = "odbijena";

    /// <summary>Vlasnik je izbacio (folder Izbaci ili obrisan fajl); ne preuzima se ponovo.</summary>
    public const string Removed = "izbacena";
}

/// <summary>Jedan red evidencije: odakle je pesma, pod kojom licencom i gde je.</summary>
public sealed record SongRow
{
    public string Hash { get; init; } = string.Empty;

    /// <summary>Otisak fajla kako je stigao sa izvora (pre upisa oznaka); za prepoznavanje istog fajla.</summary>
    public string OriginalHash { get; init; } = string.Empty;

    public string Key { get; init; } = string.Empty;
    public string Status { get; init; } = SongStatus.InLibrary;
    public string Reason { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string SourceId { get; init; } = string.Empty;
    public string Page { get; init; } = string.Empty;
    public string License { get; init; } = string.Empty;
    public string LicenseUrl { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Release { get; init; } = string.Empty;
    public string Genre { get; init; } = string.Empty;
    public string Mood { get; init; } = string.Empty;
    public double? Bpm { get; init; }
    public double? Lufs { get; init; }
    public double Seconds { get; init; }
    public int Score { get; init; }
    public string Path { get; init; } = string.Empty;
    public string Labels { get; init; } = string.Empty;
    public string Added { get; init; } = string.Empty;

    /// <summary>Izdavac (netlabel) na izvoru; za ucenje iz izbacenih pesama.</summary>
    public string Publisher { get; init; } = string.Empty;

    /// <summary>Izdanje (album/EP) na izvoru.</summary>
    public string ReleaseId { get; init; } = string.Empty;
}

/// <summary>Mala baza kolektora (kolektor.db). Potpuno odvojena od baze radija.</summary>
public sealed class Store : IDisposable
{
    private readonly SqliteConnection _db;

    public Store(string path)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Exec("""
            PRAGMA journal_mode=DELETE;
            CREATE TABLE IF NOT EXISTS pesme(
              id INTEGER PRIMARY KEY,
              hash TEXT NOT NULL DEFAULT '', hash_izvor TEXT NOT NULL DEFAULT '', kljuc TEXT NOT NULL DEFAULT '', status TEXT NOT NULL, razlog TEXT NOT NULL DEFAULT '',
              izvor TEXT NOT NULL DEFAULT '', izvor_id TEXT NOT NULL DEFAULT '', stranica TEXT NOT NULL DEFAULT '',
              licenca TEXT NOT NULL DEFAULT '', licenca_url TEXT NOT NULL DEFAULT '',
              izvodjac TEXT NOT NULL DEFAULT '', naslov TEXT NOT NULL DEFAULT '', izdanje TEXT NOT NULL DEFAULT '',
              zanr TEXT NOT NULL DEFAULT '', atmosfera TEXT NOT NULL DEFAULT '', bpm REAL, lufs REAL, sekundi REAL NOT NULL DEFAULT 0,
              ocena INTEGER NOT NULL DEFAULT 0, putanja TEXT NOT NULL DEFAULT '', oznake TEXT NOT NULL DEFAULT '', dodato TEXT NOT NULL DEFAULT '');
            CREATE INDEX IF NOT EXISTS pesme_hash ON pesme(hash);
            CREATE INDEX IF NOT EXISTS pesme_hash_izvor ON pesme(hash_izvor);
            CREATE INDEX IF NOT EXISTS pesme_kljuc ON pesme(kljuc);
            CREATE INDEX IF NOT EXISTS pesme_izvor_id ON pesme(izvor_id);
            CREATE TABLE IF NOT EXISTS izdanja(izvor_id TEXT PRIMARY KEY, obradjeno TEXT NOT NULL);
            """);

        // dodato u Fazi 3: postojeca baza (iz Faze 2) dobija nove kolone, stari redovi ostaju
        EnsureColumn("izdavac");
        EnsureColumn("izdanje_id");
    }

    public void Dispose() => _db.Dispose();

    public void Add(SongRow s)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pesme(izdavac,izdanje_id,hash,hash_izvor,kljuc,status,razlog,izvor,izvor_id,stranica,licenca,licenca_url,izvodjac,naslov,izdanje,zanr,atmosfera,bpm,lufs,sekundi,ocena,putanja,oznake,dodato)
            VALUES($izdavac,$izdanje_id,$hash,$hash_izvor,$kljuc,$status,$razlog,$izvor,$izvor_id,$stranica,$licenca,$licenca_url,$izvodjac,$naslov,$izdanje,$zanr,$atmosfera,$bpm,$lufs,$sekundi,$ocena,$putanja,$oznake,$dodato)
            """;
        cmd.Parameters.AddWithValue("$izdavac", s.Publisher);
        cmd.Parameters.AddWithValue("$izdanje_id", s.ReleaseId.Length > 0 ? s.ReleaseId : ReleaseOf(s.SourceId));
        cmd.Parameters.AddWithValue("$hash", s.Hash);
        cmd.Parameters.AddWithValue("$hash_izvor", s.OriginalHash);
        cmd.Parameters.AddWithValue("$kljuc", s.Key);
        cmd.Parameters.AddWithValue("$status", s.Status);
        cmd.Parameters.AddWithValue("$razlog", s.Reason);
        cmd.Parameters.AddWithValue("$izvor", s.Source);
        cmd.Parameters.AddWithValue("$izvor_id", s.SourceId);
        cmd.Parameters.AddWithValue("$stranica", s.Page);
        cmd.Parameters.AddWithValue("$licenca", s.License);
        cmd.Parameters.AddWithValue("$licenca_url", s.LicenseUrl);
        cmd.Parameters.AddWithValue("$izvodjac", s.Artist);
        cmd.Parameters.AddWithValue("$naslov", s.Title);
        cmd.Parameters.AddWithValue("$izdanje", s.Release);
        cmd.Parameters.AddWithValue("$zanr", s.Genre);
        cmd.Parameters.AddWithValue("$atmosfera", s.Mood);
        cmd.Parameters.AddWithValue("$bpm", (object?)s.Bpm ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lufs", (object?)s.Lufs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sekundi", s.Seconds);
        cmd.Parameters.AddWithValue("$ocena", s.Score);
        cmd.Parameters.AddWithValue("$putanja", s.Path);
        cmd.Parameters.AddWithValue("$oznake", s.Labels);
        cmd.Parameters.AddWithValue("$dodato", string.IsNullOrEmpty(s.Added) ? Now() : s.Added);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Izvor (snimak sa sajta) je vec obradjen, bilo kako: ne preuzima se ponovo.</summary>
    public bool KnownSourceId(string sourceId) => Scalar("SELECT COUNT(*) FROM pesme WHERE izvor_id=$v", sourceId) > 0;

    /// <summary>Isti fajl je vec u biblioteci ili ga je vlasnik izbacio.</summary>
    public string? StatusOfHash(string hash) => Text("SELECT status FROM pesme WHERE (hash=$v OR hash_izvor=$v) AND status IN ('u_biblioteci','izbacena') LIMIT 1", hash);

    /// <summary>Isti snimak (izvodjac, naslov, trajanje) je vec u biblioteci ili izbacen.</summary>
    public string? StatusOfKey(string key) => Text("SELECT status FROM pesme WHERE kljuc=$v AND status IN ('u_biblioteci','izbacena') LIMIT 1", key);

    public bool ReleaseDone(string id) => Scalar("SELECT COUNT(*) FROM izdanja WHERE izvor_id=$v", id) > 0;

    public void MarkRelease(string id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO izdanja(izvor_id, obradjeno) VALUES($v, $t)";
        cmd.Parameters.AddWithValue("$v", id);
        cmd.Parameters.AddWithValue("$t", Now());
        cmd.ExecuteNonQuery();
    }

    public int CountInLibrary(string? source = null) => (int)(source is null
        ? Scalar("SELECT COUNT(*) FROM pesme WHERE status='u_biblioteci'", null)
        : Scalar("SELECT COUNT(*) FROM pesme WHERE status='u_biblioteci' AND izvor=$v", source));

    public IReadOnlyList<SongRow> InLibrary() => Query("SELECT * FROM pesme WHERE status='u_biblioteci' ORDER BY atmosfera, izvodjac, naslov");

    public IReadOnlyList<SongRow> All() => Query("SELECT * FROM pesme ORDER BY id");

    /// <summary>Vlasnik je izbacio pesmu (po otisku fajla). Vraca true ako je pesma bila u biblioteci.</summary>
    public bool MarkRemovedByHash(string hash, string reason)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "UPDATE pesme SET status='izbacena', razlog=$r WHERE hash=$h AND status='u_biblioteci'";
        cmd.Parameters.AddWithValue("$h", hash);
        cmd.Parameters.AddWithValue("$r", reason);
        return cmd.ExecuteNonQuery() > 0;
    }

    public void UpdatePath(string oldPath, string newPath)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "UPDATE pesme SET putanja=$n WHERE putanja=$o";
        cmd.Parameters.AddWithValue("$o", oldPath);
        cmd.Parameters.AddWithValue("$n", newPath);
        cmd.ExecuteNonQuery();
    }

    public void MarkRemovedByPath(string path, string reason)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "UPDATE pesme SET status='izbacena', razlog=$r WHERE putanja=$p AND status='u_biblioteci'";
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$r", reason);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Koliko pesama istog izvodjaca (po delovima imena) je vec u biblioteci.</summary>
    public int ArtistCount(IReadOnlySet<string> tokens)
    {
        var n = 0;
        foreach (var row in InLibrary())
        {
            if (Rules.ArtistTokens(row.Artist).Overlaps(tokens))
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>
    /// Sta je kolektor naucio iz pesama koje je vlasnik izbacio: izdanja iz kojih je izbacena bar jedna pesma,
    /// i izdavaci kod kojih je izbaceno najmanje 3 pesme i ne manje nego sto ih je ostalo.
    /// </summary>
    public (IReadOnlySet<string> Releases, IReadOnlySet<string> Publishers) Learned()
    {
        var releases = new HashSet<string>(StringComparer.Ordinal);
        var stats = new Dictionary<string, (int Kept, int Removed)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in All())
        {
            var release = row.ReleaseId.Length > 0 ? row.ReleaseId : ReleaseOf(row.SourceId);
            if (row.Status == SongStatus.Removed && release.Length > 0)
            {
                releases.Add(release);
            }

            if (row.Publisher.Length > 0 && row.Status is SongStatus.Removed or SongStatus.InLibrary)
            {
                var (kept, removed) = stats.GetValueOrDefault(row.Publisher);
                stats[row.Publisher] = row.Status == SongStatus.Removed ? (kept, removed + 1) : (kept + 1, removed);
            }
        }

        var publishers = stats.Where(x => x.Value.Removed >= 3 && x.Value.Removed >= x.Value.Kept).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (releases, publishers);
    }

    /// <summary>"ia:izdanje/fajl.mp3" -> "ia:izdanje"; ostali izvori: ceo id.</summary>
    public static string ReleaseOf(string sourceId)
    {
        if (sourceId.Length == 0)
        {
            return string.Empty;
        }

        var slash = sourceId.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 ? sourceId[..slash] : sourceId;
    }

    private void EnsureColumn(string name)
    {
        using var check = _db.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('pesme') WHERE name=$n";
        check.Parameters.AddWithValue("$n", name);
        if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            Exec($"ALTER TABLE pesme ADD COLUMN {name} TEXT NOT NULL DEFAULT ''");
        }
    }

    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private void Exec(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private long Scalar(string sql, string? value)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        if (value is not null)
        {
            cmd.Parameters.AddWithValue("$v", value);
        }

        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private string? Text(string sql, string value)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$v", value);
        return cmd.ExecuteScalar() as string;
    }

    private List<SongRow> Query(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<SongRow>();
        while (r.Read())
        {
            list.Add(new SongRow
            {
                Hash = r.GetString(r.GetOrdinal("hash")),
                OriginalHash = r.GetString(r.GetOrdinal("hash_izvor")),
                Key = r.GetString(r.GetOrdinal("kljuc")),
                Status = r.GetString(r.GetOrdinal("status")),
                Reason = r.GetString(r.GetOrdinal("razlog")),
                Source = r.GetString(r.GetOrdinal("izvor")),
                SourceId = r.GetString(r.GetOrdinal("izvor_id")),
                Page = r.GetString(r.GetOrdinal("stranica")),
                License = r.GetString(r.GetOrdinal("licenca")),
                LicenseUrl = r.GetString(r.GetOrdinal("licenca_url")),
                Artist = r.GetString(r.GetOrdinal("izvodjac")),
                Title = r.GetString(r.GetOrdinal("naslov")),
                Release = r.GetString(r.GetOrdinal("izdanje")),
                Genre = r.GetString(r.GetOrdinal("zanr")),
                Mood = r.GetString(r.GetOrdinal("atmosfera")),
                Bpm = r.IsDBNull(r.GetOrdinal("bpm")) ? null : r.GetDouble(r.GetOrdinal("bpm")),
                Lufs = r.IsDBNull(r.GetOrdinal("lufs")) ? null : r.GetDouble(r.GetOrdinal("lufs")),
                Seconds = r.GetDouble(r.GetOrdinal("sekundi")),
                Score = r.GetInt32(r.GetOrdinal("ocena")),
                Path = r.GetString(r.GetOrdinal("putanja")),
                Labels = r.GetString(r.GetOrdinal("oznake")),
                Added = r.GetString(r.GetOrdinal("dodato")),
                Publisher = r.GetString(r.GetOrdinal("izdavac")),
                ReleaseId = r.GetString(r.GetOrdinal("izdanje_id")),
            });
        }

        return list;
    }
}
