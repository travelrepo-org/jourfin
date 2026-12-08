using Jourfin.Application.Calendars;
using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Infrastructure;
using Jourfin.Rendering.Pages;
using Jourfin.RenderTests;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using NodaTime;

namespace Jourfin.Tests.Calendars;

/// <summary>The photo calendar (T11): month and week pages, chosen photos kept per month, and a calendar from photos with no dates at all.</summary>
public sealed class CalendarTests
{
    [Fact]
    public void WeeksCoverEveryDayOnceAndSpreadingIsEven()
    {
        // January 2028 starts on a Saturday: with Monday weeks the first page starts on 27 December 2027.
        var january = CalendarPages.Weeks(new YearMonth(2028, 1), IsoDayOfWeek.Monday, first: true);
        Assert.Equal(new LocalDate(2027, 12, 27), january[0]);
        var all = new CalendarSettings(new YearMonth(2028, 1), 12, CalendarLayout.Week, IsoDayOfWeek.Monday, "de").AllMonths
            .SelectMany((m, i) => CalendarPages.Weeks(m, IsoDayOfWeek.Monday, i == 0)).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        var days = all.SelectMany(w => Enumerable.Range(0, 7).Select(w.PlusDays)).ToHashSet();
        for (var d = new LocalDate(2028, 1, 1); d.Year == 2028; d = d.PlusDays(1)) Assert.Contains(d, days);

        var photos = Enumerable.Range(1, 14).Select(i => new Id<MediaItem>(new Guid($"0195f36c-4d2c-7000-8000-{i:x12}"))).ToList();
        var months = new CalendarSettings(new YearMonth(2028, 1), 12, CalendarLayout.Month, IsoDayOfWeek.Monday, "en").AllMonths.ToList();
        var spread = CalendarPages.Spread(photos, months);
        Assert.Equal([2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1], months.Select(m => spread[m].Count));
        Assert.Equal(photos, months.SelectMany(m => spread[m]));
    }

    [Fact]
    public async Task APileOfScansWithoutDatesBecomesAGermanCalendarFor2028WithWeekNumbersInMonthsAndWeeks()
    {
        using var temp = new TempFolder();
        var file = temp.File("no-times.jourfin");
        FormatSupport.Pack(Path.Combine(Conformance.ConformanceSuite.Fixtures, "no-times"), file);
        var workspace = (await ProjectWorkspace.OpenAsync(file, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 11, 1, 9, 0)), cancellation: TestContext.Current.CancellationToken)).Value!;
        using var _ = workspace;
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        Assert.All(workspace.Document.Library, m => Assert.Null(m.Taken));

        // The person picks the year and gives the photos to months by hand; nothing asks for a date.
        var calendar = new Production
        {
            Id = Id<Production>.New(),
            Kind = ProductionKind.Calendar,
            Title = "Unser Jahr",
            Preset = "jourfin.presets.calendar-a4-portrait",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(210, 297),
            BleedMm = 3,
            Calendar = new CalendarSettings(new YearMonth(2028, 1), 12, CalendarLayout.Month, IsoDayOfWeek.Monday, "de") { WeekNumbers = true },
        };
        Assert.True(workspace.Execute(new AddProduction(calendar)).Succeeded);
        var scans = workspace.Document.Library.Select(m => m.Id).ToList();
        var chosen = new Dictionary<YearMonth, List<Id<MediaItem>>>
        {
            [new YearMonth(2028, 1)] = [scans[0], scans[1]],
            [new YearMonth(2028, 2)] = [scans[2]],
        };
        var pages = CalendarPages.Build(TemplateCatalog.BuiltIn, workspace.Document, calendar, chosen, scans[0]);
        Assert.True(workspace.Execute(new SetProductionPages(calendar.Id, pages)).Succeeded);
        calendar = workspace.Document.Productions.Single(p => p.Id == calendar.Id);
        Assert.Equal(13, calendar.Pages.Count);
        Assert.Equal("Januar 2028", calendar.Pages[1].Elements.OfType<TextElement>().Single(e => e.Slot == "title").ResolvedText);
        Assert.Equal(chosen[new YearMonth(2028, 1)], CalendarPages.Photos(calendar)[new YearMonth(2028, 1)]);

        // The export goes through the book's PDF path and asks for nothing the photos do not have.
        using var exports = new Exports(workspace, cache, null, TemplateCatalog.BuiltIn);
        // The fixture's scans are tiny, so the only errors are about resolution; none is about time or place.
        var found = exports.Prepare(calendar.Id, new OutputOptions());
        Assert.All(found.Where(d => d.Severity == Severity.Error), d => Assert.Equal("output.low-resolution", d.Code));
        Assert.DoesNotContain(found, d => d.Code.Contains("time", StringComparison.Ordinal) || d.Code.Contains("date", StringComparison.Ordinal) || d.Code.Contains("position", StringComparison.Ordinal));
        var pdf = await exports.ExportAsync(calendar.Id, new OutputOptions(), temp.File("Unser Jahr.pdf"), force: true, cancellation: TestContext.Current.CancellationToken);
        Assert.Equal([temp.File("Unser Jahr.pdf")], pdf.Value);
        Assert.StartsWith("%PDF-1.7", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf.Value![0]))[..8], StringComparison.Ordinal);

        PageRenderContext Context(Production p) => new()
        {
            Project = workspace.Document,
            Production = p,
            Theme = TemplateCatalog.BuiltIn.Theme("jourfin.themes.calm")!,
            Templates = TemplateCatalog.BuiltIn,
            Images = exports.Pictures,
        };
        var (month, problems) = PageRenderer.Render(Context(calendar), calendar.Pages[1], 420);
        using (month)
        {
            Assert.Empty(problems);
            RenderSupport.Matches(month, "calendar/month-de-2028-01");
        }

        // Week pages, and back: each month keeps its photos.
        var weekly = calendar with { Calendar = calendar.Calendar! with { Layout = CalendarLayout.Week } };
        var weekPages = CalendarPages.Build(TemplateCatalog.BuiltIn, workspace.Document, weekly, CalendarPages.Photos(calendar), CalendarPages.CoverPhoto(calendar));
        weekly = weekly with { Pages = weekPages };
        Assert.Equal(new LocalDate(2027, 12, 27), weekly.Pages[1].Week);
        Assert.True(weekly.Pages.Count > 50);
        Assert.Equal(CalendarPages.Photos(calendar)[new YearMonth(2028, 1)], CalendarPages.Photos(weekly)[new YearMonth(2028, 1)]);
        Assert.Equal(CalendarPages.Photos(calendar)[new YearMonth(2028, 2)], CalendarPages.Photos(weekly)[new YearMonth(2028, 2)]);
        var (week, weekProblems) = PageRenderer.Render(Context(weekly), weekly.Pages[1], 420);
        using (week)
        {
            Assert.Empty(weekProblems);
            RenderSupport.Matches(week, "calendar/week-de-2027-12-27");
        }
        var back = calendar with { Pages = CalendarPages.Build(TemplateCatalog.BuiltIn, workspace.Document, calendar, CalendarPages.Photos(weekly), CalendarPages.CoverPhoto(weekly)) };
        Assert.Equal(calendar.Pages.Select(p => p.Id), back.Pages.Select(p => p.Id));
        foreach (var (m, list) in CalendarPages.Photos(calendar)) Assert.Equal(list, CalendarPages.Photos(back)[m]);
    }
}
