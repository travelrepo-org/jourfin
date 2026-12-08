using System.IO.Compression;
using Jourfin.Application.Calendars;
using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Application.Templates;
using Jourfin.Application.Trips;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Infrastructure;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using Jourfin.Tests.Media;
using Jourfin.Tests.Trips;
using Jourfin.Trip;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Tests.Templates;

/// <summary>
/// The fixture <c>every-template</c> (PROJECT_FORMAT §8, T12): the sample trip linked into a portable project with six
/// small photos, a photo book with a page from each book template, and two calendars that between them use every
/// calendar template (upright in German with Monday weeks and week numbers, landscape in English with Sunday weeks).
/// <c>JOURFIN_UPDATE_FIXTURES=1</c> writes it again; otherwise this checks a fresh build uses the same templates.
/// </summary>
public sealed class EveryTemplateFixture
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    [Fact]
    public async Task EveryBuiltInPageTemplateIsUsedOnceInTheFixture()
    {
        using var temp = new TempFolder();
        var trip = Path.Combine(temp.Path, "Spring in Japan");
        await TripFixtures.SpringInJapanAsync(trip, TestContext.Current.CancellationToken);
        var file = temp.File("every-template.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Spring in Japan", StorageMode.Portable, Clock)).Value!;
        using (workspace)
        {
            using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
            Assert.True((await new TripLinks(workspace, Clock, new TripReader(TripFixtures.Backend)).LinkAsync(trip, TestContext.Current.CancellationToken)).Applied);
            var colours = new[] { SKColors.Teal, SKColors.Coral, SKColors.SteelBlue, SKColors.Goldenrod, SKColors.OliveDrab, SKColors.Plum };
            var files = colours.Select((c, i) => SyntheticPhoto.Write(Path.Combine(temp.Path, "camera"), $"DSC0{4800 + i}.JPG", SyntheticPhoto.Jpeg(i % 3 == 2 ? 40 : 60, i % 3 == 2 ? 60 : 40, c))).ToList();
            await new MediaImport(workspace, cache).ImportAsync(files, cancellation: TestContext.Current.CancellationToken);
            var photos = workspace.Document.Library.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
            var chapter = workspace.Document.Storyboard.Chapters[1];
            Assert.True(workspace.Execute(new SetChapterMedia(chapter.Id, [.. photos.Select(p => p.Id)])).Succeeded);
            var catalog = TemplateCatalog.BuiltIn;

            // The book: one page from each book template.
            var book = new Production { Id = Id<Production>.New(), Kind = ProductionKind.PhotoBook, Title = "Spring in Japan", Preset = "jourfin.presets.a4-landscape", Unit = PageUnit.Millimetres, PageSize = new Size(297, 210), BleedMm = 3 };
            Assert.True(workspace.Execute(new AddProduction(book)).Succeeded);
            foreach (var template in catalog.All("page").Select(t => catalog.Page(t.Id)!).Where(t => !t.Tags.Contains("calendar")).OrderBy(t => t.Id, StringComparer.Ordinal))
            {
                var whole = template.Tags.Contains("cover") || template.Id.EndsWith("summary", StringComparison.Ordinal);
                var page = new Page { Id = Id<Page>.New(), Chapter = whole ? null : chapter.Id };
                var built = PageLayouts.Build(catalog, workspace.Document, workspace.Document.Productions.First(p => p.Id == book.Id), page, template.Id, photos.Take(3).ToList())!.Page;
                Assert.True(workspace.Execute(new AddPage(book.Id, built)).Succeeded);
            }

            // The calendars: months, weeks and the wide sheets.
            var upright = new Production
            {
                Id = Id<Production>.New(),
                Kind = ProductionKind.Calendar,
                Title = "Unser Jahr",
                Preset = "jourfin.presets.calendar-a4-portrait",
                Unit = PageUnit.Millimetres,
                PageSize = new Size(210, 297),
                BleedMm = 3,
                Calendar = new CalendarSettings(new YearMonth(2028, 1), 2, CalendarLayout.Month, IsoDayOfWeek.Monday, "de") { WeekNumbers = true }
            };
            var wide = new Production
            {
                Id = Id<Production>.New(),
                Kind = ProductionKind.Calendar,
                Title = "Our year",
                Preset = "jourfin.presets.calendar-a4-landscape",
                Unit = PageUnit.Millimetres,
                PageSize = new Size(297, 210),
                BleedMm = 3,
                Calendar = new CalendarSettings(new YearMonth(2028, 4), 1, CalendarLayout.Month, IsoDayOfWeek.Sunday, "en")
            };
            foreach (var calendar in new[] { upright, wide })
            {
                Assert.True(workspace.Execute(new AddProduction(calendar)).Succeeded);
                var months = calendar.Calendar!.AllMonths.ToList();
                var chosen = CalendarPages.Spread([.. photos.Take(months.Count * 2).Select(p => p.Id)], months);
                Assert.True(workspace.Execute(new SetProductionPages(calendar.Id, CalendarPages.Build(catalog, workspace.Document, calendar, chosen, photos[^1].Id))).Succeeded);
                var now = workspace.Document.Productions.First(p => p.Id == calendar.Id);
                var week = CalendarPages.Weeks(months[0], calendar.Calendar.WeekStart, first: true)[0];
                var weekPage = PageLayouts.Build(catalog, workspace.Document, now, new Page { Id = Id<Page>.New(), Month = months[0], Week = week }, CalendarPages.WeekTemplate(calendar), [photos[1]])!.Page;
                var grid = weekPage.Elements.OfType<CalendarGridElement>().Single();
                weekPage = weekPage with { Elements = weekPage.Elements.Replace(e => e.Id == grid.Id, _ => grid with { Marks = [new CalendarMark(week.PlusDays(2), "Sam")] }) };
                Assert.True(workspace.Execute(new AddPage(calendar.Id, weekPage)).Succeeded);
            }
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
        }

        var used = (await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document!.Productions.SelectMany(p => p.Pages).Select(p => p.Template).OfType<string>().ToHashSet();
        Assert.Equal(TemplateCatalog.BuiltIn.All("page").Select(t => t.Id).ToHashSet(), used);

        var folder = Path.Combine(FormatSupport.Root, "tests", "fixtures", "every-template");
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_FIXTURES") == "1")
        {
            // The trip folder of whoever wrote the fixture is no part of it; pictures are copied as they are.
            foreach (var old in Directory.EnumerateFileSystemEntries(folder).Where(e => Path.GetFileName(e) != "README.md"))
            {
                if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
                else File.Delete(old);
            }
            using var archive = ZipFile.OpenRead(file);
            foreach (var entry in archive.Entries.Where(e => e.FullName != "mimetype" && !e.FullName.EndsWith('/')))
            {
                var target = Path.Combine(folder, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (!entry.FullName.EndsWith(".yaml", StringComparison.Ordinal))
                {
                    entry.ExtractToFile(target, overwrite: true);
                    continue;
                }
                using var reader = new StreamReader(entry.Open());
                File.WriteAllText(target, reader.ReadToEnd().Replace(Path.GetFullPath(trip), "/home/alex/Trips/Spring in Japan", StringComparison.Ordinal));
            }
            return;
        }
        Assert.True(File.Exists(Path.Combine(folder, "jourfin.yaml")), "Run with JOURFIN_UPDATE_FIXTURES=1 to write the fixture.");
        var fixture = temp.File("fixture.jourfin");
        FormatSupport.Pack(folder, fixture);
        var expected = (await Jourfin.Format.Container.ProjectFile.OpenAsync(fixture, TestContext.Current.CancellationToken)).Document!;
        Assert.Equal(used, expected.Productions.SelectMany(p => p.Pages).Select(p => p.Template).OfType<string>().ToHashSet());
        Assert.Equal([ProductionKind.PhotoBook, ProductionKind.Calendar, ProductionKind.Calendar], expected.Productions.Select(p => p.Kind));
        Assert.Equal(6, expected.Library.Count);
    }
}
