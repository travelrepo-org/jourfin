using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jourfin.Infrastructure;
using Jourfin.UI;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>
/// One window: the start screen or one project (JOURFIN_UX.md §13). Views are built in code from <see cref="Model"/>
/// and rebuilt when it changes; dialogs are sheets inside the window.
/// </summary>
public partial class MainWindow : Window
{
    private bool renderQueued;
    private bool closing;

    /// <summary>A window on the application's store and the system clock.</summary>
    public MainWindow() : this(App.Services.GetRequiredService<LocalStore>(), SystemClock.Instance)
    {
    }

    /// <summary>A window on a store and a clock (tests and the screenshot tool pass their own).</summary>
    public MainWindow(LocalStore store, IClock clock)
    {
        InitializeComponent();
        Dialogs = new Dialogs(this, () => Model!.Strings);
        Model = new ShellModel(store, clock, Dialogs);
        Model.Changed += (_, _) => QueueRender();
        Model.AppearanceChanged += (_, _) => Render();
        KeyDown += OnKeyDown;
        // Photos, videos and folders dropped anywhere on an open project are imported into "Added files"; track files become recordings.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = Model?.Workspace is { ReadOnly: false } && e.DataTransfer.TryGetFiles() is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (Model.Workspace is not { ReadOnly: false } || e.DataTransfer.TryGetFiles() is not { Length: > 0 } items) return;
            var paths = items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList();
            // Track files become recordings; everything else goes to the library.
            var recordings = paths.Where(ShellModel.IsRecordingFile).ToList();
            var media = paths.Except(recordings).ToList();
            if (recordings.Count > 0) await Model.ImportRecordingsAsync(recordings);
            if (media.Count > 0) await Model.ImportAsync(media, null);
        });
        Closing += async (_, e) =>
        {
            if (closing || Model.Workspace is null) return;
            e.Cancel = true;
            closing = true;
            await Model.CloseAsync();
            Close();
        };
        Closed += (_, _) => Model.Dispose();
        if (this.GetPlatformSettings() is { } platform) platform.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(Render);
        SizeChanged += (_, _) =>
        {
            UpdateScale();
            if (Model.HasProject && CompactSidebar != compactShown) QueueRender();
        };
        if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 34;
            TitleBar.IsVisible = true;
            Win32Properties.SetWindowCornerPreference(this, Win32Properties.WindowCornerPreference.Round);
            TitleBar.PointerPressed += (_, e) => { if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; else BeginMoveDrag(e); };
        }
        Render();
    }

    /// <summary>The window's state.</summary>
    public ShellModel Model { get; }

    /// <summary>The window's dialogs.</summary>
    public Dialogs Dialogs { get; }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DialogLayer.Children.Count > 0 || e.Handled) return;
        var command = e.KeyModifiers.HasFlag(Shortcuts.Command);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var typing = FocusManager?.GetFocusedElement() is TextBox;
        Func<Task>? action = (e.Key, command, shift) switch
        {
            (Key.K, true, false) => Model.PaletteAsync,
            (Key.Z, true, false) when !typing => () => { Model.Undo(); return Task.CompletedTask; }
            ,
            (Key.Z, true, true) or (Key.Y, true, false) when !typing => () => { Model.Redo(); return Task.CompletedTask; }
            ,
            (Key.S, true, false) => Model.SaveAsync,
            (Key.E, true, false) when Model.ExportableOutput is not null => () => Model.ExportAsync(),
            (Key.O, true, false) => Model.OpenAsync,
            (Key.N, true, true) => () => Model.NewProjectAsync(),
            (Key.N, true, false) when Model.HasProject => Model.NewOutputAsync,
            (Key.OemComma, true, false) => () => Model.Interaction.SettingsAsync(Model),
            (Key.Escape, false, false) when Model.Selection is not null && !typing => () => { Model.Select(null); return Task.CompletedTask; }
            ,
            _ => null,
        };
        if (action is null && e.KeyModifiers == KeyModifiers.Alt && Model.HasProject && e.Key is >= Key.D1 and <= Key.D9 && e.Key - Key.D1 < Pages.All.Count)
        {
            var page = Pages.All[e.Key - Key.D1].Key;
            action = () => { Model.Navigate(page); return Task.CompletedTask; };
        }
        if (action is null && Model.Page == "TrackEditor" && !typing && (e.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.None && TrackEditorView.Shortcut(Model, e.Key))
        {
            e.Handled = true;
            return;
        }
        if (action is null) return;
        e.Handled = true;
        _ = action();
    }

    private void QueueRender()
    {
        if (renderQueued) return;
        renderQueued = true;
        Dispatcher.UIThread.Post(() => { renderQueued = false; Render(); }, DispatcherPriority.Render);
    }

    private void ApplyTheme()
    {
        RequestedThemeVariant = Model.Theme switch { "Light" => ThemeVariant.Light, "Dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };
        Classes.Set("compact", Model.Density == "Compact");
        Classes.Set("reduced-motion", Model.ReducedMotion);
        Title = Model.Workspace is { } w ? w.Document.Title + " – Jourfin" : "Jourfin";
        TitleText.Text = Title;
    }

    private void UpdateScale()
    {
        RootLayout.LayoutTransform = null;
        WorkspaceLayout.Width = ClientSize.Width;
        WorkspaceLayout.Height = ClientSize.Height;
    }

    /// <summary>Builds the views from the model.</summary>
    public void Render()
    {
        ApplyTheme();
        UpdateScale();
        StartHost.IsVisible = !Model.HasProject;
        ProjectShell.IsVisible = Model.HasProject;
        if (!Model.HasProject)
        {
            StartHost.Content = StartView.Build(this);
            Sidebar.Child = Header.Child = ToolbarHost.Child = InspectorHost.Child = null;
            MainContent.Content = null;
            return;
        }
        StartHost.Content = null;
        compactShown = CompactSidebar;
        Sidebar.Width = compactShown ? 60 : 236;
        // A rebuild replaces every control; one with an automation id that had the focus gets it back, so keyboard
        // work such as moving a range in the track profile goes on across changes.
        var focusedId = FocusManager?.GetFocusedElement() is Control focused ? AutomationProperties.GetAutomationId(focused) : null;
        Sidebar.Child = ShellViews.Sidebar(this);
        Header.Child = ShellViews.Header(this);
        ToolbarHost.Child = ShellViews.Toolbar(this);
        MainContent.Content = PageViews.Build(this);
        InspectorHost.IsVisible = Model.Selection is not null;
        InspectorHost.Child = Model.Selection is { } selection ? InspectorView.Build(this, selection) : null;
        if (!string.IsNullOrEmpty(focusedId)) RestoreFocus(focusedId);
    }

    /// <summary>Whether the sidebar shows icons only: in the track editor when the window is narrow.</summary>
    public bool CompactSidebar => Model.Page == "TrackEditor" && ClientSize.Width < 1500;

    private bool compactShown;

    private void RestoreFocus(string automationId, bool afterLayout = false)
    {
        var again = ProjectShell.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == automationId);
        if (again is null)
        {
            // Inside a scroll viewer or another template the new control appears only after layout.
            if (!afterLayout) Dispatcher.UIThread.Post(() => RestoreFocus(automationId, afterLayout: true), DispatcherPriority.Loaded);
            return;
        }
        if (TopLevel.GetTopLevel(again) is not null) again.Focus(NavigationMethod.Tab);
        else again.AttachedToVisualTree += (_, _) => again.Focus(NavigationMethod.Tab);
    }

    /// <summary>A short message at the bottom of the window, read out by screen readers.</summary>
    public void ShowToast(string message)
    {
        var text = Ui.Text(message).Res(TextBlock.ForegroundProperty, "Text").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(14, 0, 8, 0); });
        var icon = Ui.Icon("info", 16, "Accent");
        var close = Ui.IconButton("x", Model.Strings["Close"], "small");
        Border? toast = null;
        toast = new Border { Child = Ui.Columns("Auto,*,Auto", icon, text, close), Padding = new Thickness(16, 8, 8, 8), MaxWidth = 560 }.Classed("raised");
        Avalonia.Automation.AutomationProperties.SetLiveSetting(toast, Avalonia.Automation.AutomationLiveSetting.Polite);
        close.Click += (_, _) => ToastLayer.Children.Remove(toast);
        ToastLayer.Children.Add(toast);
        while (ToastLayer.Children.Count > 3) ToastLayer.Children.RemoveAt(0);
        DispatcherTimer.RunOnce(() => ToastLayer.Children.Remove(toast), TimeSpan.FromSeconds(5));
    }
}
