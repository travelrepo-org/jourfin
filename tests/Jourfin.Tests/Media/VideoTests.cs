using System.Diagnostics;
using System.Text;
using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Infrastructure;
using Jourfin.Media;
using Jourfin.Tests.Format;
using Jourfin.Tests.Generators;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Tests.Media;

/// <summary>Videos, motion photos, Live Photos and 360° (T03).</summary>
public sealed class VideoTests
{
    /// <summary>The ffmpeg the tests use; CI sets JOURFIN_FFMPEG to the pinned build and JOURFIN_REQUIRE_FFMPEG=1.</summary>
    public static FfmpegTools Ffmpeg()
    {
        if (FfmpegLocator.Find() is { } tools) return tools;
        if (Environment.GetEnvironmentVariable("JOURFIN_REQUIRE_FFMPEG") == "1") Assert.Fail("JOURFIN_REQUIRE_FFMPEG is set, but no ffmpeg 6 or newer was found.");
        Assert.Skip("No ffmpeg here; CI runs these tests with the pinned build.");
        return null!;
    }

    /// <summary>A short synthetic video made by ffmpeg: its test pattern and a tone, encoded with built-in encoders only.</summary>
    public static string MakeVideo(FfmpegTools tools, string path, double seconds = 2, string size = "320x240", string? extra = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var args = $"-v error -y -f lavfi -i testsrc=size={size}:rate=25 -f lavfi -i sine=frequency=440:sample_rate=48000 -t {seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} -c:v mpeg4 -q:v 5 -c:a aac {extra} -metadata creation_time=2027-04-05T04:42:10Z \"{path}\"";
        using var p = Process.Start(new ProcessStartInfo(tools.Ffmpeg, args) { RedirectStandardError = true, UseShellExecute = false })!;
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, error);
        return path;
    }

    [Fact]
    public void ProbeOutputIsReadWithRotationPlaceSoundAndThreeSixty()
    {
        const string json = """
            {
              "streams": [
                {"codec_type": "video", "width": 1920, "height": 1080, "avg_frame_rate": "30000/1001",
                 "side_data_list": [{"side_data_type": "Display Matrix", "rotation": -90}, {"side_data_type": "Spherical Mapping", "projection": "equirectangular"}],
                 "tags": {"com.apple.quicktime.content.identifier": "A1B2C3"}},
                {"codec_type": "audio"}
              ],
              "format": {"duration": "2.468000", "tags": {"creation_time": "2027-04-05T04:42:10.000000Z", "location": "+36.7383+139.5014+1268.400/"}}
            }
            """;
        var probe = VideoProbe.Parse(json);
        Assert.Equal((1080, 1920), (probe.Width, probe.Height));
        Assert.Equal(Duration.FromMilliseconds(2468), probe.Duration);
        Assert.Equal(29.97, probe.FrameRate!.Value, 2);
        Assert.True(probe.Audio);
        Assert.True(probe.Spherical);
        Assert.Equal(Instant.FromUtc(2027, 4, 5, 4, 42, 10), probe.Created);
        Assert.Equal((36.7383, 139.5014, 1268.4), (probe.Latitude!.Value, probe.Longitude!.Value, probe.Altitude!.Value));
        Assert.Equal("A1B2C3", probe.ContentIdentifier);
    }

    /// <summary>A Google motion photo: a JPEG with XMP naming the clip at its end, and the clip appended.</summary>
    public static byte[] MotionPhoto(byte[] clip, bool microVideo = false)
    {
        var jpeg = SyntheticPhoto.Jpeg(64, 48, SKColors.Teal, MediaLibraryTests.KegonFalls);
        var xmp = microVideo
            ? $"""<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description xmlns:GCamera="http://ns.google.com/photos/1.0/camera/" GCamera:MicroVideo="1" GCamera:MicroVideoOffset="{clip.Length}" GCamera:MicroVideoPresentationTimestampUs="1500000"/></rdf:RDF></x:xmpmeta>"""
            : $"""<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description xmlns:GCamera="http://ns.google.com/photos/1.0/camera/" xmlns:Container="http://ns.google.com/photos/1.0/container/" xmlns:Item="http://ns.google.com/photos/1.0/container/item/" GCamera:MotionPhoto="1" GCamera:MotionPhotoPresentationTimestampUs="1200000"><Container:Directory><rdf:Seq><rdf:li rdf:parseType="Resource"><Container:Item Item:Mime="image/jpeg" Item:Semantic="Primary" Item:Length="0"/></rdf:li><rdf:li rdf:parseType="Resource"><Container:Item Item:Mime="video/mp4" Item:Semantic="MotionPhoto" Item:Length="{clip.Length}"/></rdf:li></rdf:Seq></Container:Directory></rdf:Description></rdf:RDF></x:xmpmeta>""";
        var payload = Encoding.UTF8.GetBytes("http://ns.adobe.com/xap/1.0/\0" + xmp);
        var segment = new byte[] { 0xFF, 0xE1, (byte)((payload.Length + 2) >> 8), (byte)((payload.Length + 2) & 0xFF) }.Concat(payload);
        return [.. jpeg.Take(2), .. segment, .. jpeg.Skip(2), .. clip];
    }

    private static readonly byte[] FakeClip = [0, 0, 0, 24, .. "ftypisom"u8.ToArray(), 0, 0, 2, 0, .. "isomiso2"u8.ToArray(), .. new byte[64]];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMotionPhotosClipIsFoundWithItsStill(bool microVideo)
    {
        var file = MotionPhoto(FakeClip, microVideo);
        var (offset, length) = MotionPhotos.Find(file)!.Value;
        Assert.Equal(FakeClip, file.AsSpan(offset, length).ToArray());
        Assert.Equal(Duration.FromMilliseconds(microVideo ? 1500 : 1200), MotionPhotos.StillTime(file));
        Assert.Null(MotionPhotos.Find(SyntheticPhoto.Jpeg(32, 32, SKColors.Teal)));
    }

    [Fact]
    public void AnOldSamsungMotionPhotoIsFoundByItsMarker()
    {
        byte[] file = [.. SyntheticPhoto.Jpeg(32, 32, SKColors.Coral), .. "MotionPhoto_Data"u8.ToArray(), .. FakeClip];
        Assert.Equal(FakeClip.Length, MotionPhotos.Find(file)!.Value.Length);
    }

    private static async Task<(TempFolder, ProjectWorkspace, MediaCache, MediaImport)> Project(FfmpegTools? tools)
    {
        var temp = new TempFolder();
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 4, 20, 18, 0)))).Value!;
        var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        return (temp, workspace, cache, new MediaImport(workspace, cache, tools is null ? null : new FfmpegDecoder(tools)));
    }

    [Fact]
    public async Task WithoutFfmpegAVideoStillImportsAndAMotionPhotoKeepsItsClip()
    {
        var (temp, workspace, cache, import) = await Project(null);
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var folder = Path.Combine(temp.Path, "phone");
        SyntheticPhoto.Write(folder, "PXL_20270405_134210.MP.jpg", MotionPhoto(FakeClip));
        SyntheticPhoto.Write(folder, "VID_0001.mp4", [.. FakeClip, 1]);
        var result = await import.ImportAsync([folder], cancellation: TestContext.Current.CancellationToken);
        Assert.Equal(2, result.Added);
        var photo = workspace.Document.Library.Single(m => m.Kind == MediaKind.Photo);
        Assert.NotNull(photo.Motion);
        Assert.True(File.Exists(cache.ClipPath(photo.Motion!.Hash)));
        await workspace.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, (await Jourfin.Format.Container.ProjectFile.InfoAsync(workspace.Path, TestContext.Current.CancellationToken)).Assets);
    }

    [Fact]
    public void ATwoToOnePhotoIsAskedAboutAndOnlyMetadataDecides()
    {
        var item = SampleProjects.Photo(1, Id<MediaSource>.New(), "IMG_360.jpg", null) with
        {
            Projection = new Suggested<Projection>(Projection.Flat, new Suggestion<Projection>(Projection.Equirectangular, SuggestionBasis.Metadata, 0.5, "Suggestion.Panorama21")),
        };
        var project = SampleProjects.Japan() with { Library = [item] };
        var answered = new Jourfin.Core.Commands.SetProjection(item.Id, Projection.Equirectangular).Apply(project).Document.Library[0].Projection;
        Assert.Equal(Projection.Equirectangular, answered.Value);
        Assert.True(answered.IsOverridden);
    }

    [Fact]
    public async Task FfmpegProbesAVideoAndMakesItsPoster()
    {
        var tools = Ffmpeg();
        var (temp, workspace, cache, import) = await Project(tools);
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var video = MakeVideo(tools, Path.Combine(temp.Path, "camera", "C0001.mp4"));
        await import.ImportAsync([video], cancellation: TestContext.Current.CancellationToken);
        var item = Assert.Single(workspace.Document.Library);
        Assert.Equal(MediaKind.Video, item.Kind);
        Assert.Equal((320, 240), (item.Width, item.Height));
        Assert.InRange(item.Duration!.Value.TotalSeconds, 1.9, 2.2);
        Assert.True(item.Audio);
        Assert.Equal(Instant.FromUtc(2027, 4, 5, 4, 42, 10), item.Taken!.Instant);
        Assert.True(cache.HasThumbnail(item.Hash, 256));
        var frame = await new FfmpegDecoder(tools).FrameAtAsync(video, Duration.FromSeconds(1), 160, TestContext.Current.CancellationToken);
        Assert.Equal((160, 120), (frame.Width, frame.Height));
        var frames = new List<Jourfin.Core.Abstractions.VideoFrame>();
        await foreach (var f in new FfmpegDecoder(tools).FramesAsync(video, new ClipRange(Duration.Zero, Duration.FromSeconds(1)), 5, TestContext.Current.CancellationToken)) frames.Add(f);
        Assert.InRange(frames.Count, 4, 6);
    }

    [Fact]
    public async Task ALivePhotoBecomesOneItemWithItsClip()
    {
        var tools = Ffmpeg();
        var (temp, workspace, cache, import) = await Project(tools);
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var folder = Path.Combine(temp.Path, "iphone");
        SyntheticPhoto.Write(folder, "IMG_4021.JPG", SyntheticPhoto.Jpeg(64, 48, SKColors.SteelBlue, MediaLibraryTests.KegonFalls));
        MakeVideo(tools, Path.Combine(folder, "IMG_4021.MOV"), 2.5, "160x120", "-f mov");
        MakeVideo(tools, Path.Combine(folder, "IMG_4022.MOV"), 8, "160x120", "-f mov");
        var result = await import.ImportAsync([folder], cancellation: TestContext.Current.CancellationToken);
        Assert.Equal(2, result.Added);
        var photo = workspace.Document.Library.Single(m => m.Kind == MediaKind.Photo);
        Assert.Equal("video/quicktime", photo.Motion!.MediaType);
        Assert.InRange(photo.Motion.Duration.TotalSeconds, 2.3, 2.7);
        Assert.Single(workspace.Document.Library, m => m.Kind == MediaKind.Video);
    }

    [Fact]
    public async Task AHeicPhotoGetsItsThumbnailThroughFfmpeg()
    {
        var tools = Ffmpeg();
        var (temp, workspace, cache, import) = await Project(tools);
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var heic = Path.Combine(FormatSupport.Root, "tests", "fixtures", "media", "stripe.heic");
        await import.ImportAsync([heic], cancellation: TestContext.Current.CancellationToken);
        var item = Assert.Single(workspace.Document.Library);
        Assert.Equal("image/heic", item.MediaType);
        Assert.True(cache.HasThumbnail(item.Hash, 256));
        using var thumb = SKBitmap.Decode(cache.ThumbnailPath(item.Hash, 256));
        Assert.Equal((96, 64), (thumb.Width, thumb.Height));
        Assert.True(thumb.GetPixel(4, 32).Red > 200, "the white stripe is on the left");
    }

    [Fact]
    public void TheBundledFfmpegIsFoundBeforeTheSystemOne()
    {
        var tools = Ffmpeg();
        Assert.True(int.Parse(tools.Version.Split('.')[0], System.Globalization.CultureInfo.InvariantCulture) >= FfmpegTools.MinimumMajor);
        Assert.Equal(tools.Ffmpeg, FfmpegLocator.Find(Path.GetDirectoryName(tools.Ffmpeg))!.Ffmpeg);
        Assert.Equal(FfmpegOrigin.Setting, FfmpegLocator.Find(Path.GetDirectoryName(tools.Ffmpeg))!.Origin);
        Assert.Null(FfmpegLocator.Find(Path.Combine(Path.GetTempPath(), "no-ffmpeg-here")) is { Origin: FfmpegOrigin.Setting } ? "found" : null);
    }
}
