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
            // A member of a group brings its group along, unless Ctrl picks it alone.
            if (!add && OpenPage?.Elements.FirstOrDefault(e => e.Id.Value == id)?.Group is { } group)
            {
                foreach (var other in OpenPage.Elements.Where(e => e.Group == group && e.Id.Value != id)) SelectedElements.Add(other.Id.Value);
            }
        }
        Selection = SelectedElements.Count > 0 ? new Selection("element", SelectedElements[0]) : CurrentOutput is { } o ? new Selection("output", o) : null;
        Refresh();
    }

    /// <summary>The render context for the open production's pages, with the canvas's pictures.</summary>
    public PageRenderContext? EditorContext()
    {
        if (Workspace?.Document is not { } d || OpenProduction is not { } p || Exports is not { } e) return null;
        var catalog = Templates.For(d.Templates);
        if (!ReferenceEquals(editorFontsFor, d.Fonts))
        {
            var w = Workspace;
            editorFonts = d.Fonts.Count == 0 ? FontLibrary.Default : new FontLibrary(d.Fonts, hash => w.OpenAssetAsync(hash).GetAwaiter().GetResult());
            editorFontsFor = d.Fonts;
        }
        return new PageRenderContext { Project = d, Production = p, Theme = catalog.ThemeFor(d, p), Templates = catalog, Images = e.Pictures, Tracks = Built, Fonts = editorFonts, VectorTiles = OutputTiles };
    }

    private FontLibrary editorFonts = FontLibrary.Default;
    private object? editorFontsFor;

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

    /// <summary>
    /// Resizes the selection from its top left; with <paramref name="keepAspect"/> the height follows the width. Several
    /// elements (a group) scale together: their box grows and each keeps its place in it.
    /// </summary>
    public bool ResizeSelection(double dw, double dh, bool keepAspect = false)
    {
        var selected = Selected;
        if (selected.Count > 1)
        {
            var (left, top) = (selected.Min(e => e.Frame.X), selected.Min(e => e.Frame.Y));
            var (width, height) = (selected.Max(e => e.Frame.X + e.Frame.Width) - left, selected.Max(e => e.Frame.Y + e.Frame.Height) - top);
            var sx = Math.Max(1, width + dw) / width;
            var sy = keepAspect ? sx : Math.Max(1, height + dh) / height;
            return Change(e => e with { Frame = new Rect(Math.Round(left + (e.Frame.X - left) * sx, 3), Math.Round(top + (e.Frame.Y - top) * sy, 3), Math.Round(e.Frame.Width * sx, 3), Math.Round(e.Frame.Height * sy, 3)) });
        }
        return Change(e =>
        {
            var w = Math.Max(1, e.Frame.Width + dw);
            var h = keepAspect ? w * e.Frame.Height / e.Frame.Width : Math.Max(1, e.Frame.Height + dh);
            return e with { Frame = e.Frame with { Width = Math.Round(w, 3), Height = Math.Round(h, 3) } };
        });
    }

    /// <summary>Puts the selected elements into one group (Ctrl+G).</summary>
    public bool GroupSelection()
    {
        if (Selected.Count < 2) return false;
        var ok = Run(new SetElementGroup([.. Selected.Select(e => e.Id)], Guid.CreateVersion7()));
        Refresh();
        return ok;
    }

    /// <summary>Takes the selected elements out of their groups (Ctrl+Shift+G).</summary>
    public bool UngroupSelection()
    {
        var grouped = Selected.Where(e => e.Group is not null).Select(e => e.Id).ToValueList();
        if (grouped.Count == 0) return false;
        var ok = Run(new SetElementGroup(grouped, null));
        Refresh();
        return ok;
    }

    /// <summary>
    /// Moves a map's area by a fraction of it (pan) or zooms it (above 1 shows less) and fixes the region there; the
    /// first change takes the area the map shows now.
    /// </summary>
    public bool AdjustMap(double dx, double dy, double zoom = 1) => Change(e =>
    {
        if (e is not MapElement map || EditorContext() is not { } context || OpenPage is not { } page) return e;
        var now = PageRenderer.MapRegion(context, page, map);
        var (w, h) = ((now.East - now.West) / zoom, (now.North - now.South) / zoom);
        var (cx, cy) = ((now.East + now.West) / 2 + dx * (now.East - now.West), (now.North + now.South) / 2 - dy * (now.North - now.South));
        var bounds = new Core.Model.GeoBounds(Math.Max(-85, cy - h / 2), cx - w / 2, Math.Min(85, cy + h / 2), cx + w / 2);
        return map with { Region = map.Region with { Auto = false, Bounds = bounds } };
    });

    /// <summary>Lets a map fit its content again.</summary>
    public bool FitMap() => Change(e => e is MapElement map ? map with { Region = map.Region with { Auto = true, Bounds = null } } : e);

    /// <summary>Turns a 360° view by degrees and changes its field of view, as dragging and the wheel do.</summary>
    public bool TurnView(double yaw, double pitch, double fovBy = 0)
    {
        if (Selected.FirstOrDefault() is not MediaElement e || e.Media is not { } id || Workspace?.Document.Library.FirstOrDefault(m => m.Id == id) is not { Projection.Value: Projection.Equirectangular } item) return false;
        var view = SphericalViews.For(e, item);
        var (min, max) = SphericalViews.FieldOfViewRange(view.Mode);
        static double Wrap(double d) => ((d % 360) + 540) % 360 - 180;
        return SetView(view with
        {
            Angles = view.Angles with { Yaw = Math.Round(Wrap(view.Angles.Yaw + yaw), 1), Pitch = Math.Round(Math.Clamp(view.Angles.Pitch + pitch, -90, 90), 1) },
            FieldOfView = Math.Round(Math.Clamp(view.FieldOfView + fovBy, min, max), 1),
        });
    }

    /// <summary>
    /// A photo from the tray onto the page: into the frame it was dropped on, else as a new photo at a point (in the
    /// production's unit), a third of the page wide.
    /// </summary>
    public bool PlacePhoto(Guid media, Guid? onElement, double x, double y)
    {
        if (OpenProduction is not { } p || OpenPage is not { } page) return false;
        var item = new Id<MediaItem>(media);
        if (onElement is { } target && page.Elements.FirstOrDefault(e => e.Id.Value == target) is PhotoElement frame)
        {
            var ok = Run(new ReplaceElement(frame with { Media = item, Crop = new Rect(0, 0, 1, 1), Still = null, View = null }));
            Refresh();
            return ok;
        }
        var photo = Workspace!.Document.Library.First(m => m.Id == item);
        var width = p.PageSize.Width / 3;
        var height = photo.Width > 0 && photo.Height > 0 ? width * photo.Height / photo.Width : width * 2 / 3;
        var element = new PhotoElement { Id = Id<Element>.New(), Frame = new Rect(Math.Round(Math.Clamp(x - width / 2, 0, p.PageSize.Width - width), 2), Math.Round(Math.Clamp(y - height / 2, 0, p.PageSize.Height - height), 2), Math.Round(width, 2), Math.Round(height, 2)), Media = item };
        var added = Run(new AddElement(page.Id, element));
        if (added) SelectElement(element.Id.Value);
        return added;
    }

    /// <summary>The photos the tray offers: the page's chapter's photos not on a page yet, then the rest of the library not used yet.</summary>
    public IReadOnlyList<MediaItem> TrayPhotos()
    {
        if (Workspace?.Document is not { } d) return [];
        var used = d.Productions.SelectMany(x => x.Pages).SelectMany(x => x.Elements).OfType<MediaElement>().Select(e => e.Media).OfType<Id<MediaItem>>().ToHashSet();
        var chapter = OpenPage?.Chapter is { } c ? d.Storyboard.Chapters.FirstOrDefault(x => x.Id == c)?.Media.Value ?? [] : [];
        return [.. chapter.Where(m => !used.Contains(m)).Select(m => d.Library.First(x => x.Id == m)).Concat(d.Library.Where(m => !used.Contains(m.Id) && !chapter.Contains(m.Id)))];
    }

    /// <summary>Moves a page before another, as dragging in the filmstrip does.</summary>
    public bool MovePageBefore(Guid page, Guid? before)
    {
        if (page == before) return false;
        var ok = Run(new MovePage(new Id<Page>(page), before is { } b ? new Id<Page>(b) : null));
        Refresh();
        return ok;
    }

    /// <summary>"Add a font file": the font joins the project's assets, so the text looks the same everywhere.</summary>
    public async Task<string?> AddFontFileAsync()
    {
        if (Workspace is not { ReadOnly: false } w) return null;
        var files = await Interaction.PickFontAsync();
        if (files is not { } path) return null;
        using var face = SkiaSharp.SKTypeface.FromFile(path);
        if (face is null)
        {
            Interaction.Toast(Strings["FontUnreadable"]);
            return null;
        }
        var bytes = await File.ReadAllBytesAsync(path);
        var hash = ContentHash.Sha256(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
        w.RegisterAsset(hash, bytes);
        var style = (face.FontWeight >= 700 ? "Bold" : face.FontWeight >= 600 ? "SemiBold" : face.FontWeight >= 500 ? "Medium" : "Regular") + (face.FontSlant != SkiaSharp.SKFontStyleSlant.Upright ? " Italic" : "");
        Run(new AddFontFile(new FontFile { Id = Id<FontFile>.New(), Family = face.FamilyName, Style = style, Origin = FontOrigin.User, File = hash }));
        Refresh();
        return face.FamilyName;
    }

    /// <summary>The fonts the chooser offers: bundled, the project's files, then this computer's.</summary>
    public (IReadOnlyList<string> Bundled, IReadOnlyList<string> Project, IReadOnlyList<string> System) FontFamilies()
    {
        var bundled = FontLibrary.BundledFamilies;
        var project = Workspace?.Document.Fonts.Select(f => f.Family).Distinct().Where(f => !bundled.Contains(f)).ToList() ?? [];
        var system = SkiaSharp.SKFontManager.Default.FontFamilies.Where(f => !bundled.Contains(f) && !project.Contains(f)).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return (bundled, project, system);
    }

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
        var calendar = p.Kind == ProductionKind.Calendar;
        return [.. catalog.All("page").Select(t => catalog.Page(t.Id)).OfType<PageTemplate>().Where(t => t.Fits(p.PageSize.Width, p.PageSize.Height) && (calendar || !t.Tags.Contains("calendar")))];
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
