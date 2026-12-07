namespace Jourfin.Core;

/// <summary>How much a diagnostic matters.</summary>
public enum Severity
{
    /// <summary>For information.</summary>
    Info,

    /// <summary>Worth a look; does not block anything.</summary>
    Warning,

    /// <summary>Blocks an export, or a command that would cause it.</summary>
    Error,
}

/// <summary>
/// A finding about a project or a command: a stable code, its severity, what it is about and a message key
/// with arguments. The problems list, the bell, <c>jourfin validate</c> and refused commands all use it;
/// the message text comes from the strings, never from code.
/// </summary>
/// <param name="Code">A stable code such as <c>media.in-use</c>. Tests and fixtures refer to it.</param>
/// <param name="Severity">How much it matters.</param>
/// <param name="Subject">The entity it is about, if any.</param>
/// <param name="MessageKey">The string key of its message, such as <c>Diagnostic.MediaInUse</c>.</param>
/// <param name="Arguments">Values for the message's placeholders, in order.</param>
public sealed record Diagnostic(string Code, Severity Severity, Guid? Subject, string MessageKey, ValueList<string> Arguments)
{
    /// <summary>An error.</summary>
    /// <param name="code">The stable code.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="messageKey">The message's string key.</param>
    /// <param name="arguments">The message's arguments.</param>
    public static Diagnostic Error(string code, Guid? subject, string messageKey, params string[] arguments) =>
        new(code, Severity.Error, subject, messageKey, arguments.ToValueList());

    /// <summary>Information.</summary>
    /// <param name="code">The stable code.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="messageKey">The message's string key.</param>
    /// <param name="arguments">The message's arguments.</param>
    public static Diagnostic Info(string code, Guid? subject, string messageKey, params string[] arguments) =>
        new(code, Severity.Info, subject, messageKey, arguments.ToValueList());

    /// <summary>A warning.</summary>
    /// <param name="code">The stable code.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="messageKey">The message's string key.</param>
    /// <param name="arguments">The message's arguments.</param>
    public static Diagnostic Warning(string code, Guid? subject, string messageKey, params string[] arguments) =>
        new(code, Severity.Warning, subject, messageKey, arguments.ToValueList());
}

/// <summary>The stable diagnostic codes Core reports, with their message keys.</summary>
public static class DiagnosticCodes
{
    /// <summary>The entity a command names does not exist.</summary>
    public const string NotFound = "entity.not-found";

    /// <summary>An entity with that id already exists.</summary>
    public const string DuplicateId = "entity.duplicate-id";

    /// <summary>A command names a position next to an entity that is not there.</summary>
    public const string PositionNotFound = "entity.position-not-found";

    /// <summary>A library item is still used on pages and cannot leave the library.</summary>
    public const string MediaInUse = "media.in-use";

    /// <summary>A library item is chosen for a chapter and cannot leave the library.</summary>
    public const string MediaChosen = "media.chosen";

    /// <summary>Chapters were derived from a trip, so its link cannot be removed.</summary>
    public const string TripInUse = "trip.in-use";

    /// <summary>Pages belong to a chapter, so it cannot be removed.</summary>
    public const string ChapterInUse = "chapter.in-use";

    /// <summary>A rebuild tried to set a value by hand; rebuilds only propose.</summary>
    public const string RebuildCannotOverride = "suggestion.rebuild-override";

    /// <summary>A name or title is empty.</summary>
    public const string EmptyName = "name.empty";

    /// <summary>A command creates a project where one exists.</summary>
    public const string ProjectExists = "project.exists";

    /// <summary>A source still has items in the library.</summary>
    public const string SourceInUse = "source.in-use";

    /// <summary>Tracks still use a recording.</summary>
    public const string RecordingInUse = "recording.in-use";

    /// <summary>A track a map or an elevation profile on a page shows cannot be removed.</summary>
    public const string TrackInUse = "track.in-use";

    /// <summary>A track command was given a part of another kind, such as a cut for a drawn part.</summary>
    public const string PartKind = "track.part-kind";

    /// <summary>A track cannot be split there: nothing lies on one side.</summary>
    public const string NothingToSplit = "track.nothing-to-split";

    /// <summary>A page's map asks for a style only the editors may use.</summary>
    public const string EditorOnlyStyle = "map.editor-only-style";

    /// <summary>A photo without a camera or a wall time cannot set a camera's clock.</summary>
    public const string NoCameraClock = "clock.no-camera";

    /// <summary>A time zone that is not in the time zone database.</summary>
    public const string UnknownZone = "time.unknown-zone";

    /// <summary>A value outside its range, such as a latitude beyond 90°.</summary>
    public const string OutOfRange = "value.out-of-range";

    /// <summary>The message key for each code.</summary>
    public static IReadOnlyDictionary<string, string> MessageKeys { get; } = new Dictionary<string, string>
    {
        [NotFound] = "Diagnostic.NotFound",
        [DuplicateId] = "Diagnostic.DuplicateId",
        [PositionNotFound] = "Diagnostic.PositionNotFound",
        [MediaInUse] = "Diagnostic.MediaInUse",
        [MediaChosen] = "Diagnostic.MediaChosen",
        [TripInUse] = "Diagnostic.TripInUse",
        [ChapterInUse] = "Diagnostic.ChapterInUse",
        [RebuildCannotOverride] = "Diagnostic.RebuildCannotOverride",
        [EmptyName] = "Diagnostic.EmptyName",
        [ProjectExists] = "Diagnostic.ProjectExists",
        [SourceInUse] = "Diagnostic.SourceInUse",
        [RecordingInUse] = "Diagnostic.RecordingInUse",
        [TrackInUse] = "Diagnostic.TrackInUse",
        [PartKind] = "Diagnostic.PartKind",
        [NothingToSplit] = "Diagnostic.NothingToSplit",
        [EditorOnlyStyle] = "Diagnostic.EditorOnlyStyle",
        [NoCameraClock] = "Diagnostic.NoCameraClock",
        [UnknownZone] = "Diagnostic.UnknownZone",
        [OutOfRange] = "Diagnostic.OutOfRange",
    };

    /// <summary>An error with the code's message key.</summary>
    /// <param name="code">One of the codes above.</param>
    /// <param name="subject">What it is about.</param>
    /// <param name="arguments">The message's arguments.</param>
    public static Diagnostic Error(string code, Guid? subject, params string[] arguments) =>
        Diagnostic.Error(code, subject, MessageKeys[code], arguments);
}
