using CsCheck;
using Jourfin.Geo;
using Jourfin.Templates;

namespace Jourfin.Tests.Geo;

/// <summary>The bundled map data, geodesy and projections (T01).</summary>
public sealed class MapDataTests
{
    [Fact]
    public void TheBundledDataHasEveryLayerAtItsScales()
    {
        var data = MapData.Default;
        Assert.Equal(["borders", "coastline", "countries", "lakes", "land", "places", "regions", "rivers"], data.Layers.Select(l => l.Name).Distinct().Order());
        Assert.Equal([110, 50, 10], data.Layers.Where(l => l.Name == "land").Select(l => l.Scale));
        var places = data.Layer("places", 10)!;
        var tokyo = places.Features.First(f => places.Property(f, "name") == "Tokyo");
        Assert.Equal("Asia/Tokyo", places.Property(tokyo, "timezone"));
        Assert.InRange(tokyo.South * MapData.Quantum, 35.5, 35.8);
        var japan = data.Layer("countries", 50)!.Features.Single(f => data.Layer("countries", 50)!.Property(f, "iso_a2") == "JP");
        Assert.Equal("Japan", data.Layer("countries", 50)!.Property(japan, "name"));
    }

    [Fact]
    public void ALayerAtACoarserScaleFallsBackToTheNearestDetailedOne()
    {
        Assert.Equal(50, MapData.Default.Layer("coastline", 110)!.Scale);
        Assert.Equal(10, MapData.Default.Layer("regions", 50)!.Scale);
        Assert.Equal(110, MapData.Default.Layer("land", 110)!.Scale);
    }

    [Fact]
    public void AFlightAcrossTheDateLineStaysContinuous()
    {
        var tokyo = new GeoPoint(35.6762, 139.6503);
        var vancouver = new GeoPoint(49.2827, -123.1207);
        var arc = Geodesy.GreatCircle(tokyo, vancouver, 64);
        Assert.Equal(65, arc.Count);
        Assert.All(arc.Zip(arc.Skip(1)), p => Assert.True(Math.Abs(p.Second.Longitude - p.First.Longitude) < 10));
        Assert.True(arc.Max(p => p.Longitude) > 180, "the arc goes east across 180°, unwrapped");
        Assert.InRange(Geodesy.DistanceKm(tokyo, vancouver), 7500, 7600);
        Assert.True(arc.Max(p => p.Latitude) > 49.3, "a great circle bends towards the pole");
    }

    [Fact]
    public void BoundsAcrossTheDateLineStayNarrow()
    {
        // Tokyo, Auckland and Vancouver: the narrow way round goes east across the Pacific, 97° wide.
        var bounds = GeoBounds.Of([new GeoPoint(35.6762, 139.6503), new GeoPoint(-36.8485, 174.7633), new GeoPoint(49.2827, -123.1207)])!.Value;
        Assert.Equal(139.6503, bounds.West, 4);
        Assert.InRange(bounds.East - bounds.West, 96, 98);
        Assert.InRange(Geodesy.Normalize(bounds.Center.Longitude), -180, 180);
        Assert.Null(GeoBounds.Of([]));
    }

    [Fact]
    public void ProjectionsRoundTrip()
    {
        Gen.Select(Gen.Double[-80, 80], Gen.Double[-180, 180]).Sample((lat, lon) =>
        {
            foreach (var projection in new[] { Projections.Mercator, Projections.EqualEarth })
            {
                var (x, y) = projection.Forward(lat, lon);
                var back = projection.Inverse(x, y);
                if (Math.Abs(back.Latitude - lat) > 1e-6 || Math.Abs(back.Longitude - lon) > 1e-6) return false;
            }
            return true;
        }, iter: 500);
        Assert.Equal(0.5, Projections.Mercator.Forward(0, 0).X, 9);
        Assert.Equal(0.5, Projections.EqualEarth.Forward(0, 0).X, 9);
    }

    [Fact]
    public void ReadingIsStableAndRejectsOtherFiles()
    {
        Assert.Throws<InvalidDataException>(() => MapData.Read(new MemoryStream("not a map at all"u8.ToArray())));
    }

    [Fact]
    public void TheBuiltInStylesAndThemesResolve()
    {
        Assert.Equal(["jourfin.maps.editing", "jourfin.maps.minimal", "jourfin.maps.outline", "jourfin.maps.street"], BuiltInTemplates.MapStyles.Select(s => s.Id));
        // Every colour of the street style resolves in both themes too.
        foreach (var layer in BuiltInTemplates.MapStyle("jourfin.maps.street")!.Vector)
        {
            foreach (var color in new[] { layer.Fill, layer.Stroke, layer.Text, layer.Halo }.Where(c => c is not null))
            {
                Assert.NotNull(BuiltInTemplates.Theme("jourfin.themes.calm")!.Resolve(color));
                Assert.NotNull(BuiltInTemplates.Theme("jourfin.themes.calm-night")!.Resolve(color));
            }
        }
        var outline = BuiltInTemplates.MapStyle("jourfin.maps.outline")!;
        var light = BuiltInTemplates.Theme("jourfin.themes.calm")!;
        var dark = BuiltInTemplates.Theme(light.DarkVariant!)!;
        foreach (var layer in outline.Layers.Values)
        {
            foreach (var color in new[] { layer.Fill, layer.Stroke, layer.Text, layer.Halo }.Where(c => c is not null))
            {
                Assert.NotNull(light.Resolve(color));
                Assert.NotNull(dark.Resolve(color));
            }
        }
        Assert.True(outline.Offline);
        Assert.Null(outline.Attribution);
        Assert.True(outline.Layers["rivers"].VisibleAt(5));
        Assert.False(outline.Layers["rivers"].VisibleAt(2));
    }
}
