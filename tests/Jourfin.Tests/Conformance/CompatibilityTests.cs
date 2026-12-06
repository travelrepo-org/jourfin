using Jourfin.Core;
using Jourfin.Core.Serialization;
using Jourfin.Format.Container;
using Jourfin.Tests.Format;

namespace Jourfin.Tests.Conformance;

/// <summary>
/// The files of released versions (PROJECT_FORMAT §7, T10): every sample under <c>samples/compat/&lt;version&gt;/</c> opens with
/// the current code for editing, validates without errors and saves again; what it held survives.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class CompatibilityTests
{
    private static string Root => Path.Combine(FormatSupport.Root, "samples", "compat");

    public static TheoryData<string> Samples => [.. Directory.EnumerateFiles(Root, "*.jourfin", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    /// <summary>The JSON of a value with the quoting of its scalars left out.</summary>
    private static string Values(object value) =>
        System.Text.RegularExpressions.Regex.Replace(System.Text.Json.JsonSerializer.Serialize(value, value.GetType(), CoreJson.Options), "\"style\":\"[a-z_]+\",?", "");

    [Fact]
    public void EveryReleaseSinceTheFirstHasItsSamples() =>
        Assert.Contains("0.1.0", Directory.EnumerateDirectories(Root).Select(Path.GetFileName));

    [Theory]
    [MemberData(nameof(Samples))]
    public async Task AReleasedSampleOpensValidatesAndSavesWithTheCurrentCode(string sample)
    {
        var path = Path.Combine(Root, sample);
        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        Assert.False(opened.ReadOnly, string.Join("; ", opened.Diagnostics.Select(d => d.Code)));
        Assert.DoesNotContain(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken), d => d.Severity == Severity.Error);

        using var temp = new TempFolder();
        var copy = temp.File("copy.jourfin");
        var saved = await ProjectFile.SaveAsync(opened.Document, copy, new SaveOptions { Origin = opened.Origin, Now = opened.Document.Manifest.Modified }, TestContext.Current.CancellationToken);
        var reopened = await ProjectFile.OpenAsync(copy, TestContext.Current.CancellationToken);
        // Every value survives; a rewritten document may quote a plain scalar the writer cannot emit plain where it
        // stands (PROJECT_FORMAT §7), so values are compared without their quoting, and a second save changes nothing.
        Assert.Equal(Values(saved.Document), Values(reopened.Document));
        var again = temp.File("again.jourfin");
        var second = await ProjectFile.SaveAsync(reopened.Document, again, new SaveOptions { Origin = reopened.Origin, Now = reopened.Document.Manifest.Modified }, TestContext.Current.CancellationToken);
        Assert.Equal(second.Document, (await ProjectFile.OpenAsync(again, TestContext.Current.CancellationToken)).Document);
        Assert.Equal(opened.Document.Library.Select(m => (m.Id, m.Hash)), reopened.Document.Library.Select(m => (m.Id, m.Hash)));
        Assert.Equal(opened.Document.Productions.SelectMany(p => p.Pages).Count(), reopened.Document.Productions.SelectMany(p => p.Pages).Count());
        Assert.Equal(Values(opened.Document.Extensions), Values(reopened.Document.Extensions));
        Assert.DoesNotContain(await ProjectFile.ValidateAsync(copy, TestContext.Current.CancellationToken), d => d.Severity == Severity.Error);
    }
}
