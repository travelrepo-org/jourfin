using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;

namespace Jourfin.Application.Media;

/// <summary>
/// Importing from a server source (T08): only the chosen items' originals are downloaded, with the linked video of a
/// Live Photo, into the local cache, then imported like files with the server's asset id as their <c>source_ref</c>.
/// </summary>
public static class ServerImport
{
    /// <summary>Downloads the chosen items and imports them; a failed download is reported, the rest go on.</summary>
    /// <param name="import">The import.</param>
    /// <param name="server">The server.</param>
    /// <param name="source">The source.</param>
    /// <param name="items">The chosen catalogue items.</param>
    /// <param name="folder">The download folder in the local cache.</param>
    /// <param name="progress">Downloads done of how many.</param>
    /// <param name="cancellation">Stops it; finished downloads stay in the cache.</param>
    public static async Task<ImportResult> ImportAsync(MediaImport import, IServerSource server, MediaSource source, IReadOnlyList<CatalogItem> items, string folder,
        IProgress<ImportProgress>? progress = null, CancellationToken cancellation = default)
    {
        var refs = new Dictionary<string, string>(StringComparer.Ordinal);
        var failed = new List<(string, string)>();
        var wanted = items.Select(i => (i.Ref, i.Name)).ToList();
        // A Live Photo's video comes along and becomes one item with its photo.
        wanted.AddRange(items.Where(i => i.Linked is not null).Select(i => (i.Linked!, Path.ChangeExtension(i.Name, ".mov"))));
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        string FileOf(string reference, string name) => Path.Combine(folder, source.Id.Value.ToString("N"), Safe(reference), Safe(name));
        foreach (var i in items.Where(i => i.Linked is not null)) pairs[FileOf(i.Linked!, Path.ChangeExtension(i.Name, ".mov"))] = FileOf(i.Ref, i.Name);
        var done = 0;
        foreach (var (reference, name) in wanted)
        {
            cancellation.ThrowIfCancellationRequested();
            var dir = Path.Combine(folder, source.Id.Value.ToString("N"), Safe(reference));
            var file = Path.Combine(dir, Safe(name));
            try
            {
                if (!File.Exists(file))
                {
                    Directory.CreateDirectory(dir);
                    var temp = file + ".part";
                    await using (var stream = await server.OpenAsync(source, reference, cancellation))
                    await using (var target = File.Create(temp))
                    {
                        await stream.CopyToAsync(target, cancellation);
                    }
                    File.Move(temp, file, overwrite: true);
                }
                refs[file] = reference;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
            {
                failed.Add((name, e.Message));
            }
            progress?.Report(new ImportProgress(++done, wanted.Count));
        }
        var result = await import.ImportAsync(refs.Keys, source.Id, null, cancellation, refs, pairs);
        return result with { Failed = [.. result.Failed, .. failed] };
    }

    /// <summary>
    /// The copy of a server item downloaded at import, kept in the local cache: used before asking the server again,
    /// so a book exports offline and an item deleted on the server can still print. Null when there is none.
    /// </summary>
    /// <param name="folder">The download folder in the local cache.</param>
    /// <param name="source">The source.</param>
    /// <param name="reference">The item's reference.</param>
    public static string? Cached(string folder, MediaSource source, string reference)
    {
        var dir = Path.Combine(folder, source.Id.Value.ToString("N"), Safe(reference));
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir).FirstOrDefault(f => !f.EndsWith(".part", StringComparison.Ordinal)) : null;
    }

    private static string Safe(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' ? '_' : c));
}
