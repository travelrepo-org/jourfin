using Jourfin.Application.Media;
using Jourfin.Core.Model;
using Microsoft.Data.Sqlite;

namespace Jourfin.Infrastructure;

/// <summary>
/// Jourfin's media cache in the local data folder (docs/tasks/0.2/T02): thumbnails as JPEG files, the hashes of
/// files already read (by path, size and time, so a rescan does not read them again) and imports still to finish.
/// Nothing here is canonical: deleting the folder loses no project content.
/// </summary>
public sealed class MediaCache : IMediaCache, Jourfin.Application.Media.ICatalogStore, IDisposable
{
    private readonly SqliteConnection db;
    private readonly Lock gate = new();

    /// <summary>A cache in <paramref name="root"/>.</summary>
    /// <param name="root">The cache folder, such as <c>&lt;data&gt;/cache</c>.</param>
    public MediaCache(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "media.db"), Pooling = false }.ToString());
        db.Open();
        Run("""
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS files (path TEXT PRIMARY KEY, size INTEGER NOT NULL, modified INTEGER NOT NULL, hash TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS pending (project TEXT NOT NULL, path TEXT NOT NULL, source TEXT NOT NULL, PRIMARY KEY (project, path));
            CREATE TABLE IF NOT EXISTS catalog (source TEXT NOT NULL, ref TEXT NOT NULL, name TEXT NOT NULL, type TEXT NOT NULL, length INTEGER NOT NULL,
                modified INTEGER NOT NULL, taken INTEGER, wall TEXT, lat REAL, lon REAL, camera TEXT, width INTEGER NOT NULL, height INTEGER NOT NULL,
                panorama INTEGER NOT NULL, PRIMARY KEY (source, ref));
            """);
        // Columns added in 0.3 for server sources; a cache from before gets them empty.
        foreach (var column in new[] { "place TEXT", "linked TEXT", "rating INTEGER", "favorite INTEGER" })
        {
            try
            {
                Run($"ALTER TABLE catalog ADD COLUMN {column}");
            }
            catch (SqliteException)
            {
            }
        }
    }

    /// <summary>The cache folder.</summary>
    public string Root { get; }

    /// <inheritdoc />
    public string Downloads => Path.Combine(Root, "downloads");

    /// <summary>Where the thumbnail of a hash at a size lives.</summary>
    /// <param name="hash">The original's hash.</param>
    /// <param name="size">The longest side.</param>
    public string ThumbnailPath(ContentHash hash, int size) => Path.Combine(Root, "thumbs", hash.Value[..2], $"{hash.Value}-{size}.jpg");

    /// <inheritdoc />
    public string StillPath(ContentHash hash, NodaTime.Duration at, int size) => Path.Combine(Root, "stills", hash.Value[..2], $"{hash.Value}-{(long)at.TotalMilliseconds}-{size}.png");

    /// <inheritdoc />
    public string ClipPath(ContentHash hash) => Path.Combine(Root, "clips", hash.Value[..2], hash.Value + ".mp4");

    /// <summary>Whether the thumbnail exists.</summary>
    /// <param name="hash">The original's hash.</param>
    /// <param name="size">The longest side.</param>
    public bool HasThumbnail(ContentHash hash, int size) => File.Exists(ThumbnailPath(hash, size));

    /// <summary>Stores a thumbnail, atomically.</summary>
    /// <param name="hash">The original's hash.</param>
    /// <param name="size">The longest side.</param>
    /// <param name="jpeg">The JPEG bytes.</param>
    public void PutThumbnail(ContentHash hash, int size, byte[] jpeg)
    {
        var path = ThumbnailPath(hash, size);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllBytes(temp, jpeg);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The hash of a file read before, when it has not changed since.</summary>
    /// <param name="path">The file.</param>
    /// <param name="size">Its size now.</param>
    /// <param name="modified">Its modification time now, in ticks.</param>
    public ContentHash? KnownHash(string path, long size, long modified)
    {
        lock (gate)
        {
            using var c = db.CreateCommand();
            c.CommandText = "SELECT hash FROM files WHERE path = $p AND size = $s AND modified = $m";
            c.Parameters.AddWithValue("$p", path);
            c.Parameters.AddWithValue("$s", size);
            c.Parameters.AddWithValue("$m", modified);
            return c.ExecuteScalar() is string h ? ContentHash.Sha256(h) : null;
        }
    }

    /// <summary>Remembers a file's hash.</summary>
    /// <param name="path">The file.</param>
    /// <param name="size">Its size.</param>
    /// <param name="modified">Its modification time in ticks.</param>
    /// <param name="hash">Its hash.</param>
    public void RememberHash(string path, long size, long modified, ContentHash hash)
    {
        lock (gate)
        {
            using var c = db.CreateCommand();
            c.CommandText = "INSERT OR REPLACE INTO files (path, size, modified, hash) VALUES ($p, $s, $m, $h)";
            c.Parameters.AddWithValue("$p", path);
            c.Parameters.AddWithValue("$s", size);
            c.Parameters.AddWithValue("$m", modified);
            c.Parameters.AddWithValue("$h", hash.Value);
            c.ExecuteNonQuery();
        }
    }

    /// <summary>Records files to import, so the import continues after a restart.</summary>
    /// <param name="items">The files.</param>
    public void AddPending(IEnumerable<PendingImport> items)
    {
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            foreach (var item in items)
            {
                using var c = db.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "INSERT OR REPLACE INTO pending (project, path, source) VALUES ($p, $f, $s)";
                c.Parameters.AddWithValue("$p", item.Project);
                c.Parameters.AddWithValue("$f", item.Path);
                c.Parameters.AddWithValue("$s", item.Source.ToString());
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Marks files as imported (or no longer wanted).</summary>
    /// <param name="project">The project file.</param>
    /// <param name="paths">The files.</param>
    public void RemovePending(string project, IEnumerable<string> paths)
    {
        lock (gate)
        {
            using var tx = db.BeginTransaction();
            foreach (var path in paths)
            {
                using var c = db.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "DELETE FROM pending WHERE project = $p AND path = $f";
                c.Parameters.AddWithValue("$p", project);
                c.Parameters.AddWithValue("$f", path);
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Files of a project whose import did not finish.</summary>
    /// <param name="project">The project file.</param>
    public IReadOnlyList<PendingImport> Pending(string project)
    {
        lock (gate)
        {
            using var c = db.CreateCommand();
            c.CommandText = "SELECT path, source FROM pending WHERE project = $p ORDER BY path";
            c.Parameters.AddWithValue("$p", project);
            using var r = c.ExecuteReader();
            var list = new List<PendingImport>();
            while (r.Read()) list.Add(new PendingImport(project, r.GetString(0), Guid.Parse(r.GetString(1))));
            return list;
        }
    }

    /// <summary>The size of the thumbnails in bytes.</summary>
    public long ThumbnailBytes() => Directory.Exists(Path.Combine(Root, "thumbs"))
        ? new DirectoryInfo(Path.Combine(Root, "thumbs")).EnumerateFiles("*.jpg", SearchOption.AllDirectories).Sum(f => f.Length)
        : 0;

    /// <inheritdoc />
    public void Dispose()
    {
        db.Dispose();
        SqliteConnection.ClearAllPools();
    }

    /// <inheritdoc />
    public IReadOnlyList<Jourfin.Application.Media.CatalogItem> Catalog(Guid source)
    {
        lock (gate)
        {
            using var c = db.CreateCommand();
            c.CommandText = "SELECT ref, name, type, length, modified, taken, wall, lat, lon, camera, width, height, panorama, place, linked, rating, favorite FROM catalog WHERE source = $s";
            c.Parameters.AddWithValue("$s", source.ToString("D"));
            using var r = c.ExecuteReader();
            var items = new List<Jourfin.Application.Media.CatalogItem>();
            while (r.Read())
            {
                NodaTime.LocalDateTime? wall = r.IsDBNull(6) ? null : NodaTime.Text.LocalDateTimePattern.ExtendedIso.Parse(r.GetString(6)).Value;
                items.Add(new Jourfin.Application.Media.CatalogItem(source, r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.IsDBNull(5) ? null : NodaTime.Instant.FromUnixTimeTicks(r.GetInt64(5)), wall,
                    r.IsDBNull(7) ? null : r.GetDouble(7), r.IsDBNull(8) ? null : r.GetDouble(8), r.IsDBNull(9) ? null : r.GetString(9),
                    r.GetInt32(10), r.GetInt32(11), r.GetInt32(12) != 0, r.IsDBNull(13) ? null : r.GetString(13), r.IsDBNull(14) ? null : r.GetString(14),
                    r.IsDBNull(15) ? null : r.GetInt32(15), !r.IsDBNull(16) && r.GetInt32(16) != 0));
            }
            return items;
        }
    }

    /// <inheritdoc />
    public void PutCatalog(IReadOnlyCollection<Jourfin.Application.Media.CatalogItem> items)
    {
        lock (gate)
        {
            using var t = db.BeginTransaction();
            using var c = db.CreateCommand();
            c.Transaction = t;
            c.CommandText = """
                INSERT OR REPLACE INTO catalog (source, ref, name, type, length, modified, taken, wall, lat, lon, camera, width, height, panorama, place, linked, rating, favorite)
                VALUES ($s, $r, $n, $t, $l, $m, $tk, $w, $la, $lo, $c, $wi, $h, $p, $pl, $li, $ra, $fa)
                """;
            foreach (var name in new[] { "$s", "$r", "$n", "$t", "$l", "$m", "$tk", "$w", "$la", "$lo", "$c", "$wi", "$h", "$p", "$pl", "$li", "$ra", "$fa" }) c.Parameters.Add(new SqliteParameter { ParameterName = name });
            foreach (var i in items)
            {
                object Db(object? v) => v ?? DBNull.Value;
                c.Parameters["$s"].Value = i.Source.ToString("D");
                c.Parameters["$r"].Value = i.Ref;
                c.Parameters["$n"].Value = i.Name;
                c.Parameters["$t"].Value = i.MediaType;
                c.Parameters["$l"].Value = i.Length;
                c.Parameters["$m"].Value = i.Modified;
                c.Parameters["$tk"].Value = Db(i.Taken?.ToUnixTimeTicks());
                c.Parameters["$w"].Value = Db(i.Wall is { } w ? NodaTime.Text.LocalDateTimePattern.ExtendedIso.Format(w) : null);
                c.Parameters["$la"].Value = Db(i.Latitude);
                c.Parameters["$lo"].Value = Db(i.Longitude);
                c.Parameters["$c"].Value = Db(i.Camera);
                c.Parameters["$wi"].Value = i.Width;
                c.Parameters["$h"].Value = i.Height;
                c.Parameters["$p"].Value = i.Panorama ? 1 : 0;
                c.Parameters["$pl"].Value = Db(i.Place);
                c.Parameters["$li"].Value = Db(i.Linked);
                c.Parameters["$ra"].Value = Db(i.Rating);
                c.Parameters["$fa"].Value = i.Favorite ? 1 : 0;
                c.ExecuteNonQuery();
            }
            t.Commit();
        }
    }

    /// <inheritdoc />
    public void DropCatalog(Guid source, IReadOnlyCollection<string> refs)
    {
        lock (gate)
        {
            using var t = db.BeginTransaction();
            using var c = db.CreateCommand();
            c.Transaction = t;
            c.CommandText = "DELETE FROM catalog WHERE source = $s AND ref = $r";
            c.Parameters.AddWithValue("$s", source.ToString("D"));
            var r = c.Parameters.Add(new SqliteParameter { ParameterName = "$r" });
            foreach (var x in refs)
            {
                r.Value = x;
                c.ExecuteNonQuery();
            }
            t.Commit();
        }
    }

    /// <summary>Where a catalogue item's thumbnail is kept: by source, place, size and time, since the bytes were never hashed.</summary>
    /// <param name="item">The item.</param>
    public string CatalogThumbnailPath(Jourfin.Application.Media.CatalogItem item)
    {
        var key = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{item.Source:D}|{item.Ref}|{item.Length}|{item.Modified}")))[..32];
        return Path.Combine(Root, "catalog", key[..2], key + ".jpg");
    }

    private void Run(string sql)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }
}
