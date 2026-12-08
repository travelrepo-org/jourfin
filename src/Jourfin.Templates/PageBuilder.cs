using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jourfin.Core;
using Jourfin.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Templates;

/// <summary>A page built from a template, what went wrong, and which media it placed.</summary>
/// <param name="Page">The page.</param>
/// <param name="Problems">Slots that could not become elements, as "slot: reason".</param>
/// <param name="Placed">The media now on the page, in slot order.</param>
public sealed record BuiltPage(Page Page, IReadOnlyList<string> Problems, IReadOnlyList<Id<MediaItem>> Placed);

/// <summary>
/// Makes the elements of a page from a template (TEMPLATES.md §3, the filler): resolves the layout for the number of
/// photos, fills photo slots from the candidates by the slots' <c>prefer</c> hints, resolves texts with their bindings and
/// fallbacks, and keeps what the person did: a photo they put in a slot, a crop, a text they wrote, elements they placed
/// freely, and on an edited page the frames they moved.
/// </summary>
public static class PageBuilder
{
    /// <summary>Builds or rebuilds a page.</summary>
    /// <param name="template">The page template.</param>
    /// <param name="project">The project, for media bindings.</param>
    /// <param name="page">The page as it is (its id, params and elements); a new page has no elements.</param>
    /// <param name="geometry">The page's size and side.</param>
    /// <param name="scope">Its bindings.</param>
    /// <param name="theme">The production's theme.</param>
    /// <param name="candidates">Media to fill empty photo slots from, best first.</param>
    public static BuiltPage Build(PageTemplate template, Project project, Page page, PageGeometry geometry, BindingScope scope, Theme? theme, IReadOnlyList<MediaItem> candidates)
    {
        var problems = new List<string>();
        var existing = page.Elements.Where(e => e.Slot is not null).GroupBy(e => e.Slot!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var kept = page.Elements.OfType<MediaElement>().Where(e => e.Slot is not null && e.Media is not null).Select(e => e.Media!.Value).ToList();
        // A page that has photos keeps their number when it is rebuilt or gets another template; a new one takes the candidates.
        var photos = kept.Count > 0 ? kept.Count : candidates.Count;
        var layout = template.LayoutFor(Math.Max(photos, 0));
        scope = scope.With(Bindings.Parameters(template, page.TemplateParams));
        var slots = LayoutResolver.Resolve(layout, geometry, scope, theme);

        // Photos first, so texts can describe them.
        var media = new Dictionary<string, MediaItem?>(StringComparer.Ordinal);
        var used = new HashSet<Id<MediaItem>>(slots.Select(s => existing.GetValueOrDefault(s.Slot.Id)).OfType<MediaElement>().Select(e => e.Media).OfType<Id<MediaItem>>());
        var pool = candidates.Where(c => !used.Contains(c.Id)).ToList();
        foreach (var slot in slots.Where(s => s.Slot.Element == "photo"))
        {
            if (existing.GetValueOrDefault(slot.Slot.Id) is MediaElement { Media: { } mine })
            {
                media[slot.Slot.Id] = project.Library.FirstOrDefault(m => m.Id == mine);
                continue;
            }
            var pick = Pick(pool, slot.Slot.Map("prefer"));
            if (pick is not null) pool.Remove(pick);
            media[slot.Slot.Id] = pick;
        }

        var elements = new List<Element>();
        foreach (var slot in slots)
        {
            // A photo that moved to a slot of another name (another template) keeps its element: on an edited page also its frame.
            var before = existing.GetValueOrDefault(slot.Slot.Id)
                ?? (slot.Slot.Element == "photo" && media.GetValueOrDefault(slot.Slot.Id) is { } shown
                    ? page.Elements.OfType<MediaElement>().FirstOrDefault(e => e.Media == shown.Id && e.Slot is { } old && slots.All(x => x.Slot.Id != old))
                    : null);
            var frame = page.Edited && before is not null ? before.Frame : slot.Frame;
            var id = before?.Id ?? new Id<Element>(Derived(page.Id.Value, slot.Slot.Id));
            var p = slot.Slot.Properties;
            try
            {
                Element? element = slot.Slot.Element switch
                {
                    "photo" => Photo(slot, id, frame, media.GetValueOrDefault(slot.Slot.Id), before as MediaElement, theme, geometry),
                    "text" => Text(slot, id, frame, before as TextElement, MediaScope(project, scope, slot, media), theme, page.Edited),
                    "map" => new MapElement
                    {
                        Id = id,
                        Slot = slot.Slot.Id,
                        Frame = frame,
                        Style = (before as MapElement)?.Style ?? Expressions.Format(Expressions.Value(slot.Slot.Text("style") ?? "jourfin.maps.outline", scope), scope.Culture),
                        Region = (before as MapElement)?.Region ?? Region(slot.Slot.Map("region")),
                        Layers = [.. TemplateYaml.List(p, "layers").OfType<YamlScalarNode>().Select(x => x.Value!)],
                        Tracks = (before as MapElement)?.Tracks ?? [],
                    },
                    "shape" => new ShapeElement
                    {
                        Id = id,
                        Slot = slot.Slot.Id,
                        Frame = frame,
                        Shape = slot.Slot.Text("shape") ?? "rect",
                        Fill = slot.Slot.Text("fill") is { } fill ? Expressions.Format(Expressions.Value(fill, scope), scope.Culture) : null,
                        Stroke = slot.Slot.Text("stroke") is { } stroke ? Expressions.Format(Expressions.Value(stroke, scope), scope.Culture) : null,
                    },
                    "elevation_profile" => new ElevationProfileElement
                    {
                        Id = id,
                        Slot = slot.Slot.Id,
                        Frame = frame,
                        Tracks = (before as ElevationProfileElement)?.Tracks ?? [],
                        X = slot.Slot.Text("x") ?? "distance",
                        Pauses = slot.Slot.Text("pauses") ?? "trim",
                        Units = slot.Slot.Text("units") ?? "metric",
                        YFrom = slot.Slot.Map("y") is { } yf && TemplateYaml.Text(yf, "from") is { } from && from != "auto" ? TemplateYaml.Number(yf, "from") : null,
                        YTo = slot.Slot.Map("y") is { } yt && TemplateYaml.Text(yt, "to") is { } to && to != "auto" ? TemplateYaml.Number(yt, "to") : null,
                        Exaggeration = slot.Slot.Map("y") is { } ye ? TemplateYaml.Number(ye, "exaggeration") ?? 1 : 1,
                        Fill = slot.Slot.Text("fill"),
                        Stroke = slot.Slot.Map("line") is { } line ? TemplateYaml.Text(line, "stroke") : null,
                        WidthPt = slot.Slot.Map("line") is { } width ? TemplateYaml.Number(width, "width_pt") ?? 1.4 : 1.4,
                        Markers = [.. TemplateYaml.List(p, "markers").OfType<YamlScalarNode>().Select(x => x.Value!)],
                        Labels = [.. TemplateYaml.List(p, "labels").OfType<YamlScalarNode>().Select(x => x.Value!)],
                    },
                    "calendar_grid" => new CalendarGridElement { Id = id, Slot = slot.Slot.Id, Frame = frame, Month = slot.Slot.Text("month") ?? "{{page.month}}", Marks = (before as CalendarGridElement)?.Marks ?? [] },
                    _ => null,
                };
                if (element is null) problems.Add($"{slot.Slot.Id}: the element {slot.Slot.Element} comes with a later version");
                else elements.Add(element with { Extensions = before?.Extensions ?? Extensions.Empty });
            }
            catch (TemplateExpressionException e)
            {
                problems.Add($"{slot.Slot.Id}: {e.Message}");
            }
        }
        // Elements placed freely, and those of slots this layout does not have but that hold the person's work, stay.
        elements.AddRange(page.Elements.Where(e => e.Slot is null));
        var built = page with { Template = template.Id, Elements = elements.ToValueList() };
        return new BuiltPage(built, problems, [.. elements.OfType<MediaElement>().Select(e => e.Media).OfType<Id<MediaItem>>()]);
    }

    private static MediaItem? Pick(List<MediaItem> pool, YamlMappingNode? prefer)
    {
        if (pool.Count == 0) return null;
        IEnumerable<MediaItem> ranked = pool;
        if (prefer is not null)
        {
            var orientation = TemplateYaml.Text(prefer, "orientation");
            var kind = TemplateYaml.Text(prefer, "kind");
            ranked = pool.OrderByDescending(m =>
                (orientation switch { "portrait" => m.Height > m.Width ? 2 : 0, "landscape" => m.Width >= m.Height ? 2 : 0, _ => 0 })
                + (kind is null ? 0 : m.Kind.ToString().Equals(kind, StringComparison.OrdinalIgnoreCase) ? 2 : 0)
                + (TemplateYaml.Text(prefer, "rating") == "high" ? m.Rating : 0));
        }
        return ranked.First();
    }

    private static PhotoElement Photo(ResolvedSlot slot, Id<Element> id, Rect frame, MediaItem? item, MediaElement? before, Theme? theme, PageGeometry geometry)
    {
        var mask = slot.Slot.Text("mask");
        var same = before is not null && before.Media == item?.Id;
        return new PhotoElement
        {
            Id = id,
            Slot = slot.Slot.Id,
            Frame = frame,
            Media = item?.Id,
            Mask = mask,
            CornerRadius = mask == "rounded" ? LayoutResolver.Millimetres(theme?.PhotoRadiusMm ?? 2, geometry.Unit) : 0,
            // The person's crop, rotation and view stay with the photo they chose.
            Crop = same ? before!.Crop : new Rect(0, 0, 1, 1),
            Transform = same ? before!.Transform : PhotoTransform.None,
            Still = same ? before!.Still : null,
            View = same ? before!.View : null,
            Caption = same ? before!.Caption : null,
            Alt = same ? before!.Alt : item?.Alt,
        };
    }

    private static TextElement Text(ResolvedSlot slot, Id<Element> id, Rect frame, TextElement? before, BindingScope scope, Theme? theme, bool edited)
    {
        var language = scope.Culture.TwoLetterISOLanguageName;
        var source = slot.Slot.Text("text", language) ?? "";
        // A text the person changed stays theirs; its bindings are still resolved.
        var text = before is not null && before.Text != source && before.Text.Length > 0 ? before.Text : source;
        var resolved = Expressions.Interpolate(text, scope);
        // The fallback stands in when the text is empty or one of its bindings is: "{{trip.days_count}} days" without a trip.
        if ((string.IsNullOrWhiteSpace(resolved) || Expressions.Names(text).Any(n => Bindings.IsBinding(n) && !Expressions.Truthy(scope.Values.GetValueOrDefault(n))))
            && slot.Slot.Text("fallback", language) is { } fallback)
        {
            resolved = Expressions.Interpolate(fallback, scope);
        }
        var styleNode = slot.Slot.Map("style");
        var role = theme?.Role(styleNode is null ? null : TemplateYaml.Text(styleNode, "role")) ?? new TypeRole("Plus Jakarta Sans", 400, 10.5, null, 0, 1.35);
        var style = new TextStyle(
            styleNode is not null && TemplateYaml.Text(styleNode, "font") is { } font ? font : role.Font,
            styleNode is not null && TemplateYaml.Number(styleNode, "weight") is { } weight ? (int)weight : role.Weight,
            styleNode is not null && TemplateYaml.Number(styleNode, "size_pt") is { } size ? size : role.SizePt,
            styleNode is not null && TemplateYaml.Text(styleNode, "color") is { } color ? color : role.Color ?? "@text");
        return new TextElement
        {
            Id = id,
            Slot = slot.Slot.Id,
            Frame = frame,
            Text = text,
            ResolvedText = resolved,
            // On a page the person edited, the style they chose stays; otherwise the theme's applies.
            Style = edited && before is not null ? before.Style : style,
            Align = Align(slot.Slot.Properties),
        };
    }

    private static TextAlign Align(YamlMappingNode p)
    {
        static Alignment Parse(string? text) => text switch { "center" => Alignment.Center, "end" or "right" or "bottom" => Alignment.End, _ => Alignment.Start };
        return TemplateYaml.Node(p, "align") switch
        {
            YamlScalarNode s => new TextAlign(Parse(s.Value), Alignment.Start),
            YamlMappingNode m => new TextAlign(Parse(TemplateYaml.Text(m, "horizontal")), Parse(TemplateYaml.Text(m, "vertical"))),
            _ => TextAlign.StartTop,
        };
    }

    private static MapRegion Region(YamlMappingNode? region) =>
        region is null ? MapRegion.Fit : new MapRegion(TemplateYaml.Bool(region, "auto") ?? true, TemplateYaml.Number(region, "padding") ?? 0.1, null);

    /// <summary>The scope for a text: with the media of the slot it names in <c>media_from</c>, or of the page's first photo.</summary>
    private static BindingScope MediaScope(Project project, BindingScope scope, ResolvedSlot slot, IReadOnlyDictionary<string, MediaItem?> media)
    {
        var item = slot.Slot.Text("media_from") is { } from ? media.GetValueOrDefault(from) : media.Values.FirstOrDefault(m => m is not null);
        return item is null ? scope : scope.With(Bindings.Media(project, item));
    }

    /// <summary>The same element id for the same slot of the same page, so a rebuild changes no id.</summary>
    private static Guid Derived(Guid page, string slot)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(page.ToString("D") + "/" + slot));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }
}
