using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>"Add an Immich server" (T08): address, key, which rights to grant, and a test before anything is kept.</summary>
public sealed partial class Dialogs
{
    /// <inheritdoc />
    public async Task<ImmichDraft?> AddImmichAsync(ShellModel shell)
    {
        var s = S;
        var name = new TextBox { Text = s["ImmichDefaultName"] }.Named(s["ImmichName"]);
        var server = new TextBox { PlaceholderText = "https://photos.example.org" }.Named(s["ImmichAddress"]);
        var key = new TextBox { PasswordChar = '•', RevealPassword = false }.Named(s["ImmichKey"]);
        var result = Ui.V(4);
        AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
        var test = Ui.Button(s["ImmichTest"], "refresh-cw", "compact");
        var add = Action("ImmichAdd", true);
        var cancel = Action("Cancel");
        add.IsEnabled = false;
        var rights = Ui.V(3, [.. Jourfin.Media.Immich.ImmichSource.Rights.Select(r => Ui.H(6, Ui.Icon("check", 13, "Success"), Ui.Text(s["ImmichRight." + r], "caption"), Ui.Text("(" + r + ")", "caption").Res(TextBlock.ForegroundProperty, "Text.Subtle")))]);

        void Line(string icon, string brush, string text) =>
            result.Children.Add(Ui.Columns("Auto,*", Ui.Icon(icon, 15, brush).Also(i => i.VerticalAlignment = VerticalAlignment.Top).Margin(0, 1, 8, 0), Ui.Text(text).Also(t => t.TextWrapping = TextWrapping.Wrap)));

        test.Click += async (_, _) =>
        {
            result.Children.Clear();
            add.IsEnabled = false;
            var address = server.Text?.Trim() ?? "";
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || string.IsNullOrWhiteSpace(key.Text))
            {
                Line("circle-x", "Danger", s["ImmichFillIn"]);
                return;
            }
            Line("refresh-cw", "Text.Muted", s["ImmichTesting"]);
            var health = await shell.TestImmichAsync(address, key.Text.Trim());
            result.Children.Clear();
            if (!health.Reachable)
            {
                foreach (var note in health.Notes) Line("circle-x", "Danger", s[note]);
                return;
            }
            Line("circle-check", "Success", s.Format("ImmichReached", health.Version ?? "?"));
            foreach (var missing in health.Missing) Line("triangle-alert", "Warning", s.Format("ImmichMissingRight", s["ImmichRight." + missing], missing));
            foreach (var note in health.Notes) Line("info", "Text.Muted", s[note]);
            if (uri.Scheme == "http" && !uri.IsLoopback) Line("triangle-alert", "Warning", s["ImmichPlainHttp"]);
            add.IsEnabled = true;
        };
        server.TextChanged += (_, _) => add.IsEnabled = false;
        key.TextChanged += (_, _) => add.IsEnabled = false;

        var body = Ui.V(14,
            Ui.Text(s["ImmichIntro"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap),
            Ui.Field(s["ImmichName"], name),
            Ui.Field(s["ImmichAddress"], server),
            Ui.Field(s["ImmichKey"], key),
            Ui.Section(s["ImmichRights"], Ui.V(6, Ui.Text(s["ImmichRightsIntro"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap), rights)),
            Ui.Columns("*,Auto", result, test),
            Ui.H(8, Ui.Icon("shield", 16, "Success"), Ui.Text(s["ImmichPrivacy"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 520; })),
            Footer(cancel, add));
        var sheet = new DialogSheet(s["ImmichTitle"], body, 600);
        add.Click += (_, _) => sheet.Close(new ImmichDraft(string.IsNullOrWhiteSpace(name.Text) ? s["ImmichDefaultName"] : name.Text.Trim(), server.Text!.Trim().TrimEnd('/'), key.Text!.Trim()));
        cancel.Click += (_, _) => sheet.Close();
        return await sheet.ShowDialog<ImmichDraft>(owner);
    }
}
