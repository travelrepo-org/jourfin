using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Jourfin.Tests.Media;
using SkiaSharp;
using Page = Jourfin.Core.Model.Page;

namespace Jourfin.Tests.Desktop;

/// <summary>The page editor (T06): every change by keyboard, one undo step each, templates that keep what was moved.</summary>
public sealed class PageEditorTests
{
    /// <summary>A project with six photos in two chapters and its first draft open in the editor at the first photo page.</summary>
    private static async Task<TestWindow> DraftAsync()
    {
        var t = new TestWindow();
        await t.CreateAsync();
        var files = Enumerable.Range(1, 6)
            .Select(i => SyntheticPhoto.Write(t.File("Camera"), $"DSC0{4800 + i}.JPG", SyntheticPhoto.Jpeg(300, 200, new SKColor((byte)(30 * i), 120, 160))))
            .ToList();
        t.Answers.PickedMedia.Enqueue(files);
        await t.Model.AddPhotosAsync();
        var library = t.Model.Workspace!.Document.Library.OrderBy(m => m.Name).Select(m => m.Id).ToList();
        Assert.True(t.Model.Run(new AddChapter(new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual("Kyoto"), Media = Suggested<ValueList<Id<MediaItem>>>.Manual([.. library.Take(4)]) })));
        Assert.True(t.Model.Run(new AddChapter(new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual("Nara"), Media = Suggested<ValueList<Id<MediaItem>>>.Manual([.. library.Skip(4)]) })));
        await t.Model.BuildDraftAsync();
        var photos = t.Model.OpenProduction!.Pages.First(p => p.Template == "jourfin.pages.photos");
        t.Model.OpenPageInEditor(photos.Id.Value);
        Probe.Layout();
        return t;
    }

    private static Button Frame(TestWindow t, Guid element) => Probe.All<Button>(t.Window).Single(b => b.Name == "el-" + element.ToString("N"));

    private static void Key(TestWindow t, Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        t.Window.KeyPress(key, modifiers, physical, null);
        Probe.Layout();
    }

    [AvaloniaFact]
    public async Task APhotoIsMovedResizedTurnedMirroredAndCroppedByKeyboardEachOneUndoStep()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var photo = m.OpenPage!.Elements.OfType<PhotoElement>().First();
        Frame(t, photo.Id.Value).Focus();
        Probe.Layout();
        Assert.Equal([photo.Id.Value], m.SelectedElements);
        Assert.StartsWith("Photo 1 of 3, DSC04802.JPG", Avalonia.Automation.AutomationProperties.GetName(Frame(t, photo.Id.Value)), StringComparison.Ordinal);
        PhotoElement Now() => m.OpenPage!.Elements.OfType<PhotoElement>().Single(e => e.Id == photo.Id);
        var steps = m.Workspace!.Bus.UndoCount;

        Key(t, Avalonia.Input.Key.Right, PhysicalKey.ArrowRight);
        Key(t, Avalonia.Input.Key.Down, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal((photo.Frame.X + 1, photo.Frame.Y + 10), (Now().Frame.X, Now().Frame.Y));
        Key(t, Avalonia.Input.Key.Left, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        Assert.Equal(photo.Frame.Width - 1, Now().Frame.Width, 3);
        Key(t, Avalonia.Input.Key.OemCloseBrackets, PhysicalKey.BracketRight, RawInputModifiers.Shift);
        Assert.Equal(15, Now().Transform.Rotate);
        Key(t, Avalonia.Input.Key.M, PhysicalKey.M);
        Assert.True(Now().Transform.MirrorX);
        // Enter crops: the arrows pan the picture, plus zooms in, Escape leaves crop mode.
        Key(t, Avalonia.Input.Key.Enter, PhysicalKey.Enter);
        Assert.True(m.CropMode);
        Key(t, Avalonia.Input.Key.OemPlus, PhysicalKey.Equal);
        Key(t, Avalonia.Input.Key.Right, PhysicalKey.ArrowRight);
        Key(t, Avalonia.Input.Key.Escape, PhysicalKey.Escape);
        Assert.False(m.CropMode);
        Assert.True(Now().Crop.Width < 1);
        Assert.True(m.OpenPage!.Edited);
        Assert.Equal(steps + 7, m.Workspace.Bus.UndoCount);

        // Each step undoes alone; seven undo everything.
        m.Undo();
        Assert.NotEqual(new Rect(0, 0, 1, 1), Now().Crop);
        for (var i = 0; i < 6; i++) m.Undo();
        Assert.Equal(photo, Now());
        Assert.False(m.OpenPage!.Edited);
    }

    [AvaloniaFact]
    public async Task AMovedPhotoStaysWhereItWasWhenAnotherTemplateIsAppliedAndResetPutsItBack()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var photo = m.OpenPage!.Elements.OfType<PhotoElement>().First();
        m.SelectElement(photo.Id.Value);
        Assert.True(m.MoveSelection(7, 5));
        var moved = m.OpenPage!.Elements.OfType<PhotoElement>().Single(e => e.Id == photo.Id).Frame;

        Assert.True(m.ApplyTemplate("jourfin.pages.chapter-opener"));
        var after = m.OpenPage!;
        Assert.Equal("jourfin.pages.chapter-opener", after.Template);
        var kept = after.Elements.OfType<PhotoElement>().Single(e => e.Media == photo.Media);
        Assert.Equal(moved, kept.Frame);
        m.Undo();
        Assert.Equal("jourfin.pages.photos", m.OpenPage!.Template);

        Assert.True(m.ApplyTemplate("jourfin.pages.photos", reset: true));
        Assert.False(m.OpenPage!.Edited);
        Assert.Equal(photo.Frame, m.OpenPage.Elements.OfType<PhotoElement>().Single(e => e.Media == photo.Media).Frame);
    }

    [AvaloniaFact]
    public async Task TextsAreEditedWithBindingsAndPagesAddedDuplicatedMovedAndRemoved()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var opener = m.OpenProduction!.Pages.First(p => p.Template == "jourfin.pages.chapter-opener");
        m.OpenPageInEditor(opener.Id.Value);
        var title = m.OpenPage!.Elements.OfType<TextElement>().First(e => e.Text.Contains("chapter.title", StringComparison.Ordinal));
        m.SelectElement(title.Id.Value);
        Probe.Layout();
        // The inspector shows the text with its binding as a chip.
        var inspector = Probe.Host(t.Window, "InspectorHost");
        Assert.Contains("chapter.title", Probe.Texts(inspector));
        Assert.True(m.SetText("{{chapter.title}} in spring"));
        Assert.Equal("{{chapter.title}} in spring", m.OpenPage!.Elements.OfType<TextElement>().Single(e => e.Id == title.Id).Text);
        Assert.True(m.SetTextStyle(title.Style with { Font = "Source Serif 4", SizePt = 24 }));
        Assert.Equal("Source Serif 4", m.OpenPage!.Elements.OfType<TextElement>().Single(e => e.Id == title.Id).Style.Font);

        var count = m.OpenProduction!.Pages.Count;
        Assert.True(m.AddPage("jourfin.pages.text"));
        Assert.Equal(count + 1, m.OpenProduction!.Pages.Count);
        Assert.Equal("jourfin.pages.text", m.OpenPage!.Template);
        Assert.True(m.DuplicatePage());
        Assert.Equal(count + 2, m.OpenProduction!.Pages.Count);
        var index = m.OpenProduction.Pages.ToList().FindIndex(p => p.Id == m.OpenPage!.Id);
        Assert.True(m.MovePageBy(-1));
        Assert.Equal(index - 1, m.OpenProduction!.Pages.ToList().FindIndex(p => p.Id == m.OpenPage!.Id));
        Assert.True(m.RemovePage());
        Assert.Equal(count + 1, m.OpenProduction!.Pages.Count);
        // Photos never leave the library with a page.
        Assert.Equal(6, m.Workspace!.Document.Library.Count);
    }

    [AvaloniaFact]
    public async Task APageWithFortyElementsStaysResponsive()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var page = m.OpenPage!;
        var many = Enumerable.Range(0, 40).Select(i => (Element)new ShapeElement { Id = Id<Element>.New(), Frame = new Rect(10 + i % 8 * 34, 10 + i / 8 * 38, 30, 30), Shape = i % 2 == 0 ? "rect" : "ellipse", Fill = "@accent-soft" }).ToList();
        Assert.True(m.Run(new ReplacePage(page with { Elements = [.. many] })));
        m.Refresh();
        Probe.Layout();
        m.SelectElement(many[20].Id.Value);
        Probe.Layout();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
        {
            Assert.True(m.MoveSelection(1, 0));
            Probe.Layout();
        }
        watch.Stop();
        Assert.Equal(40, Probe.All<Button>(t.Window).Count(b => b.Name?.StartsWith("el-", StringComparison.Ordinal) == true));
        Assert.True(watch.ElapsedMilliseconds < 8000, $"ten moves took {watch.ElapsedMilliseconds} ms");
    }
}
