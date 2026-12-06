using Jourfin.Application.Recordings;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Recordings;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>
/// Recordings coming into the project (docs/tasks/0.2/T05): files picked or dropped, the range of a long history,
/// duplicates and join suggestions answered on the Tracks page.
/// </summary>
public sealed partial class ShellModel
{
    /// <summary>Whether a file looks like a recording rather than a photo, by its name and first bytes.</summary>
    /// <param name="path">The file.</param>
    public static bool IsRecordingFile(string path)
    {
        if (!File.Exists(path)) return false;
        var name = Path.GetFileName(path);
        var extension = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        if (extension is "gpx" or "fit" or "tcx" or "kml" or "kmz" or "geojson" or "rec") return true;
        if (extension is not ("json" or "zip")) return false;
        try
        {
            using var file = File.OpenRead(path);
            var head = new byte[64 * 1024];
            var read = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return RecordingReaders.Default.For(name, head.AsSpan(0, read)) is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Picks recording files and imports them.</summary>
    public async Task AddRecordingsAsync()
    {
        if (Workspace is not { ReadOnly: false }) return;
        var files = await Interaction.PickRecordingsAsync();
        if (files.Count > 0) await ImportRecordingsAsync(files);
    }

    /// <summary>Imports recordings; long histories ask for their range first.</summary>
    /// <param name="paths">The files.</param>
    public async Task ImportRecordingsAsync(IReadOnlyList<string> paths)
    {
        if (Workspace is not { ReadOnly: false } w) return;
        var key = "recordings-" + Guid.NewGuid().ToString("N")[..8];
        Work.Add(new WorkItem(key, Strings.Format("WorkReadingRecordings", paths.Count), false));
        Refresh();
        var import = new RecordingImport(w);
        RecordingImportResult result;
        try
        {
            result = await import.ImportAsync(paths);
        }
        catch (InvalidOperationException e)
        {
            Interaction.Toast(Strings.Format("RecordingsFailed", e.Message));
            return;
        }
        finally
        {
            Work.RemoveAll(x => x.Key == key);
            Refresh();
        }
        var parts = new List<string>();
        var added = result.Added;
        foreach (var history in result.Histories)
        {
            var zones = HistoryZones();
            if (await Interaction.HistoryRangeAsync(history, RangeSuggestions(history, zones), zones) is { } range)
            {
                added += import.ImportRange(history, range).Added;
            }
        }
        parts.Add(Strings.Format("RecordingsAdded", added));
        if (result.KnownAgain > 0) parts.Add(Strings.Format("RecordingsKnownAgain", result.KnownAgain));
        if (result.Failed.Count > 0) parts.Add(Strings.Format("RecordingsUnreadable", result.Failed.Count, string.Join(", ", result.Failed.Select(f => f.Name).Take(3))));
        if (result.NotRecordings.Count > 0) parts.Add(Strings.Format("RecordingsNotRecognised", result.NotRecordings.Count));
        Interaction.Toast(string.Join(" · ", parts));
        Navigate("Tracks");
    }

    /// <summary>The zone of each day: where the trip was that day, else <see cref="HistoryZone"/>.</summary>
    public Jourfin.Application.Timeline.DayZones HistoryZones() => new(Workspace?.Document.TripSnapshots ?? [], HistoryZone());

    /// <summary>The zone of days outside every trip: the first trip's, else this computer's.</summary>
    public DateTimeZone HistoryZone() =>
        Workspace?.Document.TripSnapshots.FirstOrDefault()?.Zone is { } id && DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is { } zone ? zone : DateTimeZoneProviders.Tzdb.GetSystemDefault();

    /// <summary>
    /// The ranges the dialog suggests (TRACKS.md §2.3): each linked trip's dates, and the span of the selected photos,
    /// where the history covers them. Each day is a day where the trip was that day.
    /// </summary>
    /// <param name="history">The history.</param>
    /// <param name="zones">The zone of each day.</param>
    public IReadOnlyList<(string Label, TimeRange Range)> RangeSuggestions(HistoryFile history, Jourfin.Application.Timeline.DayZones zones)
    {
        var list = new List<(string, TimeRange)>();
        if (Workspace is not { } w || history.Span is not { } span) return list;
        foreach (var trip in w.Document.TripSnapshots)
        {
            if (trip.Start is not { } first || trip.End is not { } last) continue;
            var range = zones.Days(first, last);
            if (range.To > span.From && range.From < span.To) list.Add((w.Document.TripSnapshots.Count == 1 ? Strings["TripDates"] : trip.Title, range));
        }
        var selected = w.Document.Library.Where(m => SelectedMedia.Contains(m.Id.Value)).Select(m => m.Taken?.Instant).OfType<Instant>().ToList();
        if (selected.Count > 0)
        {
            var range = zones.Days(zones.DateOf(selected.Min()), zones.DateOf(selected.Max()));
            if (range.To > span.From && range.From < span.To) list.Add((Strings["SelectedPhotos"], range));
        }
        return list;
    }

    /// <summary>Uses one recording of a duplicate pair and keeps the other as a reference.</summary>
    /// <param name="keep">The recording to use.</param>
    public void UseRecording(Id<Recording> keep)
    {
        if (Workspace is not { ReadOnly: false } w || w.Document.Recordings.FirstOrDefault(r => r.Id == keep)?.SameAs is not { } other) return;
        var result = w.Execute(TrackSuggestions.With(w.Document, new ResolveDuplicate(keep, other)));
        if (!result.Succeeded) Interaction.Toast(Message(result.Diagnostics[0]));
    }

    /// <summary>Declines a join suggestion.</summary>
    /// <param name="group">The suggested group.</param>
    public void KeepRecordingsSeparate(Guid group)
    {
        if (Workspace is not { ReadOnly: false } w) return;
        w.Execute(TrackSuggestions.With(w.Document, new Jourfin.Core.Commands.KeepRecordingsSeparate(group)));
    }

    /// <summary>Removes a recording after asking.</summary>
    /// <param name="id">The recording.</param>
    public async Task RemoveRecordingAsync(Id<Recording> id)
    {
        if (Workspace is not { ReadOnly: false } w || w.Document.Recordings.FirstOrDefault(r => r.Id == id) is not { } recording) return;
        if (!await Interaction.ConfirmAsync(Strings["RemoveRecordingTitle"], Strings.Format("RemoveRecordingBody", recording.Name), Strings["Remove"], danger: true)) return;
        if (RecordingEdits.Remove(w.Document, id) is not { } remove)
        {
            var users = string.Join(", ", w.Document.Tracks.Where(t => t.Recordings.Contains(id)).Select(t => t.Name));
            Interaction.Toast(Strings.Format("Diagnostic.RecordingInUse", users));
            return;
        }
        var result = w.Execute(remove);
        if (!result.Succeeded) Interaction.Toast(Message(result.Diagnostics[0]));
    }

    private readonly Dictionary<Guid, (string Key, Jourfin.Geo.Tracks.BuiltTrack Built)> builtTracks = [];

    /// <summary>A track as built, from a cache that follows its recipe and inputs.</summary>
    /// <param name="track">The track.</param>
    public Jourfin.Geo.Tracks.BuiltTrack Built(Track track)
    {
        var document = Workspace!.Document;
        var key = Jourfin.Geo.Tracks.TrackBuilder.Key(track, document);
        if (builtTracks.TryGetValue(track.Id.Value, out var cached) && cached.Key == key) return cached.Built;
        var built = Jourfin.Geo.Tracks.TrackBuilder.Instance.Build(track, document);
        builtTracks[track.Id.Value] = (key, built);
        return built;
    }

    /// <summary>When a built track was, in the project's zone; null without times.</summary>
    /// <param name="built">The built track.</param>
    public string? TrackWhen(Jourfin.Geo.Tracks.BuiltTrack built)
    {
        var times = built.Points.Where(p => p.Time is not null).Select(p => p.Time!.Value).ToList();
        if (times.Count == 0) return null;
        var zone = HistoryZone();
        var a = times.Min().InZone(zone);
        var b = times.Max().InZone(zone);
        var day = a.Date.ToString("ddd d MMM yyyy", Strings.Culture);
        return a.Date == b.Date
            ? $"{day} · {a.TimeOfDay.ToString("HH:mm", Strings.Culture)}–{b.TimeOfDay.ToString("HH:mm", Strings.Culture)}"
            : $"{day} {a.TimeOfDay.ToString("HH:mm", Strings.Culture)} – {b.Date.ToString("ddd d MMM", Strings.Culture)} {b.TimeOfDay.ToString("HH:mm", Strings.Culture)}";
    }

    /// <summary>A time range in the project's zone: "Sun 5 Apr · 09:40–15:10".</summary>
    /// <param name="span">The range.</param>
    public string TrackWhenSpan(TimeRange span)
    {
        var zone = HistoryZone();
        var a = span.From.InZone(zone);
        var b = span.To.InZone(zone);
        var day = a.Date.ToString("ddd d MMM", Strings.Culture);
        return a.Date == b.Date
            ? $"{day} · {a.TimeOfDay.ToString("HH:mm", Strings.Culture)}–{b.TimeOfDay.ToString("HH:mm", Strings.Culture)}"
            : $"{day} {a.TimeOfDay.ToString("HH:mm", Strings.Culture)} – {b.Date.ToString("ddd d MMM", Strings.Culture)} {b.TimeOfDay.ToString("HH:mm", Strings.Culture)}";
    }

    /// <summary>Makes a new, empty track by hand and opens it in the editor.</summary>
    public void NewTrack()
    {
        if (Workspace is not { ReadOnly: false } w) return;
        var track = new Track { Id = Id<Track>.New(), Name = Strings["NewTrackName"] };
        if (w.Execute(new CreateTrack(track)).Succeeded) OpenTrackEditor(track.Id);
    }

    /// <summary>Deletes a track; a suggested one stays deleted. One step to undo; the recordings stay.</summary>
    /// <param name="id">The track.</param>
    public async Task RemoveTrackAsync(Id<Track> id)
    {
        if (Workspace is not { ReadOnly: false } w || w.Document.Tracks.FirstOrDefault(t => t.Id == id) is not { } track) return;
        if (!await Interaction.ConfirmAsync(Strings["DeleteTrackTitle"], Strings.Format("DeleteTrackBody", track.Name), Strings["Delete"], danger: true)) return;
        var result = w.Execute(new RemoveTrack(id));
        if (!result.Succeeded) Interaction.Toast(Message(result.Diagnostics[0]));
    }

    /// <summary>When a recording was made, in the zone the project shows times in: "Thu 8 Apr 2027 · 10:00–10:29".</summary>
    /// <param name="recording">The recording.</param>
    public string RecordingWhen(Recording recording)
    {
        if (recording.Span is not { } span) return Strings["NoTimes"];
        var zone = HistoryZone();
        var a = span.From.InZone(zone);
        var b = span.To.InZone(zone);
        var day = a.Date.ToString("ddd d MMM yyyy", Strings.Culture);
        return a.Date == b.Date
            ? $"{day} · {a.TimeOfDay.ToString("HH:mm", Strings.Culture)}–{b.TimeOfDay.ToString("HH:mm", Strings.Culture)}"
            : $"{day} {a.TimeOfDay.ToString("HH:mm", Strings.Culture)} – {b.Date.ToString("ddd d MMM", Strings.Culture)} {b.TimeOfDay.ToString("HH:mm", Strings.Culture)}";
    }
}
