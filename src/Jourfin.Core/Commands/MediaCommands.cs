using Jourfin.Core.Model;

namespace Jourfin.Core.Commands;

/// <summary>Sets what a person writes about a library item: caption, alt text, rating and tags. Null leaves a field as it is.</summary>
/// <param name="Media">The item.</param>
/// <param name="Caption">The caption; empty removes it.</param>
/// <param name="Alt">The alt text; empty removes it.</param>
/// <param name="Rating">0 to 5.</param>
/// <param name="Tags">The tags, replacing the old ones.</param>
public sealed record UpdateMedia(Id<MediaItem> Media, string? Caption = null, string? Alt = null, int? Rating = null, ValueList<string>? Tags = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        !Positions.Has(document.Library, Media.Value) ? Invalid(DiagnosticCodes.NotFound, Media.Value)
        : Rating is < 0 or > 5 ? Invalid(DiagnosticCodes.OutOfRange, Media.Value)
        : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Library.First(m => m.Id == Media);
        var updated = old with
        {
            Caption = Caption is null ? old.Caption : Caption.Trim().Length == 0 ? null : Caption.Trim(),
            Alt = Alt is null ? old.Alt : Alt.Trim().Length == 0 ? null : Alt.Trim(),
            Rating = Rating ?? old.Rating,
            Tags = Tags is null ? old.Tags : Tags.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToValueList(),
        };
        return Done(document with { Library = document.Library.Replace(m => m.Id == Media, _ => updated) },
            new UpdateMedia(Media, old.Caption ?? "", old.Alt ?? "", old.Rating, old.Tags), Media.Value);
    }
}

/// <summary>Changes a production's title, preset, page size, unit, bleed or theme; its pages stay as they are.</summary>
/// <param name="Production">The production as it is to be; its pages are ignored.</param>
public sealed record UpdateProduction(Production Production) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateProduction";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.Productions.FirstOrDefault(p => p.Id == Production.Id) is not { } old) return Invalid(DiagnosticCodes.NotFound, Production.Id.Value);
        if (old.Kind != Production.Kind) return Invalid(DiagnosticCodes.OutOfRange, Production.Id.Value);
        if (string.IsNullOrWhiteSpace(Production.Title)) return Invalid(DiagnosticCodes.EmptyName, Production.Id.Value);
        if (Production.PageSize.Width <= 0 || Production.PageSize.Height <= 0 || Production.BleedMm is < 0) return Invalid(DiagnosticCodes.OutOfRange, Production.Id.Value);
        return Production.Theme is { } theme && !Positions.Has(document.Themes, theme.Value) ? Invalid(DiagnosticCodes.NotFound, theme.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Productions.First(p => p.Id == Production.Id);
        var updated = Production with { Pages = old.Pages, Title = Production.Title.Trim() };
        return Done(document with { Productions = document.Productions.Replace(p => p.Id == Production.Id, _ => updated) }, new UpdateProduction(old), Production.Id.Value);
    }
}
