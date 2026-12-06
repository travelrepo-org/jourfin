using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Rendering.Pages;
using SkiaSharp;

namespace Jourfin.RenderTests;

/// <summary>The three 360° views of an equirectangular test grid (T03): references, straight lines, resolution.</summary>
public sealed class SphericalRenderTests
{
    private static readonly SKColor Equator = new(0xD6, 0x28, 0x28);
    private static readonly SKColor Ahead = new(0x1E, 0x9E, 0x3C);
    private static readonly SKColor Right = new(0x24, 0x5C, 0xD6);
    private static readonly SKColor Behind = new(0xC0, 0x2C, 0xC0);

    /// <summary>
    /// The test grid: lines every 15°, the equator red, straight ahead (0°) green, 90° to the right blue, behind
    /// magenta, the sky a pale blue and the ground a pale green, so every view shows where it looks.
    /// </summary>
    private static SKImage Grid(int width = 1440)
    {
        var height = width / 2;
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var c = surface.Canvas;
        using (var sky = new SKPaint { Color = new SKColor(0xDC, 0xEA, 0xF5) }) c.DrawRect(0, 0, width, height / 2f, sky);
        using (var ground = new SKPaint { Color = new SKColor(0xE2, 0xEE, 0xD8) }) c.DrawRect(0, height / 2f, width, height / 2f, ground);
        float X(double lon) => (float)((lon / 360 + 0.5) * width);
        float Y(double lat) => (float)((0.5 - lat / 180) * height);
        using var line = new SKPaint { Color = new SKColor(0x6B, 0x78, 0x84), StrokeWidth = 1.5f, IsAntialias = true };
        for (var lon = -180; lon < 180; lon += 15) c.DrawLine(X(lon), 0, X(lon), height, line);
        for (var lat = -75; lat <= 75; lat += 15) c.DrawLine(0, Y(lat), width, Y(lat), line);
        void Meridian(double lon, SKColor color)
        {
            using var paint = new SKPaint { Color = color, StrokeWidth = 5, IsAntialias = true };
            c.DrawLine(X(lon), 0, X(lon), height, paint);
        }
        Meridian(0, Ahead);
        Meridian(90, Right);
        Meridian(-180, Behind);
        Meridian(180 - 0.01, Behind);
        using (var equator = new SKPaint { Color = Equator, StrokeWidth = 5, IsAntialias = true }) c.DrawLine(0, Y(0), width, Y(0), equator);
        return surface.Snapshot();
    }

    public static TheoryData<string, ViewMode, double, double, double, double, int, int> Views => new()
    {
        { "flat", ViewMode.Flat, 30, 10, 0, 90, 480, 320 },
        { "flat-rolled", ViewMode.Flat, -20, -15, 12, 60, 480, 320 },
        { "panorama", ViewMode.Panorama, 0, 0, 0, 90, 640, 160 },
        { "planet", ViewMode.Planet, 0, -90, 0, 270, 360, 360 },
        { "tunnel", ViewMode.Planet, 0, 90, 30, 270, 360, 360 },
    };

    [Theory]
    [MemberData(nameof(Views))]
    public void EachViewOfTheTestGridRendersAsItsReference(string name, ViewMode mode, double yaw, double pitch, double roll, double fov, int width, int height)
    {
        using var grid = Grid();
        using var view = Spherical.Project(grid, new SphericalView(mode, new ViewAngles(yaw, pitch, roll), fov, []), width, height);
        using var bitmap = SKBitmap.FromImage(view);
        RenderSupport.Matches(bitmap, $"spherical/{name}");
    }

    private static bool Near(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue) < 90;

    [Fact]
    public void StraightLinesOfTheGridStayStraightInTheFlatView()
    {
        using var grid = Grid(2880);
        // Looking straight ahead and up a little: the meridian ahead is a great circle through the view's centre, so it
        // runs straight down the middle; looking level and to the side, the equator runs straight across the middle.
        using (var up = SKBitmap.FromImage(Spherical.Project(grid, new SphericalView(ViewMode.Flat, new ViewAngles(0, 20, 0), 90, []), 400, 300)))
        {
            for (var y = 10; y < 290; y += 10)
            {
                var xs = Enumerable.Range(0, 400).Where(x => Near(up.GetPixel(x, y), Ahead)).ToList();
                Assert.True(xs.Count > 0 && Math.Abs(xs.Average() - 199.5) <= 1.5, $"row {y}: the meridian ahead is at {(xs.Count > 0 ? xs.Average() : -1):0.0}");
            }
        }
        using (var side = SKBitmap.FromImage(Spherical.Project(grid, new SphericalView(ViewMode.Flat, new ViewAngles(45, 0, 0), 100, []), 400, 300)))
        {
            for (var x = 10; x < 390; x += 10)
            {
                var ys = Enumerable.Range(0, 300).Where(y => Near(side.GetPixel(x, y), Equator)).ToList();
                Assert.True(ys.Count > 0 && Math.Abs(ys.Average() - 149.5) <= 1.5, $"column {x}: the equator is at {(ys.Count > 0 ? ys.Average() : -1):0.0}");
            }
            // Turned 45° to the right, the 90° meridian is right of the middle and the one ahead left of it.
            var right = Enumerable.Range(0, 400).Where(x => Near(side.GetPixel(x, 60), Right)).Average();
            var ahead = Enumerable.Range(0, 400).Where(x => Near(side.GetPixel(x, 60), Ahead)).Average();
            Assert.True(right > 200 && ahead < 200, $"right {right:0}, ahead {ahead:0}");
        }
    }

    [Fact]
    public void ANarrowFlatViewInAWideFrameHasTooFewPixelsForPrint()
    {
        // A 5760-pixel 360° photo: 30° of it across 200 mm is 480 pixels, about 61 dpi; the panorama strip has all 5760.
        var narrow = new SphericalView(ViewMode.Flat, default, 30, []);
        var dpi = Spherical.SourcePixelsAcross(5760, narrow, 1.5) / (200 / 25.4);
        Assert.InRange(dpi, 60, 62);
        Assert.True(Spherical.SourcePixelsAcross(5760, SphericalViews.Default(ViewMode.Panorama), 4) / (200 / 25.4) > 200);
        // What is sampled grows with a narrower view, so the output is not starved.
        Assert.True(Spherical.SourceWidthFor(narrow, 1000, 1.5) >= 12000);
    }
}
