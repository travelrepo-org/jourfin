using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>"Connect an AI assistant" (T09), as Jourfold shows it: the configuration to copy, read-only, and the guide.</summary>
public sealed partial class Dialogs
{
    /// <inheritdoc />
    public async Task<string?> PickFontAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = S["AddFontFile"], FileTypeFilter = [new FilePickerFileType(S["FontFiles"]) { Patterns = ["*.ttf", "*.otf"] }] });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    /// <inheritdoc />
    public async Task ConnectAssistantAsync(ShellModel shell)
    {
        var s = S;
        var readOnly = new CheckBox { Content = s["AssistantReadOnly"], IsChecked = false };
        var configuration = new TextBox { Text = shell.AssistantConfiguration(false), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = FontFamily.Parse("monospace"), FontSize = 12 };
        AutomationProperties.SetName(configuration, s["AssistantConfiguration"]);
        readOnly.IsCheckedChanged += (_, _) => configuration.Text = shell.AssistantConfiguration(readOnly.IsChecked == true);
        Control Wrapped(string text, string style) => Ui.Text(text, style).Also(t => t.TextWrapping = TextWrapping.Wrap);
        var guide = Ui.Button(s["SaveAgentGuide"], "file-text", "ghost", "compact");
        guide.Click += async (_, _) =>
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = s["SaveAgentGuide"], SuggestedFileName = "SKILL.md", DefaultExtension = "md" });
            if (file?.TryGetLocalPath() is { } path) await File.WriteAllTextAsync(path, Jourfin.Mcp.ProjectServer.Guide);
        };
        var body = Ui.V(12,
            Wrapped(s["AssistantIntro"], "muted"),
            readOnly,
            Ui.V(6, Ui.Text(s["AssistantConfiguration"], "title"), configuration),
            Ui.Card(Ui.V(6,
                Ui.Columns("Auto,*", Ui.Icon("shield", 15, "Text.Subtle").Also(i => i.VerticalAlignment = VerticalAlignment.Top), Wrapped(s["AssistantChanges"], "caption").Margin(8, 0, 0, 0)),
                Ui.Columns("Auto,*", Ui.Icon("lock", 15, "Text.Subtle").Also(i => i.VerticalAlignment = VerticalAlignment.Top), Wrapped(s["AssistantPrivacy"], "caption").Margin(8, 0, 0, 0))), 12),
            Ui.V(2, Wrapped(s["AgentGuideHint"], "caption"), Ui.H(4, guide)));
        var copy = Ui.Button(s["CopyConfiguration"], "copy", "ghost");
        var close = Action("Close", true);
        var sheet = new DialogSheet(s["ConnectAssistant"], Ui.V(12, body, Footer(copy, close)), 640);
        copy.Click += async (_, _) =>
        {
            await CopyAsync(configuration.Text ?? "");
            Toast(s["Copied"]);
        };
        close.Click += (_, _) => sheet.Close();
        await sheet.ShowDialog(owner);
    }
}
