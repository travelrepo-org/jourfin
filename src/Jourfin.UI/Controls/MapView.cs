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

    private MapCamera FitCamera(int w, int h) => Content is { } c
        ? MapRenderer.Fit(c.Pad(0.1), w, h)
        : MapRenderer.Fit(new GeoBounds(-50, -170, 72, 190), w, h, 8);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (Scene() is { } scene) context.Custom(new DrawOperation(new Rect(Bounds.Size), scene));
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
    }

    /// <inheritdoc />
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        dragFrom = e.GetPosition(this);
        e.Pointer.Capture(this);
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
