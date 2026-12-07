using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Core.Commands;

/// <summary>
/// Puts an element in place of the one with its id on the same page: what moving, resizing, turning, cropping or
/// editing a text on the canvas makes of it (T06). Its kind cannot change.
/// </summary>
/// <param name="Element">The element as it is to be.</param>
public sealed record ReplaceElement(Element Element) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ReplaceElement";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.PageOf(Element.Id) is not { } page) return Invalid(DiagnosticCodes.NotFound, Element.Id.Value);
        var old = page.Elements.First(e => e.Id == Element.Id);
        if (old.GetType() != Element.GetType()) return Invalid(DiagnosticCodes.OutOfRange, Element.Id.Value);
        if (Element.Frame.Width <= 0 || Element.Frame.Height <= 0) return Invalid(DiagnosticCodes.OutOfRange, Element.Id.Value);
        if (Element is MediaElement { Media: { } media } && !Positions.Has(document.Library, media.Value)) return Invalid(DiagnosticCodes.NotFound, media.Value);
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var page = document.PageOf(Element.Id)!;
        var old = page.Elements.First(e => e.Id == Element.Id);
        var changed = document.WithElements(page.Id, elements => elements.Replace(e => e.Id == Element.Id, _ => Element)).MarkEdited(page.Id);
        return Done(changed, page.Template is null || page.Edited ? new ReplaceElement(old) : new ReplacePage(page), Element.Id.Value);
    }
}

/// <summary>
/// Chooses the frame a photo or video element shows from its video or motion clip (VIDEO_AND_360.md §2); null goes back
/// to the default (a third into a video, the photo itself for a motion photo).
/// </summary>
/// <param name="Element">The element.</param>
/// <param name="Still">The time in the clip, or null.</param>
public sealed record SetStill(Id<Element> Element, Duration? Still) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetStill";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.PageOf(Element)?.Elements.First(e => e.Id == Element) is not MediaElement element) return Invalid(DiagnosticCodes.NotFound, Element.Value);
        if (Still is not { } at) return Valid;
        var item = element.Media is { } m ? document.Library.FirstOrDefault(x => x.Id == m) : null;
        var length = item?.Motion?.Duration ?? item?.Duration;
        return at < Duration.Zero || length is { } l && at > l ? Invalid(DiagnosticCodes.OutOfRange, Element.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var page = document.PageOf(Element)!;
        var old = (MediaElement)page.Elements.First(e => e.Id == Element);
        Element changed = old switch
        {
            PhotoElement p => p with { Still = Still },
            VideoElement v => v with { Still = Still },
            _ => old,
        };
        return Done(document.WithElements(page.Id, elements => elements.Replace(e => e.Id == Element, _ => changed)), new SetStill(Element, old.Still), Element.Value);
    }
}

/// <summary>
/// Sets how a 360° photo or video looks in its element (VIDEO_AND_360.md §3): flat view, panorama strip or little
/// planet with its angles and field of view; null goes back to the item's initial view.
/// </summary>
/// <param name="Element">The element.</param>
/// <param name="View">The view, or null.</param>
public sealed record SetView(Id<Element> Element, SphericalView? View) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetView";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.PageOf(Element)?.Elements.First(e => e.Id == Element) is not MediaElement) return Invalid(DiagnosticCodes.NotFound, Element.Value);
        if (View is not { } v) return Valid;
        var (min, max) = SphericalViews.FieldOfViewRange(v.Mode);
        return v.FieldOfView < min || v.FieldOfView > max || Math.Abs(v.Angles.Pitch) > 90 ? Invalid(DiagnosticCodes.OutOfRange, Element.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var page = document.PageOf(Element)!;
        var old = (MediaElement)page.Elements.First(e => e.Id == Element);
        Element changed = old switch
        {
            PhotoElement p => p with { View = View },
            VideoElement v => v with { View = View },
            _ => old,
        };
        return Done(document.WithElements(page.Id, elements => elements.Replace(e => e.Id == Element, _ => changed)), new SetView(Element, old.View), Element.Value);
    }
}

/// <summary>Sets where a 360° item looks when it is placed (the library item's initial view); null looks ahead.</summary>
/// <param name="Media">The item.</param>
/// <param name="View">The direction, or null.</param>
public sealed record SetInitialView(Id<MediaItem> Media, ViewAngles? View) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetInitialView";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Library, Media.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Media.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var item = document.Library.First(m => m.Id == Media);
        return Done(document with { Library = document.Library.Replace(m => m.Id == Media, m => m with { InitialView = View }) }, new SetInitialView(Media, item.InitialView), Media.Value);
    }
}

/// <summary>The limits and defaults of 360° views.</summary>
public static class SphericalViews
{
    /// <summary>
    /// The field of view a mode allows: flat 20° to 120° across; the panorama strip's band 20° to 180° high; the little
    /// planet 120° to 340°, the angle from straight down to the frame's edge doubled (180° puts the horizon at the edge).
    /// </summary>
    /// <param name="mode">The mode.</param>
    public static (double Min, double Max) FieldOfViewRange(ViewMode mode) => mode switch
    {
        ViewMode.Flat => (20, 120),
        ViewMode.Panorama => (20, 180),
        _ => (120, 340),
    };

    /// <summary>The view an element of a 360° item shows: its own, else a flat view in the item's initial direction.</summary>
    /// <param name="element">The element.</param>
    /// <param name="item">The item.</param>
    public static SphericalView For(MediaElement element, MediaItem item) =>
        element.View ?? new SphericalView(ViewMode.Flat, item.InitialView ?? default, 75, []);

    /// <summary>A mode's default view, for switching modes.</summary>
    /// <param name="mode">The mode.</param>
    /// <param name="angles">Where it looks.</param>
    public static SphericalView Default(ViewMode mode, ViewAngles angles = default) => mode switch
    {
        ViewMode.Flat => new SphericalView(mode, angles, 75, []),
        ViewMode.Panorama => new SphericalView(mode, angles with { Pitch = 0, Roll = 0 }, 90, []),
        _ => new SphericalView(mode, angles with { Pitch = -90 }, 270, []),
    };
}

/// <summary>
/// Puts elements of one page into a group, so they are selected and moved together, or takes them out of their group
/// with a null group (gap round after T09).
/// </summary>
/// <param name="Elements">The elements, all on one page; at least two to group.</param>
/// <param name="Group">The group, or null to ungroup.</param>
public sealed record SetElementGroup(ValueList<Id<Element>> Elements, Guid? Group) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => Group is null ? "Command.Ungroup" : "Command.Group";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (Elements.Count == 0 || document.PageOf(Elements[0]) is not { } page) return Invalid(DiagnosticCodes.NotFound, Elements.FirstOrDefault().Value);
        if (Elements.Any(e => !page.Elements.Any(x => x.Id == e))) return Invalid(DiagnosticCodes.OutOfRange, page.Id.Value);
        return Group is not null && Elements.Distinct().Count() < 2 ? Invalid(DiagnosticCodes.OutOfRange, page.Id.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var page = document.PageOf(Elements[0])!;
        var changed = document.WithElements(page.Id, elements => elements.Select(e => Elements.Contains(e.Id) ? e with { Group = Group } : e).ToValueList()).MarkEdited(page.Id);
        return Done(changed, new ReplacePage(page), [.. Elements.Select(e => e.Value)]);
    }
}
