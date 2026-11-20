using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Jourfin.Geo;
using Jourfin.UI;

namespace Jourfin.Tests.Desktop;

/// <summary>The map view works with the keyboard alone (T01).</summary>
public sealed class MapViewTests
{
    private static (Window Window, MapView Map) Show()
    {
        var map = new MapView { Content = new GeoBounds(34.6, 135.4, 36.8, 139.8) };
        var window = new Window { Width = 800, Height = 500, Content = map };
        window.Show();
        Probe.Layout();
        map.Focus();
        return (window, map);
    }

    [AvaloniaFact]
    public void ArrowKeysPanPlusAndMinusZoomAndHomeFits()
    {
        var (window, map) = Show();
        var fitted = map.Scene()!.Camera;
        Assert.InRange(fitted.Center.Latitude, 35, 36.5);
        Assert.InRange(fitted.Zoom, 5, 8);

        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        Assert.True(map.Camera.Center.Longitude > fitted.Center.Longitude);
        window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
        Assert.True(map.Camera.Center.Latitude > fitted.Center.Latitude);
        window.KeyPress(Key.OemPlus, RawInputModifiers.None, PhysicalKey.Equal, null);
        Assert.Equal(fitted.Zoom + 1, map.Camera.Zoom, 6);
        window.KeyPress(Key.OemMinus, RawInputModifiers.None, PhysicalKey.Minus, null);
        window.KeyPress(Key.OemMinus, RawInputModifiers.None, PhysicalKey.Minus, null);
        Assert.Equal(fitted.Zoom - 1, map.Camera.Zoom, 6);
        window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
        Assert.Equal(fitted, map.Camera);
        window.Close();
    }

    [AvaloniaFact]
    public void DraggingMovesTheMapAndTheWheelZoomsAroundThePointer()
    {
        var (window, map) = Show();
        var before = map.Scene()!.Camera;
        window.MouseDown(new Point(400, 250), MouseButton.Left);
        window.MouseMove(new Point(300, 250));
        window.MouseUp(new Point(300, 250), MouseButton.Left);
        Assert.True(map.Camera.Center.Longitude > before.Center.Longitude, "dragging left shows what lies east");
        window.MouseWheel(new Point(400, 250), new Vector(0, 2));
        Assert.True(map.Camera.Zoom > before.Zoom);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheMapPageShowsAMapThatCanBeFocused()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        Probe.Layout();
        t.Model.Navigate("Map");
        Probe.Layout();
        var map = Probe.All<MapView>(t.Window).Single();
        Assert.True(map.Focusable);
        Assert.Equal("Map", Avalonia.Automation.AutomationProperties.GetName(map));
        Assert.Contains("Arrow keys", Avalonia.Automation.AutomationProperties.GetHelpText(map), StringComparison.Ordinal);
    }
}
