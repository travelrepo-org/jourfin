using Jourfin.Application.Calendars;
using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Application.Story;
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

namespace Jourfin.Tests.Outputs;

/// <summary>
/// The 1.0 acceptance in small (ROADMAP, T12): photos with no dates, no places and no trip become a book and a calendar,
/// each exported as a PDF and drawn page by page as its reference; and the calendars of <c>every-template</c> render as
/// their references, page by page.
/// </summary>
public sealed class FreeOrderTests
{
    private static async Task<(TempFolder Temp, ProjectWorkspace Workspace, MediaCache Cache)> Open(string fixture)
    {
        var temp = new TempFolder();
        var file = temp.File(fixture + ".jourfin");
        FormatSupport.Pack(Path.Combine(Conformance.ConformanceSuite.Fixtures, fixture), file);
        var workspace = (await ProjectWorkspace.OpenAsync(file, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 11, 1, 9, 0)), cancellation: TestContext.Current.CancellationToken)).Value!;
        return (temp, workspace, new MediaCache(Path.Combine(temp.Path, "cache")));
    }

    private static void PagesMatch(ProjectWorkspace workspace, Exports exports, Production production, string name)
    {
        var context = new PageRenderContext
        {
            Project = workspace.Document,
            Production = production,
            Theme = TemplateCatalog.BuiltIn.For(workspace.Document.Templates).ThemeFor(workspace.Document, production),
            Templates = TemplateCatalog.BuiltIn.For(workspace.Document.Templates),
            Images = exports.Pictures,
        };
        for (var i = 0; i < production.Pages.Count; i++)
        {
            var (bitmap, problems) = PageRenderer.Render(context, production.Pages[i], 300);
            using (bitmap)
            {
                Assert.DoesNotContain(problems, p => p.Code != "text.overflow");
                RenderSupport.Matches(bitmap, $"{name}/page-{i + 1:00}");
            }
        }
    }

    [Fact]
    public async Task ScansWithoutDatesPlacesOrATripBecomeABookAndACalendarExportedAsTheirReferences()
    {
        var (temp, workspace, cache) = await Open("no-times");
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        Assert.Empty(workspace.Document.TripSnapshots);
        Assert.All(workspace.Document.Library, m => Assert.True(m.Taken is null && m.Position is null));
        using var exports = new Exports(workspace, cache, null, TemplateCatalog.BuiltIn);

        // The book: the first draft in the person's order, nothing asked about time or place.
        var (commands, bookId) = FirstDraft.Build(TemplateCatalog.BuiltIn, workspace.Document, workspace.Document.Productions.FirstOrDefault(p => p.Kind == ProductionKind.PhotoBook)?.Id, "Odds and ends");
        Assert.True(workspace.Execute(new CommandGroup("Command.BuildDraft", commands)).Succeeded);
        var book = workspace.Document.Productions.Single(p => p.Id == bookId);
        Assert.NotEmpty(book.Pages);
        var found = exports.Prepare(book.Id, new OutputOptions());
        Assert.All(found.Where(d => d.Severity == Severity.Error), d => Assert.Equal("output.low-resolution", d.Code));
        var bookPdf = await exports.ExportAsync(book.Id, new OutputOptions(), temp.File("book.pdf"), force: true, cancellation: TestContext.Current.CancellationToken);
        Assert.True(new FileInfo(bookPdf.Value![0]).Length > 0);
        PagesMatch(workspace, exports, book, "free-order/book");

        // The calendar: the person picks the year and spreads the scans by hand.
        var calendar = new Production
        {
            Id = Id<Production>.New(),
            Kind = ProductionKind.Calendar,
            Title = "Odds and ends",
            Preset = "jourfin.presets.calendar-square-30",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(300, 300),
            Calendar = new CalendarSettings(new YearMonth(2028, 1), 3, CalendarLayout.Month, IsoDayOfWeek.Monday, "en"),
        };
        Assert.True(workspace.Execute(new AddProduction(calendar)).Succeeded);
        var months = calendar.Calendar!.AllMonths.ToList();
        var pages = CalendarPages.Build(TemplateCatalog.BuiltIn, workspace.Document, calendar, CalendarPages.Spread([.. workspace.Document.Library.Select(m => m.Id)], months), null);
        Assert.True(workspace.Execute(new SetProductionPages(calendar.Id, pages)).Succeeded);
        calendar = workspace.Document.Productions.Single(p => p.Id == calendar.Id);
        var calendarPdf = await exports.ExportAsync(calendar.Id, new OutputOptions(), temp.File("calendar.pdf"), force: true, cancellation: TestContext.Current.CancellationToken);
        Assert.True(new FileInfo(calendarPdf.Value![0]).Length > 0);
        PagesMatch(workspace, exports, calendar, "free-order/calendar");
    }

    [Fact]
    public async Task TheCalendarsOfEveryTemplateRenderPageByPageAsTheirReferences()
    {
        var (temp, workspace, cache) = await Open("every-template");
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        using var exports = new Exports(workspace, cache, null, TemplateCatalog.BuiltIn);
        var calendars = workspace.Document.Productions.Where(p => p.Kind == ProductionKind.Calendar).ToList();
        Assert.Equal(2, calendars.Count);
        PagesMatch(workspace, exports, calendars[0], "every-template/calendar-de");
        PagesMatch(workspace, exports, calendars[1], "every-template/calendar-en");
    }
}
