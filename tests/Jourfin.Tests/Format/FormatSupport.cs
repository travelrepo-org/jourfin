using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format.Container;

namespace Jourfin.Tests.Format;

/// <summary>A folder under the system temp folder, deleted afterwards.</summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder() => Directory.CreateDirectory(Path);

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jourfin-tests", Guid.NewGuid().ToString("N"));

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Delete(Path);

    /// <summary>Deletes a folder and everything in it, also the read-only objects Git writes, which Windows keeps otherwise.</summary>
    public static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) System.IO.File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Asset bytes held in memory.</summary>
public sealed class MemoryAssets : IAssetProvider
{
    public Dictionary<ContentHash, byte[]> Bytes { get; } = [];

    public Stream? Open(ContentHash hash) => Bytes.TryGetValue(hash, out var b) ? new MemoryStream(b, writable: false) : null;

    public ContentHash Add(byte[] bytes)
    {
        var hash = ContentHash.Sha256(Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Bytes[hash] = bytes;
        return hash;
    }
}

public static class FormatSupport
{
    public static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Jourfin.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Jourfin.sln not found above the test binaries.");
    }

    /// <summary>Gives every item stored in the file real bytes and their hash.</summary>
    public static (Project Project, MemoryAssets Assets) WithRealAssets(Project project)
    {
        var assets = new MemoryAssets();
        var library = project.Library.Select(m =>
        {
            if (m.Stored != StoredForm.Original) return m;
            var item = m with { Hash = assets.Add(Encoding.UTF8.GetBytes($"pixels of {m.Name} {m.Id}")) };
            return item.Motion is { } clip ? item with { Motion = clip with { Hash = assets.Add(Encoding.UTF8.GetBytes($"clip of {m.Id}")) } } : item;
        }).ToValueList();
        var recordings = project.Recordings.Select(r => r with { Original = assets.Add(Encoding.UTF8.GetBytes($"<gpx>{r.Id}</gpx>")) }).ToValueList();
        return (project with { Library = library, Recordings = recordings }, assets);
    }

    /// <summary>Packs a fixture source folder into a <c>.jourfin</c> file the way the format lays it out.</summary>
    public static void Pack(string folder, string target)
    {
        using var file = File.Create(target);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        var time = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        void Add(string name, byte[] bytes, CompressionLevel level)
        {
            var entry = archive.CreateEntry(name, level);
            entry.LastWriteTime = time;
            using var stream = entry.Open();
            stream.Write(bytes);
        }
        Add(Layout.MimeType, Encoding.ASCII.GetBytes(Layout.MediaType), CompressionLevel.NoCompression);
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .Where(f => f is not ("expected.yaml" or "README.md"))
            .OrderBy(f => f == Layout.Manifest ? 0 : f.StartsWith("document/", StringComparison.Ordinal) ? 1 : f.StartsWith("assets/", StringComparison.Ordinal) ? 3 : 2)
            .ThenBy(f => f, StringComparer.Ordinal);
        foreach (var name in files)
        {
            Add(name, File.ReadAllBytes(Path.Combine(folder, name)), name.StartsWith("assets/", StringComparison.Ordinal) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        }
    }

    /// <summary>Every entry's name and content.</summary>
    public static Dictionary<string, byte[]> Entries(string file)
    {
        using var archive = ZipFile.OpenRead(file);
        return archive.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        });
    }

    public static string Text(this Dictionary<string, byte[]> entries, string name) => Encoding.UTF8.GetString(entries[name]);
}
