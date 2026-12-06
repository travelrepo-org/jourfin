using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Jourfin.Geo;
using Jourfin.Rendering.Maps;
using Jourfin.Templates;
using SkiaSharp;

namespace Jourfin.UI;

/// <summary>
/// A map the person can move: drag or arrow keys to pan, wheel, pinch or +/− to zoom, Home or 0 to fit what it
/// shows (docs/tasks/0.2/T01). Drawn by <see cref="MapRenderer"/>, the same renderer as every other map, in the
/// app's light or dark theme. Owners set the lines, markers and an accessible summary.
/// </summary>
public sealed class MapView : Control
{
    /// <summary>How far one arrow key moves, as a share of the view.</summary>
    public const double KeyStep = 1.0 / 6;

    private Point? dragFrom;
    private MapCamera camera = new(new GeoPoint(20, 10), 1);
    private bool cameraSet;

    /// <summary>A focusable map.</summary>
    public MapView()
    {
        Focusable = true;
        ClipToBounds = true;
        GestureRecognizers.Add(new PinchGestureRecognizer());
        AddHandler(InputElement.PinchEvent, (_, e) =>
        {
            if (Scene() is { } scene) Camera = MapRenderer.ZoomAt(scene, Math.Log2(e.Scale) * 0.25, new SKPoint((float)e.ScaleOrigin.X * scene.Width, (float)e.ScaleOrigin.Y * scene.Height));
        });
    }

    /// <summary>Raised when the camera moved.</summary>
    public event EventHandler? CameraChanged;

    /// <summary>Where the map looks. Until set, the map fits <see cref="Content"/>, or shows the world.</summary>
    public MapCamera Camera
    {
        get => camera;
        set
        {
            camera = value;
            cameraSet = true;
            CameraChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    /// <summary>What "fit" shows: the bounds of the content, or null for the whole world.</summary>
    public GeoBounds? Content
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    }

    /// <summary>The style id, such as <c>jourfin.maps.outline</c>.</summary>
    public string StyleId
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = "jourfin.maps.outline";

    /// <summary>Lines above the map.</summary>
    public IReadOnlyList<MapLine> Lines
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = [];

    /// <summary>Markers above the lines.</summary>
    public IReadOnlyList<MapMarker> Markers
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = [];

    /// <summary>The language of labels.</summary>
    public string Language { get; set; } = "en";

    /// <summary>
    /// Tiles for an online style, such as the editors' background; null keeps the map offline. The view draws again when
    /// a tile arrives.
    /// </summary>
    public IMapTileSource? Tiles
    {
        get => tiles;
        set
        {
            if (tiles is INotifyTiles old) old.Arrived -= OnTileArrived;
            tiles = value;
            if (tiles is INotifyTiles now) now.Arrived += OnTileArrived;
            InvalidateVisual();
        }
    }

    private IMapTileSource? tiles;

    private void OnTileArrived(object? sender, EventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(InvalidateVisual);

    /// <summary>The scene for the current size, or null before the first layout.</summary>
    public MapScene? Scene()
    {
        var (w, h) = ((int)Math.Round(Bounds.Width), (int)Math.Round(Bounds.Height));
        if (w <= 0 || h <= 0) return null;
        if (!cameraSet) camera = FitCamera(w, h);
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var style = BuiltInTemplates.MapStyle(StyleId) ?? BuiltInTemplates.MapStyle("jourfin.maps.outline")!;
        var theme = BuiltInTemplates.Theme(dark ? "jourfin.themes.calm-night" : "jourfin.themes.calm")!;
        return new MapScene(camera, w, h, style, theme) { Lines = Lines, Markers = Markers, Language = Language, Tiles = style.Tiles is null ? null : Tiles };
    }

    /// <summary>Shows everything in <see cref="Content"/>, or the world.</summary>
    public void Fit()
    {
        var (w, h) = ((int)Math.Round(Bounds.Width), (int)Math.Round(Bounds.Height));
        if (w > 0 && h > 0) Camera = FitCamera(w, h);
    }

    /// <summary>The margin in pixels that fitting keeps around the content; small for thumbnails.</summary>
    public double FitPadding { get; set; } = 24;

    /// <summary>The least margin in degrees that fitting adds around the content, so one point is not shown at street level.</summary>
    public double FitMinimumDegrees { get; set; } = 0.005;

    private MapCamera FitCamera(int w, int h) => Content is { } c
        ? MapRenderer.Fit(c.Pad(0.1, FitMinimumDegrees), w, h, FitPadding)
        : MapRenderer.Fit(new GeoBounds(-50, -170, 72, 190), w, h, 8);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (Scene() is { } scene) context.Custom(new DrawOperation(new Rect(Bounds.Size), scene));
        if (Crosshair)
        {
            var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
            var pen = new Pen(Brushes.Black, 1.2);
            context.DrawLine(pen, c - new Point(10, 0), c + new Point(10, 0));
            context.DrawLine(pen, c - new Point(0, 10), c + new Point(0, 10));
            context.DrawEllipse(null, new Pen(Brushes.White, 1), c, 4, 4);
        }
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Scene() is not { } scene) return;
        MapCamera? moved = e.Key switch
        {
            Key.Left => MapRenderer.Pan(scene, -scene.Width * KeyStep, 0),
            Key.Right => MapRenderer.Pan(scene, scene.Width * KeyStep, 0),
            Key.Up => MapRenderer.Pan(scene, 0, -scene.Height * KeyStep),
            Key.Down => MapRenderer.Pan(scene, 0, scene.Height * KeyStep),
            Key.Add or Key.OemPlus => MapRenderer.ZoomAt(scene, 1),
            Key.Subtract or Key.OemMinus => MapRenderer.ZoomAt(scene, -1),
            Key.Home or Key.D0 or Key.NumPad0 => FitCamera(scene.Width, scene.Height),
            _ => null,
        };
        if (moved is { } c)
        {
            Camera = c;
            e.Handled = true;
        }
        else if (e.Key == Key.Space && Crosshair)
        {
            // Without a mouse: move the map under the crosshair with the arrow keys, Space clicks the centre.
            Click(new Point(scene.Width / 2.0, scene.Height / 2.0), e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            e.Handled = true;
        }
    }

    /// <summary>Shows a crosshair in the middle, where Space clicks: for tools that place points with the keyboard.</summary>
    public bool Crosshair
    {
        get => crosshair;
        set
        {
            crosshair = value;
            InvalidateVisual();
        }
    }

    private bool crosshair;

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        dragFrom = e.GetPosition(this);
        pressedAt = dragFrom;
        e.Pointer.Capture(this);
    }

    /// <summary>
    /// Raised for a click that did not move the map: where on the globe, how many metres a pixel covers there, and
    /// whether Alt was held (which turns snapping off while drawing).
    /// </summary>
    public event EventHandler<MapClick>? Clicked;

    private Point? pressedAt;

    /// <summary>Where on the globe a pixel of the view lies, or null before the first layout.</summary>
    /// <param name="pixel">The pixel.</param>
    public GeoPoint? GeoAt(Point pixel) =>
        Scene() is { } scene ? MapRenderer.FromScreen(scene, new SkiaSharp.SKPoint((float)pixel.X, (float)pixel.Y)) : null;

    /// <summary>The point under the crosshair, in the middle of the view.</summary>
    public GeoPoint? Centre => GeoAt(new Point(Bounds.Width / 2, Bounds.Height / 2));

    /// <summary>Clicks the map at a pixel, as a pointer or a keyboard action on the centre does.</summary>
    /// <param name="pixel">Where in the view.</param>
    /// <param name="alt">Whether Alt is held.</param>
    public void Click(Point pixel, bool alt = false)
    {
        if (Scene() is not { } scene) return;
        var at = MapRenderer.FromScreen(scene, new SkiaSharp.SKPoint((float)pixel.X, (float)pixel.Y));
        Clicked?.Invoke(this, new MapClick(at, 156_543.034 * Math.Cos(at.Latitude * Math.PI / 180) / Math.Pow(2, scene.Camera.Zoom), alt));
    }

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (dragFrom is not { } from || Scene() is not { } scene) return;
        var at = e.GetPosition(this);
        Camera = MapRenderer.Pan(scene, from.X - at.X, from.Y - at.Y);
        dragFrom = at;
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var at = e.GetPosition(this);
        if (pressedAt is { } start && Math.Abs(start.X - at.X) + Math.Abs(start.Y - at.Y) < 4) Click(at, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
        pressedAt = null;
        dragFrom = null;
        e.Pointer.Capture(null);
    }

    /// <inheritdoc />
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Scene() is not { } scene) return;
        var at = e.GetPosition(this);
        Camera = MapRenderer.ZoomAt(scene, Math.Clamp(e.Delta.Y, -3, 3) * 0.5, new SKPoint((float)at.X, (float)at.Y));
        e.Handled = true;
    }

    private sealed class DrawOperation(Rect bounds, MapScene scene) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;

        public void Dispose()
        {
        }

        public bool Equals(ICustomDrawOperation? other) => false;

        public bool HitTest(Point p) => bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            MapRenderer.Draw(lease.SkCanvas, scene);
        }
    }
}

/// <summary>A click on a map.</summary>
/// <param name="At">Where on the globe.</param>
/// <param name="MetresPerPixel">How many metres a pixel covers there.</param>
/// <param name="Alt">Whether Alt was held.</param>
public sealed record MapClick(GeoPoint At, double MetresPerPixel, bool Alt);
