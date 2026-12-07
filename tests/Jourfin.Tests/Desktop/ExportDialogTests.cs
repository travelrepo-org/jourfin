using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Page = Jourfin.Core.Model.Page;
using Jourfin.Templates;

namespace Jourfin.Tests.Desktop;

/// <summary>The export dialog and the preset editor (T04).</summary>
public sealed class ExportDialogTests
{
    private static async Task<(TestWindow T, Production Book)> BookAsync()
    {
        var t = new TestWindow();
        await t.CreateAsync();
        t.Answers.NewOutputs.Enqueue(new NewOutputDraft("photobook", "Spring in Japan"));
        await t.Model.NewOutputAsync();
        var book = t.Model.Workspace!.Document.Productions.Single();
        var page = new Page
        {
            Id = Id<Page>.New(),
            Elements =
            [
                new TextElement { Id = Id<Element>.New(), Frame = new Rect(20, 20, 200, 30), Text = "Spring in Japan", Style = new TextStyle("Outfit", 600, 30, "@text") },
                new TextElement { Id = Id<Element>.New(), Frame = new Rect(1, 180, 100, 20), Text = "Kyoto, close to the edge", Style = new TextStyle("Plus Jakarta Sans", 400, 10, "@text") },
            ],
        };
        Assert.True(t.Model.Run(new AddPage(book.Id, page)));
        Probe.Layout();
        return (t, t.Model.Workspace!.Document.Productions.Single());
    }

    [AvaloniaFact]
    public async Task TheExportButtonExportsTheBookAndTheDialogListsItsProblems()
    {
        var (t, book) = await BookAsync();
        using var _ = t;
        var export = Probe.All<Button>(Probe.Host(t.Window, "Header")).First(b => Probe.Name(b)?.StartsWith("Export Spring in Japan", StringComparison.Ordinal) == true);
        Assert.True(export.IsEnabled);

        // Through the script: the session prepares, runs and writes the PDF next to the project.
        t.Answers.RunExports = true;
        await t.Model.ExportAsync();
        var session = Assert.Single(t.Answers.Exports);
        Assert.Equal(book.Id, session.Production.Id);
        Assert.Contains(session.Diagnostics, d => d.Code == "output.outside-safe-area");
        Assert.True(File.Exists(session.Target), session.Target);
        Assert.EndsWith("Spring in Japan.pdf", session.Target, StringComparison.Ordinal);

        // The real dialog: problems with their severity in words, the options, and Cancel.
        var dialog = t.Window.Dialogs.ExportAsync(t.Model.StartExport(book.Id.Value)!);
        Probe.Layout();
        var sheet = Probe.Sheet(t.Window);
        var texts = Probe.Texts(sheet).ToList();
        Assert.Contains("Export Spring in Japan", texts);
        Assert.Contains("A text on page 1 reaches outside the safe area and may be trimmed.", texts);
        Assert.Contains(Probe.All<Control>(sheet), c => Probe.Name(c)?.StartsWith("Warning: A text on page 1", StringComparison.Ordinal) == true);
        Assert.Contains("Screen version", texts);
        Assert.Contains("Remove location metadata", texts);
        Assert.True(Probe.Button(sheet, "Export").IsEnabled);
        Probe.Click(sheet, "Cancel");
        await dialog;
        Assert.Empty(t.Window.FindControl<Grid>("DialogLayer")!.Children);
    }

    [AvaloniaFact]
    public async Task APresetMadeInTheEditorIsSavedAsAFileAndOfferedEverywhere()
    {
        var (t, _) = await BookAsync();
        using var __ = t;
        var editor = t.Model.PresetsAsync();
        Probe.Layout();
        var sheet = Probe.Sheet(t.Window);
        Assert.Contains("A4 landscape", Probe.Texts(sheet));
        Assert.Contains("Built-in presets cannot change; duplicate one to make it yours.", Probe.Texts(sheet));
        var list = Probe.All<ListBox>(sheet).Single();
        list.SelectedItem = list.Items.OfType<Choice>().Single(c => c.Label == "A4 landscape");
        Probe.Layout();
        Probe.Click(Probe.Sheet(t.Window), "Duplicate");
        Probe.Layout();
        var id = PresetFiles.IdFor("A4 landscape (copy)");
        Assert.True(File.Exists(Path.Combine(t.Model.TemplatesFolder, id, "template.yaml")));
        var copy = t.Model.Templates.Preset(id)!;
        Assert.Equal((297.0, 210.0, 3.0), (copy.PageSize.Width, copy.PageSize.Height, copy.BleedMm));

        // Now it is the person's own: the fields can change, and Save writes them.
        sheet = Probe.Sheet(t.Window);
        var width = Probe.All<NumericUpDown>(sheet).First(n => Probe.Name(n) == "Width (mm)");
        Assert.True(width.IsEnabled);
        width.Value = 280;
        Probe.Click(sheet, "Save");
        Probe.Layout();
        Assert.Equal(280, t.Model.Templates.Preset(id)!.PageSize.Width);
        Probe.Click(Probe.Sheet(t.Window), "Close");
        await editor;
    }

    [Fact]
    public void PresetFilesRoundTripAndBadOnesAreRefused()
    {
        var folder = Path.Combine(Path.GetTempPath(), "jourfin-presets-" + Guid.NewGuid().ToString("N"));
        try
        {
            var preset = TemplateCatalog.BuiltIn.Preset("jourfin.presets.a4-landscape")! with
            {
                Id = PresetFiles.IdFor("Fotobuch Größe 30 × 30"),
                Names = new Dictionary<string, string> { ["de"] = "Fotobuch Größe 30 × 30", ["en"] = "Book 30 × 30" },
                PageSize = new Size(300, 300),
                SpineBaseMm = 4,
                SpinePerPageMm = 0.12,
                CoverWrapMm = 17,
                Notes = new Dictionary<string, string> { ["en"] = "Upload \"cover\" and pages separately." },
            };
            Assert.Equal("user.presets.fotobuch-grosse-30-30", preset.Id);
            var file = PresetFiles.Save(folder, preset);
            var read = new TemplateCatalog(null, folder).Preset(preset.Id)!;
            Assert.Equal(preset.Names, read.Names);
            Assert.Equal((preset.PageSize, preset.SpineBaseMm, preset.SpinePerPageMm, preset.CoverWrapMm), (read.PageSize, read.SpineBaseMm, read.SpinePerPageMm, read.CoverWrapMm));
            Assert.Equal(preset.Notes, read.Notes);
            Assert.Equal(4 + 0.12 * 40, read.SpineMm(40), 6);

            // An imported copy of a built-in preset becomes the person's own; a file that is no preset is refused.
            var shared = Path.Combine(folder, "shared.yaml");
            File.WriteAllText(shared, PresetFiles.Yaml(TemplateCatalog.BuiltIn.Preset("jourfin.presets.square-21")!));
            var (imported, problem) = PresetFiles.Import(folder, shared);
            Assert.Null(problem);
            Assert.StartsWith("user.presets.", imported!.Id, StringComparison.Ordinal);
            File.WriteAllText(shared, "id: x\nkind: theme\nversion: 1\n");
            Assert.Equal("preset.not-a-preset", PresetFiles.Import(folder, shared).Problem);
            Assert.Contains("preset.size", PresetFiles.Check(preset with { PageSize = new Size(10, 300) }));
            Assert.Contains("preset.safe-margin", PresetFiles.Check(preset with { SafeMarginMm = 200 }));
            Assert.False(PresetFiles.Remove(folder, "jourfin.presets.a4-landscape"));
            Assert.True(PresetFiles.Remove(folder, preset.Id));
            Assert.False(File.Exists(file));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
