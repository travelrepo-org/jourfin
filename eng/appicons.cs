#!/usr/bin/env dotnet
// Renders every application icon from the canonical brand SVGs, so mark.svg stays the only source:
//
//   dotnet run eng/appicons.cs -- assets/branding
//
// writes icon-16/32/64/128/256/512.png (the mark on a transparent square; 16 px from small.svg, the 16 px pass),
// jourfin.ico (16, 24, 32, 48, 64, 128 and 256 px, PNG-compressed, the small mark up to 24 px) and jourfin.icns
// (the mark on a white rounded square with a soft shadow, sized like other macOS icons, as Jourfold's
// eng/macos-icon.cs draws jourfold.icns). The outputs are checked in; CI runs this and fails on a diff.
//
//   dotnet run eng/appicons.cs -- assets/branding --check
//
// renders without writing and compares every image (also those inside .ico and .icns) with the checked-in files
// pixel by pixel: at most 1 % of the pixels may differ, by at most 24 per channel. Skia rasterises edge pixels
// differently on each system (on macOS by up to a full step of alpha), so CI regenerates and compares bytes on
// Linux only, where the files are made; --check is for a quick look on the same system.
// The SVGs must hold only <path> elements without transforms (eng/brand.py has the same rule).
#:property RestorePackagesWithLockFile=false
#:property PublishAot=false
#:package SkiaSharp@3.119.4
#:package SkiaSharp.NativeAssets.Linux@3.119.4
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SkiaSharp;

var folder = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "assets/branding";
var check = args.Contains("--check");
var problems = new List<string>();
void Output(string name, byte[] data, Func<byte[], IEnumerable<byte[]>> images)
{
    var file = Path.Combine(folder, name);
    if (!check)
    {
        File.WriteAllBytes(file, data);
        return;
    }
    var expected = images(File.ReadAllBytes(file)).ToList();
    var actual = images(data).ToList();
    if (expected.Count != actual.Count) problems.Add($"{name}: {actual.Count} images, {expected.Count} checked in");
    foreach (var (a, b) in actual.Zip(expected)) if (Differs(a, b) is { } why) problems.Add($"{name}: {why}");
}
IEnumerable<byte[]> Single(byte[] png) => [png];
var mark = Load(Path.Combine(folder, "mark.svg"));
var small = Load(Path.Combine(folder, "small.svg"));

foreach (var size in new[] { 16, 32, 64, 128, 256, 512 })
{
    Output($"icon-{size}.png", Png(size, canvas => Draw(canvas, size <= 24 ? small : mark, 0, 0, size)), Single);
}

// .ico: a header, one directory entry per size, then the PNG data.
var icoSizes = new[] { 16, 24, 32, 48, 64, 128, 256 };
var icoImages = icoSizes.Select(s => Png(s, canvas => Draw(canvas, s <= 24 ? small : mark, 0, 0, s))).ToArray();
using (var ico = new MemoryStream())
using (var w = new BinaryWriter(ico))
{
    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)icoSizes.Length);
    var offset = 6 + 16 * icoSizes.Length;
    for (var i = 0; i < icoSizes.Length; i++)
    {
        w.Write((byte)(icoSizes[i] % 256)); w.Write((byte)(icoSizes[i] % 256)); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)1); w.Write((ushort)32); w.Write(icoImages[i].Length); w.Write(offset);
        offset += icoImages[i].Length;
    }
    foreach (var image in icoImages) w.Write(image);
    w.Flush();
    Output("jourfin.ico", ico.ToArray(), IcoImages);
}

// .icns: PNG images at the sizes macOS asks for, the mark on a white rounded body with a shadow (824 px of 1024).
byte[] MacIcon(int size) => Png(size, canvas =>
{
    canvas.Scale(size / 1024f);
    var body = new SKRect(100, 100, 924, 924);
    using (var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 70), IsAntialias = true, ImageFilter = SKImageFilter.CreateBlur(14, 14) })
        canvas.DrawRoundRect(new SKRect(body.Left, body.Top + 12, body.Right, body.Bottom + 12), 185, 185, shadow);
    using (var white = new SKPaint { Color = SKColors.White, IsAntialias = true }) canvas.DrawRoundRect(body, 185, 185, white);
    Draw(canvas, size <= 32 ? small : mark, 512 - 280, 512 - 280, 560);
});
var entries = new (string Type, int Size)[] { ("icp4", 16), ("icp5", 32), ("ic11", 32), ("icp6", 64), ("ic12", 64), ("ic07", 128), ("ic08", 256), ("ic13", 256), ("ic09", 512), ("ic14", 512), ("ic10", 1024) };
var chunks = entries.Select(e => (e.Type, Data: MacIcon(e.Size))).ToArray();
using (var icns = new MemoryStream())
{
    void Head(string type, int length)
    {
        icns.Write(System.Text.Encoding.ASCII.GetBytes(type));
        icns.Write([(byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length]);
    }
    Head("icns", 8 + chunks.Sum(c => 8 + c.Data.Length));
    foreach (var (type, data) in chunks)
    {
        Head(type, 8 + data.Length);
        icns.Write(data);
    }
    Output("jourfin.icns", icns.ToArray(), IcnsImages);
}
if (problems.Count > 0)
{
    foreach (var problem in problems) Console.Error.WriteLine(problem);
    Console.Error.WriteLine("The app icons do not match their sources. Run: dotnet run eng/appicons.cs -- assets/branding");
    return 1;
}
Console.WriteLine(check ? $"{folder}: the app icons match their sources" : $"{folder}: icon-*.png, jourfin.ico, jourfin.icns");
return 0;

static IEnumerable<byte[]> IcoImages(byte[] ico)
{
    var count = BitConverter.ToUInt16(ico, 4);
    for (var i = 0; i < count; i++)
    {
        var size = BitConverter.ToInt32(ico, 6 + 16 * i + 8);
        var offset = BitConverter.ToInt32(ico, 6 + 16 * i + 12);
        yield return ico[offset..(offset + size)];
    }
}

static IEnumerable<byte[]> IcnsImages(byte[] icns)
{
    static int Length(byte[] b, int at) => b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3];
    for (var at = 8; at < icns.Length; at += Length(icns, at + 4)) yield return icns[(at + 8)..(at + Length(icns, at + 4))];
}

static string? Differs(byte[] actual, byte[] expected)
{
    using var a = SKBitmap.Decode(actual);
    using var b = SKBitmap.Decode(expected);
    if (a.Width != b.Width || a.Height != b.Height) return $"{a.Width} px drawn, {b.Width} px checked in";
    var off = 0;
    for (var y = 0; y < a.Height; y++)
    for (var x = 0; x < a.Width; x++)
    {
        SKColor p = a.GetPixel(x, y), q = b.GetPixel(x, y);
        var d = Math.Max(Math.Max(Math.Abs(p.Red - q.Red), Math.Abs(p.Green - q.Green)), Math.Max(Math.Abs(p.Blue - q.Blue), Math.Abs(p.Alpha - q.Alpha)));
        if (d > 24) return $"{a.Width} px: pixel {x},{y} differs by {d}";
        if (d > 0) off++;
    }
    return off > a.Width * a.Height / 100 ? $"{a.Width} px: {off} pixels differ" : null;
}

static (float Box, (SKPath Path, SKColor Color)[] Shapes) Load(string file)
{
    var doc = XDocument.Load(file);
    XNamespace ns = "http://www.w3.org/2000/svg";
    var box = float.Parse(doc.Root!.Attribute("viewBox")!.Value.Split(' ')[2], CultureInfo.InvariantCulture);
    var shapes = doc.Root.Descendants(ns + "path").Select(p =>
    {
        if (p.Attribute("transform") is not null) throw new InvalidDataException($"{file}: transforms are not allowed.");
        var path = SKPath.ParseSvgPathData(p.Attribute("d")!.Value);
        path.FillType = p.Attribute("fill-rule")?.Value == "evenodd" ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
        var hex = (p.Attribute("fill")?.Value ?? "#000").TrimStart('#');
        if (hex.Length == 3) hex = Regex.Replace(hex, "(.)", "$1$1");
        return (path, SKColor.Parse(hex));
    }).ToArray();
    return (box, shapes);
}

static void Draw(SKCanvas canvas, (float Box, (SKPath Path, SKColor Color)[] Shapes) svg, float x, float y, float size)
{
    canvas.Save();
    canvas.Translate(x, y);
    canvas.Scale(size / svg.Box);
    foreach (var (path, color) in svg.Shapes)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawPath(path, paint);
    }
    canvas.Restore();
}

static byte[] Png(int size, Action<SKCanvas> draw)
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
    surface.Canvas.Clear(SKColors.Transparent);
    draw(surface.Canvas);
    using var image = surface.Snapshot();
    using var png = image.Encode(SKEncodedImageFormat.Png, 100);
    return png.ToArray();
}
