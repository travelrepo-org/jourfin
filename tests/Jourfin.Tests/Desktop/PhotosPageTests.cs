using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Jourfin.Core.Model;
using Jourfin.Tests.Media;
using SkiaSharp;

namespace Jourfin.Tests.Desktop;

/// <summary>The Photos and Sources pages (T02), with the keyboard.</summary>
public sealed class PhotosPageTests
{
    private static async Task<TestWindow> WithPhotos(int count)
    {
        var t = new TestWindow();
        await t.CreateAsync();
        var files = Enumerable.Range(1, count)
            .Select(i => SyntheticPhoto.Write(t.File("Camera"), $"DSC{i:00000}.JPG", SyntheticPhoto.Jpeg(64, 48, new SKColor((byte)(40 * i), 120, 160), new SyntheticPhoto.Exif(new DateTime(2027, 4, 3, 9, 0, 0).AddMinutes(i)))))
            .ToList();
        t.Answers.PickedMedia.Enqueue(files);
        await t.Model.AddPhotosAsync();
        t.Model.Navigate("Photos");
        Probe.Layout();
        return t;
    }

    [AvaloniaFact]
    public async Task AddedPhotosShowAsTilesWithThumbnailsAndASummary()
    {
        using var t = await WithPhotos(5);
        Assert.Equal(5, t.Model.Workspace!.Document.Library.Count);
        var tiles = Probe.All<Button>(t.Window).Where(b => b.Classes.Contains("tile")).ToList();
        Assert.Equal(5, tiles.Count);
        Assert.All(tiles, tile => Assert.NotNull(Probe.All<Image>(tile).Single().Source));
        Assert.StartsWith("DSC00001.JPG, 3 Apr 2027, 09:01", AutomationProperties.GetName(tiles[0]), StringComparison.Ordinal);
        Assert.Contains(t.Answers.Toasts, x => x.StartsWith("5 added to the library", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ArrowKeysMoveSpaceSelectsAndTheInspectorShowsTheDetails()
    {
        using var t = await WithPhotos(4);
        var first = Probe.All<Button>(t.Window).First(b => b.Classes.Contains("tile"));
        first.Focus();
        t.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        Probe.Layout();
        var focused = t.Window.FocusManager!.GetFocusedElement() as Button;
        Assert.Equal(t.Model.VisibleMedia()[1].Id.Value, focused!.Tag);
        t.Window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
        Probe.Layout();
        Assert.Equal([t.Model.VisibleMedia()[1].Id.Value], t.Model.SelectedMedia);
        Assert.Equal("media", t.Model.Selection!.Kind);
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == "Taken");
    }

    [AvaloniaFact]
    public async Task AFolderBecomesASourceAndItsPhotosComeIn()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var folder = t.File("Pictures");
        SyntheticPhoto.Write(folder, "nara-park.jpg", SyntheticPhoto.Jpeg(64, 64, SKColors.SaddleBrown));
        t.Answers.Folder = folder;
        await t.Model.AddSourceAsync();
        var d = t.Model.Workspace!.Document;
        var source = d.Sources.Single(s => s.Kind == SourceKind.Folder);
        Assert.Equal("Pictures", source.Name);
        Assert.Single(d.Library, m => m.Source == source.Id);
        t.Model.Navigate("Sources");
        Probe.Layout();
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == "1 in the library");
    }

    [AvaloniaFact]
    public async Task NotUsedYetAndSortingChangeWhatIsShown()
    {
        using var t = await WithPhotos(3);
        t.Model.PhotoSort = "name";
        Assert.Equal(["DSC00001.JPG", "DSC00002.JPG", "DSC00003.JPG"], t.Model.VisibleMedia().Select(m => m.Name));
        t.Model.OnlyUnused = true;
        Assert.Equal(3, t.Model.VisibleMedia().Count);
    }
}
