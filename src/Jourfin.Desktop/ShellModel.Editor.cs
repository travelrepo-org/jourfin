using Jourfin.Application.Templates;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Rendering.Pages;
using Jourfin.Templates;
using NodaTime;
using Page = Jourfin.Core.Model.Page;

namespace Jourfin.Desktop;

/// <summary>
/// The page editor (T06, JOURFIN_UX §4): the open page, the selected elements, and every change as one command, so
/// each is one undo step, works by keyboard and is the same an assistant could make.
/// </summary>
public sealed partial class ShellModel
{
    /// <summary>The page open in the editor.</summary>
    public Guid? CurrentPage { get; private set; }

    /// <summary>The selected elements, the first being the one the inspector shows.</summary>
    public List<Guid> SelectedElements { get; } = [];

    /// <summary>Whether the selected photo is in crop mode: the arrows pan the picture in its frame, plus and minus zoom.</summary>
    public bool CropMode { get; set; }

    /// <summary>The canvas zoom; 0 fits the page into the window.</summary>
    public double EditorZoom { get; set; }

    /// <summary>The production open in Pages.</summary>
    public Production? OpenProduction => CurrentOutput is { } id ? Workspace?.Document.Productions.FirstOrDefault(p => p.Id.Value == id) : null;

    /// <summary>The page open in the editor: the chosen one, else the first.</summary>
    public Page? OpenPage => OpenProduction is { } p ? p.Pages.FirstOrDefault(x => x.Id.Value == CurrentPage) ?? p.Pages.FirstOrDefault() : null;

    /// <summary>The elements of the open page that are selected.</summary>
    public IReadOnlyList<Element> Selected => OpenPage is { } page ? [.. SelectedElements.Select(id => page.Elements.FirstOrDefault(e => e.Id.Value == id)).OfType<Element>()] : [];

    /// <summary>Opens a page of the open production.</summary>
    /// <param name="page">The page.</param>
    public void OpenPageInEditor(Guid page)
    {
        CurrentPage = page;
        SelectedElements.Clear();
        CropMode = false;
        Refresh();
    }

    /// <summary>Selects an element; with <paramref name="add"/> it joins or leaves the selection.</summary>
    /// <param name="element">The element, or null for none.</param>
    /// <param name="add">Ctrl-click: toggle in the selection.</param>
    public void SelectElement(Guid? element, bool add = false)
    {
        CropMode = false;
        if (element is not { } id) SelectedElements.Clear();
        else if (add && SelectedElements.Contains(id)) SelectedElements.Remove(id);
        else
        {
            if (!add) SelectedElements.Clear();
            if (!SelectedElements.Contains(id)) SelectedElements.Add(id);
        }
        Selection = SelectedElements.Count > 0 ? new Selection("element", SelectedElements[0]) : CurrentOutput is { } o ? new Selection("output", o) : null;
        Refresh();
    }

    /// <summary>The render context for the open production's pages, with the canvas's pictures.</summary>
    public PageRenderContext? EditorContext()
    {
        if (Workspace?.Document is not { } d || OpenProduction is not { } p || Exports is not { } e) return null;
        var catalog = Templates.For(d.Templates);
        return new PageRenderContext { Project = d, Production = p, Theme = catalog.ThemeFor(d, p), Templates = catalog, Images = e.Pictures, Tracks = Built };
    }

    /// <summary>How a screen reader names an element: "Photo 2 of 3, Fushimi Inari Taisha, 130 by 90 millimetres".</summary>
    /// <param name="element">The element.</param>
    public string Describe(Element element)
    {
        var s = Strings;
        var page = OpenPage!;
        var kind = element switch { PhotoElement => "Photo", VideoElement => "Video", TextElement => "Text", MapElement => "MapElement", ElevationProfileElement => "Profile", ShapeElement => "Shape", _ => "Element" };
        var same = page.Elements.Where(e => e.GetType() == element.GetType()).ToList();
        var what = element switch
        {
            MediaElement { Media: { } m } => Workspace!.Document.Library.FirstOrDefault(x => x.Id == m) is { } item ? item.Caption ?? item.Name : "",
            MediaElement => s["EmptyFrame"],
            TextElement t => t.ResolvedText ?? t.Text,
            _ => "",
        };
        var unit = OpenProduction!.Unit == PageUnit.Millimetres ? s["Millimetres"] : s["Pixels"];
        var size = s.Format("ElementSize", Math.Round(element.Frame.Width), Math.Round(element.Frame.Height), unit);
        return string.Join(", ", new[] { s.Format("ElementOf", s["ElementKind." + kind], same.IndexOf(element) + 1, same.Count), what, size }.Where(x => x.Length > 0));
    }

    private bool Change(Func<Element, Element> change)
    {
        var selected = Selected;
        if (selected.Count == 0 || Workspace is not { ReadOnly: false }) return false;
        var commands = selected.Select(e => (DocumentCommand)new ReplaceElement(change(e))).ToValueList();
        var ok = Run(commands.Count == 1 ? commands[0] : new CommandGroup("Command.ReplaceElement", commands));
        Refresh();
        return ok;
    }

    /// <summary>Moves the selection by a distance in the production's unit.</summary>
    public bool MoveSelection(double dx, double dy) => Change(e => e with { Frame = e.Frame with { X = Math.Round(e.Frame.X + dx, 3), Y = Math.Round(e.Frame.Y + dy, 3) } });

    /// <summary>Resizes the selection from its top left; with <paramref name="keepAspect"/> the height follows the width.</summary>
    public bool ResizeSelection(double dw, double dh, bool keepAspect = false) => Change(e =>
    {
        var w = Math.Max(1, e.Frame.Width + dw);
        var h = keepAspect ? w * e.Frame.Height / e.Frame.Width : Math.Max(1, e.Frame.Height + dh);
        return e with { Frame = e.Frame with { Width = Math.Round(w, 3), Height = Math.Round(h, 3) } };
    });

    /// <summary>Sets the selected element's frame as numbers, as the inspector does.</summary>
    public bool SetFrame(Rect frame) => frame.Width > 0 && frame.Height > 0 && Change(e => e with { Frame = frame });

    /// <summary>Turns the selected photos by degrees clockwise.</summary>
    public bool RotateSelection(double degrees) => Change(e => e is MediaElement m ? Media(m, m.Transform with { Rotate = Normal(m.Transform.Rotate + degrees) }) : e);

    /// <summary>Mirrors the selected photos left to right.</summary>
    public bool MirrorSelection() => Change(e => e is MediaElement m ? Media(m, m.Transform with { MirrorX = !m.Transform.MirrorX }) : e);

    /// <summary>
    /// Crop mode: pans the picture in its frame by a fraction of the picture, or zooms it (factor above 1 shows less).
    /// The crop starts from what "fill the frame" shows.
    /// </summary>
    public bool Crop(double dx, double dy, double zoom = 1) => Change(e =>
    {
        if (e is not MediaElement m) return e;
        var c = m.Crop == new Rect(0, 0, 1, 1) ? FillCrop(m) : m.Crop;
        var w = Math.Clamp(c.Width / zoom, 0.05, 1);
        var h = Math.Clamp(c.Height / zoom, 0.05, 1);
        var x = Math.Clamp(c.X + (c.Width - w) / 2 + dx, 0, 1 - w);
        var y = Math.Clamp(c.Y + (c.Height - h) / 2 + dy, 0, 1 - h);
        return Media(m, null, new Rect(Math.Round(x, 4), Math.Round(y, 4), Math.Round(w, 4), Math.Round(h, 4)));
    });

    /// <summary>Takes the crop back to "fill the frame".</summary>
    public bool ResetCrop() => Change(e => e is MediaElement m ? Media(m, null, new Rect(0, 0, 1, 1)) : e);

    /// <summary>Puts another photo into the selected frame.</summary>
    public bool SwapPhoto(Guid media) => Change(e => e is MediaElement m ? Media(m, null, new Rect(0, 0, 1, 1)) is PhotoElement p ? p with { Media = new Id<MediaItem>(media), Still = null, View = null } : m : e);

    /// <summary>Sets the selected text: the text with its bindings, frozen to what it says now if it had been frozen.</summary>
    public bool SetText(string text) => Change(e => e is TextElement t ? t with { Text = text, ResolvedText = t.ResolvedText is null ? null : Resolve(text) } : e);

    /// <summary>Sets the selected texts' style.</summary>
    public bool SetTextStyle(TextStyle style) => Change(e => e is TextElement t ? t with { Style = style } : e);

    /// <summary>Sets the selected texts' alignment.</summary>
    public bool SetTextAlign(TextAlign align) => Change(e => e is TextElement t ? t with { Align = align } : e);

    /// <summary>Sets the selected map's style, layers and region.</summary>
    public bool SetMap(Func<MapElement, MapElement> change) => Change(e => e is MapElement map ? change(map) : e);

    /// <summary>Removes the selected elements; photos stay in the library.</summary>
    public bool RemoveSelection()
    {
        var ids = Selected.Select(e => e.Id).ToList();
        if (ids.Count == 0) return false;
        var ok = Run(ids.Count == 1 ? new RemoveElement(ids[0]) : new CommandGroup("Command.RemoveElement", [.. ids.Select(id => (DocumentCommand)new RemoveElement(id))]));
        SelectedElements.Clear();
        Refresh();
        return ok;
    }

    /// <summary>Re-lays the open page with a template: moved elements stay unless <paramref name="reset"/>; photos keep their slots by preference.</summary>
    /// <param name="template">The page template.</param>
    /// <param name="reset">"Reset to template": every element back where the template puts it.</param>
    public bool ApplyTemplate(string template, bool reset = false)
    {
        if (Workspace?.Document is not { } d || OpenProduction is not { } p || OpenPage is not { } page) return false;
        var photos = page.Elements.OfType<MediaElement>().Select(e => e.Media).OfType<Id<MediaItem>>().Select(id => d.Library.First(m => m.Id == id)).ToList();
        var basis = reset ? page with { Edited = false } : page;
        if (PageLayouts.Build(Templates, d, p, basis, template, photos, Built) is not { } built) return false;
        var ok = Run(new ReplacePage(built.Page with { Template = template, Edited = !reset && page.Edited }));
        Refresh();
        return ok;
    }

    /// <summary>Adds a page from a template after the open one and opens it.</summary>
    public bool AddPage(string template)
    {
        if (Workspace?.Document is not { } d || OpenProduction is not { } p) return false;
        var index = OpenPage is { } open ? p.Pages.ToList().FindIndex(x => x.Id == open.Id) : p.Pages.Count - 1;
        var page = new Page { Id = Id<Page>.New(), Chapter = OpenPage?.Chapter, Template = template };
        var shown = p.Pages.SelectMany(x => x.Elements.OfType<MediaElement>()).Select(e => e.Media).ToHashSet();
        var chapter = OpenPage?.Chapter is { } c ? d.Storyboard.Chapters.FirstOrDefault(x => x.Id == c) : null;
        var candidates = (chapter?.Media.Value ?? []).Concat(d.Library.Select(m => m.Id)).Where(m => !shown.Contains(m)).Distinct().Select(id => d.Library.First(m => m.Id == id)).Take(4).ToList();
        var before = index + 1 < p.Pages.Count ? p.Pages[index + 1].Id : (Id<Page>?)null;
        var added = new AddPage(p.Id, page, before).Apply(d).Document;
        if (PageLayouts.Build(Templates, added, added.Productions.First(x => x.Id == p.Id), page, template, candidates, Built) is not { } built) return false;
        if (!Run(new AddPage(p.Id, built.Page with { Template = template }, before))) return false;
        OpenPageInEditor(page.Id.Value);
        return true;
    }

    /// <summary>Duplicates the open page right after it, with new ids.</summary>
    public bool DuplicatePage()
    {
        if (OpenProduction is not { } p || OpenPage is not { } page) return false;
        var copy = page with { Id = Id<Page>.New(), Elements = [.. page.Elements.Select(e => e with { Id = Id<Element>.New() })] };
        var index = p.Pages.ToList().FindIndex(x => x.Id == page.Id);
        var before = index + 1 < p.Pages.Count ? p.Pages[index + 1].Id : (Id<Page>?)null;
        if (!Run(new AddPage(p.Id, copy, before))) return false;
        OpenPageInEditor(copy.Id.Value);
        return true;
    }

    /// <summary>Removes the open page; its photos stay in the library.</summary>
    public bool RemovePage()
    {
        if (OpenProduction is not { } p || OpenPage is not { } page) return false;
        var index = p.Pages.ToList().FindIndex(x => x.Id == page.Id);
        if (!Run(new RemovePage(page.Id))) return false;
        var rest = OpenProduction!.Pages;
        CurrentPage = rest.Count == 0 ? null : rest[Math.Min(index, rest.Count - 1)].Id.Value;
        SelectedElements.Clear();
        Refresh();
        return true;
    }

    /// <summary>Moves the open page one place earlier or later.</summary>
    public bool MovePageBy(int by)
    {
        if (OpenProduction is not { } p || OpenPage is not { } page) return false;
        var pages = p.Pages.ToList();
        var index = pages.FindIndex(x => x.Id == page.Id);
        var target = index + by;
        if (target < 0 || target >= pages.Count) return false;
        var before = by < 0 ? pages[target].Id : target + 1 < pages.Count ? pages[target + 1].Id : (Id<Page>?)null;
        var ok = Run(new MovePage(page.Id, before));
        Refresh();
        return ok;
    }

    /// <summary>The page templates that fit the open production's aspect.</summary>
    public IReadOnlyList<PageTemplate> PageTemplates()
    {
        if (Workspace?.Document is not { } d || OpenProduction is not { } p) return [];
        var catalog = Templates.For(d.Templates);
        return [.. catalog.All("page").Select(t => catalog.Page(t.Id)).OfType<PageTemplate>().Where(t => t.Fits(p.PageSize.Width, p.PageSize.Height))];
    }

    /// <summary>Sets the frame a video or motion photo shows.</summary>
    public bool SetStill(Duration? at)
    {
        if (Selected.FirstOrDefault() is not MediaElement e) return false;
        var ok = Run(new SetStill(e.Id, at));
        Refresh();
        return ok;
    }

    /// <summary>Sets the 360° view of the selected photo.</summary>
    public bool SetView(SphericalView? view)
    {
        if (Selected.FirstOrDefault() is not MediaElement e) return false;
        var ok = Run(new SetView(e.Id, view));
        Refresh();
        return ok;
    }

    private string Resolve(string text)
    {
        if (Workspace?.Document is not { } d || OpenProduction is not { } p || OpenPage is not { } page) return text;
        var scope = PageLayouts.Scope(d, p, page, Built);
        return Expressions.Interpolate(text, scope);
    }

    private static double Normal(double degrees) => ((degrees % 360) + 540) % 360 - 180;

    private static Element Media(MediaElement m, PhotoTransform? transform = null, Rect? crop = null) => m switch
    {
        PhotoElement p => p with { Transform = transform ?? p.Transform, Crop = crop ?? p.Crop },
        VideoElement v => v with { Transform = transform ?? v.Transform, Crop = crop ?? v.Crop },
        _ => m,
    };

    private Rect FillCrop(MediaElement m)
    {
        var item = m.Media is { } id ? Workspace?.Document.Library.FirstOrDefault(x => x.Id == id) : null;
        if (item is null || item.Width <= 0 || item.Height <= 0) return new Rect(0, 0, 1, 1);
        var frame = m.Frame.Width / m.Frame.Height;
        var image = (double)item.Width / item.Height;
        return image > frame ? new Rect((1 - frame / image) / 2, 0, frame / image, 1) : new Rect(0, (1 - image / frame) / 2, 1, image / frame);
    }
}
