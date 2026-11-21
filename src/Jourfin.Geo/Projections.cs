namespace Jourfin.Geo;

/// <summary>A map projection to a plane where the whole world spans x from 0 to 1.</summary>
public interface IProjection
{
    /// <summary>The projection's id as styles name it: <c>mercator</c> or <c>equal-earth</c>.</summary>
    string Id { get; }

    /// <summary>The world's height in the same units as its width of 1.</summary>
    double WorldHeight { get; }

    /// <summary>A position on the plane; x grows east, y grows south. Longitudes outside [-180, 180) give x outside [0, 1).</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east, unwrapped.</param>
    (double X, double Y) Forward(double latitude, double longitude);

    /// <summary>The position at a point of the plane.</summary>
    /// <param name="x">Across.</param>
    /// <param name="y">Down.</param>
    GeoPoint Inverse(double x, double y);
}

/// <summary>Projections by id.</summary>
public static class Projections
{
    /// <summary>Web Mercator, for regional maps.</summary>
    public static readonly IProjection Mercator = new WebMercator();

    /// <summary>Equal Earth, an equal-area projection for whole-world maps.</summary>
    public static readonly IProjection EqualEarth = new EqualEarthProjection();

    /// <summary>A projection by its id.</summary>
    /// <param name="id">The id.</param>
    public static IProjection ById(string id) => id switch
    {
        "equal-earth" => EqualEarth,
        _ => Mercator,
    };

    private sealed class WebMercator : IProjection
    {
        private const double Limit = 85.0511287798;

        public string Id => "mercator";

        public double WorldHeight => 1;

        public (double X, double Y) Forward(double latitude, double longitude)
        {
            var lat = Math.Clamp(latitude, -Limit, Limit) * Math.PI / 180;
            return ((longitude + 180) / 360, (1 - Math.Log(Math.Tan(lat) + 1 / Math.Cos(lat)) / Math.PI) / 2);
        }

        public GeoPoint Inverse(double x, double y) =>
            new(Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) * 180 / Math.PI, x * 360 - 180);
    }

    // Šavrič, Patterson and Jenny (2018). Scaled so the equator spans x from 0 to 1.
    private sealed class EqualEarthProjection : IProjection
    {
        private const double A1 = 1.340264, A2 = -0.081106, A3 = 0.000893, A4 = 0.003796;
        private static readonly double M = Math.Sqrt(3) / 2;
        private static readonly double HalfWidth = 2 * Math.Sqrt(3) * Math.PI / (3 * A1);

        public string Id => "equal-earth";

        public double WorldHeight => Y(Math.PI / 2) * 2 / (2 * HalfWidth);

        public (double X, double Y) Forward(double latitude, double longitude)
        {
            var phi = latitude * Math.PI / 180;
            var theta = Math.Asin(M * Math.Sin(phi));
            var t2 = theta * theta;
            var t6 = t2 * t2 * t2;
            var x = 2 * Math.Sqrt(3) * (longitude * Math.PI / 180) * Math.Cos(theta) / (3 * (9 * A4 * t6 * t2 + 7 * A3 * t6 + 3 * A2 * t2 + A1));
            var y = theta * (A4 * t6 * t2 + A3 * t6 + A2 * t2 + A1);
            return ((x + HalfWidth) / (2 * HalfWidth), (Y(Math.PI / 2) - y) / (2 * HalfWidth));
        }

        public GeoPoint Inverse(double x, double y)
        {
            var px = x * 2 * HalfWidth - HalfWidth;
            var py = Y(Math.PI / 2) - y * 2 * HalfWidth;
            var theta = py;
            for (var i = 0; i < 12; i++)
            {
                var t2 = theta * theta;
                var t6 = t2 * t2 * t2;
                var f = theta * (A1 + A2 * t2 + t6 * (A3 + A4 * t2)) - py;
                var fp = A1 + 3 * A2 * t2 + t6 * (7 * A3 + 9 * A4 * t2);
                theta -= f / fp;
            }
            var tt = theta * theta;
            var tt6 = tt * tt * tt;
            var lon = 3 * px * (A1 + 3 * A2 * tt + tt6 * (7 * A3 + 9 * A4 * tt)) / (2 * Math.Sqrt(3) * Math.Cos(theta));
            return new GeoPoint(Math.Asin(Math.Sin(theta) / M) * 180 / Math.PI, lon * 180 / Math.PI);
        }

        private static double Y(double phi)
        {
            var theta = Math.Asin(M * Math.Sin(phi));
            var t2 = theta * theta;
            var t6 = t2 * t2 * t2;
            return theta * (A4 * t6 * t2 + A3 * t6 + A2 * t2 + A1);
        }
    }
}
