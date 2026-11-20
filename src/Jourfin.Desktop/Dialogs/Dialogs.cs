using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Jourfin.Application;
using Jourfin.Core.Model;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>The window's in-window dialogs and the platform's file pickers.</summary>
/// <param name="owner">The window.</param>
/// <param name="strings">The current strings.</param>
public sealed partial class Dialogs(MainWindow owner, Func<Strings> strings) : IInteraction
{
    private Strings S => strings();

    private Button Action(string key, bool primary = false, string? icon = null)
    {
        var button = Ui.Button(S[key], icon, primary ? "primary" : "");
        button.IsDefault = primary;
        return button;
    }

    private static StackPanel Footer(params Control[] buttons) =>
        Ui.H(8, buttons).Also(h => { h.HorizontalAlignment = HorizontalAlignment.Right; h.Margin = new Thickness(0, 8, 0, 0); });

    /// <inheritdoc />
    public async Task<NewProjectDraft?> NewProjectAsync(string folder, string title)
    {
        var name = new TextBox { Text = title, PlaceholderText = S["ProjectNamePlaceholder"] }.Named(S["ProjectName"]);
        var where = Ui.Text("", "caption").Also(t => t.TextWrapping = TextWrapping.Wrap);
        var chosenFolder = folder;
        StorageMode? mode = null;
        var create = Action("CreateProject", true);
        var cancel = Action("Cancel");
        var change = Ui.Button(S["ChangeFolder"], "folder-open", "ghost", "compact");
        ChoiceButton ModeCard(StorageMode value, string titleKey, string bodyKey, string icon)
        {
            var card = new ChoiceButton
            {
                Content = Ui.Columns("Auto,*", Ui.Icon(icon, 20, "Accent").Also(i => i.VerticalAlignment = VerticalAlignment.Top),
                    Ui.V(3, Ui.Text(S[titleKey], "title"), Ui.Text(S[bodyKey], "caption")).Margin(12, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(14, 12),
            }.Classed("tile");
            AutomationProperties.SetName(card, S[titleKey] + ". " + S[bodyKey]);
            return card;
        }
        var portable = ModeCard(StorageMode.Portable, "Portable", "PortableExplain", "hard-drive");
        var linked = ModeCard(StorageMode.Linked, "Linked", "LinkedExplain", "link");
        void Update()
        {
            portable.IsSelected = mode == StorageMode.Portable;
            linked.IsSelected = mode == StorageMode.Linked;
            var file = FileName(name.Text);
            where.Text = S.Format("ProjectFileWillBe", Path.Combine(chosenFolder, file));
            create.IsEnabled = !string.IsNullOrWhiteSpace(name.Text) && mode is not null;
        }
        portable.Click += (_, _) => { mode = StorageMode.Portable; Update(); };
        linked.Click += (_, _) => { mode = StorageMode.Linked; Update(); };
        name.TextChanged += (_, _) => Update();
        change.Click += async (_, _) => { if (await FolderAsync(S["ChooseProjectsFolder"]) is { } f) { chosenFolder = f; Update(); } };
        Update();
        var body = Ui.V(14,
            Ui.Field(S["ProjectName"], name),
            Ui.Field(S["StorageMode"], Ui.V(8, Ui.Text(S["StorageModeQuestion"], "muted"), portable, linked, Ui.Text(S["StorageModeLater"], "caption"))),
            Ui.Columns("*,Auto", where, change),
            Footer(cancel, create));
        var sheet = new DialogSheet(S["NewProject"], body, 560);
        create.Click += (_, _) => { if (mode is { } m && !string.IsNullOrWhiteSpace(name.Text)) sheet.Close(new NewProjectDraft(Path.Combine(chosenFolder, FileName(name.Text)), name.Text.Trim(), m)); };
        cancel.Click += (_, _) => sheet.Close();
        return await sheet.ShowDialog<NewProjectDraft>(owner);
    }

    private static string FileName(string? title)
    {
        var name = string.Concat((string.IsNullOrWhiteSpace(title) ? "Project" : title.Trim()).Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' or ':' ? '-' : c));
        return name + ".jourfin";
    }

    /// <inheritdoc />
    public async Task<NewOutputDraft?> NewOutputAsync()
    {
        string? kind = null;
        var name = new TextBox { PlaceholderText = S["OutputNamePlaceholder"] }.Named(S["OutputName"]);
        var create = Action("Add", true);
        var cancel = Action("Cancel");
        var cards = Outputs.Kinds.Select(k =>
        {
            var card = new ChoiceButton
            {
                Content = Ui.V(6, Ui.KindMark(owner, k, 40).Also(i => i.HorizontalAlignment = HorizontalAlignment.Center), Ui.Text(S["Kind." + k], "title").Also(t => t.HorizontalAlignment = HorizontalAlignment.Center)),
                Width = 118,
                Padding = new Thickness(8, 12),
                Tag = k,
            }.Classed("tile");
            AutomationProperties.SetName(card, S["Kind." + k]);
            return card;
        }).ToList();
        void Update()
        {
            foreach (var c in cards) c.IsSelected = (string)c.Tag! == kind;
            create.IsEnabled = kind is not null && !string.IsNullOrWhiteSpace(name.Text);
        }
        foreach (var c in cards)
        {
            c.Click += (_, _) =>
            {
                kind = (string)c.Tag!;
                if (string.IsNullOrWhiteSpace(name.Text)) name.Text = owner.Model.Workspace?.Document.Title ?? S["Kind." + kind];
                Update();
            };
        }
        name.TextChanged += (_, _) => Update();
        Update();
        var sheet = new DialogSheet(S["NewOutput"], Ui.V(14, Ui.Flow(10, [.. cards]), Ui.Field(S["OutputName"], name), Ui.Text(S["NewOutputHint"], "caption"), Footer(cancel, create)), 560);
        create.Click += (_, _) => { if (kind is not null && !string.IsNullOrWhiteSpace(name.Text)) sheet.Close(new NewOutputDraft(kind, name.Text.Trim())); };
        cancel.Click += (_, _) => sheet.Close();
        return await sheet.ShowDialog<NewOutputDraft>(owner);
    }

    /// <inheritdoc />
    public async Task<string?> OpenProjectAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = S["OpenProject"],
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(S["JourfinProject"]) { Patterns = ["*.jourfin"], MimeTypes = ["application/vnd.jourfin.project"] }],
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> PickMediaAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = S["AddPhotos"],
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(S["PhotosAndVideos"]) { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.heic", "*.heif", "*.avif", "*.gif", "*.tif", "*.tiff", "*.mp4", "*.mov", "*.m4v", "*.mkv", "*.webm"] },
                FilePickerFileTypes.All,
            ],
        });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    /// <inheritdoc />
    public async Task<string?> FolderAsync(string title) =>
        (await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false })).FirstOrDefault()?.TryGetLocalPath();

    /// <inheritdoc />
    public async Task<string?> PromptAsync(string title, string initial = "")
    {
        var text = new TextBox { Text = initial }.Named(title);
        var ok = Action("Save", true);
        var cancel = Action("Cancel");
        var sheet = new DialogSheet(title, Ui.V(16, text, Footer(cancel, ok)), 480);
        ok.Click += (_, _) => sheet.Close(text.Text);
        cancel.Click += (_, _) => sheet.Close(null);
        sheet.Opened += (_, _) => { text.Focus(); text.SelectAll(); };
        return await sheet.ShowDialog<string?>(owner);
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmAsync(string title, string message, string confirm, bool danger = false)
    {
        var ok = Ui.Button(confirm, null, danger ? "danger" : "primary");
        ok.IsDefault = true;
        var cancel = Action("Cancel");
        var sheet = new DialogSheet(title, Ui.V(16, new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap }.Classed("muted"), Footer(cancel, ok)), 500);
        ok.Click += (_, _) => sheet.Close(true);
        cancel.Click += (_, _) => sheet.Close(false);
        return await sheet.ShowDialog<bool>(owner);
    }

    /// <inheritdoc />
    public async Task<string?> PaletteAsync(IReadOnlyList<Choice> commands)
    {
        DialogSheet? sheet = null;
        var filter = new TextBox { PlaceholderText = S["PaletteFilter"] }.Classed("search").Named(S["PaletteFilter"]);
        var list = Ui.V(2);
        void Fill()
        {
            list.Children.Clear();
            foreach (var c in commands.Where(c => string.IsNullOrWhiteSpace(filter.Text) || c.Label.Contains(filter.Text, StringComparison.CurrentCultureIgnoreCase)))
            {
                var shortcut = c.Shortcut is null ? null : new Border { Child = Ui.Text(Shortcuts.Label(c.Shortcut), "caption"), Padding = new Thickness(6, 1), CornerRadius = new CornerRadius(4) }.Res(Border.BackgroundProperty, "Bg.Subtle");
                var row = new Button { Content = Ui.Columns("Auto,*,Auto", c.Icon is null ? null : Ui.Icon(c.Icon, 16, "Text.Muted").Margin(0, 0, 12, 0), Ui.V(0, Ui.Line(c.Label, "title"), c.Hint is null ? null : Ui.Text(c.Hint, "caption")), shortcut), Padding = new Thickness(12, 8) }.Classed("row").Named(c.Label);
                row.Click += (_, _) => sheet?.Close(c.Id);
                list.Children.Add(row);
            }
        }
        filter.TextChanged += (_, _) => Fill();
        filter.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter) return;
            if (list.Children.OfType<Button>().FirstOrDefault() is { } first) first.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            e.Handled = true;
        };
        Fill();
        var search = new Panel { Children = { filter, Ui.Icon("search", 15, "Text.Subtle").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(11, 0, 0, 0); }) } };
        sheet = new DialogSheet(S["Palette"], Ui.V(10, search, new ScrollViewer { Content = list, MaxHeight = 420 }), 560, top: true);
        return await sheet.ShowDialog<string?>(owner);
    }

    /// <inheritdoc />
    public async Task CopyAsync(string text)
    {
        if (owner.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    /// <inheritdoc />
    public void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Toast(S["CannotOpen"]);
        }
    }

    /// <inheritdoc />
    public void Toast(string message) => owner.ShowToast(message);
}
