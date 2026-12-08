using Jourfin.Core.Model;
using SkiaSharp;

namespace Jourfin.Rendering.Pages;

/// <summary>
/// The three views of an equirectangular 360° picture (VIDEO_AND_360.md §3) as one SkSL shader that runs on the CPU
/// raster backend, so the canvas, the PDF and video frames get the same pixels: a flat view (yaw, pitch, roll and a
/// horizontal field of view), the panorama strip (the whole circle across, starting at the yaw heading, a band of the
/// field of view high around the pitch) and the little planet (stereographic, looking down, or up for a tunnel with a
/// positive pitch; the field of view is the angle from straight down to the frame's edge, doubled; roll turns it).
/// The picture is resampled at the target resolution and then drawn like any picture.
/// </summary>
public static class Spherical
{
    private const string Source = """
        uniform shader image;
        uniform float2 imageSize;
        uniform float2 outSize;
        uniform float mode;
        uniform float3x3 turn;
        uniform float4 view;

        const float PI = 3.14159265358979;

        half4 main(float2 p) {
            float lon;
            float lat;
            if (mode < 0.5) {
                // Flat: a pinhole camera, x to the right, y up, z ahead, turned by yaw, pitch and roll.
                float focal = 0.5 * outSize.x / tan(view.w * 0.5);
                float3 d = normalize(turn * float3(p.x - 0.5 * outSize.x, 0.5 * outSize.y - p.y, focal));
                lon = atan(d.x, d.z);
                lat = asin(clamp(d.y, -1.0, 1.0));
            } else if (mode < 1.5) {
                // Panorama strip: the whole circle across from the heading, the band around the horizon height.
                lon = view.x - PI + p.x / outSize.x * 2.0 * PI;
                lat = view.y + (0.5 - p.y / outSize.y) * view.w;
            } else {
                // Little planet: the stereographic projection of the sphere seen from above (or below for a tunnel).
                float2 c = (p - 0.5 * outSize) / (0.5 * min(outSize.x, outSize.y));
                float r = length(c) * 2.0 * tan(view.w * 0.25);
                float down = 2.0 * atan(r * 0.5);
                lat = view.y > 0.0 ? 0.5 * PI - down : down - 0.5 * PI;
                lon = atan(c.x, view.y > 0.0 ? -c.y : c.y) + view.z + view.x;
            }
            float u = fract(lon / (2.0 * PI) + 0.5) * imageSize.x;
            float v = clamp((0.5 - lat / PI) * imageSize.y, 0.5, imageSize.y - 0.5);
            return image.eval(float2(u, v));
        }
        """;

    private static readonly Lazy<SKRuntimeEffect> Effect = new(() =>
        SKRuntimeEffect.CreateShader(Source, out var error) ?? throw new InvalidOperationException("The 360° shader does not compile: " + error));

    /// <summary>A view of an equirectangular picture at a size in pixels.</summary>
    /// <param name="equirectangular">The picture, 2 : 1, longitude across.</param>
    /// <param name="view">The view.</param>
    /// <param name="width">The output's width in pixels.</param>
    /// <param name="height">The output's height in pixels.</param>
    public static SKImage Project(SKImage equirectangular, SphericalView view, int width, int height)
    {
        var info = new SKImageInfo(Math.Max(1, width), Math.Max(1, height), SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var image = equirectangular.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var uniforms = new SKRuntimeEffectUniforms(Effect.Value)
        {
            ["imageSize"] = new[] { (float)equirectangular.Width, equirectangular.Height },
            ["outSize"] = new[] { (float)info.Width, info.Height },
            ["mode"] = view.Mode switch { ViewMode.Flat => 0f, ViewMode.Panorama => 1f, _ => 2f },
            ["turn"] = Turn(view.Angles),
            ["view"] = new[] { Radians(view.Angles.Yaw), Radians(view.Angles.Pitch), Radians(view.Angles.Roll), Radians(view.FieldOfView) },
        };
        var children = new SKRuntimeEffectChildren(Effect.Value) { ["image"] = image };
        using var shader = Effect.Value.ToShader(uniforms, children);
        using var paint = new SKPaint { Shader = shader };
        surface.Canvas.DrawRect(SKRect.Create(info.Width, info.Height), paint);
        return surface.Snapshot();
    }

    /// <summary>
    /// The source pixels a view spreads across its frame's width, for the print check (OUTPUTS.md §2): a narrow flat view
    /// of a 5760-pixel picture in a wide frame has few.
    /// </summary>
    /// <param name="sourceWidth">The equirectangular picture's width.</param>
    /// <param name="view">The view.</param>
    /// <param name="frameAspect">The frame's width over its height.</param>
    public static double SourcePixelsAcross(int sourceWidth, SphericalView view, double frameAspect) => view.Mode switch
    {
        ViewMode.Flat => sourceWidth * view.FieldOfView / 360,
        ViewMode.Panorama => sourceWidth,
        // The horizon's circle carries the whole width; it sits at 2 ÷ (2 tan(fov/4)) of the half frame.
        _ => sourceWidth / Math.PI * (2 / (2 * Math.Tan(view.FieldOfView * Math.PI / 720))) * Math.Max(1, frameAspect),
    };

    /// <summary>The source pixels needed to sample a view at an output width without losing detail.</summary>
    /// <param name="view">The view.</param>
    /// <param name="outputWidth">The output's width in pixels.</param>
    /// <param name="frameAspect">The frame's width over its height.</param>
    public static int SourceWidthFor(SphericalView view, int outputWidth, double frameAspect)
    {
        var needed = view.Mode switch
        {
            ViewMode.Flat => outputWidth * 360 / view.FieldOfView,
            ViewMode.Panorama => outputWidth,
            _ => outputWidth * Math.PI * Math.Tan(view.FieldOfView * Math.PI / 720) / Math.Max(1, frameAspect),
        };
        return (int)Math.Ceiling(needed);
    }

    private static float Radians(double degrees) => (float)(degrees * Math.PI / 180);

    /// <summary>Yaw turns right about the up axis, pitch up about the side axis, roll clockwise about the view axis; column-major for SkSL.</summary>
    private static float[] Turn(ViewAngles a)
    {
        var (y, p, r) = (a.Yaw * Math.PI / 180, a.Pitch * Math.PI / 180, a.Roll * Math.PI / 180);
        double[,] yaw = { { Math.Cos(y), 0, Math.Sin(y) }, { 0, 1, 0 }, { -Math.Sin(y), 0, Math.Cos(y) } };
        double[,] pitch = { { 1, 0, 0 }, { 0, Math.Cos(p), Math.Sin(p) }, { 0, -Math.Sin(p), Math.Cos(p) } };
        double[,] roll = { { Math.Cos(r), Math.Sin(r), 0 }, { -Math.Sin(r), Math.Cos(r), 0 }, { 0, 0, 1 } };
        var m = Multiply(Multiply(yaw, pitch), roll);
        return [(float)m[0, 0], (float)m[1, 0], (float)m[2, 0], (float)m[0, 1], (float)m[1, 1], (float)m[2, 1], (float)m[0, 2], (float)m[1, 2], (float)m[2, 2]];
    }

    private static double[,] Multiply(double[,] a, double[,] b)
    {
        var m = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var k = 0; k < 3; k++) m[i, j] += a[i, k] * b[k, j];
            }
        }
        return m;
    }
}
