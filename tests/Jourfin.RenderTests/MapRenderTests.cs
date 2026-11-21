using Jourfin.Geo;
using Jourfin.Rendering.Maps;
using Jourfin.Templates;

namespace Jourfin.RenderTests;

/// <summary>Reference renders of the offline map styles (T01): Japan, New Zealand across the date line, Hamburg.</summary>
public sealed class MapRenderTests
{
    public static readonly GeoPoint Tokyo = new(35.6762, 139.6503);
    public static readonly GeoPoint Kyoto = new(35.0116, 135.7681);
    public static readonly GeoPoint Nikko = new(36.7199, 139.6982);
    public static readonly GeoPoint Osaka = new(34.6937, 135.5023);
    public static readonly GeoPoint Auckland = new(-36.8485, 174.7633);
    public static readonly GeoPoint Vancouver = new(49.2827, -123.1207);
    public static readonly GeoPoint Hamburg = new(53.5511, 9.9937);

    public static TheoryData<string, string, string> Scenes()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var place in new[] { "japan", "new-zealand", "hamburg" })
        {
            foreach (var style in new[] { "outline", "minimal" })
            {
                foreach (var theme in new[] { "light", "dark" }) data.Add(place, style, theme);
            }
        }
        return data;
    }

    public static MapScene Scene(string place, string style, string theme)
    {
        var mapStyle = BuiltInTemplates.MapStyle("jourfin.maps." + style)!;
        var colors = BuiltInTemplates.Theme(theme == "dark" ? "jourfin.themes.calm-night" : "jourfin.themes.calm")!;
        const int width = 640, height = 400;
        return place switch
        {
            "japan" => new MapScene(MapRenderer.Fit(GeoBounds.Of([Tokyo, Kyoto, Nikko, Osaka])!.Value.Pad(0.6), width, height), width, height, mapStyle, colors)
            {
                Lines = [new MapLine([Tokyo, Nikko], MapLineKind.Measured), new MapLine([Tokyo, Kyoto, Osaka], MapLineKind.Inferred)],
                Markers = [new MapMarker(Nikko), new MapMarker(Kyoto, Inferred: true)],
            },
            // From Auckland across the date line to Vancouver: one arc, never a line back across the map.
            "new-zealand" => new MapScene(new MapCamera(new GeoPoint(5, -160), 1.6), width, height, mapStyle, colors)
            {
                Lines = [new MapLine([Auckland, Vancouver], MapLineKind.Leg)],
                Markers = [new MapMarker(Auckland), new MapMarker(Vancouver)],
            },
            _ => new MapScene(new MapCamera(Hamburg, 9), width, height, mapStyle, colors)
            {
                Lines = [new MapLine([new GeoPoint(53.5436, 9.9886), new GeoPoint(53.5413, 9.9841), new GeoPoint(53.5598, 9.9817)], MapLineKind.Measured)],
            },
        };
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void OfflineMapsLookAsTheirReferences(string place, string style, string theme)
    {
        using var bitmap = MapRenderer.Render(Scene(place, style, theme));
        RenderSupport.Matches(bitmap, $"maps/{place}-{style}-{theme}");
    }

    [Fact]
    public void TheSameSceneGivesTheSamePixels()
    {
        using var a = MapRenderer.Render(Scene("japan", "outline", "light"));
        using var b = MapRenderer.Render(Scene("japan", "outline", "light"));
        Assert.Equal(a.Bytes, b.Bytes);
    }
}
