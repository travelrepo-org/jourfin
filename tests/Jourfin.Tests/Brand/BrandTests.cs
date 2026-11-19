using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Jourfin.Application;
using Jourfin.Tests.Format;

namespace Jourfin.Tests.Brand;

public sealed partial class BrandTests
{
    [Theory]
    [InlineData("0.1.0", "Golden Grouper")]
    [InlineData("0.1.1", "Gregarious Grouper")]
    [InlineData("0.1.2", "Groovy Grouper")]
    [InlineData("0.2.0", "Bright Beluga")]
    [InlineData("0.3.0", "Kinetic Koi")]
    public void CodeNamesAreStable(string version, string expected) => Assert.Equal(expected, CodeNames.For(version));

    [Fact]
    public void APatchChangesOnlyTheAdjective()
    {
        foreach (var feature in new[] { "0.1", "0.2", "0.7", "1.0", "1.4" })
        {
            var creature = CodeNames.For(feature + ".0").Split(' ')[1];
            var names = Enumerable.Range(0, 9).Select(patch => CodeNames.For($"{feature}.{patch}")).ToList();
            Assert.All(names, n => Assert.Equal(creature, n.Split(' ')[1]));
            Assert.All(names, n => Assert.Equal(char.ToUpperInvariant(creature[0]), n[0]));
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.Equal(CodeNames.For(feature + ".2"), CodeNames.For(feature + ".2-beta.1+abc"));
        }
    }

    [Fact]
    public void TheReleaseScriptComputesTheSameCodeNames()
    {
        foreach (var version in new[] { "0.1.0", "0.1.3", "0.4.0", "0.9.2", "1.0.0", "2.3.1" })
        {
            var info = new ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3") { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var a in new[] { Path.Combine(FormatSupport.Root, "eng", "version.py"), "--codename", version }) info.ArgumentList.Add(a);
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            Assert.Equal(CodeNames.For(version), output);
        }
    }

    [Fact]
    public void TokensMatchJourfoldWhereBothHaveAKey()
    {
        var jourfold = Path.Combine(FormatSupport.Root, "..", "jourfold", "src", "Jourfold.UI", "Theme", "Tokens.axaml");
        Assert.SkipUnless(File.Exists(jourfold), "Jourfold is not checked out beside Jourfin.");
        var ours = Tokens(Path.Combine(FormatSupport.Root, "src", "Jourfin.UI", "Theme", "Tokens.axaml"));
        var theirs = Tokens(jourfold);
        var shared = ours.Keys.Intersect(theirs.Keys).ToList();
        Assert.True(shared.Count > 50, $"only {shared.Count} shared tokens");
        Assert.All(shared, key => Assert.True(ours[key] == theirs[key], $"{key}: {ours[key]} here, {theirs[key]} in Jourfold"));
        foreach (var editor in new[] { "Canvas.Bg", "Canvas.PageShadow", "Guide", "Provenance.Measured", "Provenance.Interpolated", "Provenance.Inferred" })
        {
            Assert.True(ours.ContainsKey("Light/" + editor) && ours.ContainsKey("Dark/" + editor), editor);
        }
    }

    [Fact]
    public void BrandSourcesAreFlatPathsTheScriptsCanRead()
    {
        var folder = Path.Combine(FormatSupport.Root, "assets", "branding");
        foreach (var file in new[] { "mark.svg", "small.svg", "monochrome.svg", "kinds/photobook.svg", "kinds/video.svg", "kinds/slideshow.svg", "kinds/calendar.svg" })
        {
            var root = XDocument.Load(Path.Combine(folder, file)).Root!;
            Assert.Equal("0 0 110 110", root.Attribute("viewBox")!.Value);
            Assert.All(root.Elements(), e =>
            {
                Assert.Equal("path", e.Name.LocalName);
                Assert.Null(e.Attribute("transform"));
                Assert.Null(e.Attribute("stroke"));
            });
        }
    }

    private static Dictionary<string, string> Tokens(string file)
    {
        var text = File.ReadAllText(file);
        var result = new Dictionary<string, string>();
        foreach (var (theme, body) in new[] { ("", text) }.Concat(ThemeBlock().Matches(text).Select(m => (m.Groups[1].Value + "/", m.Groups[2].Value))))
        {
            var scope = theme.Length == 0 ? ThemeBlock().Replace(body, "") : body;
            foreach (Match m in Token().Matches(scope)) result[theme + m.Groups[1].Value] = m.Groups[2].Value.Trim().Replace("Jourfold.UI", "Jourfin.UI", StringComparison.Ordinal);
        }
        return result;
    }

    [GeneratedRegex(@"<ResourceDictionary x:Key=""(Light|Dark)"">(.*?)</ResourceDictionary>", RegexOptions.Singleline)]
    private static partial Regex ThemeBlock();

    [GeneratedRegex(@"<\w+(?::\w+)? x:Key=""([^""]+)""[^>]*>([^<]*)<")]
    private static partial Regex Token();
}
