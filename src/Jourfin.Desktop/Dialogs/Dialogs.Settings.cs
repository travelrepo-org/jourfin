using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.UI;

namespace Jourfin.Desktop;

public sealed partial class Dialogs
{
    private static string settingsPage = "General";

    /// <summary>
    /// Settings in Jourfold's layout: pages on the left, rows with a title, a line of explanation and a control on the
    /// right, "About Jourfin" at the bottom left. Other pages come with their features (JOURFIN_UX.md §8).
    /// </summary>
    public async Task SettingsAsync(ShellModel model)
    {
        var nav = Ui.V(2);
        nav.Width = 200;
        var page = Ui.V(4);
        var about = Ui.Button(model.Strings["AboutJourfin"], "info", "ghost");
        var left = new DockPanel { Width = 200 };
        DockPanel.SetDock(about, Dock.Bottom);
        left.Children.Add(about);
        left.Children.Add(nav);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MinHeight = 460 };
        grid.Children.Add(left);
        grid.Children.Add(new ScrollViewer { Content = page.Margin(28, 0, 6, 0), MaxHeight = 560 }.Col(1));
        var pages = new[] { ("General", "sliders-horizontal"), ("Privacy", "shield"), ("Advanced", "wrench") };
        DialogSheet? sheet = null;
        about.Click += async (_, _) => { sheet?.Close(); await AboutAsync(model); };

        void Render()
        {
            var s = model.Strings;
            nav.Children.Clear();
            page.Children.Clear();
            ((Button)about).Content = Ui.H(7, Ui.Icon("info", 15), new TextBlock { Text = s["AboutJourfin"] });
            foreach (var (key, icon) in pages)
            {
                var b = ShellViews.NavButton(s["Settings." + key], icon, settingsPage == key);
                b.Click += (_, _) => { settingsPage = key; Render(); };
                nav.Children.Add(b);
            }
            page.Children.Add(Ui.Text(s["Settings." + settingsPage], "h2").Margin(0, 0, 0, 12));

            void Row(string title, string? description, Control control)
            {
                var row = Ui.Columns("*,Auto", Ui.V(2, Ui.Text(title, "strong"), description is null ? null : Ui.Text(description, "caption")).Margin(0, 0, 16, 0), control.Also(c => c.VerticalAlignment = VerticalAlignment.Center));
                page.Children.Add(new Border { Child = row, Padding = new Thickness(0, 12), BorderThickness = new Thickness(0, 0, 0, 1) }.Res(Border.BorderBrushProperty, "Line.Soft"));
            }
            ComboBox Option(string key, string current, params (string Value, string Label)[] values)
            {
                var choices = values.Select(v => new Choice(v.Value, v.Label)).ToArray();
                var combo = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => c.Id == current), Width = 220, DisplayMemberBinding = new Avalonia.Data.Binding(nameof(Choice.Label)) };
                AutomationProperties.SetName(combo, s["Setting." + key]);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is Choice c && c.Id != current)
                    {
                        model.SetSetting(key, c.Id);
                        Render();
                    }
                };
                return combo;
            }
            ToggleSwitch Toggle(string key, bool value)
            {
                var t = new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null };
                AutomationProperties.SetName(t, s["Setting." + key]);
                t.IsCheckedChanged += (_, _) => model.SetSetting(key, t.IsChecked == true ? "true" : "false");
                return t;
            }

            switch (settingsPage)
            {
                case "General":
                    Row(s["Setting.language"], s["Setting.languageHint"], Option("language", model.LanguageSetting, ("system", s["SystemLanguage"]), ("en", "English"), ("de", "Deutsch")));
                    Row(s["Setting.theme"], null, ShellViews.Segmented([("System", s["ThemeSystem"], "monitor"), ("Light", s["ThemeLight"], "sun"), ("Dark", s["ThemeDark"], "moon")], model.Theme, v => { model.SetSetting("theme", v); Render(); }));
                    Row(s["Setting.density"], s["Setting.densityHint"], ShellViews.Segmented([("Comfortable", s["DensityComfortable"], null), ("Compact", s["DensityCompact"], null)], model.Density, v => { model.SetSetting("density", v); Render(); }));
                    Row(s["Setting.reducedmotion"], s["Setting.reducedmotionHint"], Toggle("reducedmotion", model.ReducedMotion));
                    var folder = Ui.Button(s["ChangeFolder"], "folder-open");
                    folder.Click += async (_, _) => { if (await FolderAsync(s["ChooseProjectsFolder"]) is { } f) { model.SetSetting("projectsfolder", f); Render(); } };
                    Row(s["Setting.projectsfolder"], model.ProjectsFolder, folder);
                    Row(s["Setting.notifications"], s["Setting.notificationsHint"], Toggle("notifications", model.DesktopNotifications));
                    if (model.Updates.Available)
                    {
                        var updates = new ToggleSwitch { IsChecked = model.Updates.On, OnContent = null, OffContent = null };
                        AutomationProperties.SetName(updates, s["UpdateChecks"]);
                        updates.IsCheckedChanged += (_, _) => model.SetUpdateChecks(updates.IsChecked == true);
                        Row(s["UpdateChecks"], s["UpdateChecksHint"], updates);
                        // Asking right away, also with the daily look turned off; the answer stays under the button.
                        var now = Ui.Button(s[model.CheckingUpdateNow ? "UpdateChecking" : "UpdateCheckNow"], "refresh-cw", "ghost");
                        now.IsEnabled = !model.CheckingUpdateNow;
                        now.Click += async (_, _) =>
                        {
                            now.IsEnabled = false;
                            now.Content = s["UpdateChecking"];
                            await model.CheckForUpdatesNowAsync();
                            if (settingsPage == "General") Render();
                        };
                        var said = model.UpdateNow is not { } answer ? null : answer.Answer switch
                        {
                            Jourfin.Application.UpdateAnswer.Newer => s.Format("UpdateAvailable", answer.Release!.Title),
                            Jourfin.Application.UpdateAnswer.Latest => s.Format("UpdateNowLatest", model.Updates.Current),
                            _ => s["UpdateNowUnreachable"],
                        };
                        Row(s["UpdateCheckNow"], said, now);
                        if (model.UpdateNow?.Release is { } release)
                        {
                            var view = Ui.Button(s["UpdateView"], "external-link", "ghost");
                            view.Click += (_, _) => Open(release.Page.AbsoluteUri);
                            page.Children.Add(view.Also(b => b.HorizontalAlignment = HorizontalAlignment.Right));
                        }
                    }
                    break;
                case "Privacy":
                    page.Children.Add(Ui.Text(s["PrivacyIntro"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap).Margin(0, 0, 0, 8));
                    foreach (var key in new[] { "StripMetadata", "HidePlaces", "RoundCoordinates" })
                    {
                        var toggle = new ToggleSwitch { IsChecked = key == "StripMetadata", IsEnabled = false, OnContent = null, OffContent = null };
                        AutomationProperties.SetName(toggle, s["Privacy." + key]);
                        Row(s["Privacy." + key], s["Privacy." + key + "Hint"], toggle);
                    }
                    page.Children.Add(Ui.Text(s["PrivacyLater"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap).Margin(0, 8, 0, 0));
                    {
                        // The editors' online map: off by default; turning it on asks and says what is sent.
                        var editorMap = new ToggleSwitch { IsChecked = model.EditorMapEnabled, OnContent = null, OffContent = null };
                        AutomationProperties.SetName(editorMap, s["Setting.editormap"]);
                        editorMap.IsCheckedChanged += async (_, _) =>
                        {
                            if (editorMap.IsChecked == true && !model.EditorMapEnabled && !await model.TurnOnEditorMapAsync()) editorMap.IsChecked = false;
                            if (editorMap.IsChecked == false && model.EditorMapEnabled) model.TurnOffEditorMap();
                            Render();
                        };
                        Row(s["Setting.editormap"], s.Format("Setting.editormapHint", Jourfin.Infrastructure.EditorMap.Host(model.EditorProvider)), editorMap);
                        // Street maps in outputs: off by default; turning it on asks and names the server.
                        var outputMap = new ToggleSwitch { IsChecked = model.OutputMapEnabled, OnContent = null, OffContent = null };
                        AutomationProperties.SetName(outputMap, s["Setting.outputmap"]);
                        outputMap.IsCheckedChanged += async (_, _) =>
                        {
                            if (outputMap.IsChecked == true && !model.OutputMapEnabled && !await model.TurnOnOutputMapAsync()) outputMap.IsChecked = false;
                            if (outputMap.IsChecked == false && model.OutputMapEnabled) model.TurnOffOutputMap();
                            Render();
                        };
                        Row(s["Setting.outputmap"], s.Format("Setting.outputmapHint", model.OutputTiles.Host), outputMap);
                        var clear = Ui.Button(s["ClearMapCache"], "trash-2");
                        clear.IsEnabled = model.MapCacheSize > 0;
                        clear.Click += (_, _) => { model.ClearMapCache(); Render(); };
                        Row(s["Setting.mapcache"], s.Format("Setting.mapcacheHint", model.Size(model.MapCacheSize), model.Size(Jourfin.Infrastructure.MapTiles.MaxCacheBytes)), clear);
                    }
                    break;
                default:
                    var data = Ui.Button(s["ShowFolder"], "folder-open");
                    data.Click += (_, _) => Open(model.Store.Root);
                    Row(s["Setting.datafolder"], model.Store.Root, data);
                    var logs = Ui.Button(s["ShowFolder"], "folder-open");
                    logs.Click += (_, _) => { Directory.CreateDirectory(Path.Combine(model.Store.Root, "logs")); Open(Path.Combine(model.Store.Root, "logs")); };
                    Row(s["Setting.logs"], s["Setting.logsHint"], logs);
                    Row(s["Setting.showids"], s["Setting.showidsHint"], Toggle("showids", model.ShowIds));
                    var tools = model.Ffmpeg;
                    var choose = Ui.Button(s["ChooseFfmpeg"], "folder-open");
                    choose.Click += async (_, _) => { if (await FolderAsync(s["ChooseFfmpeg"]) is { } f) { model.SetFfmpeg(f); Render(); } };
                    Row(s["Setting.ffmpeg"], tools is null ? s["FfmpegMissing"] : s.Format("FfmpegFound", tools.Version, s["FfmpegOrigin." + tools.Origin], tools.Ffmpeg), choose);
                    {
                        // The editors' tile server, so Jourfin and Jourfold can move to another one together.
                        var server = new TextBox { Text = model.Store.Get(Jourfin.Infrastructure.EditorMap.ServerKey) ?? "", PlaceholderText = model.EditorProvider.UrlTemplate, Width = 300 };
                        AutomationProperties.SetName(server, s["Setting.tileserver"]);
                        server.LostFocus += (_, _) =>
                        {
                            if (!model.SetEditorServer(server.Text)) Toast(s["TileServerInvalid"]);
                        };
                        Row(s["Setting.tileserver"], s["Setting.tileserverHint"], server);
                    }
                    break;
            }
        }

        Render();
        var close = Action("Close", true);
        sheet = new DialogSheet(model.Strings["Settings"], Ui.V(12, grid, Footer(close)), 860);
        close.Click += (_, _) => sheet.Close();
        await sheet.ShowDialog(owner);
    }
}
