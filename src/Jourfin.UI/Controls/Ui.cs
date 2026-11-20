using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Jourfin.UI;

/// <summary>
/// Small factory kit for code-built views, copied from Jourfold's and kept in step (without the trip-person avatars,
/// with the project avatar and the kind marks). Every color comes from a theme token so Light, Dark and
/// high contrast stay consistent; no view chooses raw colors.
/// </summary>
public static class Ui
{
    /// <summary>A thin bar filled to <paramref name="ratio"/> (0 to 1), such as a category's part of what was spent.</summary>
    public static Control ShareBar(double ratio, double height = 6)
    {
        ratio = double.IsFinite(ratio) ? Math.Clamp(ratio, 0, 1) : 0;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions(ratio.ToString(inv) + "*," + (1 - ratio).ToString(inv) + "*"), Height = height };
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2) }.Res(Border.BackgroundProperty, "Bg.Muted").Col(0, 2));
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2) }.Res(Border.BackgroundProperty, "Accent"));
        return bar;
    }

    public static T Res<T>(this T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }
    public static T Classed<T>(this T control, params string[] classes) where T : StyledElement
    {
        foreach (var c in classes) if (c.Length > 0) control.Classes.Add(c);
        return control;
    }
    public static T Named<T>(this T control, string name) where T : Control
    {
        AutomationProperties.SetName(control, name);
        if (control is not TextBlock) ToolTip.SetTip(control, name);
        return control;
    }
    public static T Margin<T>(this T control, double l, double t = double.NaN, double r = double.NaN, double b = double.NaN) where T : Control
    {
        control.Margin = double.IsNaN(t) ? new Thickness(l) : new Thickness(l, t, double.IsNaN(r) ? l : r, double.IsNaN(b) ? t : b);
        return control;
    }
    public static T Col<T>(this T control, int column, int span = 1) where T : Control { Grid.SetColumn(control, column); if (span > 1) Grid.SetColumnSpan(control, span); return control; }
    public static T Row<T>(this T control, int row, int span = 1) where T : Control { Grid.SetRow(control, row); if (span > 1) Grid.SetRowSpan(control, span); return control; }

    public static TextBlock Text(string? text, params string[] classes)
    {
        var block = new TextBlock { Text = text ?? "", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        return block.Classed(classes);
    }
    public static TextBlock Line(string? text, params string[] classes)
    {
        var block = new TextBlock { Text = text ?? "", TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(block, text);
        return block.Classed(classes);
    }
    public static UI.Icon Icon(string kind, double size = 16, string? brush = null)
    {
        var icon = new UI.Icon(kind, size) { VerticalAlignment = VerticalAlignment.Center };
        return brush is null ? icon : icon.Res(UI.Icon.ForegroundProperty, brush);
    }
    public static StackPanel V(double spacing, params Control?[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var c in children) if (c is not null) panel.Children.Add(c);
        return panel;
    }
    /// <summary>A row of buttons or chips that continues on the next line when it does not fit, for example in German.</summary>
    public static WrapPanel Flow(double spacing, params Control?[] children)
    {
        var panel = new WrapPanel { ItemSpacing = spacing, LineSpacing = spacing };
        foreach (var c in children) if (c is not null) panel.Children.Add(c);
        return panel;
    }
    public static StackPanel H(double spacing, params Control?[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) if (c is not null) { c.VerticalAlignment = c.VerticalAlignment == VerticalAlignment.Stretch ? VerticalAlignment.Center : c.VerticalAlignment; panel.Children.Add(c); }
        return panel;
    }
    /// <summary>A grid whose children are placed in consecutive columns.</summary>
    public static Grid Columns(string definitions, params Control?[] children)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(definitions) };
        var index = 0;
        foreach (var c in children) { if (c is not null) { if (Grid.GetColumn(c) == 0) Grid.SetColumn(c, index); grid.Children.Add(c); } index++; }
        return grid;
    }
    public static Border Card(Control child, double padding = 16, string cls = "card") => new Border { Child = child, Padding = new Thickness(padding) }.Classed(cls);
    public static Border Divider() => new Border().Classed("divider");

    public static Button Button(string text, string? icon = null, params string[] classes) => Labeled(new Button(), text, icon, classes);
    /// <summary>One option of a choice; <paramref name="selected"/> marks the chosen one for sight and screen readers.</summary>
    public static ChoiceButton Choice(string text, string? icon, bool selected, params string[] classes) => Labeled(new ChoiceButton { IsSelected = selected }, text, icon, classes);
    private static T Labeled<T>(T button, string text, string? icon, string[] classes) where T : Button
    {
        button.Content = icon is null ? text : H(7, Icon(icon, 15), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(button, text);
        return button.Classed(classes);
    }
    public static Button IconButton(string icon, string label, params string[] classes)
    {
        var button = new Button { Content = Icon(icon, 16) }.Classed("icon").Classed(classes);
        return button.Named(label);
    }

    public static Border Pill(string text, string? icon, string background, string foreground)
    {
        var content = H(5, icon is null ? null : Icon(icon, 12).Res(UI.Icon.ForegroundProperty, foreground), Text(text, "caption").Res(TextBlock.ForegroundProperty, foreground));
        if (content.Children.LastOrDefault() is TextBlock t) { t.FontWeight = FontWeight.SemiBold; t.FontSize = 11.5; t.TextWrapping = TextWrapping.NoWrap; }
        return new Border { Child = content, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left }.Classed("pill").Res(Border.BackgroundProperty, background);
    }

    /// <summary>A colored square with an icon, used for entity kinds.</summary>
    public static Border Tile(string icon, string kindKey, double size = 32)
    {
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 4),
            Child = Icon(icon, size * 0.5, "Kind." + kindKey + ".Fg").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center),
            VerticalAlignment = VerticalAlignment.Center
        }.Res(Border.BackgroundProperty, "Kind." + kindKey + ".Bg");
    }

    /// <summary>
    /// The first letters of the first and the last word that start with a capital or are the only words, such as
    /// "SJ" for "Spring in Japan" and "OE" for "Odds and ends 2026"; small words and numbers in between are skipped.
    /// </summary>
    public static string Initials(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).ToArray();
        if (words.Length == 0) return "?";
        var last = words.Skip(1).LastOrDefault(w => char.IsUpper(w[0])) ?? (words.Length > 1 ? words[^1] : null);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        return char.ToUpper(words[0][0], culture) + (last is null ? "" : char.ToUpper(last[0], culture).ToString());
    }

    // Soft colours that sit with Jourfold's palette; a project keeps its colour because it comes from its id.
    private static readonly string[] AvatarColors = ["#2E6F95", "#0F7B7A", "#7A5C9E", "#A0612F", "#3D7A4F", "#9C4565", "#56708A"];

    /// <summary>A project's square avatar: its initials on a soft colour derived from its id.</summary>
    /// <param name="title">The project's name.</param>
    /// <param name="id">The project's id.</param>
    /// <param name="size">The edge length.</param>
    public static Decoration ProjectAvatar(string title, Guid id, double size = 36)
    {
        var color = Color.Parse(AvatarColors[(int)(BitConverter.ToUInt32(id.ToByteArray(), 12) % (uint)AvatarColors.Length)]);
        var text = new TextBlock { Text = Initials(title), Foreground = Brushes.White, FontSize = Math.Max(10, size * 0.36), FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var avatar = new Decoration { Width = size, Height = size, CornerRadius = new CornerRadius(size / 4), Background = new SolidColorBrush(color), Child = text, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(avatar, title);
        return avatar;
    }

    /// <summary>The coloured mark of an output kind (BRAND.md, "Kind marks"); a navy page with the pin for kinds without one.</summary>
    /// <param name="host">A control in the window, to find the drawing.</param>
    /// <param name="kind">The kind, such as "photobook".</param>
    /// <param name="size">The edge length.</param>
    public static Image KindMark(Control host, string kind, double size = 20)
    {
        var key = "Brand.Kind." + (kind.Length > 0 ? char.ToUpperInvariant(kind[0]) + kind[1..] : kind);
        var source = host.TryFindResource(key, out var found) ? found as IImage : host.TryFindResource("Brand.Small", out var small) ? small as IImage : null;
        return new Image { Source = source, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>
    /// A dashed circle with a question mark where a person is missing, such as nobody entered as having paid. In the
    /// warning colour when something needs fixing, quiet when it is only not decided yet.
    /// </summary>
    public static Control Unknown(double size, bool warning)
    {
        var mark = Text("?", "caption").Also(t => { t.FontSize = Math.Max(9, size * 0.45); t.FontWeight = FontWeight.Bold; t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; });
        var ring = new Avalonia.Controls.Shapes.Ellipse { Width = size - 2, Height = size - 2, StrokeThickness = 1.5, StrokeDashArray = [2.5, 2] };
        if (warning) { ring.Res(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Warning"); mark.Res(TextBlock.ForegroundProperty, "Warning"); ring.Res(Avalonia.Controls.Shapes.Shape.FillProperty, "Warning.Soft"); }
        else { ring.Res(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Text.Subtle"); mark.Res(TextBlock.ForegroundProperty, "Text.Muted"); }
        return new Panel { Width = size, Height = size, Children = { ring.Also(r => { r.HorizontalAlignment = HorizontalAlignment.Center; r.VerticalAlignment = VerticalAlignment.Center; }), mark } }.Classed("unknown", warning ? "warning" : "open");
    }

    public static Control EmptyState(string icon, string title, string body, params Control[] actions)
    {
        var circle = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Child = Icon(icon, 28, "Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center), HorizontalAlignment = HorizontalAlignment.Center }.Res(Border.BackgroundProperty, "Accent.Soft");
        var panel = V(10, circle, Text(title, "h3").Also(t => t.TextAlignment = TextAlignment.Center), Text(body, "muted").Also(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 420; }));
        if (actions.Length > 0) panel.Children.Add(H(8, actions).Also(h => { h.HorizontalAlignment = HorizontalAlignment.Center; h.Margin = new Thickness(0, 8, 0, 0); }));
        panel.HorizontalAlignment = HorizontalAlignment.Center; panel.VerticalAlignment = VerticalAlignment.Center; panel.Margin = new Thickness(24, 48);
        return panel;
    }

    public static Control Section(string title, Control content, Control? action = null)
    {
        var header = Columns("*,Auto", Text(title.ToUpperInvariant(), "overline"), action);
        return V(8, header, content);
    }
    public static Control Field(string label, Control value) => V(5, Text(label, "label"), value);

    public static Control Scroll(Control content, double padding = 0) => new ScrollViewer { Content = padding > 0 ? new Border { Padding = new Thickness(padding), Child = content } : content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public static T? FindDescendant<T>(this Visual root, Func<T, bool> predicate) where T : Visual => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<T>().FirstOrDefault(predicate);
    public static T Also<T>(this T value, Action<T> configure) { configure(value); return value; }

    /// <summary>
    /// Removes <paramref name="control"/> from its current parent, so a dialog that rebuilds its layout can place the same
    /// editor (and the text in it) somewhere new. Avalonia controls can have only one parent.
    /// </summary>
    public static T Detach<T>(T control) where T : Control
    {
        switch (control.Parent)
        {
            case Panel panel: panel.Children.Remove(control); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl content: content.Content = null; break;
        }
        return control;
    }

    public static IBrush? Brush(StyledElement element, string key) => element.TryFindResource(key, element.ActualThemeVariant, out var value) ? value as IBrush : null;
}
