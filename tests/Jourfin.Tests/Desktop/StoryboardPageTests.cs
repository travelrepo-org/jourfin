using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Tests.Media;
using SkiaSharp;

namespace Jourfin.Tests.Desktop;

/// <summary>The Storyboard page (T05): chapters as columns, "Not sorted yet", moving photos by keyboard, the first draft.</summary>
public sealed class StoryboardPageTests
{
    [AvaloniaFact]
    public async Task PhotosMoveBetweenChaptersByKeyboardAndTheDraftBecomesABook()
    {
        using var t = new TestWindow();
        await t.CreateAsync("Odds and ends 2026");
        var files = Enumerable.Range(1, 5)
            .Select(i => SyntheticPhoto.Write(t.File("Camera"), $"IMG_{i:0000}.JPG", SyntheticPhoto.Jpeg(64, 48, new SKColor((byte)(40 * i), 120, 160))))
            .ToList();
        t.Answers.PickedMedia.Enqueue(files);
        await t.Model.AddPhotosAsync();
        var food = new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual("Food") };
        var blue = new Chapter { Id = Id<Chapter>.New(), Title = Suggested<string>.Manual("Blue things") };
        Assert.True(t.Model.Run(new AddChapter(food)));
        Assert.True(t.Model.Run(new AddChapter(blue)));
        t.Model.Navigate("Storyboard");
        Probe.Layout();

        var texts = Probe.Texts(t.Window).ToList();
        Assert.Contains("Food", texts);
        Assert.Contains("Blue things", texts);
        Assert.Contains("Not sorted yet", texts);
        Assert.NotNull(Probe.Button(t.Window, "Build a first draft"));

        // Alt+← moves a photo from "Not sorted yet" into the last chapter, again into the one before; Delete takes it out.
        var first = t.Model.Workspace!.Document.Library.OrderBy(m => m.Name).First();
        Button Tile() => Probe.All<Button>(t.Window).Single(b => b.Name == "story-" + first.Id.Value.ToString("N"));
        Tile().Focus();
        t.Window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        Probe.Layout();
        Assert.Equal([first.Id], t.Model.Workspace.Document.Storyboard.Chapters.Single(c => c.Id == blue.Id).Media.Value);
        Tile().Focus();
        t.Window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        Probe.Layout();
        Assert.Equal([first.Id], t.Model.Workspace.Document.Storyboard.Chapters.Single(c => c.Id == food.Id).Media.Value);
        Assert.Empty(t.Model.Workspace.Document.Storyboard.Chapters.Single(c => c.Id == blue.Id).Media.Value);
        Assert.Contains("Food", Probe.Texts(t.Window));

        // The others go to "Blue things"; the draft keeps the order the person gave.
        var rest = t.Model.Workspace.Document.Library.Where(m => m.Id != first.Id).OrderBy(m => m.Name).Select(m => m.Id).ToValueList();
        Assert.True(t.Model.Run(new SetChapterMedia(blue.Id, rest)));
        Probe.Click(t.Window, "Build a first draft");
        Probe.Layout();
        var book = t.Model.Workspace.Document.Productions.Single();
        Assert.Equal(ProductionKind.PhotoBook, book.Kind);
        Assert.Equal("Pages", t.Model.Page);
        Assert.Equal(book.Id.Value, t.Model.CurrentOutput);
        var shown = book.Pages.Where(p => p.Template != "jourfin.pages.cover").SelectMany(p => p.Elements.OfType<PhotoElement>().Select(e => e.Media!.Value)).ToList();
        Assert.Equal([first.Id, .. rest], shown);
        // One step undoes the whole draft.
        t.Model.Undo();
        Assert.Empty(t.Model.Workspace.Document.Productions);
    }
}
