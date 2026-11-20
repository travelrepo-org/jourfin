using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using NodaTime;
using NodaTime.Text;
using SkiaSharp;

namespace Jourfin.Media;

/// <summary>Where an ffmpeg came from, as Settings → Advanced shows it.</summary>
public enum FfmpegOrigin
{
    /// <summary>The path chosen in Settings.</summary>
    Setting,

    /// <summary>The <c>JOURFIN_FFMPEG</c> environment variable.</summary>
    Environment,

    /// <summary>The copy in Jourfin's package (docs/OUTPUTS.md §4).</summary>
    Bundled,

    /// <summary>An ffmpeg on the system's PATH.</summary>
    System,
}

/// <summary>An ffmpeg and its ffprobe, with the version they report.</summary>
/// <param name="Ffmpeg">The ffmpeg program.</param>
/// <param name="Ffprobe">The ffprobe program.</param>
/// <param name="Version">The version, such as <c>9.0.2</c>.</param>
/// <param name="Origin">Where it was found.</param>
public sealed record FfmpegTools(string Ffmpeg, string Ffprobe, string Version, FfmpegOrigin Origin)
{
    /// <summary>The oldest major version Jourfin works with.</summary>
    public const int MinimumMajor = 6;
}

/// <summary>
/// Finds ffmpeg (docs/tasks/0.2/T03): the path set in Settings, <c>JOURFIN_FFMPEG</c>, the copy bundled next to
/// Jourfin, then the system's PATH. A candidate counts only when it runs and reports version 6 or newer.
/// </summary>
public static partial class FfmpegLocator
{
    private static readonly string Exe = OperatingSystem.IsWindows() ? ".exe" : "";

    /// <summary>The first usable ffmpeg, or null.</summary>
    /// <param name="setting">The path chosen in Settings: the ffmpeg program or its folder.</param>
    public static FfmpegTools? Find(string? setting = null)
    {
        foreach (var (candidate, origin) in Candidates(setting))
        {
            if (Check(candidate, origin) is { } tools) return tools;
        }
        return null;
    }

    private static IEnumerable<(string, FfmpegOrigin)> Candidates(string? setting)
    {
        if (!string.IsNullOrWhiteSpace(setting)) yield return (Program(setting), FfmpegOrigin.Setting);
        if (System.Environment.GetEnvironmentVariable("JOURFIN_FFMPEG") is { Length: > 0 } env) yield return (Program(env), FfmpegOrigin.Environment);
        var bundled = Path.Combine(AppContext.BaseDirectory, "ffmpeg");
        yield return (Path.Combine(bundled, "bin", "ffmpeg" + Exe), FfmpegOrigin.Bundled);
        yield return (Path.Combine(bundled, "ffmpeg" + Exe), FfmpegOrigin.Bundled);
        foreach (var dir in (System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return (Path.Combine(dir, "ffmpeg" + Exe), FfmpegOrigin.System);
        }
    }

    private static string Program(string path) => Directory.Exists(path)
        ? new[] { Path.Combine(path, "bin", "ffmpeg" + Exe), Path.Combine(path, "ffmpeg" + Exe) }.FirstOrDefault(File.Exists) ?? Path.Combine(path, "ffmpeg" + Exe)
        : path;

    private static FfmpegTools? Check(string ffmpeg, FfmpegOrigin origin)
    {
        if (!File.Exists(ffmpeg)) return null;
        ffmpeg = Path.GetFullPath(ffmpeg);
        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe" + Exe);
        if (!File.Exists(ffprobe)) return null;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(ffmpeg, ["-hide_banner", "-version"]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
            var first = process.StandardOutput.ReadLine() ?? "";
            process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(10_000)) return null;
            var match = VersionPattern().Match(first);
            if (!match.Success) return null;
            var version = match.Groups[1].Value;
            return int.Parse(version.Split('.')[0], CultureInfo.InvariantCulture) >= FfmpegTools.MinimumMajor ? new FfmpegTools(ffmpeg, ffprobe, version, origin) : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"ffmpeg version n?(\d+\.\d+(?:\.\d+)?)")]
    private static partial Regex VersionPattern();
}

/// <summary>What ffprobe says about a video or photo file.</summary>
/// <param name="Duration">The length, for videos.</param>
/// <param name="Width">Width as shown (after rotation).</param>
/// <param name="Height">Height as shown.</param>
/// <param name="FrameRate">Frames per second.</param>
/// <param name="Audio">Whether it has sound.</param>
/// <param name="Created">The creation time the container records, in UTC.</param>
/// <param name="Latitude">Latitude from the container's location tag.</param>
/// <param name="Longitude">Longitude from the location tag.</param>
/// <param name="Altitude">Altitude from the location tag.</param>
/// <param name="Spherical">Whether the video says it is equirectangular 360°.</param>
/// <param name="ContentIdentifier">Apple's content identifier, which pairs a Live Photo's video with its photo.</param>
public sealed partial record VideoProbe(Duration? Duration, int Width, int Height, double? FrameRate, bool Audio, Instant? Created, double? Latitude, double? Longitude, double? Altitude, bool Spherical, string? ContentIdentifier)
{
    /// <summary>Reads ffprobe's JSON (<c>-show_format -show_streams</c>).</summary>
    /// <param name="json">The JSON.</param>
    public static VideoProbe Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var streams = root.TryGetProperty("streams", out var s) ? s.EnumerateArray().ToList() : [];
        var video = streams.FirstOrDefault(x => Text(x, "codec_type") == "video" && !(x.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var a) && a.GetInt32() == 1));
        var format = root.TryGetProperty("format", out var f) ? f : default;
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in new[] { format, video })
        {
            if (source.ValueKind == JsonValueKind.Object && source.TryGetProperty("tags", out var t))
            {
                foreach (var p in t.EnumerateObject()) tags.TryAdd(p.Name, p.Value.ToString());
            }
        }
        var (w, h) = video.ValueKind == JsonValueKind.Object ? (Int(video, "width"), Int(video, "height")) : (0, 0);
        var rotation = 0;
        if (video.ValueKind == JsonValueKind.Object && video.TryGetProperty("side_data_list", out var sides))
        {
            foreach (var side in sides.EnumerateArray())
            {
                if (side.TryGetProperty("rotation", out var r) && r.TryGetDouble(out var deg)) rotation = (int)Math.Round(deg);
            }
        }
        if (Math.Abs(rotation) % 180 == 90) (w, h) = (h, w);
        var spherical = video.ValueKind == JsonValueKind.Object && video.TryGetProperty("side_data_list", out var sd)
            && sd.EnumerateArray().Any(x => Text(x, "side_data_type") == "Spherical Mapping" && (Text(x, "projection") ?? "").Contains("equirectangular", StringComparison.OrdinalIgnoreCase));
        double? seconds = double.TryParse(Text(format, "duration") ?? (video.ValueKind == JsonValueKind.Object ? Text(video, "duration") : null), NumberStyles.Float, CultureInfo.InvariantCulture, out var secs) ? secs : null;
        double? fps = null;
        if (video.ValueKind == JsonValueKind.Object && Text(video, "avg_frame_rate") is { } rate && rate.Split('/') is [var n, var d2] && double.TryParse(n, CultureInfo.InvariantCulture, out var num) && double.TryParse(d2, CultureInfo.InvariantCulture, out var den) && den > 0)
        {
            fps = Math.Round(num / den, 3);
        }
        Instant? created = tags.TryGetValue("creation_time", out var c) && InstantPattern.ExtendedIso.Parse(c.Replace(' ', 'T')) is { Success: true } parsed ? parsed.Value : null;
        double? lat = null, lon = null, alt = null;
        var location = tags.GetValueOrDefault("location") ?? tags.GetValueOrDefault("com.apple.quicktime.location.ISO6709");
        if (location is not null && Iso6709().Match(location) is { Success: true } m)
        {
            lat = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            lon = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            alt = m.Groups[3].Success ? double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : null;
        }
        return new VideoProbe(seconds is { } x && x > 0 ? NodaTime.Duration.FromMilliseconds(Math.Round(x * 1000)) : null, w, h, fps,
            streams.Any(x => Text(x, "codec_type") == "audio"), created, lat, lon, alt, spherical, tags.GetValueOrDefault("com.apple.quicktime.content.identifier"));
    }

    private static string? Text(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v.ToString() : null;

    private static int Int(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.TryGetInt32(out var i) ? i : 0;

    [GeneratedRegex(@"^([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)?")]
    private static partial Regex Iso6709();
}

/// <summary>
/// <see cref="IVideoDecoder"/> through ffmpeg as a process (docs/VIDEO_AND_360.md §4): probing, single frames for
/// posters and stills (also HEIC photos, ADR-005), and frames of a range. Frames come back over a pipe, so nothing
/// is written to disk.
/// </summary>
/// <param name="tools">The ffmpeg to use.</param>
public sealed class FfmpegDecoder(FfmpegTools tools) : IVideoDecoder
{
    /// <summary>The ffmpeg in use.</summary>
    public FfmpegTools Tools => tools;

    /// <summary>Probes a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Stops it.</param>
    public async Task<VideoProbe> ProbeAsync(string path, CancellationToken cancellation)
    {
        var (output, _) = await RunAsync(tools.Ffprobe, ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", path], cancellation);
        return VideoProbe.Parse(Encoding.UTF8.GetString(output));
    }

    /// <summary>A frame as a PNG, scaled so its longest side is at most <paramref name="maxSize"/>.</summary>
    /// <param name="path">The video or image.</param>
    /// <param name="at">The time; zero for an image.</param>
    /// <param name="maxSize">The longest side, or null for full size.</param>
    /// <param name="cancellation">Stops it.</param>
    public async Task<byte[]> FramePngAsync(string path, Duration at, int? maxSize, CancellationToken cancellation)
    {
        var args = new List<string> { "-v", "error" };
        if (at > Duration.Zero) args.AddRange(["-ss", at.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)]);
        args.AddRange(["-i", path, "-frames:v", "1", "-an"]);
        if (maxSize is { } m) args.AddRange(["-vf", $"scale='if(gt(iw,ih),min({m},iw),-2)':'if(gt(iw,ih),-2,min({m},ih))'"]);
        args.AddRange(["-c:v", "png", "-f", "image2pipe", "-"]);
        var (output, error) = await RunAsync(tools.Ffmpeg, args, cancellation);
        return output.Length > 0 ? output : throw new InvalidDataException("ffmpeg returned no frame: " + error.Trim());
    }

    /// <inheritdoc />
    public async Task<VideoFrame> FrameAtAsync(string path, Duration at, int? maxSize, CancellationToken cancellation)
    {
        var png = await FramePngAsync(path, at, maxSize, cancellation);
        using var bitmap = SKBitmap.Decode(png) ?? throw new InvalidDataException("ffmpeg returned an unreadable frame.");
        using var rgba = bitmap.Copy(SKColorType.Rgba8888);
        return new VideoFrame(at, rgba.Width, rgba.Height, rgba.Bytes);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<VideoFrame> FramesAsync(string path, ClipRange range, double framesPerSecond, [EnumeratorCancellation] CancellationToken cancellation)
    {
        var probe = await ProbeAsync(path, cancellation);
        if (probe.Width <= 0 || probe.Height <= 0) yield break;
        var (w, h) = (probe.Width - probe.Width % 2, probe.Height - probe.Height % 2);
        var start = new ProcessStartInfo(tools.Ffmpeg)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-v", "error", "-ss", range.From.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "-i", path,
                     "-t", (range.To - range.From).TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "-an",
                     "-vf", $"fps={framesPerSecond.ToString(CultureInfo.InvariantCulture)},scale={w}:{h}", "-pix_fmt", "rgba", "-f", "rawvideo", "-" })
        {
            start.ArgumentList.Add(a);
        }
        using var process = Process.Start(start)!;
        _ = process.StandardError.ReadToEndAsync(cancellation);
        await using var registration = cancellation.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
        var size = w * h * 4;
        var index = 0;
        while (true)
        {
            var buffer = new byte[size];
            var read = 0;
            while (read < size)
            {
                var n = await process.StandardOutput.BaseStream.ReadAsync(buffer.AsMemory(read), cancellation);
                if (n == 0) break;
                read += n;
            }
            if (read < size) break;
            yield return new VideoFrame(range.From + Duration.FromSeconds(index++ / framesPerSecond), w, h, buffer);
        }
        await process.WaitForExitAsync(cancellation);
    }

    private static async Task<(byte[] Output, string Error)> RunAsync(string program, IEnumerable<string> args, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start) ?? throw new IOException("ffmpeg did not start.");
        await using var registration = cancellation.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output, cancellation);
        var error = process.StandardError.ReadToEndAsync(cancellation);
        await Task.WhenAll(copy, error);
        await process.WaitForExitAsync(cancellation);
        return (output.ToArray(), await error);
    }
}
