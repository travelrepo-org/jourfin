using Jourfin.Application.Media;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Media;
using Jourfin.Rendering.Pages;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using NodaTime;
using SkiaSharp;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Media;

/// <summary>Stills of videos and the commands for stills and 360° views (T03).</summary>
public sealed class StillTests
{
    [Fact]
    public async Task AStillChosenAtTwoPointFourSecondsShowsThatFrameOnThePage()
    {
        var tools = VideoTests.Ffmpeg();
        var temp = new TempFolder();
        using var _ = temp;
        var workspace = (await Jourfin.Application.Projects.ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Portable,
            new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 4, 20, 18, 0)))).Value!;
        using var __ = workspace;
        using var cache = new Jourfin.Infrastructure.MediaCache(Path.Combine(temp.Path, "cache"));
        var decoder = new FfmpegDecoder(tools);
        var video = VideoTests.MakeVideo(tools, Path.Combine(temp.Path, "camera", "C0002.mp4"), seconds: 3);
        await new MediaImport(workspace, cache, decoder).ImportAsync([video], cancellation: TestContext.Current.CancellationToken);
        var item = Assert.Single(workspace.Document.Library);

        var book = IdOf<Production>(0x3000);
        var page = new Page
        {
            Id = IdOf<Page>(0x3001),
            Elements = [new PhotoElement { Id = IdOf<Element>(0x3002), Frame = new Rect(0, 0, 160, 120), Media = item.Id }],
        };
        Assert.True(workspace.Execute(new AddProduction(new Production
        {
            Id = book,
            Kind = ProductionKind.PhotoBook,
            Title = "Spring in Japan",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(160, 120),
        })).Succeeded);
        Assert.True(workspace.Execute(new AddPage(book, page)).Succeeded);
        Assert.False(workspace.Execute(new SetStill(IdOf<Element>(0x3002), Duration.FromSeconds(9))).Succeeded);
        Assert.True(workspace.Execute(new SetStill(IdOf<Element>(0x3002), Duration.FromMilliseconds(2400))).Succeeded);

        using var pictures = new MediaPictures(workspace, cache, decoder);
        var production = workspace.Document.Productions.Single();
        var context = new PageRenderContext
        {
            Project = workspace.Document,
            Production = production,
            Theme = TemplateCatalog.BuiltIn.Theme("jourfin.themes.calm")!,
            Templates = TemplateCatalog.BuiltIn,
            Images = pictures,
        };
        var (rendered, problems) = PageRenderer.Render(context, production.Pages[0], 320);
        using var __rendered = rendered;
        Assert.Empty(problems);

        SKBitmap Frame(double seconds)
        {
            var frame = decoder.FrameAtAsync(video, Duration.FromMilliseconds((long)(seconds * 1000)), 320, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            using var image = SKImage.FromPixelCopy(new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul), frame.Rgba.Span);
            return SKBitmap.FromImage(image);
        }
        using var chosen = Frame(2.4);
        using var byDefault = Frame(1.0);
        Assert.True(Difference(rendered, chosen) < 12, $"the page differs from the frame at 2.4 s by {Difference(rendered, chosen):0.0}");
        Assert.True(Difference(rendered, byDefault) > Difference(rendered, chosen) + 4, "the page shows the default frame, not the chosen one");
        Assert.True(File.Exists(cache.StillPath(item.Hash, Duration.FromMilliseconds(2400), 1024)), "the still is cached by hash, time and size");

        // Undo goes back to the default, a third into the clip.
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Null(((PhotoElement)workspace.Document.Productions[0].Pages[0].Elements[0]).Still);
    }

    /// <summary>The mean difference of two pictures' colours, 0 to 255, sampled on a grid.</summary>
    private static double Difference(SKBitmap a, SKBitmap b)
    {
        using var scaled = b.Resize(new SKImageInfo(a.Width, a.Height), new SKSamplingOptions(SKFilterMode.Linear));
        double sum = 0;
        var n = 0;
        for (var y = 4; y < a.Height - 4; y += 3)
        {
            for (var x = 4; x < a.Width - 4; x += 3)
            {
                var (p, q) = (a.GetPixel(x, y), scaled.GetPixel(x, y));
                sum += (Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue)) / 3.0;
                n++;
            }
        }
        return sum / n;
    }

    [Fact]
    public void StillsViewsAndElementsAreCheckedBeforeTheyChangeAnything()
    {
        var project = Japan();
        // A view outside its mode's range, a pitch past straight up, a still before the start.
        Assert.NotEmpty(new SetView(IdOf<Element>(50), new SphericalView(ViewMode.Flat, default, 150, [])).Validate(project));
        Assert.NotEmpty(new SetView(IdOf<Element>(50), new SphericalView(ViewMode.Planet, new ViewAngles(0, 95, 0), 270, [])).Validate(project));
        Assert.Empty(new SetView(IdOf<Element>(50), SphericalViews.Default(ViewMode.Panorama)).Validate(project));
        Assert.NotEmpty(new SetStill(IdOf<Element>(50), Duration.FromSeconds(-1)).Validate(project));
        Assert.NotEmpty(new SetStill(IdOf<Element>(52), Duration.FromSeconds(1)).Validate(project));
        // An element keeps its kind and a frame of some size.
        Assert.NotEmpty(new ReplaceElement(new ShapeElement { Id = IdOf<Element>(50), Frame = new Rect(0, 0, 10, 10), Shape = "rect" }).Validate(project));
        Assert.NotEmpty(new ReplaceElement(new PhotoElement { Id = IdOf<Element>(50), Frame = new Rect(0, 0, 0, 10) }).Validate(project));
        Assert.NotEmpty(new ReplaceElement(new PhotoElement { Id = IdOf<Element>(50), Frame = new Rect(0, 0, 10, 10), Media = IdOf<MediaItem>(999) }).Validate(project));

        // The default still: a third into a video, the photo itself for a motion photo unless a frame was chosen.
        var photo = new PhotoElement { Id = IdOf<Element>(50), Frame = new Rect(0, 0, 10, 10) };
        var clip = project.Library[0] with { Kind = MediaKind.Video, Duration = Duration.FromSeconds(9) };
        Assert.Equal(Duration.FromSeconds(3), Stills.For(photo, clip));
        var motion = project.Library[0] with { Motion = new MotionClip(ContentHash.Sha256(new string('4', 64)), "video/mp4", Duration.FromSeconds(2), Duration.FromSeconds(1.5)) };
        Assert.Null(Stills.For(photo, motion));
        Assert.Equal(Duration.FromSeconds(1), Stills.For(photo with { Still = Duration.FromSeconds(1) }, motion));
        Assert.Null(Stills.For(photo, project.Library[0]));
        // A 360° item shows its initial direction flat until a view is set.
        Assert.Equal(new SphericalView(ViewMode.Flat, new ViewAngles(120, -10, 0), 75, []), SphericalViews.For(photo, project.Library[0] with { InitialView = new ViewAngles(120, -10, 0) }));
    }
}
