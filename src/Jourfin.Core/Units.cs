namespace Jourfin.Core;

/// <summary>A length on paper, in millimetres. Print productions use it for page sizes and frames.</summary>
/// <param name="Value">Millimetres.</param>
public readonly record struct Millimetres(double Value)
{
    /// <summary>Millimetres per inch.</summary>
    public const double PerInch = 25.4;

    /// <summary>The length in pixels at a resolution.</summary>
    /// <param name="dotsPerInch">Pixels per inch, such as 300 for print.</param>
    public Pixels ToPixels(double dotsPerInch) => new(Value / PerInch * dotsPerInch);
}

/// <summary>A length on screen, in pixels. Slideshows and videos use it for page sizes and frames.</summary>
/// <param name="Value">Pixels.</param>
public readonly record struct Pixels(double Value);

/// <summary>A duration in seconds, for page durations, transitions and motion.</summary>
/// <param name="Value">Seconds; never negative.</param>
public readonly record struct Seconds(double Value)
{
    /// <summary>The same duration as a Noda Time duration.</summary>
    public NodaTime.Duration ToDuration() => NodaTime.Duration.FromSeconds(Value);
}

/// <summary>The unit a production measures its pages in.</summary>
public enum PageUnit
{
    /// <summary>Millimetres, for print.</summary>
    Millimetres,

    /// <summary>Pixels, for screens.</summary>
    Pixels,
}

/// <summary>A width and height in a production's unit.</summary>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct Size(double Width, double Height);

/// <summary>An axis-aligned rectangle in a production's unit, measured from the page's top left corner.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="Width">Width; not negative.</param>
/// <param name="Height">Height; not negative.</param>
public readonly record struct Rect(double X, double Y, double Width, double Height)
{
    /// <summary>The right edge.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double Right => X + Width;

    /// <summary>The bottom edge.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double Bottom => Y + Height;

    /// <summary>The same rectangle moved.</summary>
    /// <param name="dx">Horizontal offset.</param>
    /// <param name="dy">Vertical offset.</param>
    public Rect Offset(double dx, double dy) => this with { X = X + dx, Y = Y + dy };
}

/// <summary>
/// A projective transform of the plane as a 3 × 3 matrix in row-major order, used for the perspective "tilt"
/// of a photo. Points are row vectors: <c>[x y 1] · M</c>, then divided by the third component.
/// </summary>
/// <param name="M11">Row 1, column 1.</param>
/// <param name="M12">Row 1, column 2.</param>
/// <param name="M13">Row 1, column 3 (perspective in x).</param>
/// <param name="M21">Row 2, column 1.</param>
/// <param name="M22">Row 2, column 2.</param>
/// <param name="M23">Row 2, column 3 (perspective in y).</param>
/// <param name="M31">Row 3, column 1 (translation in x).</param>
/// <param name="M32">Row 3, column 2 (translation in y).</param>
/// <param name="M33">Row 3, column 3.</param>
public readonly record struct Transform3(
    double M11, double M12, double M13,
    double M21, double M22, double M23,
    double M31, double M32, double M33)
{
    /// <summary>The transform that changes nothing.</summary>
    public static Transform3 Identity { get; } = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    /// <summary>Applies the transform to a point.</summary>
    /// <param name="x">The point's x.</param>
    /// <param name="y">The point's y.</param>
    public (double X, double Y) Apply(double x, double y)
    {
        var w = x * M13 + y * M23 + M33;
        return ((x * M11 + y * M21 + M31) / w, (x * M12 + y * M22 + M32) / w);
    }

    /// <summary>This transform followed by <paramref name="next"/>.</summary>
    /// <param name="next">The transform applied after this one.</param>
    public Transform3 Then(Transform3 next) => new(
        M11 * next.M11 + M12 * next.M21 + M13 * next.M31,
        M11 * next.M12 + M12 * next.M22 + M13 * next.M32,
        M11 * next.M13 + M12 * next.M23 + M13 * next.M33,
        M21 * next.M11 + M22 * next.M21 + M23 * next.M31,
        M21 * next.M12 + M22 * next.M22 + M23 * next.M32,
        M21 * next.M13 + M22 * next.M23 + M23 * next.M33,
        M31 * next.M11 + M32 * next.M21 + M33 * next.M31,
        M31 * next.M12 + M32 * next.M22 + M33 * next.M32,
        M31 * next.M13 + M32 * next.M23 + M33 * next.M33);
}
