using System.Globalization;
using Jourfin.Application.Projects;
using Jourfin.Application.Templates;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format.Container;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using NodaTime;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Templates;

/// <summary>Templates (T01, TEMPLATES.md): expressions, the layout resolver, the built-in set, the user folder, embedding.</summary>
public sealed class TemplateTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    private static BindingScope Scope(params (string Name, object? Value)[] values) =>
        new(values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal), English);

    // ---- expressions ----

    [Fact]
    public void ExpressionsResolveNamesFunctionsAndTexts()
    {
        var scope = Scope(("chapter.title", "Nikko"), ("chapter.day_number", 3d), ("chapter.date", new LocalDate(2027, 4, 5)),
            ("trip.people", new List<string> { "Alex", "Sam" }), ("stats.distance_total_km", 23.4), ("gap", "6mm"));
        Assert.Equal("Day 3 · Nikko", Expressions.Interpolate("Day {{chapter.day_number}} · {{chapter.title}}", scope));
        Assert.Equal("5 April", Expressions.Interpolate("{{format_date(chapter.date, 'd MMMM')}}", scope));
        Assert.Equal("NIKKO", Expressions.Interpolate("{{upper(chapter.title)}}", scope));
        Assert.Equal("Alex & Sam", Expressions.Interpolate("{{join(trip.people, ' & ')}}", scope));
        Assert.Equal("2", Expressions.Interpolate("{{count(trip.people)}}", scope));
        Assert.Equal("23 km", Expressions.Interpolate("{{km(stats.distance_total_km)}}", scope));
        Assert.Equal(3d, Expressions.Value("{{chapter.day_number}}", scope));
        Assert.Equal("", Expressions.Interpolate("{{trip.title}}", scope));
        Assert.Equal(["chapter.title", "gap"], Expressions.Names("{{upper(chapter.title)}} {{gap}} {{'x'}}").ToList());
        Assert.Throws<TemplateExpressionException>(() => Expressions.Evaluate("loop(trip.people)", scope));
        Assert.Throws<TemplateExpressionException>(() => Expressions.Interpolate("{{chapter.title", scope));
        Assert.False(Expressions.Truthy("false"));
        Assert.True(Expressions.Truthy(new List<string> { "Alex" }));
    }

    // ---- layout ----

    private static LayoutTemplate Grid(string margin, string gap, string[] columns, string[] rows, params (string Id, string Element, GridArea Area)[] slots) =>
        new(columns, rows, gap, margin, "10mm", [.. slots.Select(s => new SlotTemplate(s.Id, s.Element, s.Area, null, null, new YamlDotNet.RepresentationModel.YamlMappingNode()))]);

    [Fact]
    public void AGridSharesItsSpaceByFractionsAfterGapsAndMargins()
    {
        var layout = Grid("12mm", "6mm", ["1fr", "2fr"], ["1fr"], ("a", "photo", new GridArea(1, 1, 1, 1)), ("b", "photo", new GridArea(2, 1, 1, 1)));
        var slots = LayoutResolver.Resolve(layout, new PageGeometry(new Size(297, 210), PageUnit.Millimetres), BindingScope.Empty);
        // 297 − 24 margin − 6 gap = 267 to share 1 : 2.
        Assert.Equal(new Rect(12, 12, 89, 186), slots[0].Frame);
        Assert.Equal(new Rect(107, 12, 178, 186), slots[1].Frame);
    }

    [Fact]
    public void TheBindingSideOfASpreadGetsTheGutterAndFullBleedSlotsReachIntoTheBleed()
    {
        var layout = Grid("10mm", "0", ["1fr"], ["1fr"], ("a", "photo", new GridArea(1, 1, 1, 1)));
        var right = LayoutResolver.Resolve(layout, new PageGeometry(new Size(210, 210), PageUnit.Millimetres, 3, PageSide.Right), BindingScope.Empty)[0].Frame;
        var left = LayoutResolver.Resolve(layout, new PageGeometry(new Size(210, 210), PageUnit.Millimetres, 3, PageSide.Left), BindingScope.Empty)[0].Frame;
        Assert.Equal(20, right.X);
        Assert.Equal(10, left.X);
        Assert.Equal(180, left.Width);

        var cover = TemplateCatalog.BuiltIn.Page("jourfin.pages.cover")!;
        var photo = LayoutResolver.Resolve(cover.Layout, new PageGeometry(new Size(297, 210), PageUnit.Millimetres, 3), BindingScope.Empty.With(Bindings.Parameters(cover, [])))[0];
        Assert.Equal(new Rect(-3, -3, 303, 216), photo.Frame);
    }

    [Fact]
    public void LengthsConvertToThePagesUnit()
    {
        var mm = new PageGeometry(new Size(297, 210), PageUnit.Millimetres);
        var px = new PageGeometry(new Size(1920, 1080), PageUnit.Pixels);
        Assert.Equal(25.4, LayoutResolver.Length("72pt", mm, 297), 6);
        Assert.Equal(96, LayoutResolver.Length("25.4mm", px, 1920), 6);
        Assert.Equal(960, LayoutResolver.Length("50%", px, 1920), 6);
        Assert.Equal(12, LayoutResolver.Length("12", mm, 297), 6);
    }

    // ---- the built-in set ----

    private static readonly TripSnapshot Snapshot = new()
    {
        Id = IdOf<TripLink>(4),
        Title = "Spring in Japan",
        Start = new LocalDate(2027, 4, 1),
        End = new LocalDate(2027, 4, 9),
        Zone = "Asia/Tokyo",
        People = [new TripPerson(Guid.CreateVersion7(), "Alex"), new TripPerson(Guid.CreateVersion7(), "Sam")],
    };

    public static TheoryData<string> PageTemplates => [.. TemplateCatalog.BuiltIn.All("page").Select(p => p.Id)];

    [Theory]
    [MemberData(nameof(PageTemplates))]
    public void EveryBuiltInPageResolvesForEachAspectWithAndWithoutATrip(string id)
    {
        var template = TemplateCatalog.BuiltIn.Page(id)!;
        Assert.Empty(TemplateChecks.Check(TemplateCatalog.BuiltIn.Get(id)!));
        Assert.Equal(["de", "en"], template.Names.Keys.Order(StringComparer.Ordinal));
        foreach (var withTrip in new[] { true, false })
        {
            var project = withTrip ? Japan() with { TripSnapshots = [Snapshot] } : Japan() with { Trips = [], TripSnapshots = [], Storyboard = new Storyboard([.. Japan().Storyboard.Chapters.Select(c => c with { Trip = null })]) };
            foreach (var language in new[] { "en", "de" })
            {
                project = project with { Language = language };
                var production = project.Productions[0];
                foreach (var (w, h) in template.Aspects)
                {
                    var sized = production with { PageSize = new Size(297, 297 * h / w), Pages = [] };
                    var page = new Page { Id = IdOf<Page>(99), Chapter = project.Storyboard.Chapters[0].Id };
                    var built = PageLayouts.Build(TemplateCatalog.BuiltIn, project with { Productions = [sized] }, sized, page, id, project.Library)!;
                    Assert.Empty(built.Problems);
                    Assert.All(built.Page.Elements, e => Assert.True(e.Frame.Width > 0 && e.Frame.Height > 0, $"{id} {e.Slot} {e.Frame}"));
                    Assert.All(built.Page.Elements.OfType<TextElement>(), t => Assert.DoesNotContain("{{", t.ResolvedText ?? "", StringComparison.Ordinal));
                    if (template.FillFrom != "none" && template.Layout.Photos > 0) Assert.NotEmpty(built.Placed);
                }
            }
        }
    }

    [Fact]
    public void TheChapterOpenerSaysTheDayInTheProjectsLanguageAndFallsBackWithoutATrip()
    {
        var project = Japan() with { TripSnapshots = [Snapshot] };
        var production = project.Productions[0];
        var page = new Page { Id = IdOf<Page>(99), Chapter = project.Storyboard.Chapters[0].Id };
        string Day(Project p) => PageLayouts.Build(TemplateCatalog.BuiltIn, p, production, page, "jourfin.pages.chapter-opener", p.Library)!.Page.Elements.OfType<TextElement>().Single(t => t.Slot == "day").ResolvedText!;
        Assert.Equal("Day 3 · Saturday, 3 April", Day(project));
        Assert.Equal("Tag 3 · Samstag, 3. April", Day(project with { Language = "de" }));
        Assert.Equal("", Day(Japan()));
        var title = PageLayouts.Build(TemplateCatalog.BuiltIn, project, production, page, "jourfin.pages.chapter-opener", project.Library)!.Page.Elements.OfType<TextElement>().Single(t => t.Slot == "title");
        Assert.Equal("Kyoto", title.ResolvedText);
    }

    [Fact]
    public void ThePhotosPageTakesTheVariantForThePhotosItHasAndRebuildingKeepsWhatThePersonChose()
    {
        var project = Japan();
        var production = project.Productions[0];
        var photos = project.Library.Where(m => m.Kind == MediaKind.Photo).ToList();
        var page = new Page { Id = IdOf<Page>(99) };
        var three = PageLayouts.Build(TemplateCatalog.BuiltIn, project, production, page, "jourfin.pages.photos", photos.Take(3).ToList())!;
        Assert.Equal(3, three.Page.Elements.OfType<PhotoElement>().Count());
        // The person swaps the second photo and crops it; a rebuild keeps both and the ids.
        var second = three.Page.Elements.OfType<PhotoElement>().ElementAt(1);
        var changed = three.Page with { Elements = [.. three.Page.Elements.Select(e => e.Id == second.Id ? second with { Media = photos[3].Id, Crop = new Rect(0.1, 0, 0.8, 1) } : e)] };
        var again = PageLayouts.Build(TemplateCatalog.BuiltIn, project, production, changed, "jourfin.pages.photos", photos)!;
        var kept = again.Page.Elements.OfType<PhotoElement>().Single(e => e.Id == second.Id);
        Assert.Equal((photos[3].Id, new Rect(0.1, 0, 0.8, 1)), (kept.Media!.Value, kept.Crop));
        Assert.Equal(three.Page.Elements.Select(e => e.Id), again.Page.Elements.Select(e => e.Id));
    }

    // ---- where templates come from ----

    private static void Copy(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    [Fact]
    public void AUserTemplateAppearsOnReloadAndWinsOverABuiltInOneOfTheSameId()
    {
        using var temp = new TempFolder();
        var catalog = new TemplateCatalog(null, temp.Path);
        Assert.Equal(TemplateOrigin.BuiltIn, catalog.Get("jourfin.pages.text")!.Origin);
        var mine = Path.Combine(temp.Path, "my-text");
        Copy(Path.Combine(FormatSupport.Root, "templates", "pages", "text"), mine);
        File.WriteAllText(Path.Combine(mine, "template.yaml"), File.ReadAllText(Path.Combine(mine, "template.yaml")).Replace("version: 1", "version: 2", StringComparison.Ordinal).Replace("Text page", "My text page", StringComparison.Ordinal));
        Assert.Equal(TemplateOrigin.BuiltIn, catalog.Get("jourfin.pages.text")!.Origin);
        catalog.Reload();
        var text = catalog.Page("jourfin.pages.text")!;
        Assert.Equal((2, "My text page"), (text.Version, text.Name("en")));
    }

    [Fact]
    public async Task ATemplateAPageUsesTravelsWithTheFileAndItsPinnedVersionWinsUntilUpdated()
    {
        using var temp = new TempFolder();
        var file = temp.File("book.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Spring in Japan", StorageMode.Portable, new Jourfin.Tests.Desktop.FixedClock(Created))).Value!;
        var production = new Production { Id = IdOf<Production>(30), Kind = ProductionKind.PhotoBook, Title = "Spring in Japan", Unit = PageUnit.Millimetres, PageSize = new Size(297, 210), Preset = "jourfin.presets.a4-landscape" };
        using (workspace)
        {
            Assert.True(workspace.Execute(new AddProduction(production)).Succeeded);
            var page = PageLayouts.Build(workspace.ProjectTemplates, workspace.Document, workspace.Document.Productions[0], new Page { Id = IdOf<Page>(40) }, "jourfin.pages.text", [])!.Page;
            Assert.True(workspace.Execute(new AddPage(production.Id, page)).Succeeded);
            Assert.Equal(["jourfin.presets.a4-landscape", "jourfin.pages.text"], workspace.Document.Templates.Select(t => t.Id).Order(StringComparer.Ordinal).Reverse());
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
        }
        Assert.Contains("templates/jourfin.pages.text/template.yaml", FormatSupport.Entries(file).Keys);

        // A newer version in the user folder does not change the project's copy until it is updated.
        var folder = temp.File("templates");
        var mine = Path.Combine(folder, "text");
        Copy(Path.Combine(FormatSupport.Root, "templates", "pages", "text"), mine);
        File.WriteAllText(Path.Combine(mine, "template.yaml"), File.ReadAllText(Path.Combine(mine, "template.yaml")).Replace("version: 1", "version: 2", StringComparison.Ordinal));
        var reopened = (await ProjectWorkspace.OpenAsync(file, new Jourfin.Tests.Desktop.FixedClock(Created), cancellation: TestContext.Current.CancellationToken)).Value!;
        using (reopened)
        {
            reopened.Templates = new TemplateCatalog(null, folder);
            Assert.Equal((TemplateOrigin.Project, 1), (reopened.ProjectTemplates.Get("jourfin.pages.text")!.Origin, reopened.ProjectTemplates.Get("jourfin.pages.text")!.Version));
            Assert.True(reopened.Execute(PageLayouts.Update(reopened.Templates, reopened.Document, "jourfin.pages.text")!).Succeeded);
            Assert.Equal(2, reopened.Document.Templates.Single(t => t.Id == "jourfin.pages.text").Version);
            // Removing the page drops the template it no longer needs.
            Assert.True(reopened.Execute(new RemovePage(IdOf<Page>(40))).Succeeded);
            Assert.DoesNotContain(reopened.Document.Templates, t => t.Id == "jourfin.pages.text");
            reopened.Bus.Undo();
            Assert.Contains(reopened.Document.Templates, t => t.Id == "jourfin.pages.text");
        }
    }

    // ---- checks ----

    [Fact]
    public void BrokenTemplatesAreNamedBySlotAndRule()
    {
        const string broken = """
            id: alex.pages.broken
            kind: page
            version: 1
            name: {en: Broken}
            aspects: ["3:2", "wide"]
            variants:
              - photos: 2
                layout:
                  grid: {columns: [1fr, 1fr], rows: [1fr]}
                  slots:
                    - {id: one, element: photo, area: {column: 1, row: 1}}
                    - {id: one, element: photo, area: {column: 3, row: 1}}
                    - {id: map, element: map, area: {column: 2, row: 1}, style: alex.maps.nowhere}
                    - {id: title, element: text, area: {column: 1, row: 1}, text: "{{chapter.title}} {{size}} {{loop(trip.people)}}"}
            """;
        var package = TemplatePackage.From(new Dictionary<string, string> { ["template.yaml"] = broken }, TemplateOrigin.User)!;
        var problems = TemplateChecks.Check(package).Select(p => (p.Code, p.Slot)).ToList();
        Assert.Contains(("template.aspect", null), problems);
        Assert.Contains(("template.slot-duplicate", "one"), problems);
        Assert.Contains(("template.area", "one"), problems);
        Assert.Contains(("template.map-style", "map"), problems);
        Assert.Contains(("template.parameter", "title"), problems);
        Assert.Contains(("template.expression", "title"), problems);
        Assert.Contains(("template.fallback", "title"), problems);
    }
}
