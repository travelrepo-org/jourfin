using System.Security.Cryptography;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Recordings;
using NodaTime;

namespace Jourfin.Application.Recordings;

/// <summary>
/// A long history that waits for its range (TRACKS.md §2.3). It holds the points read from the file in memory while the
/// range dialog is open; the file itself is never copied into the project or the cache.
/// </summary>
/// <param name="Name">The file's name.</param>
/// <param name="Data">What was read.</param>
public sealed record HistoryFile(string Name, RecordingData Data)
{
    /// <summary>The time the history spans.</summary>
    public TimeRange? Span => Data.Span is { } s ? new TimeRange(s.From, s.To) : null;

    /// <summary>The points within a range, for the dialog's map preview.</summary>
    /// <param name="range">The range.</param>
    public IReadOnlyList<GeoSample> Preview(TimeRange range) => [.. Data.Within(range.From, range.To).Points];
}

/// <summary>What an import did.</summary>
/// <param name="Added">New recordings.</param>
/// <param name="KnownAgain">Files that were already a recording (the same bytes); they became a further origin.</param>
/// <param name="Failed">Files that could not be read, with the reason.</param>
/// <param name="NotRecordings">Files no reader takes.</param>
/// <param name="Histories">Long histories that wait for a range.</param>
/// <param name="JoinGroups">How many "Join … into one track?" suggestions were made.</param>
/// <param name="SameWay">How many "looks like the same as …" suggestions were made.</param>
public sealed record RecordingImportResult(int Added, int KnownAgain, IReadOnlyList<(string Name, string Reason)> Failed, IReadOnlyList<string> NotRecordings,
    IReadOnlyList<HistoryFile> Histories, int JoinGroups, int SameWay)
{
    /// <summary>Nothing happened.</summary>
    public static RecordingImportResult None { get; } = new(0, 0, [], [], [], 0, 0);
}

/// <summary>
/// Brings recordings into an open project (T05): files picked or dropped, the chosen range of a long history, and the
/// track files attached to a linked trip. Each import is one undoable step; the same bytes are one recording with
/// several origins, and the same way recorded twice is suggested as a duplicate.
/// </summary>
/// <param name="workspace">The open project.</param>
/// <param name="readers">The readers; the built-in ones by default.</param>
public sealed class RecordingImport(ProjectWorkspace workspace, RecordingReaders? readers = null)
{
    private readonly RecordingReaders _readers = readers ?? RecordingReaders.Default;

    /// <summary>Imports files. Long histories are read but not imported: they come back in the result and wait for a range.</summary>
    /// <param name="paths">The files.</param>
    /// <param name="cancellation">Stops it between files.</param>
    public async Task<RecordingImportResult> ImportAsync(IReadOnlyList<string> paths, CancellationToken cancellation = default)
    {
        var failed = new List<(string, string)>();
        var notRecordings = new List<string>();
        var histories = new List<HistoryFile>();
        var fresh = new List<(Recording Recording, byte[] Bytes)>();
        var origins = new Dictionary<Id<Recording>, ValueList<RecordingOrigin>>();
        var known = workspace.Document.Recordings.Where(r => r.Original is not null).ToDictionary(r => r.Original!);
        var knownAgain = 0;
        foreach (var path in paths)
        {
            cancellation.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            byte[] bytes;
            try
            {
                bytes = await File.ReadAllBytesAsync(path, cancellation);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((name, e.Message));
                continue;
            }
            var hash = Hash(bytes);
            var origin = RecordingOrigin.Import(name);
            if (known.TryGetValue(hash, out var existing))
            {
                knownAgain++;
                var list = origins.TryGetValue(existing.Id, out var o) ? o : existing.Origins;
                if (!list.Contains(origin)) origins[existing.Id] = list.Add(origin);
                continue;
            }
            var twin = fresh.FindIndex(f => f.Recording.Original == hash);
            if (twin >= 0)
            {
                // The same bytes twice in one import: one recording that remembers both names.
                knownAgain++;
                var r = fresh[twin].Recording;
                if (!r.Origins.Contains(origin)) fresh[twin] = (r with { Origins = r.Origins.Add(origin) }, fresh[twin].Bytes);
                continue;
            }
            RecordingData? data;
            try
            {
                data = await Task.Run(() => _readers.Read(name, bytes), cancellation);
            }
            catch (Exception e) when (e is RecordingFormatException or InvalidDataException or FormatException or OverflowException)
            {
                failed.Add((name, e.Message));
                continue;
            }
            if (data is null)
            {
                notRecordings.Add(name);
                continue;
            }
            if (data.IsEmpty)
            {
                failed.Add((name, "no points"));
                continue;
            }
            if (data.IsHistory && (data.Span is { } span && span.To - span.From > Duration.FromDays(2)))
            {
                histories.Add(new HistoryFile(name, data));
                continue;
            }
            fresh.Add((Make(data, name, hash, origin, null), bytes));
        }
        var result = Apply(fresh, origins);
        return new RecordingImportResult(result.Added, knownAgain, failed, notRecordings, histories, result.JoinGroups, result.SameWay);
    }

    /// <summary>
    /// Imports the chosen range of a long history: only its points are stored, written as a GPX that becomes the
    /// recording's original. The file that was read is not kept anywhere.
    /// </summary>
    /// <param name="history">The history.</param>
    /// <param name="range">The range, from inclusive to exclusive.</param>
    /// <param name="name">The recording's name; the file's name and the range by default.</param>
    public RecordingImportResult ImportRange(HistoryFile history, TimeRange range, string? name = null)
    {
        var data = history.Data.Within(range.From, range.To);
        if (data.IsEmpty) return RecordingImportResult.None;
        var gpx = GpxWriter.Write(data with { Name = name ?? history.Name });
        var hash = Hash(gpx);
        if (workspace.Document.Recordings.Any(r => r.Original == hash)) return RecordingImportResult.None with { KnownAgain = 1 };
        var recording = Make(data, history.Name, hash, RecordingOrigin.Import(history.Name), range) with { Name = name ?? Path.GetFileNameWithoutExtension(history.Name) };
        var result = Apply([(recording, gpx)], []);
        return new RecordingImportResult(result.Added, 0, [], [], [], result.JoinGroups, result.SameWay);
    }

    /// <summary>
    /// The commands that bring a linked trip's track files into the project (TRACKS.md §2.4): new files become
    /// recordings with a trip origin, files already in the project gain that origin, and files that left the trip are
    /// marked as gone. Empty when nothing changes. Run as part of linking or "Updated from trip".
    /// </summary>
    /// <param name="document">The project as it is.</param>
    /// <param name="trip">The trip link.</param>
    /// <param name="files">The trip's track files: where they are attached, and their bytes.</param>
    public ValueList<DocumentCommand> FromTrip(Project document, Id<TripLink> trip, IReadOnlyList<(Guid? Item, TripFile File, byte[] Bytes)> files)
    {
        var commands = new List<DocumentCommand>();
        var fresh = new List<(Recording Recording, byte[] Bytes)>();
        var byHash = document.Recordings.Where(r => r.Original is not null).ToDictionary(r => r.Original!);
        var wanted = new Dictionary<Id<Recording>, ValueList<RecordingOrigin>>();
        foreach (var (item, file, bytes) in files)
        {
            var origin = RecordingOrigin.FromTrip(trip, item, file.Path, file.Name);
            if (byHash.TryGetValue(file.Hash, out var existing))
            {
                var list = wanted.TryGetValue(existing.Id, out var o) ? o : existing.Origins;
                // Already an origin: it is there again (no longer gone); otherwise it is added at the end.
                list = list.Any(x => x with { Gone = false } == origin)
                    ? list.Select(x => x with { Gone = false } == origin ? origin : x).ToValueList()
                    : list.Add(origin);
                wanted[existing.Id] = list;
                continue;
            }
            if (fresh.Any(f => f.Recording.Original == file.Hash)) continue;
            RecordingData? data;
            try
            {
                data = _readers.Read(file.Name, bytes);
            }
            catch (Exception e) when (e is RecordingFormatException or InvalidDataException or FormatException or OverflowException)
            {
                continue; // the file stays in the trip; nothing to show from it
            }
            if (data is null || data.IsEmpty) continue;
            fresh.Add((Make(data, file.Name, file.Hash, origin, null), bytes));
        }
        // Files of this trip that are no longer attached: their recordings stay, marked as gone.
        var present = files.Select(f => (f.Item, f.File.Path)).ToHashSet();
        foreach (var recording in document.Recordings)
        {
            var list = wanted.TryGetValue(recording.Id, out var o) ? o : recording.Origins;
            var marked = list.Select(x => x.Kind == "trip" && x.Trip == trip && !x.Gone && !present.Contains((x.Item, x.File ?? "")) ? x with { Gone = true } : x).ToValueList();
            if (marked != recording.Origins) wanted[recording.Id] = marked;
            else wanted.Remove(recording.Id);
        }
        foreach (var (id, list) in wanted.OrderBy(w => w.Key.Value)) commands.Add(new SetRecordingOrigins(id, list));
        if (fresh.Count > 0)
        {
            var (added, changed) = RecordingSuggestions.For(document.Recordings, [.. fresh.Select(f => f.Recording)]);
            foreach (var (recording, bytes) in fresh) workspace.RegisterAsset(recording.Original!, bytes);
            commands.Add(new ImportRecordings(added));
            if (changed.Count > 0) commands.Add(new RestoreRecordings(changed));
        }
        return commands.ToValueList();
    }

    private (int Added, int JoinGroups, int SameWay) Apply(List<(Recording Recording, byte[] Bytes)> fresh, Dictionary<Id<Recording>, ValueList<RecordingOrigin>> origins)
    {
        var commands = new List<DocumentCommand>();
        foreach (var (id, list) in origins) commands.Add(new SetRecordingOrigins(id, list));
        var (added, changed) = RecordingSuggestions.For(workspace.Document.Recordings, [.. fresh.Select(f => f.Recording)]);
        if (added.Count > 0)
        {
            foreach (var (recording, bytes) in fresh) workspace.RegisterAsset(recording.Original!, bytes);
            commands.Add(new ImportRecordings(added));
        }
        if (changed.Count > 0) commands.Add(new RestoreRecordings(changed));
        if (commands.Count == 0) return (0, 0, 0);
        // The suggested tracks follow in the same step: a track per recording, per join group or per trip item.
        var all = TrackSuggestions.Then(workspace.Document, commands);
        var result = workspace.Execute(all.Count == 1 ? all[0] : new CommandGroup("Command.ImportRecordings", all.ToValueList()));
        if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Diagnostics.Select(d => d.Code)));
        return (added.Count, added.Select(r => r.JoinGroup.Value).OfType<Guid>().Distinct().Count(), added.Concat(changed).Count(r => r.ReferenceOnly.Value));
    }

    private static Recording Make(RecordingData data, string fileName, ContentHash hash, RecordingOrigin origin, TimeRange? range) => new()
    {
        Id = Id<Recording>.New(),
        Name = data.Name is { Length: > 0 } n && data.Format != "google-history" ? n : Path.GetFileNameWithoutExtension(fileName),
        Device = data.Device,
        SourceName = fileName,
        SourceFormat = data.Format,
        Range = range,
        Origins = [origin],
        Accuracy = data.MedianAccuracy,
        Original = hash,
        Segments = data.Segments.Select(s => new RecordingSegment(s.Select(p => new RecordedPoint(p.Time, p.Latitude, p.Longitude, p.Elevation)).ToValueList())).ToValueList(),
        Markers = data.Markers.Select(m => new RecordingMarker(m.Name, m.Latitude, m.Longitude, m.Time)).ToValueList(),
        Activities = data.Activities.Select(a => new RecordingActivity(a.From, a.To, a.Kind)).ToValueList(),
    };

    /// <summary>The content hash of bytes, as recordings and assets are identified.</summary>
    /// <param name="bytes">The bytes.</param>
    public static ContentHash Hash(byte[] bytes) => ContentHash.Sha256(Convert.ToHexStringLower(SHA256.HashData(bytes)));
}
