using Jourfin.Application.Projects;
using Jourfin.Application.Templates;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Tests.Format;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Templates;

/// <summary>
/// The fixture <c>embedded-templates</c> (PROJECT_FORMAT §5, T01): a photo book on A4 landscape with a text page someone
/// wrote and a trip summary, whose templates, preset and map style travel in <c>templates/</c>.
/// <c>JOURFIN_UPDATE_FIXTURES=1</c> writes it again; otherwise this checks a fresh project embeds the same.
/// </summary>
public sealed class TemplatesFixture
{
    [Fact]
    public async Task TheEmbeddedTemplatesFixtureEmbedsWhatAFreshProjectEmbeds()
    {
        using var temp = new TempFolder();
        var file = temp.File("embedded-templates.jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, "Spring in Japan", StorageMode.Portable, new Jourfin.Tests.Desktop.FixedClock(Created))).Value!;
        using (workspace)
        {
            var book = new Production
            {
                Id = IdOf<Production>(0x7001),
                Kind = ProductionKind.PhotoBook,
                Title = "Spring in Japan",
                Unit = PageUnit.Millimetres,
                PageSize = new Size(297, 210),
                BleedMm = 3,
                Preset = "jourfin.presets.a4-landscape",
            };
            Assert.True(workspace.Execute(new AddProduction(book)).Succeeded);
            var text = PageLayouts.Build(workspace.ProjectTemplates, workspace.Document, workspace.Document.Productions[0], new Page { Id = IdOf<Page>(0x7002) }, "jourfin.pages.text", [])!.Page;
            text = text with
            {
                Edited = true,
                // The heading and the body are grouped (gap round): they move together.
                Elements = [.. text.Elements.Select(e => e is TextElement { Slot: "heading" } t ? t with { Text = "Before we left", ResolvedText = "Before we left", Group = IdOf<Page>(0x7004).Value } : e is TextElement { Slot: "body" } ? e with { Group = IdOf<Page>(0x7004).Value } : e)],
            };
            Assert.True(workspace.Execute(new AddPage(book.Id, text)).Succeeded);
            var summary = PageLayouts.Build(workspace.ProjectTemplates, workspace.Document, workspace.Document.Productions[0], new Page { Id = IdOf<Page>(0x7003) }, "jourfin.pages.trip-summary", [])!.Page;
            Assert.True(workspace.Execute(new AddPage(book.Id, summary)).Succeeded);
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
        }
        var folder = Path.Combine(FormatSupport.Root, "tests", "fixtures", "embedded-templates");
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_FIXTURES") == "1")
        {
            Jourfin.Tests.Geo.ClocksFixture.Extract(file, folder);
            return;
        }
        Assert.True(File.Exists(Path.Combine(folder, "jourfin.yaml")), "Run with JOURFIN_UPDATE_FIXTURES=1 to write the fixture.");
        var fixture = temp.File("fixture.jourfin");
        FormatSupport.Pack(folder, fixture);
        var expected = (await Jourfin.Format.Container.ProjectFile.OpenAsync(fixture, TestContext.Current.CancellationToken)).Document;
        var fresh = (await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        Assert.Equal(["jourfin.maps.outline", "jourfin.pages.text", "jourfin.pages.trip-summary", "jourfin.presets.a4-landscape"], expected.Templates.Select(t => t.Id));
        Assert.Equal(expected.Templates, fresh.Templates);
        Assert.Equal(expected.Productions.Single().Pages.Select(p => (p.Template, p.Elements.Count)), fresh.Productions.Single().Pages.Select(p => (p.Template, p.Elements.Count)));
        Assert.Equal(2, expected.Productions.Single().Pages[0].Elements.Count(e => e.Group == IdOf<Page>(0x7004).Value));
        Assert.Equal(expected.Productions.Single().Pages[0].Elements.Select(e => e.Group), fresh.Productions.Single().Pages[0].Elements.Select(e => e.Group));
    }
}
