using Jourfin.Core.Model;

namespace Jourfin.Core.Commands;

/// <summary>Adds a page to a production.</summary>
/// <param name="Production">The production.</param>
/// <param name="Page">The page with its elements.</param>
/// <param name="Before">The page to put it before; null for the end.</param>
public sealed record AddPage(Id<Production> Production, Page Page, Id<Page>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AddPage";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        var production = document.Productions.FirstOrDefault(p => p.Id == Production);
        if (production is null) return Invalid(DiagnosticCodes.NotFound, Production.Value);
        foreach (var id in Page.Elements.Select(e => e.Id.Value).Prepend(Page.Id.Value))
        {
            if (ProjectIds.CheckNew(document, id) is { Count: > 0 } taken) return taken;
        }
        if (Page.Chapter is { } chapter && !Positions.Has(document.Storyboard.Chapters, chapter.Value)) return Invalid(DiagnosticCodes.NotFound, chapter.Value);
        if (Page.Elements.OfType<MediaElement>().FirstOrDefault(e => e.Media is { } m && !Positions.Has(document.Library, m.Value)) is { } missing)
        {
            return Invalid(DiagnosticCodes.NotFound, missing.Media!.Value.Value);
        }
        return Positions.CheckAdd(production.Pages, Page, Before?.Value);
    }

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document.WithPages(Production, pages => Positions.Insert(pages, Page, Before?.Value)), new RemovePage(Page.Id), Page.Id.Value);
}

/// <summary>Removes a page. The library keeps every item it showed.</summary>
/// <param name="Id">The page.</param>
public sealed record RemovePage(Id<Page> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemovePage";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        document.ProductionOf(Id) is null ? Invalid(DiagnosticCodes.NotFound, Id.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var production = document.ProductionOf(Id)!;
        var (pages, removed, next) = Positions.Remove(production.Pages, Id.Value);
        return Done(document.WithPages(production.Id, _ => pages),
            new AddPage(production.Id, removed, next is { } n ? new Id<Page>(n) : null), Id.Value);
    }
}

/// <summary>Moves a page within its production.</summary>
/// <param name="Id">The page.</param>
/// <param name="Before">The page to put it before; null for the end.</param>
public sealed record MovePage(Id<Page> Id, Id<Page>? Before) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.MovePage";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        document.ProductionOf(Id) is { } production ? Positions.CheckMove(production.Pages, Id.Value, Before?.Value) : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var production = document.ProductionOf(Id)!;
        var (pages, oldNext) = Positions.Move(production.Pages, Id.Value, Before?.Value);
        return Done(document.WithPages(production.Id, _ => pages), new MovePage(Id, oldNext is { } n ? new Id<Page>(n) : null), Id.Value);
    }
}

/// <summary>Adds an element to a page.</summary>
/// <param name="Page">The page.</param>
/// <param name="Element">The element.</param>
/// <param name="Before">The element to put it behind (elements are drawn in order); null for the front.</param>
public sealed record AddElement(Id<Page> Page, Element Element, Id<Element>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AddElement";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.PageById(Page) is not { } page) return Invalid(DiagnosticCodes.NotFound, Page.Value);
        if (ProjectIds.CheckNew(document, Element.Id.Value) is { Count: > 0 } taken) return taken;
        if (Element is MediaElement { Media: { } media } && !Positions.Has(document.Library, media.Value)) return Invalid(DiagnosticCodes.NotFound, media.Value);
        if (Element is MapElement map && MapElement.EditorOnlyStyles.Contains(map.Style)) return Invalid(DiagnosticCodes.EditorOnlyStyle, Element.Id.Value, map.Style);
        return Positions.CheckAdd(page.Elements, Element, Before?.Value);
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.PageById(Page)!;
        var changed = document.WithElements(Page, elements => Positions.Insert(elements, Element, Before?.Value)).MarkEdited(Page);
        return Done(changed, old.Template is null ? new RemoveElement(Element.Id) : new ReplacePage(old), Element.Id.Value);
    }
}

/// <summary>Removes an element from its page. A photo it showed stays in the library.</summary>
/// <param name="Id">The element.</param>
public sealed record RemoveElement(Id<Element> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveElement";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        document.PageOf(Id) is null ? Invalid(DiagnosticCodes.NotFound, Id.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var page = document.PageOf(Id)!;
        var (elements, removed, next) = Positions.Remove(page.Elements, Id.Value);
        var changed = document.WithElements(page.Id, _ => elements).MarkEdited(page.Id);
        return Done(changed, page.Template is null ? new AddElement(page.Id, removed, next is { } n ? new Id<Element>(n) : null) : new ReplacePage(page), Id.Value);
    }
}

internal static class PageEdits
{
    public static Production? ProductionOf(this Project project, Id<Page> page) =>
        project.Productions.FirstOrDefault(p => p.Pages.Any(x => x.Id == page));

    public static Page? PageById(this Project project, Id<Page> page) =>
        project.Productions.SelectMany(p => p.Pages).FirstOrDefault(p => p.Id == page);

    public static Page? PageOf(this Project project, Id<Element> element) =>
        project.Productions.SelectMany(p => p.Pages).FirstOrDefault(p => p.Elements.Any(e => e.Id == element));

    public static Project WithPages(this Project project, Id<Production> production, Func<ValueList<Page>, ValueList<Page>> change) =>
        project with { Productions = project.Productions.Replace(p => p.Id == production, p => p with { Pages = change(p.Pages) }) };

    /// <summary>Marks a page built from a template as changed by hand, so rebuilds and drafts keep it.</summary>
    public static Project MarkEdited(this Project project, Id<Page> page)
    {
        var production = project.ProductionOf(page)!;
        return project.WithPages(production.Id, pages => pages.Replace(p => p.Id == page, p => p.Template is null || p.Edited ? p : p with { Edited = true }));
    }

    public static Project WithElements(this Project project, Id<Page> page, Func<ValueList<Element>, ValueList<Element>> change)
    {
        var production = project.ProductionOf(page)!;
        return project.WithPages(production.Id, pages => pages.Replace(p => p.Id == page, p => p with { Elements = change(p.Elements) }));
    }
}

/// <summary>
/// Puts a page in place of the one with its id: what applying or switching a template, or "Reset to template", makes of
/// it (TEMPLATES.md §3). New elements must have new ids; the page keeps its place in the production.
/// </summary>
/// <param name="Page">The page as it is to be.</param>
public sealed record ReplacePage(Page Page) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ReplacePage";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.ProductionOf(Page.Id) is not { } production) return Invalid(DiagnosticCodes.NotFound, Page.Id.Value);
        var old = production.Pages.First(p => p.Id == Page.Id);
        var mine = old.Elements.Select(e => e.Id.Value).ToHashSet();
        foreach (var id in Page.Elements.Select(e => e.Id.Value).Where(id => !mine.Contains(id)))
        {
            if (ProjectIds.CheckNew(document, id) is { Count: > 0 } taken) return taken;
        }
        if (Page.Chapter is { } chapter && !Positions.Has(document.Storyboard.Chapters, chapter.Value)) return Invalid(DiagnosticCodes.NotFound, chapter.Value);
        if (Page.Elements.OfType<MediaElement>().FirstOrDefault(e => e.Media is { } m && !Positions.Has(document.Library, m.Value)) is { } missing)
        {
            return Invalid(DiagnosticCodes.NotFound, missing.Media!.Value.Value);
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var production = document.ProductionOf(Page.Id)!;
        var old = production.Pages.First(p => p.Id == Page.Id);
        return Done(document.WithPages(production.Id, pages => pages.Select(p => p.Id == Page.Id ? Page : p).ToValueList()), new ReplacePage(old),
            [.. old.Elements.Select(e => e.Id.Value).Concat(Page.Elements.Select(e => e.Id.Value)).Prepend(Page.Id.Value).Distinct()]);
    }
}

/// <summary>
/// Sets the templates copied into the project (PROJECT_FORMAT §5): those its productions use, each at the version the
/// project pins. A rebuild adds the ones newly used and drops the ones no longer used; "Update template" replaces one.
/// </summary>
/// <param name="Templates">All embedded templates, by id.</param>
public sealed record SetEmbeddedTemplates(ValueList<EmbeddedTemplate> Templates) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetEmbeddedTemplates";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Templates.GroupBy(t => t.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice
            ? Invalid(DiagnosticCodes.DuplicateId, null, twice.Key)
            : Templates.FirstOrDefault(t => t.Files.All(f => f.Path != "template.yaml")) is { } bare ? Invalid(DiagnosticCodes.NotFound, null, bare.Id + "/template.yaml") : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Templates = [.. Templates.OrderBy(t => t.Id, StringComparer.Ordinal)] }, new SetEmbeddedTemplates(document.Templates), document.Id.Value);
}
