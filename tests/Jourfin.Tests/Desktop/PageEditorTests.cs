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

    [AvaloniaFact]
    public async Task GroupedElementsAreSelectedMovedAndScaledTogetherAndUngroupedByKeyboard()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var photos = m.OpenPage!.Elements.OfType<PhotoElement>().Take(2).ToList();
        m.SelectElement(photos[0].Id.Value);
        m.SelectElement(photos[1].Id.Value, add: true);
        Probe.Layout();
        Assert.Equal(2, m.SelectedElements.Count);
        Key(t, Avalonia.Input.Key.G, PhysicalKey.G, RawInputModifiers.Control);
        var group = m.OpenPage!.Elements.First(e => e.Id == photos[0].Id).Group;
        Assert.NotNull(group);
        Assert.Equal(group, m.OpenPage.Elements.First(e => e.Id == photos[1].Id).Group);
        Assert.True(m.OpenPage.Edited);

        // Clicking one member selects the group; moving and scaling take both.
        m.SelectElement(null);
        m.SelectElement(photos[1].Id.Value);
        Assert.Equal(2, m.SelectedElements.Count);
        Assert.True(m.MoveSelection(5, 0));
        Assert.All(photos, p => Assert.Equal(p.Frame.X + 5, m.OpenPage!.Elements.First(e => e.Id == p.Id).Frame.X, 3));
        var (left, right) = (m.OpenPage!.Elements.First(e => e.Id == photos[0].Id).Frame, m.OpenPage.Elements.First(e => e.Id == photos[1].Id).Frame);
        var box = Math.Max(left.X + left.Width, right.X + right.Width) - Math.Min(left.X, right.X);
        Assert.True(m.ResizeSelection(box, 0, keepAspect: true));
        Assert.Equal(left.Width * 2, m.OpenPage!.Elements.First(e => e.Id == photos[0].Id).Frame.Width, 2);
        Assert.Equal(right.Width * 2, m.OpenPage.Elements.First(e => e.Id == photos[1].Id).Frame.Width, 2);

        // Ctrl+Shift+G ungroups; the round trip through the file keeps a group.
        Frame(t, photos[0].Id.Value).Focus();
        Probe.Layout();
        Key(t, Avalonia.Input.Key.G, PhysicalKey.G, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.All(m.OpenPage!.Elements, e => Assert.Null(e.Group));
        Assert.True(m.Workspace!.Bus.Undo().Succeeded);
        Assert.NotNull(m.OpenPage!.Elements.First(e => e.Id == photos[0].Id).Group);
    }

    [AvaloniaFact]
    public async Task AMapsAreaAndA360ViewAreAdjustedInPlace()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var page = m.OpenPage!;
        var map = new MapElement { Id = Id<Element>.New(), Frame = new Rect(10, 10, 100, 60), Style = "jourfin.maps.outline" };
        Assert.True(m.Run(new AddElement(page.Id, map)));
        m.SelectElement(map.Id.Value);
        Probe.Layout();
        Frame(t, map.Id.Value).Focus();
        Probe.Layout();
        // Enter adjusts the map: the arrow moves its area east, plus zooms in, 0 fits the content again.
        Key(t, Avalonia.Input.Key.Enter, PhysicalKey.Enter);
        Assert.True(m.CropMode);
        Key(t, Avalonia.Input.Key.Right, PhysicalKey.ArrowRight);
        MapElement Now() => m.OpenPage!.Elements.OfType<MapElement>().Single();
        Assert.False(Now().Region.Auto);
        var first = Now().Region.Bounds!.Value;
        Key(t, Avalonia.Input.Key.OemPlus, PhysicalKey.Equal);
        var zoomed = Now().Region.Bounds!.Value;
        Assert.True(zoomed.East - zoomed.West < first.East - first.West);
        Assert.Equal((first.East + first.West) / 2, (zoomed.East + zoomed.West) / 2, 6);
        Key(t, Avalonia.Input.Key.D0, PhysicalKey.Digit0);
        Assert.True(Now().Region.Auto);
        Key(t, Avalonia.Input.Key.Escape, PhysicalKey.Escape);
        Assert.False(m.CropMode);

        // A 360° photo turns by keyboard (and dragging) in its frame.
        var photo = page.Elements.OfType<PhotoElement>().First();
        Assert.True(m.Run(new SetProjection(photo.Media!.Value, Projection.Equirectangular)));
        m.SelectElement(photo.Id.Value);
        Probe.Layout();
        Frame(t, photo.Id.Value).Focus();
        Probe.Layout();
        Key(t, Avalonia.Input.Key.Enter, PhysicalKey.Enter);
        Assert.Contains(Probe.All<TextBlock>(t.Window), b => b.Text == m.Strings["ViewAdjustHint"]);
        var before = m.OpenPage!.Elements.OfType<PhotoElement>().Single(e => e.Id == photo.Id);
        var yaw = SphericalViews.For(before, m.Workspace!.Document.Library.First(x => x.Id == photo.Media)).Angles.Yaw;
        Key(t, Avalonia.Input.Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        var after = m.OpenPage!.Elements.OfType<PhotoElement>().Single(e => e.Id == photo.Id);
        Assert.Equal(yaw + 10, after.View!.Angles.Yaw, 1);
    }

    [AvaloniaFact]
    public async Task PhotosComeFromTheTrayPagesAreDraggedInTheFilmstripAndFontFilesJoinTheProject()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var page = m.OpenPage!;
        // A photo nobody placed yet: added to the library, so the tray offers it.
        t.Answers.PickedMedia.Enqueue([SyntheticPhoto.Write(t.File("Camera"), "DSC04901.JPG", SyntheticPhoto.Jpeg(400, 200, SKColors.Teal))]);
        await m.AddPhotosAsync();
        m.Refresh();
        Probe.Layout();
        var spare = m.Workspace!.Document.Library.Single(x => x.Name == "DSC04901.JPG");
        Assert.Contains(spare, m.TrayPhotos());
        Assert.Contains(Probe.All<Button>(t.Window), b => Avalonia.Automation.AutomationProperties.GetName(b) == m.Strings.Format("TrayPhoto", "DSC04901.JPG"));

        // Onto the page: a new photo in its shape; onto a frame: that frame shows it.
        var count = m.OpenPage!.Elements.Count;
        Assert.True(m.PlacePhoto(spare.Id.Value, null, 100, 80));
        var added = m.OpenPage!.Elements.OfType<PhotoElement>().Single(e => e.Media == spare.Id);
        Assert.Equal(count + 1, m.OpenPage.Elements.Count);
        Assert.Equal(2, added.Frame.Width / added.Frame.Height, 2);
        Assert.True(m.Workspace.Bus.Undo().Succeeded);
        var target = m.OpenPage!.Elements.OfType<PhotoElement>().First();
        Assert.True(m.PlacePhoto(spare.Id.Value, target.Id.Value, 0, 0));
        Assert.Equal(spare.Id, m.OpenPage!.Elements.OfType<PhotoElement>().First(e => e.Id == target.Id).Media);
        Assert.DoesNotContain(spare, m.TrayPhotos());

        // Dragging in the filmstrip: the open page goes first.
        var pages = m.OpenProduction!.Pages;
        Assert.True(m.MovePageBefore(page.Id.Value, pages[0].Id.Value));
        Assert.Equal(page.Id, m.OpenProduction!.Pages[0].Id);
        Assert.True(m.MovePageBefore(page.Id.Value, null));
        Assert.Equal(page.Id, m.OpenProduction!.Pages[^1].Id);

        // A font file: its bytes go into the project, and the chooser lists it with the computer's fonts.
        var file = t.File("Fonts/Handwriting.ttf");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.Copy(Path.Combine(Jourfin.Tests.Format.FormatSupport.Root, "assets", "fonts", "Caveat-Regular.ttf"), file);
        t.Answers.FontFile = file;
        Assert.Equal("Caveat", await m.AddFontFileAsync());
        Assert.Single(m.Workspace!.Document.Fonts);
        Assert.Equal(FontOrigin.User, m.Workspace.Document.Fonts[0].Origin);
        Assert.Contains("Caveat", m.FontFamilies().Bundled);
        Assert.True(m.Workspace.Bus.Undo().Succeeded);
        Assert.Empty(m.Workspace.Document.Fonts);
    }

    [AvaloniaFact]
    public async Task AStreetMapAsksBeforeItsServerIsUsedAndAMapTiltsFromTheInspector()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        var requests = 0;
        m.MapHttp = () => new HttpClient(new CountingHandler(() => requests++));
        var page = m.OpenPage!;
        var map = new MapElement { Id = Id<Element>.New(), Frame = new Rect(10, 10, 100, 60), Style = "jourfin.maps.outline", Region = new MapRegion(false, 0, new Jourfin.Core.Model.GeoBounds(36.72, 139.46, 36.76, 139.52)) };
        Assert.True(m.Run(new AddElement(page.Id, map)));
        m.SelectElement(map.Id.Value);
        Probe.Layout();
        var style = Probe.All<ComboBox>(t.Window).Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == m.Strings["Field.MapStyle"]);

        // Declined: the map keeps its style, and no server hears of it.
        t.Answers.Confirms.Enqueue(false);
        style.SelectedItem = "jourfin.maps.street";
        Probe.Layout();
        Assert.Equal("jourfin.maps.outline", m.OpenPage!.Elements.OfType<MapElement>().Single().Style);
        Assert.False(m.OutputMapEnabled);
        Assert.Equal(0, requests);

        // Agreed: the switch is on and the map is a street map.
        style = Probe.All<ComboBox>(t.Window).Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == m.Strings["Field.MapStyle"]);
        t.Answers.Confirms.Enqueue(true);
        style.SelectedItem = "jourfin.maps.street";
        await Probe.Until(() => m.OpenPage!.Elements.OfType<MapElement>().Single().Style == "jourfin.maps.street", 4000);
        Assert.True(m.OutputMapEnabled);

        // Tilting from the inspector: one switch, then direction, tilt and lift as numbers.
        var tilted = Probe.All<ToggleSwitch>(t.Window).Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == m.Strings["Field.Tilted"]);
        tilted.IsChecked = true;
        Probe.Layout();
        Assert.Equal(MapViewMode.Tilted, m.OpenPage!.Elements.OfType<MapElement>().Single().View!.Mode);
        var bearing = Probe.All<NumericUpDown>(t.Window).Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == m.Strings["Field.Bearing"]);
        bearing.Value = 120;
        Probe.Layout();
        Assert.Equal(120, m.OpenPage!.Elements.OfType<MapElement>().Single().View!.Bearing);
        Assert.True(m.OpenPage.Edited);
    }

    private sealed class CountingHandler(Action counted) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            counted();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        }
    }

    [AvaloniaFact]
    public async Task ACalendarGetsItsMonthsPhotosByHandSpreadsThemAndKeepsThemAcrossLayouts()
    {
        using var t = await DraftAsync();
        var m = t.Model;
        t.Answers.NewOutputs.Enqueue(new NewOutputDraft("calendar", "Our year"));
        await m.NewOutputAsync();
        Probe.Layout();
        var calendar = m.OpenCalendar!;
        Assert.Equal(13, calendar.Pages.Count);
        Assert.Equal("jourfin.pages.calendar-cover", calendar.Pages[0].Template);

        // The month strip and its tray: Enter on a photo gives it to the open page's month.
        var january = calendar.Pages[1];
        m.OpenPageInEditor(january.Id.Value);
        Probe.Layout();
        var photo = m.CalendarCandidates()[0];
        var tile = Probe.All<Button>(t.Window).First(b => Avalonia.Automation.AutomationProperties.GetName(b) == m.Strings.Format("TrayPhoto", photo.Name));
        tile.Focus();
        Key(t, Avalonia.Input.Key.Enter, PhysicalKey.Enter);
        Assert.Equal([photo.Id], m.CalendarPhotos()[january.Month!.Value]);
        Assert.Contains(Probe.All<Button>(t.Window), b => Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(january.Month!.Value.OnDayOfMonth(1).ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo(m.OpenCalendar!.Calendar!.Locale)), StringComparison.Ordinal) == true);

        // Spreading the six photos gives each of the first six months one; one undo step takes it back.
        Assert.True(m.SpreadOverMonths());
        var spread = m.CalendarPhotos();
        Assert.Equal(6, spread.Values.Sum(v => v.Count));
        Assert.True(m.Workspace!.Bus.Undo().Succeeded);
        Assert.Equal([photo.Id], m.CalendarPhotos()[january.Month!.Value]);
        Assert.True(m.Workspace.Bus.Redo().Succeeded);

        // Week pages and back keep every month's photos.
        var before = m.CalendarPhotos().ToDictionary(x => x.Key, x => x.Value.ToList());
        Assert.True(m.SetCalendar(c => c with { Layout = CalendarLayout.Week, WeekNumbers = true }));
        Assert.True(m.OpenCalendar!.Pages.Count > 50);
        Assert.True(m.SetCalendar(c => c with { Layout = CalendarLayout.Month }));
        Assert.Equal(13, m.OpenCalendar!.Pages.Count);
        foreach (var (month, list) in before) Assert.Equal(list, m.CalendarPhotos()[month]);
        Assert.True(m.OpenCalendar.Calendar!.WeekNumbers);
    }
}
