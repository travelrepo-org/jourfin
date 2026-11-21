namespace Jourfin.Geo;

/// <summary>A position in degrees, WGS 84.</summary>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
public readonly record struct GeoPoint(double Latitude, double Longitude);

/// <summary>A rectangle in degrees. <see cref="West"/> may be greater than 180 when it crosses the date line.</summary>
/// <param name="South">Southern edge.</param>
/// <param name="West">Western edge.</param>
/// <param name="North">Northern edge.</param>
/// <param name="East">Eastern edge, unwrapped (greater than <see cref="West"/>).</param>
public readonly record struct GeoBounds(double South, double West, double North, double East)
{
    /// <summary>The centre.</summary>
    public GeoPoint Center => new((South + North) / 2, Geodesy.Normalize((West + East) / 2));

    /// <summary>The smallest bounds holding all points; longitudes are unwrapped so a group across the date line stays narrow.</summary>
    /// <param name="points">The points.</param>
    public static GeoBounds? Of(IEnumerable<GeoPoint> points)
    {
        var list = points.ToList();
        if (list.Count == 0) return null;
        // The narrowest span: everything except the widest gap between neighbouring longitudes.
        var sorted = list.Select(p => Geodesy.Normalize(p.Longitude)).Order().ToList();
        var gap = Enumerable.Range(0, sorted.Count).Select(i => (i, d: (i + 1 < sorted.Count ? sorted[i + 1] : sorted[0] + 360) - sorted[i])).MaxBy(x => x.d);
        var west = sorted[(gap.i + 1) % sorted.Count];
        var east = sorted[gap.i];
        if (east < west) east += 360;
        return new GeoBounds(list.Min(p => p.Latitude), west, list.Max(p => p.Latitude), east);
    }

    /// <summary>These bounds grown by a fraction of their size on every side, with a minimum in degrees.</summary>
    /// <param name="fraction">The fraction, such as 0.1.</param>
    /// <param name="minimum">The smallest half-size in degrees.</param>
    public GeoBounds Pad(double fraction, double minimum = 0.005)
    {
        var dy = Math.Max((North - South) * fraction, minimum);
        var dx = Math.Max((East - West) * fraction, minimum);
        return new GeoBounds(Math.Max(-85, South - dy), West - dx, Math.Min(85, North + dy), East + dx);
    }
}

/// <summary>Distances, great circles and longitudes on the sphere.</summary>
public static class Geodesy
{
    /// <summary>The mean Earth radius in kilometres.</summary>
    public const double EarthRadiusKm = 6371.0088;

    /// <summary>A longitude in [-180, 180).</summary>
    /// <param name="longitude">Any longitude.</param>
    public static double Normalize(double longitude)
    {
        var l = (longitude + 180) % 360;
        if (l < 0) l += 360;
        return l - 180;
    }

    /// <summary>Longitudes made continuous: each differs from the one before by at most 180°, so a line across the date line does not jump.</summary>
    /// <param name="longitudes">Longitudes in order.</param>
    public static IEnumerable<double> Unwrap(IEnumerable<double> longitudes)
    {
        double? previous = null;
        foreach (var l in longitudes)
        {
            var value = l;
            if (previous is { } p)
            {
                while (value - p > 180) value -= 360;
                while (value - p < -180) value += 360;
            }
            previous = value;
            yield return value;
        }
    }

    /// <summary>The great-circle distance in kilometres.</summary>
    /// <param name="a">One point.</param>
    /// <param name="b">The other.</param>
    public static double DistanceKm(GeoPoint a, GeoPoint b)
    {
        var (la1, la2) = (Rad(a.Latitude), Rad(b.Latitude));
        var h = Math.Pow(Math.Sin((la2 - la1) / 2), 2) + Math.Cos(la1) * Math.Cos(la2) * Math.Pow(Math.Sin(Rad(b.Longitude - a.Longitude) / 2), 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Points along the great circle from <paramref name="a"/> to <paramref name="b"/>, ends included, longitudes unwrapped.</summary>
    /// <param name="a">The start.</param>
    /// <param name="b">The end.</param>
    /// <param name="segments">How many pieces; at least 1.</param>
    public static IReadOnlyList<GeoPoint> GreatCircle(GeoPoint a, GeoPoint b, int segments = 64)
    {
        segments = Math.Max(1, segments);
        var (p1, l1, p2, l2) = (Rad(a.Latitude), Rad(a.Longitude), Rad(b.Latitude), Rad(b.Longitude));
        var d = 2 * Math.Asin(Math.Sqrt(Math.Pow(Math.Sin((p2 - p1) / 2), 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Pow(Math.Sin((l2 - l1) / 2), 2)));
        var points = new List<GeoPoint>(segments + 1);
        for (var i = 0; i <= segments; i++)
        {
            var f = (double)i / segments;
            if (d < 1e-12)
            {
                points.Add(a);
                continue;
            }
            var s1 = Math.Sin((1 - f) * d) / Math.Sin(d);
            var s2 = Math.Sin(f * d) / Math.Sin(d);
            var x = s1 * Math.Cos(p1) * Math.Cos(l1) + s2 * Math.Cos(p2) * Math.Cos(l2);
            var y = s1 * Math.Cos(p1) * Math.Sin(l1) + s2 * Math.Cos(p2) * Math.Sin(l2);
            var z = s1 * Math.Sin(p1) + s2 * Math.Sin(p2);
            points.Add(new GeoPoint(Deg(Math.Atan2(z, Math.Sqrt(x * x + y * y))), Deg(Math.Atan2(y, x))));
        }
        var lons = Unwrap(points.Select(p => p.Longitude)).ToList();
        return [.. points.Select((p, i) => p with { Longitude = lons[i] })];
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180;

    private static double Deg(double radians) => radians * 180 / Math.PI;
}
