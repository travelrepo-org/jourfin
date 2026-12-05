using Jourfin.Application.Recordings;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>The track editor's tools (TRACKS.md §4).</summary>
public enum TrackTool
{
    /// <summary>Select a range in the profile or on the map.</summary>
    Select,

    /// <summary>Draw points; they snap to photos and recordings.</summary>
    Draw,

    /// <summary>Add a leg by two clicks.</summary>
    Leg,

    /// <summary>Move a recorded point: click it, then where it goes.</summary>
    Move,

    /// <summary>Remove a recorded point by clicking it.</summary>
    Remove,
}

/// <summary>
/// The track editor (docs/tasks/0.2/T08): which track is open, the selected range, the tool and the profile's axes, and
/// the actions, each one or more commands of T06 so they are undoable and open to an assistant.
/// </summary>
public sealed partial class ShellModel
{
    /// <summary>The track open in the editor, or null.</summary>
    public Id<Track>? EditorTrack { get; private set; }

    /// <summary>The selected range along the track, or null.</summary>
    public TrackRange? EditorRange { get; private set; }

    /// <summary>The tool in use.</summary>
    public TrackTool EditorTool { get; private set; } = TrackTool.Select;

    /// <summary>What the profile shows: elevation or speed.</summary>
    public string ProfileValue { get; set; } = "elevation";

    /// <summary>What the profile is drawn over: distance or time.</summary>
    public string ProfileAxis { get; set; } = "distance";

    /// <summary>The part selected in the parts list, or null.</summary>
    public Guid? EditorPart { get; set; }

    /// <summary>The chapter whose photos the editor shows; all with a position when null.</summary>
    public Id<Chapter>? EditorPhotoChapter { get; set; }

    /// <summary>Points drawn so far with the drawing tool.</summary>
    public List<Waypoint> DrawnPoints { get; } = [];

    /// <summary>The first end of a leg drawn by clicks.</summary>
    public Jourfin.Geo.GeoPoint? LegStart { get; private set; }

    /// <summary>The point being moved with the move tool.</summary>
    public (Guid Part, NodaTime.Instant Time)? MovingPoint { get; private set; }

    /// <summary>The open track, or null when none is open or it is gone.</summary>
    public Track? OpenTrack => EditorTrack is { } id ? Workspace?.Document.Tracks.FirstOrDefault(t => t.Id == id) : null;

    /// <summary>Opens a track in the editor.</summary>
    /// <param name="id">The track.</param>
    public void OpenTrackEditor(Id<Track> id)
    {
        EditorTrack = id;
        EditorRange = null;
        EditorPart = null;
        SetTool(TrackTool.Select);
        Navigate("TrackEditor");
    }

    /// <summary>Back to the Tracks page.</summary>
    public void CloseTrackEditor()
    {
        EditorTrack = null;
        SetTool(TrackTool.Select);
        Navigate("Tracks");
    }

    /// <summary>The built open track and its points with their distances.</summary>
    public (BuiltTrack Built, IReadOnlyList<AlongPoint> Points)? EditorBuilt()
    {
        if (OpenTrack is not { } track) return null;
        var built = Built(track);
        return (built, TrackEditing.Along(built));
    }

    /// <summary>Changes the selected range; the views follow.</summary>
    /// <param name="range">The range, or null.</param>
    public void SelectRange(TrackRange? range)
    {
        EditorRange = range is { } r && EditorBuilt() is { } b && b.Points.Count > 0 ? r.Clamp(b.Points[^1].Along) : null;
        Refresh();
    }

    /// <summary>Changes the tool; an unfinished drawing or leg is dropped.</summary>
    /// <param name="tool">The tool.</param>
    public void SetTool(TrackTool tool)
    {
        EditorTool = tool;
        DrawnPoints.Clear();
        LegStart = null;
        MovingPoint = null;
        Refresh();
    }

    private bool Edit(IReadOnlyList<DocumentCommand> commands, string? labelKey = null)
    {
        if (Workspace is not { ReadOnly: false } w || commands.Count == 0) return false;
        var command = commands.Count == 1 ? commands[0] : new CommandGroup(labelKey ?? commands[0].LabelKey, commands.ToValueList());
        var result = w.Execute(command);
        if (!result.Succeeded) Interaction.Toast(Message(result.Diagnostics[0]));
        return result.Succeeded;
    }

    /// <summary>Cuts the selected range out of the track.</summary>
    public void CutSelection()
    {
        if (OpenTrack is not { } track || EditorRange is not { } range || EditorBuilt() is not { } b) return;
        var commands = TrackEditing.Cut(Workspace!.Document, track, b.Points, range);
        if (commands.Count == 0)
        {
            Interaction.Toast(Strings["NothingToCut"]);
            return;
        }
        if (Edit(commands, "Command.EditTrack")) EditorRange = null;
    }

    /// <summary>Keeps only the selected range.</summary>
    public void KeepSelection()
    {
        if (OpenTrack is not { } track || EditorRange is not { } range || EditorBuilt() is not { } b) return;
        if (Edit(TrackEditing.KeepOnly(Workspace!.Document, track, b.Points, range), "Command.EditTrack")) EditorRange = null;
    }

    /// <summary>Splits the track at the start of the selection.</summary>
    public void SplitAtSelection()
    {
        if (OpenTrack is not { } track || EditorRange is not { } range || EditorBuilt() is not { } b || TrackEditing.Split(track, b.Points, range) is not { } split) return;
        if (Edit([split])) EditorRange = null;
    }

    /// <summary>Trims the pause within the selection.</summary>
    public void TrimPauseInSelection()
    {
        if (OpenTrack is not { } track || EditorRange is not { } range || EditorBuilt() is not { } b || TrackEditing.PauseIn(b.Built, b.Points, range) is not { } pause) return;
        Edit([new DecidePause(track.Id, pause.From + (pause.To - pause.From) / 2, PauseAction.Trim)]);
    }

    /// <summary>Decides a pause.</summary>
    /// <param name="pause">The pause.</param>
    /// <param name="action">Keep, collapse or trim.</param>
    public void DecidePause(BuiltPause pause, PauseAction action)
    {
        if (OpenTrack is not { } track) return;
        Edit([new DecidePause(track.Id, pause.From + (pause.To - pause.From) / 2, action)]);
    }

    /// <summary>Changes the filters.</summary>
    /// <param name="change">How.</param>
    public void SetFilters(Func<TrackFilters, TrackFilters> change)
    {
        if (OpenTrack is not { } track) return;
        Edit([new SetFilter(track.Id, change(track.Filters))]);
    }

    /// <summary>Moves a part one place up or down.</summary>
    /// <param name="part">The part.</param>
    /// <param name="up">Up or down.</param>
    public void MovePartBy(Guid part, bool up)
    {
        if (OpenTrack is not { } track) return;
        var index = track.Parts.IndexOf(p => p.Id == part);
        if (up && index > 0) Edit([new MovePart(track.Id, part, track.Parts[index - 1].Id)]);
        else if (!up && index >= 0 && index < track.Parts.Count - 1) Edit([new MovePart(track.Id, part, index + 2 < track.Parts.Count ? track.Parts[index + 2].Id : null)]);
    }

    /// <summary>Removes a part.</summary>
    public void RemovePart(Guid part)
    {
        if (OpenTrack is { } track) Edit([new RemovePart(track.Id, part)]);
    }

    /// <summary>Turns a part around.</summary>
    public void ReversePart(Guid part)
    {
        if (OpenTrack is { } track) Edit([new ReversePart(track.Id, part)]);
    }

    /// <summary>Sets how a part joins the one before it.</summary>
    public void SetJoin(Guid part, TrackJoin join)
    {
        if (OpenTrack is { } track) Edit([new SetJoin(track.Id, part, join)]);
    }

    /// <summary>Puts the parts in time order.</summary>
    public void SortParts()
    {
        if (OpenTrack is { } track) Edit([new SortPartsByTime(track.Id)]);
    }

    /// <summary>Appends another track to this one.</summary>
    public void JoinWith(Id<Track> other)
    {
        if (OpenTrack is { } track) Edit([new JoinTracks(track.Id, other)]);
    }

    /// <summary>Adds a recording as a part.</summary>
    public void AddRecordingPart(Id<Recording> recording)
    {
        if (OpenTrack is { } track) Edit([new AddPart(track.Id, new RecordingPart { Id = Guid.CreateVersion7(), Recording = recording })]);
    }

    /// <summary>Adds a leg from a journey of a linked trip.</summary>
    public void AddLegFromTrip(TripLeg leg)
    {
        if (OpenTrack is { } track) Edit([new AddPart(track.Id, TrackEditing.LegFromTrip(leg))]);
    }

    /// <summary>
    /// A click on the editor's map, as the tool in use takes it: drawing adds a point (snapped within 24 pixels unless
    /// Alt is held), the leg tool takes two ends, move takes the point and then its place, remove takes the point.
    /// </summary>
    public void MapClicked(MapClick click)
    {
        if (OpenTrack is not { } track || Workspace is not { } w) return;
        var at = new GeoPosition(click.At.Latitude, Jourfin.Geo.Geodesy.Normalize(click.At.Longitude));
        var radius = 24 * click.MetresPerPixel;
        switch (EditorTool)
        {
            case TrackTool.Draw:
                DrawnPoints.Add(click.Alt ? new Waypoint(at) : TrackEditing.Snap(w.Document, at, radius));
                Refresh();
                break;
            case TrackTool.Leg when LegStart is not { } start:
                LegStart = click.At;
                Refresh();
                break;
            case TrackTool.Leg:
                var leg = new LegPart
                {
                    Id = Guid.CreateVersion7(),
                    Join = TrackJoin.Gap,
                    Kind = track.Kind == "flight" ? "flight" : "other",
                    From = new LegEnd(Point: new GeoPosition(LegStart!.Value.Latitude, Jourfin.Geo.Geodesy.Normalize(LegStart.Value.Longitude))),
                    To = new LegEnd(Point: at),
                    Shape = LegShape.GreatCircle,
                };
                LegStart = null;
                Edit([new AddPart(track.Id, leg)]);
                break;
            case TrackTool.Move when MovingPoint is not { } _:
                if (EditorBuilt() is { } b && TrackEditing.NearestRecorded(track, b.Points, at, radius) is { } found) MovingPoint = found;
                else Interaction.Toast(Strings["NoPointHere"]);
                Refresh();
                break;
            case TrackTool.Move:
                var (part, time) = MovingPoint!.Value;
                MovingPoint = null;
                Edit([new MovePoint(track.Id, part, time, null, at)]);
                break;
            case TrackTool.Remove:
                if (EditorBuilt() is { } built && TrackEditing.NearestRecorded(track, built.Points, at, radius) is { } point) Edit([new RemovePoint(track.Id, point.Part, point.Time, null)]);
                else Interaction.Toast(Strings["NoPointHere"]);
                break;
        }
    }

    /// <summary>Finishes a drawing: the points become a drawn part, joined to the one before by a line.</summary>
    public void FinishDrawing()
    {
        if (OpenTrack is not { } track || DrawnPoints.Count < 2) return;
        var part = new DrawnPart { Id = Guid.CreateVersion7(), Join = TrackJoin.Line, Waypoints = [.. DrawnPoints] };
        DrawnPoints.Clear();
        // A drawing that ends before a part begins is put before it, as a retraced start is.
        var before = track.Parts.Select(p => (p, Start: TrackEdits.StartOf(p, Workspace!.Document)))
            .FirstOrDefault(x => x.Start is { } s && part.Waypoints.LastOrDefault(w => w.Time is not null)?.Time is { } end && end <= s).p?.Id;
        Edit([new AddPart(track.Id, before is null ? part : part with { Join = TrackJoin.Direct }, before)]);
    }
}
