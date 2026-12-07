using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Templates;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>The export dialog (JOURFIN_UX §9) and the preset editor (JOURFIN_UX §5).</summary>
public sealed partial class Dialogs
{
    /// <inheritdoc />
    public async Task ExportAsync(ExportSession session)
    {
        var s = S;
        var p = session.Production;
        var host = new ContentControl();
        var sheet = new DialogSheet(s.Format("ExportTitle", p.Title), host, 620, s["ExportFormat." + session.Format.Id]);
        using var stop = new CancellationTokenSource();
        var running = false;

        Control Form()
        {
            var problems = Ui.V(6);
            var start = Action("ExportStart", true, "download");
            var cancel = Action("Cancel");
            var summary = Ui.Text("", "muted").Also(t => t.TextWrapping = TextWrapping.Wrap);
            var target = Ui.Text(session.Target, "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 440; });
            var change = Ui.Button(s["ChangeTarget"], "folder-open", "ghost", "compact");

            ToggleSwitch Toggle(bool value, string key) =>
                new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null }.Also(t => AutomationProperties.SetName(t, s[key]));
            var screen = Toggle(session.Options.Screen, "ExportScreen");
            var marks = Toggle(session.Options.CropMarks, "ExportCropMarks");
            var location = Toggle(true, "ExportStripLocation");
            location.IsEnabled = false;

            void Update()
            {
                problems.Children.Clear();
                foreach (var d in session.Diagnostics.OrderBy(d => d.Severity == Severity.Error ? 0 : d.Severity == Severity.Warning ? 1 : 2))
                {
                    var (icon, brush, label) = d.Severity switch
                    {
                        Severity.Error => ("circle-x", "Danger", s["SeverityError"]),
                        Severity.Warning => ("triangle-alert", "Warning", s["SeverityWarning"]),
                        _ => ("info", "Text.Muted", s["SeverityInfo"]),
                    };
                    var text = s.Has(d.MessageKey) ? s.Format(d.MessageKey, d.Arguments.Cast<object?>().ToArray()) : d.Code;
                    var row = Ui.Columns("Auto,*", Ui.Icon(icon, 15, brush).Also(i => i.VerticalAlignment = VerticalAlignment.Top).Margin(0, 1, 10, 0),
                        Ui.Text(text).Also(t => t.TextWrapping = TextWrapping.Wrap));
                    AutomationProperties.SetName(row, label + ": " + text);
                    problems.Children.Add(row);
                }
                if (problems.Children.Count == 0) problems.Children.Add(Ui.H(8, Ui.Icon("circle-check", 15, "Success"), Ui.Text(s["ExportNoProblems"])));
                var preset = model.Exports?.Registry.Get(session.Format.Id) is Jourfin.Outputs.PhotoBook.PhotoBookOutput book && model.Workspace is { } w
                    ? book.PresetOf(w.Document, p).Name(s.Language) : "";
                summary.Text = s.Format("ExportSummary", preset, p.Pages.Count, Size(session.EstimatedBytes));
                start.IsEnabled = session.CanStart;
                marks.IsEnabled = session.Options.Screen == false;
                target.Text = session.Target;
            }
            screen.IsCheckedChanged += (_, _) => { session.Change(session.Options with { Screen = screen.IsChecked == true, CropMarks = screen.IsChecked != true && marks.IsChecked == true }); Update(); };
            marks.IsCheckedChanged += (_, _) => { session.Change(session.Options with { CropMarks = marks.IsChecked == true }); Update(); };
            change.Click += async (_, _) =>
            {
                if (await SaveFileAsync(s["ExportTarget"], session.Target, "pdf", s["PdfFiles"]) is { } chosen)
                {
                    session.Target = chosen;
                    Update();
                }
            };
            start.Click += async (_, _) => await RunAsync();
            cancel.Click += (_, _) => sheet.Close();
            Update();

            Control Option(string key, ToggleSwitch toggle) => Ui.Columns("*,Auto", Ui.V(2, Ui.Text(s[key], "title"), Ui.Text(s[key + "Hint"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap)), toggle);
            return Ui.V(16,
                summary,
                Ui.Section(s["ExportProblems"], problems),
                Ui.Section(s["ExportOptions"], Ui.V(10, Option("ExportScreen", screen), Option("ExportCropMarks", marks), Option("ExportStripLocation", location))),
                Ui.Section(s["ExportTarget"], Ui.Columns("*,Auto", target, change)),
                Footer(cancel, start));
        }

        async Task RunAsync()
        {
            running = true;
            var pages = Ui.Text(s["ExportStarting"], "title");
            AutomationProperties.SetLiveSetting(pages, AutomationLiveSetting.Polite);
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, MinHeight = 6 };
            AutomationProperties.SetName(bar, s["ExportProgress"]);
            var stopButton = Action("Cancel");
            stopButton.Click += (_, _) => stop.Cancel();
            host.Content = Ui.V(14, pages, bar, Ui.Text(session.Target, "caption").Also(t => t.TextWrapping = TextWrapping.Wrap), Footer(stopButton));
            var progress = new Progress<OutputProgress>(x =>
            {
                pages.Text = s.Format("ExportPage", x.Page, x.Pages);
                bar.Value = x.Fraction;
            });
            try
            {
                var files = await session.RunAsync(progress, stop.Token);
                running = false;
                host.Content = files.Count == 0 ? Form() : Done(files);
            }
            catch (OperationCanceledException)
            {
                running = false;
                Toast(s["ExportCancelled"]);
                sheet.Close();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                running = false;
                host.Content = Ui.V(14, Ui.H(8, Ui.Icon("circle-x", 16, "Danger"), Ui.Text(s.Format("ExportFailed", e.Message)).Also(t => t.TextWrapping = TextWrapping.Wrap)), Footer(Action("Close").Also(b => b.Click += (_, _) => sheet.Close())));
            }
        }

        Control Done(IReadOnlyList<string> files)
        {
            var open = Action("OpenFile", true, "external-link");
            open.Click += (_, _) => Open(files[0]);
            var folder = Action("ShowInFolder", false, "folder-open");
            folder.Click += (_, _) => Open(Path.GetDirectoryName(files[0])!);
            var close = Action("Close");
            close.Click += (_, _) => sheet.Close();
            var list = Ui.V(4, [.. files.Select(f => Ui.H(8, Ui.Icon("file-text", 15, "Text.Muted"), Ui.Text(Path.GetFileName(f))))]);
            var done = Ui.H(8, Ui.Icon("circle-check", 18, "Success"), Ui.Text(s["ExportDone"], "title"));
            AutomationProperties.SetLiveSetting(done, AutomationLiveSetting.Polite);
            return Ui.V(14, done, list, Ui.Text(Path.GetDirectoryName(files[0]), "caption"), Footer(close, folder, open));
        }

        host.Content = Form();
        sheet.Opened += (_, _) => { };
        await sheet.ShowDialog(owner);
        if (running) await stop.CancelAsync();
    }

    private ShellModel model => owner.Model;

    private string Size(long bytes) => bytes < 1024 * 1024 ? S.Format("SizeKB", Math.Max(1, bytes / 1024)) : S.Format("SizeMB", Math.Round(bytes / (1024.0 * 1024)));

    /// <summary>The platform's save dialog for one kind of file.</summary>
    private async Task<string?> SaveFileAsync(string title, string suggested, string extension, string typeName)
    {
        var start = Path.GetDirectoryName(suggested) is { Length: > 0 } dir && Directory.Exists(dir) ? await owner.StorageProvider.TryGetFolderFromPathAsync(dir) : null;
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = Path.GetFileName(suggested),
            SuggestedStartLocation = start,
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = ["*." + extension] }],
        });
        return file?.TryGetLocalPath();
    }

    /// <inheritdoc />
    public async Task PresetsAsync(ShellModel shell)
    {
        var s = S;
        var folder = shell.TemplatesFolder;
        var host = new ContentControl();
        var sheet = new DialogSheet(s["PresetsTitle"], host, 680, s["PresetsSubtitle"]);
        string? selected = null;

        IReadOnlyList<Preset> Presets() => [.. shell.Templates.All("preset").Select(p => shell.Templates.Preset(p.Id)).OfType<Preset>().Where(p => p.Output == "photobook")];

        void Show()
        {
            var presets = Presets();
            var current = presets.FirstOrDefault(p => p.Id == selected) ?? presets.FirstOrDefault();
            selected = current?.Id;
            var own = current?.Id.StartsWith("user.", StringComparison.Ordinal) == true;
            var list = new ListBox { ItemsSource = presets.Select(p => new Choice(p.Id, p.Name(s.Language), p.Id.StartsWith("user.", StringComparison.Ordinal) ? s["PresetOwn"] : s["PresetBuiltIn"])).ToList(), MinWidth = 220, MaxHeight = 380 };
            list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Choice>((c, _) => c is null ? new TextBlock() : Ui.V(1, Ui.Line(c.Label), Ui.Text(c.Hint, "caption")), true);
            AutomationProperties.SetName(list, s["PresetsTitle"]);
            list.SelectedIndex = presets.ToList().FindIndex(p => p.Id == selected);
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedItem is Choice c && c.Id != selected)
                {
                    selected = c.Id;
                    Show();
                }
            };

            NumericUpDown Number(double value, string key, double min, double max, double step = 1)
            {
                var n = new NumericUpDown { Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, FormatString = "0.###", IsEnabled = own, Width = 140 };
                AutomationProperties.SetName(n, s[key]);
                return n;
            }
            var form = Ui.V(10);
            var save = Action("Save", true);
            var duplicate = Ui.Button(s["PresetDuplicate"], "copy", "compact");
            var remove = Ui.Button(s["PresetRemove"], "trash-2", "compact", "ghost");
            var export = Ui.Button(s["PresetExport"], "upload", "compact", "ghost");
            var import = Ui.Button(s["PresetImport"], "download", "compact", "ghost");
            var problem = Ui.Text("", "caption").Also(t => t.TextWrapping = TextWrapping.Wrap);
            if (current is { } c0)
            {
                var name = new TextBox { Text = c0.Name(s.Language), IsEnabled = own }.Named(s["PresetName"]);
                var width = Number(c0.PageSize.Width, "PresetWidth", 50, 2000);
                var height = Number(c0.PageSize.Height, "PresetHeight", 50, 2000);
                var bleed = Number(c0.BleedMm, "PresetBleed", 0, 20, 0.5);
                var safe = Number(c0.SafeMarginMm, "PresetSafeMargin", 0, 100, 0.5);
                var spineBase = Number(c0.SpineBaseMm, "PresetSpineBase", 0, 100, 0.1);
                var spinePage = Number(c0.SpinePerPageMm, "PresetSpinePerPage", 0, 2, 0.01);
                var wrap = Number(c0.CoverWrapMm, "PresetWrap", 0, 50, 0.5);
                var spreads = new ToggleSwitch { IsChecked = c0.Spreads, OnContent = null, OffContent = null, IsEnabled = own }.Also(t => AutomationProperties.SetName(t, s["PresetSpreads"]));
                var notes = new TextBox { Text = c0.Notes.GetValueOrDefault(s.Language) ?? c0.Notes.GetValueOrDefault("en") ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 64, IsEnabled = own }.Named(s["PresetNotes"]);
                Preset Edited()
                {
                    static double D(NumericUpDown n) => (double)(n.Value ?? 0);
                    var names = new Dictionary<string, string>(c0.Names) { [s.Language] = name.Text?.Trim() ?? "" };
                    var noteMap = new Dictionary<string, string>(c0.Notes);
                    if (string.IsNullOrWhiteSpace(notes.Text)) noteMap.Remove(s.Language);
                    else noteMap[s.Language] = notes.Text.Trim();
                    return c0 with
                    {
                        Names = names,
                        PageSize = new Jourfin.Core.Size(D(width), D(height)),
                        BleedMm = D(bleed),
                        SafeMarginMm = D(safe),
                        Spreads = spreads.IsChecked == true,
                        SpineBaseMm = D(spineBase),
                        SpinePerPageMm = D(spinePage),
                        CoverWrapMm = D(wrap),
                        Notes = noteMap,
                    };
                }
                form.Children.Add(Ui.Field(s["PresetName"], name));
                form.Children.Add(Ui.H(12, Ui.Field(s["PresetWidth"], width), Ui.Field(s["PresetHeight"], height)));
                form.Children.Add(Ui.H(12, Ui.Field(s["PresetBleed"], bleed), Ui.Field(s["PresetSafeMargin"], safe)));
                form.Children.Add(Ui.H(12, Ui.Field(s["PresetSpineBase"], spineBase), Ui.Field(s["PresetSpinePerPage"], spinePage)));
                form.Children.Add(Ui.H(12, Ui.Field(s["PresetWrap"], wrap), Ui.Field(s["PresetSpreads"], spreads)));
                form.Children.Add(Ui.Field(s["PresetNotes"], notes));
                form.Children.Add(Ui.Text(own ? s["PresetOwnHint"] : s["PresetBuiltInHint"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
                form.Children.Add(problem);
                save.IsVisible = own;
                remove.IsVisible = own;
                save.Click += (_, _) =>
                {
                    var preset = Edited();
                    if (PresetFiles.Check(preset) is { Count: > 0 } wrong)
                    {
                        problem.Text = string.Join(" ", wrong.Select(w => s["Problem." + w]));
                        return;
                    }
                    PresetFiles.Save(folder, preset);
                    shell.ReloadTemplates();
                    Toast(s.Format("PresetSaved", preset.Name(s.Language)));
                    Show();
                };
                duplicate.Click += (_, _) =>
                {
                    var copyName = s.Format("PresetCopyName", c0.Name(s.Language));
                    var id = PresetFiles.IdFor(copyName);
                    for (var n = 2; Presets().Any(p => p.Id == id); n++) id = PresetFiles.IdFor(copyName + " " + n);
                    PresetFiles.Save(folder, c0 with { Id = id, Names = new Dictionary<string, string> { [s.Language] = copyName }, Notes = c0.Notes });
                    shell.ReloadTemplates();
                    selected = id;
                    Show();
                };
                remove.Click += async (_, _) =>
                {
                    if (!await ConfirmAsync(s["PresetRemove"], s.Format("PresetRemoveConfirm", c0.Name(s.Language)), s["Remove"], danger: true)) return;
                    PresetFiles.Remove(folder, c0.Id);
                    shell.ReloadTemplates();
                    selected = null;
                    Show();
                };
                export.Click += async (_, _) =>
                {
                    if (await SaveFileAsync(s["PresetExport"], c0.Name(s.Language) + ".yaml", "yaml", s["PresetFiles"]) is { } path)
                    {
                        File.WriteAllText(path, PresetFiles.Yaml(c0));
                        Toast(s.Format("PresetExported", Path.GetFileName(path)));
                    }
                };
            }
            import.Click += async (_, _) =>
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = s["PresetImport"], FileTypeFilter = [new FilePickerFileType(s["PresetFiles"]) { Patterns = ["*.yaml", "*.yml"] }] });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
                var (preset, wrong) = PresetFiles.Import(folder, path);
                if (preset is null)
                {
                    problem.Text = s["Problem." + wrong];
                    return;
                }
                shell.ReloadTemplates();
                selected = preset.Id;
                Toast(s.Format("PresetImported", preset.Name(s.Language)));
                Show();
            };
            var close = Action("Close");
            close.Click += (_, _) => sheet.Close();
            var tools = Ui.H(6, duplicate, import, export, remove);
            host.Content = Ui.V(14,
                tools,
                Ui.Columns("Auto,*", list.Also(l => l.VerticalAlignment = VerticalAlignment.Top), form.Margin(18, 0, 0, 0)),
                Footer(close, save));
        }

        Show();
        await sheet.ShowDialog(owner);
    }
}
