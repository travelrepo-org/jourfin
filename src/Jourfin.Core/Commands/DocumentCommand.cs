using System.Text.Json.Serialization;
using Jourfin.Core.Model;

namespace Jourfin.Core.Commands;

/// <summary>
/// A change to a project. Every mutation, from the window, the command line or an assistant, is one of
/// these: validated against the document, applied to produce a new document and the inverse command, and
/// serializable with entity ids only, never indexes or file names.
/// </summary>
public interface IDocumentCommand
{
    /// <summary>The string key of the label shown for undo and redo and in the history.</summary>
    string LabelKey { get; }

    /// <summary>Who caused it.</summary>
    CommandOrigin Origin { get; }

    /// <summary>What stops the command on this document; empty when it can be applied.</summary>
    /// <param name="document">The current document.</param>
    ValueList<Diagnostic> Validate(Project document);

    /// <summary>Applies the command to a document it validated against.</summary>
    /// <param name="document">The current document.</param>
    /// <returns>The new document, the command that restores the current one, and the ids it touched.</returns>
    Applied Apply(Project document);
}

/// <summary>The result of applying a command.</summary>
/// <param name="Document">The new document.</param>
/// <param name="Inverse">The command that turns the new document back into the old one.</param>
/// <param name="Touched">The ids of the entities that changed, were added or were removed.</param>
public sealed record Applied(Project Document, DocumentCommand Inverse, ValueList<Guid> Touched);

/// <summary>The base of every command. Its JSON form names the command in <c>command</c>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "command")]
[JsonDerivedType(typeof(CreateProject), "create_project")]
[JsonDerivedType(typeof(DiscardProject), "discard_project")]
[JsonDerivedType(typeof(SetProjectTitle), "set_project_title")]
[JsonDerivedType(typeof(SetStorageMode), "set_storage_mode")]
[JsonDerivedType(typeof(AddTripLink), "add_trip_link")]
[JsonDerivedType(typeof(RemoveTripLink), "remove_trip_link")]
[JsonDerivedType(typeof(UpdateTripLink), "update_trip_link")]
[JsonDerivedType(typeof(SetTripSnapshot), "set_trip_snapshot")]
[JsonDerivedType(typeof(AddSource), "add_source")]
[JsonDerivedType(typeof(RemoveSource), "remove_source")]
[JsonDerivedType(typeof(ImportMedia), "import_media")]
[JsonDerivedType(typeof(RemoveImportedMedia), "remove_imported_media")]
[JsonDerivedType(typeof(SetProjection), "set_projection")]
[JsonDerivedType(typeof(RestoreProjection), "restore_projection")]
[JsonDerivedType(typeof(ImportRecordings), "import_recordings")]
[JsonDerivedType(typeof(RemoveImportedRecordings), "remove_imported_recordings")]
[JsonDerivedType(typeof(RemoveRecording), "remove_recording")]
[JsonDerivedType(typeof(RestoreRecording), "restore_recording")]
[JsonDerivedType(typeof(ResolveDuplicate), "resolve_duplicate")]
[JsonDerivedType(typeof(KeepRecordingsSeparate), "keep_recordings_separate")]
[JsonDerivedType(typeof(SetRecordingOrigins), "set_recording_origins")]
[JsonDerivedType(typeof(RestoreRecordings), "restore_recordings")]
[JsonDerivedType(typeof(CreateTrack), "create_track")]
[JsonDerivedType(typeof(RemoveTrack), "remove_track")]
[JsonDerivedType(typeof(RestoreTrack), "restore_track")]
[JsonDerivedType(typeof(RemoveSuggestedTrack), "remove_suggested_track")]
[JsonDerivedType(typeof(ReplaceTrack), "replace_track")]
[JsonDerivedType(typeof(RenameTrack), "rename_track")]
[JsonDerivedType(typeof(SetTrackKind), "set_track_kind")]
[JsonDerivedType(typeof(SetTrackChapter), "set_track_chapter")]
[JsonDerivedType(typeof(AddPart), "add_part")]
[JsonDerivedType(typeof(RemovePart), "remove_part")]
[JsonDerivedType(typeof(MovePart), "move_part")]
[JsonDerivedType(typeof(SetPartRange), "set_part_range")]
[JsonDerivedType(typeof(CutRange), "cut_range")]
[JsonDerivedType(typeof(RestoreRange), "restore_range")]
[JsonDerivedType(typeof(MovePoint), "move_point")]
[JsonDerivedType(typeof(RemovePoint), "remove_point")]
[JsonDerivedType(typeof(SetWaypoints), "set_waypoints")]
[JsonDerivedType(typeof(SetLeg), "set_leg")]
[JsonDerivedType(typeof(ReversePart), "reverse_part")]
[JsonDerivedType(typeof(SetJoin), "set_join")]
[JsonDerivedType(typeof(SortPartsByTime), "sort_parts_by_time")]
[JsonDerivedType(typeof(SetFilter), "set_filter")]
[JsonDerivedType(typeof(DecidePause), "decide_pause")]
[JsonDerivedType(typeof(SetElevationOffset), "set_elevation_offset")]
[JsonDerivedType(typeof(SplitTrack), "split_track")]
[JsonDerivedType(typeof(JoinTracks), "join_tracks")]
[JsonDerivedType(typeof(SetCameraOffset), "set_camera_offset")]
[JsonDerivedType(typeof(AnchorPhoto), "anchor_photo")]
[JsonDerivedType(typeof(RestoreClocks), "restore_clocks")]
[JsonDerivedType(typeof(PlaceMedia), "place_media")]
[JsonDerivedType(typeof(ClearPlacement), "clear_placement")]
[JsonDerivedType(typeof(RestorePositions), "restore_positions")]
[JsonDerivedType(typeof(UpdateFusion), "update_fusion")]
[JsonDerivedType(typeof(AddMedia), "add_media")]
[JsonDerivedType(typeof(RemoveMedia), "remove_media")]
[JsonDerivedType(typeof(AddProduction), "add_production")]
[JsonDerivedType(typeof(RemoveProduction), "remove_production")]
[JsonDerivedType(typeof(RenameProduction), "rename_production")]
[JsonDerivedType(typeof(MoveProduction), "move_production")]
[JsonDerivedType(typeof(AddChapter), "add_chapter")]
[JsonDerivedType(typeof(RemoveChapter), "remove_chapter")]
[JsonDerivedType(typeof(RenameChapter), "rename_chapter")]
[JsonDerivedType(typeof(SetChapterTitle), "set_chapter_title")]
[JsonDerivedType(typeof(SetChapterCandidates), "set_chapter_candidates")]
[JsonDerivedType(typeof(MoveChapter), "move_chapter")]
[JsonDerivedType(typeof(ApplySuggestions), "apply_suggestions")]
[JsonDerivedType(typeof(RestoreChapters), "restore_chapters")]
[JsonDerivedType(typeof(AddPage), "add_page")]
[JsonDerivedType(typeof(RemovePage), "remove_page")]
[JsonDerivedType(typeof(MovePage), "move_page")]
[JsonDerivedType(typeof(ReplacePage), "replace_page")]
[JsonDerivedType(typeof(SetEmbeddedTemplates), "set_embedded_templates")]
[JsonDerivedType(typeof(AddElement), "add_element")]
[JsonDerivedType(typeof(RemoveElement), "remove_element")]
[JsonDerivedType(typeof(ReplaceElement), "replace_element")]
[JsonDerivedType(typeof(SetChapterMedia), "set_chapter_media")]
[JsonDerivedType(typeof(MoveMediaToChapter), "move_media_to_chapter")]
[JsonDerivedType(typeof(MergeChapters), "merge_chapters")]
[JsonDerivedType(typeof(SplitChapter), "split_chapter")]
[JsonDerivedType(typeof(ConfirmChapter), "confirm_chapter")]
[JsonDerivedType(typeof(SetProductionPages), "set_production_pages")]
[JsonDerivedType(typeof(UpdateMedia), "update_media")]
[JsonDerivedType(typeof(UpdateProduction), "update_production")]
[JsonDerivedType(typeof(ReplaceMediaContent), "replace_media_content")]
[JsonDerivedType(typeof(RestoreMediaContent), "restore_media_content")]
[JsonDerivedType(typeof(RelinkMedia), "relink_media")]
[JsonDerivedType(typeof(SetElementGroup), "set_element_group")]
[JsonDerivedType(typeof(AddFontFile), "add_font_file")]
[JsonDerivedType(typeof(RemoveFontFile), "remove_font_file")]
[JsonDerivedType(typeof(SetStill), "set_still")]
[JsonDerivedType(typeof(SetView), "set_view")]
[JsonDerivedType(typeof(SetInitialView), "set_initial_view")]
[JsonDerivedType(typeof(CommandGroup), "group")]
public abstract record DocumentCommand : IDocumentCommand
{
    /// <inheritdoc />
    public CommandOrigin Origin { get; init; } = CommandOrigin.User;

    /// <inheritdoc />
    [JsonIgnore]
    public abstract string LabelKey { get; }

    /// <inheritdoc />
    public abstract ValueList<Diagnostic> Validate(Project document);

    /// <inheritdoc />
    public abstract Applied Apply(Project document);

    /// <summary>The result of an apply, with the inverse carrying this command's origin.</summary>
    /// <param name="document">The new document.</param>
    /// <param name="inverse">The inverse command.</param>
    /// <param name="touched">The ids touched.</param>
    protected Applied Done(Project document, DocumentCommand inverse, params Guid[] touched) =>
        new(document, inverse with { Origin = Origin }, touched.ToValueList());

    /// <summary>No problems.</summary>
    protected static ValueList<Diagnostic> Valid => [];

    /// <summary>One problem.</summary>
    /// <param name="code">The diagnostic code.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="arguments">The message's arguments.</param>
    protected static ValueList<Diagnostic> Invalid(string code, Guid? subject, params string[] arguments) =>
        [DiagnosticCodes.Error(code, subject, arguments)];
}

/// <summary>
/// Several commands as one undo step, such as everything a template rebuild changes. Each command validates
/// against the document the previous ones produced.
/// </summary>
/// <param name="Label">The string key of the group's label.</param>
/// <param name="Commands">The commands, in order.</param>
public sealed record CommandGroup(string Label, ValueList<DocumentCommand> Commands) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => Label;

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        foreach (var command in Commands)
        {
            var problems = command.Validate(document);
            if (problems.Any(p => p.Severity == Severity.Error)) return problems;
            document = command.Apply(document).Document;
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var inverses = new List<DocumentCommand>();
        var touched = new List<Guid>();
        foreach (var command in Commands)
        {
            var applied = command.Apply(document);
            document = applied.Document;
            inverses.Insert(0, applied.Inverse);
            touched.AddRange(applied.Touched);
        }
        return new Applied(document, new CommandGroup(Label, inverses.ToValueList()) { Origin = Origin }, touched.Distinct().ToValueList());
    }
}
