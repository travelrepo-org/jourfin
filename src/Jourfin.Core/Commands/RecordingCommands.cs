using Jourfin.Core.Model;

namespace Jourfin.Core.Commands;

/// <summary>Adds recordings an import or a trip brought in (TRACKS.md §2), as one step.</summary>
/// <param name="Recordings">The new recordings.</param>
public sealed record ImportRecordings(ValueList<Recording> Recordings) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ImportRecordings";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        var ids = document.Recordings.Select(r => r.Id.Value).ToHashSet();
        var hashes = document.Recordings.Select(r => r.Original).OfType<ContentHash>().ToHashSet();
        foreach (var recording in Recordings)
        {
            if (!ids.Add(recording.Id.Value) || ProjectIds.CheckNew(document, recording.Id.Value).Count > 0) return Invalid(DiagnosticCodes.DuplicateId, recording.Id.Value);
            // The same bytes are one recording with several origins, never two recordings.
            if (recording.Original is { } original && !hashes.Add(original)) return Invalid(DiagnosticCodes.DuplicateId, recording.Id.Value, original.Value);
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Recordings = document.Recordings.Concat(Recordings).ToValueList() }, new RemoveImportedRecordings(Recordings.Select(r => r.Id).ToValueList()), [.. Recordings.Select(r => r.Id.Value)]);
}

/// <summary>Takes recordings out of the project again: the undo of <see cref="ImportRecordings"/>.</summary>
/// <param name="Ids">The recordings.</param>
public sealed record RemoveImportedRecordings(ValueList<Id<Recording>> Ids) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ImportRecordings";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Ids.FirstOrDefault(id => !Positions.Has(document.Recordings, id.Value)) is { IsEmpty: false } missing ? Invalid(DiagnosticCodes.NotFound, missing.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var gone = Ids.Select(i => i.Value).ToHashSet();
        var all = document.Recordings;
        var removed = all.Where(r => gone.Contains(r.Id.Value)).ToValueList();
        // Recordings at the end come back with one import; others go back to their places, last first, so each one's
        // next recording is already there.
        DocumentCommand inverse = all.Skip(all.Count - removed.Count).All(r => gone.Contains(r.Id.Value))
            ? new ImportRecordings(removed)
            : new CommandGroup(LabelKey, [.. Enumerable.Range(0, all.Count).Where(i => gone.Contains(all[i].Id.Value)).Reverse()
                .Select(i => (DocumentCommand)new RestoreRecording(all[i], i + 1 < all.Count ? all[i + 1].Id : null))]);
        return Done(document with { Recordings = all.Where(r => !gone.Contains(r.Id.Value)).ToValueList() }, inverse, [.. gone]);
    }
}

/// <summary>
/// Removes one recording; refused while a track uses it. The recording's original asset goes with the next save unless
/// something else mentions it.
/// </summary>
/// <param name="Id">The recording.</param>
public sealed record RemoveRecording(Id<Recording> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveRecording";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Recordings, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        var users = document.Tracks.Where(t => t.Recordings.Contains(Id)).Select(t => t.Name).ToList();
        return users.Count > 0 ? Invalid(DiagnosticCodes.RecordingInUse, Id.Value, string.Join(", ", users)) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (recordings, removed, next) = Positions.Remove(document.Recordings, Id.Value);
        // A recording that named this one as its duplicate no longer has one.
        recordings = recordings.Select(r => r.SameAs == Id ? r with { SameAs = null } : r).ToValueList();
        var touched = document.Recordings.Where(r => r.SameAs == Id).ToValueList();
        var inverse = new CommandGroup(LabelKey, [new RestoreRecording(removed, next is { } n ? new Id<Recording>(n) : null), new RestoreRecordings(touched)]);
        return Done(document with { Recordings = recordings }, inverse, [Id.Value, .. touched.Select(r => r.Id.Value)]);
    }
}

/// <summary>Puts a removed recording back where it was: the undo of <see cref="RemoveRecording"/>.</summary>
/// <param name="Recording">The recording.</param>
/// <param name="Before">The recording it stood before; null for the end.</param>
public sealed record RestoreRecording(Recording Recording, Id<Recording>? Before) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveRecording";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        ProjectIds.CheckNew(document, Recording.Id.Value) is { Count: > 0 } taken ? taken : Positions.CheckAdd(document.Recordings, Recording, Before?.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Recordings = Positions.Insert(document.Recordings, Recording, Before?.Value) }, new RemoveRecording(Recording.Id), Recording.Id.Value);
}

/// <summary>
/// Answers "looks like the same as …" (TRACKS.md §2.5): keeps one recording and makes the other a reference. Both
/// stay in the project; asking again the other way round swaps them.
/// </summary>
/// <param name="Keep">The recording to use.</param>
/// <param name="Reference">The recording to keep only as a reference.</param>
public sealed record ResolveDuplicate(Id<Recording> Keep, Id<Recording> Reference) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ResolveDuplicate";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Recordings, Keep.Value)) return Invalid(DiagnosticCodes.NotFound, Keep.Value);
        if (!Positions.Has(document.Recordings, Reference.Value)) return Invalid(DiagnosticCodes.NotFound, Reference.Value);
        return Keep == Reference ? Invalid(DiagnosticCodes.DuplicateId, Keep.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Recordings.Where(r => r.Id == Keep || r.Id == Reference).ToValueList();
        var recordings = document.Recordings
            .Replace(r => r.Id == Keep, r => r with { ReferenceOnly = r.ReferenceOnly.Override(false, Origin), SameAs = Reference })
            .Replace(r => r.Id == Reference, r => r with { ReferenceOnly = r.ReferenceOnly.Override(true, Origin), SameAs = Keep });
        return Done(document with { Recordings = recordings }, new RestoreRecordings(old), Keep.Value, Reference.Value);
    }
}

/// <summary>Declines "Join … recordings into one track?" (TRACKS.md §2.2): the recordings of the group stay separate.</summary>
/// <param name="Group">The suggested group.</param>
public sealed record KeepRecordingsSeparate(Guid Group) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.KeepRecordingsSeparate";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        document.Recordings.Any(r => r.JoinGroup.Value == Group) ? Valid : Invalid(DiagnosticCodes.NotFound, Group);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Recordings.Where(r => r.JoinGroup.Value == Group).ToValueList();
        var recordings = document.Recordings.Select(r => r.JoinGroup.Value == Group ? r with { JoinGroup = r.JoinGroup.Override(null, Origin) } : r).ToValueList();
        return Done(document with { Recordings = recordings }, new RestoreRecordings(old), [.. old.Select(r => r.Id.Value)]);
    }
}

/// <summary>
/// Changes where recordings came from: a second import of the same bytes adds an origin; a file that left the trip
/// is marked as gone. Nothing else about the recording changes.
/// </summary>
/// <param name="Id">The recording.</param>
/// <param name="Origins">Its origins as they are to be.</param>
public sealed record SetRecordingOrigins(Id<Recording> Id, ValueList<RecordingOrigin> Origins) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ImportRecordings";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Recordings, Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Recordings.First(r => r.Id == Id).Origins;
        return Done(document with { Recordings = document.Recordings.Replace(r => r.Id == Id, r => r with { Origins = Origins }) }, new SetRecordingOrigins(Id, old), Id.Value);
    }
}

/// <summary>Puts recordings back exactly as they were, by id: the undo of the commands above.</summary>
/// <param name="Recordings">The recordings as they were.</param>
public sealed record RestoreRecordings(ValueList<Recording> Recordings) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ResolveDuplicate";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Recordings.FirstOrDefault(r => !Positions.Has(document.Recordings, r.Id.Value)) is { } missing ? Invalid(DiagnosticCodes.NotFound, missing.Id.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var current = document.Recordings;
        var old = Recordings.Select(r => current.First(x => x.Id == r.Id)).ToValueList();
        foreach (var recording in Recordings) current = current.Replace(r => r.Id == recording.Id, _ => recording);
        return Done(document with { Recordings = current }, new RestoreRecordings(old), [.. Recordings.Select(r => r.Id.Value)]);
    }
}
