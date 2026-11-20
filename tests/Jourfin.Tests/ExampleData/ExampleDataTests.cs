using System.Globalization;
using System.Text.RegularExpressions;
using Jourfin.Tests.Format;
using YamlDotNet.RepresentationModel;

namespace Jourfin.Tests.ExampleData;

/// <summary>
/// Examples use only the places, zones, currencies, people and addresses of <c>tests/example-data.yaml</c>
/// (AGENTS.md, "Example data"). This scans the repository's text files for what can be checked by machine:
/// coordinates far from every allowed city, time zones, currency codes, e-mail addresses and GitHub handles.
/// Names of places cannot be checked this way; reviews still have to.
/// </summary>
public sealed partial class ExampleDataTests
{
    private static readonly string[] Extensions = [".cs", ".md", ".yaml", ".yml", ".json", ".py", ".axaml", ".html", ".txt", ".gpx", ".kml", ".geojson", ".tcx", ".csv", ".iss", ".ps1", ".sh"];

    // Third-party texts and generated files that quote other projects; never examples.
    private static readonly string[] Skipped = ["licenses/", "THIRD_PARTY_NOTICES.md", "assets/", "mapdata/", "eng/dependency-audit", "packages.lock.json", "packages.nuget.lock.json", "artifacts/", "/bin/", "/obj/"];

    private sealed record City(string Name, string Zone, double Latitude, double Longitude);

    private sealed record Allowed(IReadOnlyList<City> Cities, double RadiusKm, double PolarLatitude, ISet<string> Zones, ISet<string> Currencies, ISet<string> Handles, IReadOnlyList<string> EmailDomains);

    private static readonly Lazy<Allowed> List = new(Load);

    private static Allowed Load()
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(File.ReadAllText(Path.Combine(FormatSupport.Root, "tests", "example-data.yaml"))));
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;
        YamlNode Get(string key) => root.Children[new YamlScalarNode(key)];
        string[] Strings(string key) => [.. ((YamlSequenceNode)Get(key)).Children.Cast<YamlScalarNode>().Select(n => n.Value!)];
        double Number(YamlNode node) => double.Parse(((YamlScalarNode)node).Value!, CultureInfo.InvariantCulture);
        var cities = ((YamlSequenceNode)Get("cities")).Children.Cast<YamlMappingNode>().Select(c =>
        {
            var at = (YamlSequenceNode)c.Children[new YamlScalarNode("at")];
            return new City(((YamlScalarNode)c.Children[new YamlScalarNode("name")]).Value!, ((YamlScalarNode)c.Children[new YamlScalarNode("zone")]).Value!, Number(at.Children[0]), Number(at.Children[1]));
        }).ToList();
        return new Allowed(
            cities,
            Number(Get("radius_km")),
            Number(Get("polar_latitude")),
            cities.Select(c => c.Zone).Concat(Strings("other_zones")).ToHashSet(StringComparer.Ordinal),
            Strings("currencies").Concat(Strings("three_decimal_currencies")).Concat(Strings("test_currencies")).ToHashSet(StringComparer.Ordinal),
            Strings("github_handles").Concat(Strings("github_organisations")).ToHashSet(StringComparer.OrdinalIgnoreCase),
            [.. Strings("email_domains"), .. Strings("email_suffixes")]);
    }

    private static IEnumerable<(string Path, string Text)> Files()
    {
        var root = FormatSupport.Root;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith(".git/", StringComparison.Ordinal) || Skipped.Any(s => relative.Contains(s, StringComparison.Ordinal))) continue;
            if (!Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
            if (relative == "tests/example-data.yaml" || relative.EndsWith("ExampleDataTests.cs", StringComparison.Ordinal)) continue;
            yield return (relative, File.ReadAllText(file));
        }
    }

    private static string Where(string path, string text, int index) => $"{path}:{text.AsSpan(0, index).Count('\n') + 1}";

    private static double Kilometres(double lat1, double lon1, double lat2, double lon2)
    {
        double R(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(R(lat2 - lat1) / 2), 2) + Math.Cos(R(lat1)) * Math.Cos(R(lat2)) * Math.Pow(Math.Sin(R(lon2 - lon1) / 2), 2);
        return 6371 * 2 * Math.Asin(Math.Sqrt(a));
    }

    // "latitude: 35.0116 … longitude: 135.7681" (YAML, JSON, GPX attributes) and a pair of numbers with at least
    // three decimals each, such as "[36.738, 139.501]", "35.0116, 135.7681" in code, or a track point after its time.
    [GeneratedRegex(@"lat(?:itude)?""?\s*[:=]\s*""?(-?\d{1,2}\.\d+)""?[\s\S]{0,80}?lon(?:gitude)?""?\s*[:=]\s*""?(-?\d{1,3}\.\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex NamedPair();

    [GeneratedRegex(@"(?<![\d.])(-?\d{1,2}\.\d{3,})\s*,\s*(-?\d{1,3}\.\d{3,})(?![\d.])")]
    private static partial Regex BarePair();

    [GeneratedRegex(@"\b(?:Africa|America|Antarctica|Arctic|Asia|Atlantic|Australia|Europe|Indian|Pacific|Etc)/[A-Za-z_+\-0-9]+(?:/[A-Za-z_]+)?")]
    private static partial Regex Zone();

    [GeneratedRegex(@"currency""?\s*[:=]\s*""?([A-Z]{3})\b")]
    private static partial Regex Currency();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@([A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+)")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<![A-Za-z0-9.\-])github\.com/([A-Za-z0-9\-]+)")]
    private static partial Regex GitHub();

    private static IEnumerable<string> Coordinates(string path, string text)
    {
        var allowed = List.Value;
        foreach (var match in NamedPair().Matches(text).Concat(BarePair().Matches(text)))
        {
            var lat = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var lon = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            if (Math.Abs(lat) > 90 || Math.Abs(lon) > 180 || Math.Abs(lat) >= allowed.PolarLatitude) continue;
            // Small numbers such as crop fractions or speeds are no coordinates.
            if (Math.Abs(lat) < 1 && Math.Abs(lon) < 1) continue;
            var nearest = allowed.Cities.MinBy(c => Kilometres(lat, lon, c.Latitude, c.Longitude))!;
            var km = Kilometres(lat, lon, nearest.Latitude, nearest.Longitude);
            if (km > allowed.RadiusKm) yield return $"{Where(path, text, match.Index)}: {lat}, {lon} is {km:0} km from {nearest.Name}";
        }
    }

    private static IEnumerable<string> Zones(string path, string text) => Zone().Matches(text)
        .Where(m => !List.Value.Zones.Contains(m.Value) && !(m.Value.StartsWith("Etc/GMT", StringComparison.Ordinal) && List.Value.Zones.Contains("Etc/GMT*")))
        .Select(m => $"{Where(path, text, m.Index)}: {m.Value}");

    private static IEnumerable<string> Currencies(string path, string text) => Currency().Matches(text)
        .Where(m => !List.Value.Currencies.Contains(m.Groups[1].Value))
        .Select(m => $"{Where(path, text, m.Index)}: {m.Groups[1].Value}");

    private static IEnumerable<string> Emails(string path, string text) => Email().Matches(text)
        .Where(m => !List.Value.EmailDomains.Any(d => d.StartsWith('.') ? m.Groups[1].Value.EndsWith(d, StringComparison.OrdinalIgnoreCase) : m.Groups[1].Value.Equals(d, StringComparison.OrdinalIgnoreCase)))
        // Package and version notations such as "pkg@1.2.3" are no addresses.
        .Where(m => !char.IsDigit(m.Groups[1].Value[0]))
        .Select(m => $"{Where(path, text, m.Index)}: {m.Value}");

    private static IEnumerable<string> Handles(string path, string text) =>
        path.StartsWith("tests/", StringComparison.Ordinal) || path.StartsWith("samples/", StringComparison.Ordinal) || path.StartsWith("templates/", StringComparison.Ordinal)
            ? GitHub().Matches(text).Where(m => !List.Value.Handles.Contains(m.Groups[1].Value)).Select(m => $"{Where(path, text, m.Index)}: {m.Value}")
            : [];

    private static void Check(string what, Func<string, string, IEnumerable<string>> check)
    {
        var problems = Files().SelectMany(f => check(f.Path, f.Text)).ToList();
        Assert.True(problems.Count == 0, what + " (tests/example-data.yaml):\n" + string.Join("\n", problems));
    }

    [Fact]
    public void CoordinatesAreNearAnAllowedCity() => Check("Coordinates outside the example places", Coordinates);

    [Fact]
    public void TimeZonesAreTheAllowedOnes() => Check("Time zones outside the example places", Zones);

    [Fact]
    public void CurrenciesAreTheAllowedOnes() => Check("Currencies outside the example list", Currencies);

    [Fact]
    public void EmailAddressesUseTheReservedDomains() => Check("E-mail addresses outside the reserved domains", Emails);

    [Fact]
    public void GitHubAccountsInTestsAndSamplesDoNotExist() => Check("GitHub accounts that may exist", Handles);

    // Each check finds what it is for, and leaves the allowed form alone.
    [Theory]
    [InlineData("coordinates", "position: {latitude: 40.7128, longitude: -74.0060}", true)]
    [InlineData("coordinates", "- [2027-04-05T00:12:03Z, 48.2082, 16.3738, 171.0]", true)]
    [InlineData("coordinates", "new TrackPoint(t, -33.8688, 151.2093, null)", true)]
    [InlineData("coordinates", "position: {latitude: 36.7383, longitude: 139.5014}", false)]
    [InlineData("coordinates", "at: [78.2232, 15.6267]", false)]
    [InlineData("coordinates", "crop: {x: 0.125, y: 0.875}", false)]
    [InlineData("zones", "timezone: Europe/Vienna", true)]
    [InlineData("zones", "timezone: America/St_Johns", false)]
    [InlineData("zones", "zone: Etc/GMT+3", false)]
    [InlineData("currencies", "currency: GBP", true)]
    [InlineData("currencies", "\"currency\": \"XTS\"", false)]
    [InlineData("emails", "alex@gmail.com", true)]
    [InlineData("emails", "alex@example.com, sam@trip.example", false)]
    [InlineData("handles", "https://github.com/alex", true)]
    [InlineData("handles", "https://github.com/alex-travels/kyoto-trip", false)]
    public void TheChecksFindWhatTheyAreFor(string check, string text, bool found)
    {
        Func<string, string, IEnumerable<string>> run = check switch
        {
            "coordinates" => Coordinates,
            "zones" => Zones,
            "currencies" => Currencies,
            "emails" => Emails,
            _ => Handles,
        };
        Assert.Equal(found, run("tests/planted.yaml", text).Any());
    }

    [Fact]
    public void TheSampleTripStaysInsideTheList()
    {
        var allowed = List.Value;
        var yaml = new YamlStream();
        yaml.Load(new StringReader(File.ReadAllText(Path.Combine(FormatSupport.Root, "tests", "example-data.yaml"))));
        var trip = (YamlMappingNode)((YamlMappingNode)yaml.Documents[0].RootNode).Children[new YamlScalarNode("sample_trip")];
        foreach (var place in ((YamlSequenceNode)trip.Children[new YamlScalarNode("places")]).Children.Cast<YamlMappingNode>())
        {
            var at = (YamlSequenceNode)place.Children[new YamlScalarNode("at")];
            var lat = double.Parse(((YamlScalarNode)at.Children[0]).Value!, CultureInfo.InvariantCulture);
            var lon = double.Parse(((YamlScalarNode)at.Children[1]).Value!, CultureInfo.InvariantCulture);
            Assert.Contains(allowed.Cities, c => Kilometres(lat, lon, c.Latitude, c.Longitude) <= allowed.RadiusKm);
        }
        Assert.Equal(21, allowed.Cities.Count);
    }
}
