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

/// <summary>
/// Takes in a changed original ("use the new version"): the item's hash, size, time and position as read from the file
/// now. Pages that show it keep their crop unless the picture's shape changed, then they fill the frame again.
/// </summary>
/// <param name="Media">The item as read again; same id.</param>
public sealed record ReplaceMediaContent(MediaItem Media) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ReplaceMediaContent";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Library, Media.Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Media.Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Library.First(m => m.Id == Media.Id);
        static double Aspect(MediaItem m) => m.Height == 0 ? 0 : (double)m.Width / m.Height;
        var reshaped = Math.Abs(Aspect(old) - Aspect(Media)) > 0.01;
        var productions = document.Productions;
        var before = document.Productions;
        if (reshaped)
        {
            productions = productions.Select(p => p with
            {
                Pages = p.Pages.Select(page => page with
                {
                    Elements = page.Elements.Select(e => e is PhotoElement ph && ph.Media == Media.Id ? ph with { Crop = new Rect(0, 0, 1, 1) } : e).ToValueList(),
                }).ToValueList(),
            }).ToValueList();
        }
        var changed = document with { Library = document.Library.Replace(m => m.Id == Media.Id, _ => Media), Productions = productions };
        return Done(changed, new RestoreMediaContent(old, before), Media.Id.Value);
    }
}

/// <summary>Puts an item and the pages back as they were before <see cref="ReplaceMediaContent"/>.</summary>
/// <param name="Media">The item as it was.</param>
/// <param name="Productions">The productions as they were.</param>
public sealed record RestoreMediaContent(MediaItem Media, ValueList<Production> Productions) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ReplaceMediaContent";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Library, Media.Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Media.Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var current = document.Library.First(m => m.Id == Media.Id);
        var changed = document with { Library = document.Library.Replace(m => m.Id == Media.Id, _ => Media), Productions = Productions };
        return Done(changed, new ReplaceMediaContent(current) { }, Media.Id.Value);
    }
}

/// <summary>Points an item at its original somewhere else: another file in a folder source, after it moved.</summary>
/// <param name="Media">The item.</param>
/// <param name="Source">The source it is in now.</param>
/// <param name="SourceRef">Where in it.</param>
public sealed record RelinkMedia(Id<MediaItem> Media, Id<MediaSource> Source, string SourceRef) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RelinkMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        !Positions.Has(document.Library, Media.Value) ? Invalid(DiagnosticCodes.NotFound, Media.Value)
        : !Positions.Has(document.Sources, Source.Value) ? Invalid(DiagnosticCodes.NotFound, Source.Value)
        : string.IsNullOrWhiteSpace(SourceRef) ? Invalid(DiagnosticCodes.OutOfRange, Media.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Library.First(m => m.Id == Media);
        var changed = document with { Library = document.Library.Replace(m => m.Id == Media, m => m with { Source = Source, SourceRef = SourceRef }) };
        return Done(changed, new RelinkMedia(Media, old.Source, old.SourceRef ?? ""), Media.Value);
    }
}

/// <summary>Adds a font file to the project, so its texts look the same on every computer; its bytes go to the asset store.</summary>
/// <param name="Font">The font.</param>
public sealed record AddFontFile(FontFile Font) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AddFontFile";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        ProjectIds.CheckNew(document, Font.Id.Value) is { Count: > 0 } taken ? taken
        : string.IsNullOrWhiteSpace(Font.Family) ? Invalid(DiagnosticCodes.EmptyName, Font.Id.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Fonts = [.. document.Fonts, Font] }, new RemoveFontFile(Font.Id), Font.Id.Value);
}

/// <summary>Removes a font file from the project; texts in its family fall back with a diagnostic.</summary>
/// <param name="Id">The font.</param>
public sealed record RemoveFontFile(Id<FontFile> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveFontFile";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        document.Fonts.Any(f => f.Id == Id) ? Valid : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var font = document.Fonts.First(f => f.Id == Id);
        return Done(document with { Fonts = document.Fonts.Where(f => f.Id != Id).ToValueList() }, new AddFontFile(font), Id.Value);
    }
}
