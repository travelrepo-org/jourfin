using System.Diagnostics;
using System.Text.Json.Nodes;
using Jourfin.Format.Container;
using Jourfin.Tests.Format;
using Json.Schema;
using NodaTime;

namespace Jourfin.Tests.Cli;

/// <summary>Runs the built <c>jourfin</c> as a separate process, as scripts and CI do.</summary>
public sealed class CliTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static string Sample(string name) => Path.Combine(FormatSupport.Root, "samples", name);

    private (int Exit, string Out, string Err) Run(params string[] args) => RunWith(new Dictionary<string, string>(), args);

    private (int Exit, string Out, string Err) RunWith(Dictionary<string, string> env, params string[] args)
    {
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = _temp.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "jourfin.dll"));
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["NO_COLOR"] = "1";
        info.Environment["JOURFIN_DATA_HOME"] = Path.Combine(_temp.Path, "data");
        info.Environment.Remove("JOURFIN_LANG");
        info.Environment["LANG"] = "en_US.UTF-8";
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        foreach (var (k, v) in env) info.Environment[k] = v;
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        process.WaitForExit(TimeSpan.FromMinutes(2));
        return (process.ExitCode, output.Result.ReplaceLineEndings("\n"), error.Result.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void HelpListsTheCommandsAndExitCodes()
    {
        var (exit, output, error) = Run("--help");
        Assert.Equal(0, exit);
        Assert.Empty(error);
        Assert.Contains("Usage: jourfin <command> [options]", output, StringComparison.Ordinal);
        Assert.Contains("new <file> --name <name> --storage portable|linked", output, StringComparison.Ordinal);
        Assert.Contains("Exit codes: 0 done", output, StringComparison.Ordinal);
        Assert.Equal(2, Run().Exit);
    }

    [Fact]
    public void HelpSpeaksGermanWhenAsked()
    {
        Assert.Contains("Aufruf: jourfin <Befehl> [Optionen]", Run("--help", "--lang", "de").Out, StringComparison.Ordinal);
        Assert.Contains("Ein Projekt auf Probleme prüfen.", RunWith(new() { ["JOURFIN_LANG"] = "de" }, "help").Out, StringComparison.Ordinal);
    }

    [Fact]
    public void VersionNamesTheProduct() => Assert.StartsWith("Jourfin 0.", Run("--version").Out, StringComparison.Ordinal);

    [Fact]
    public async Task NewCreatesAProjectThatValidatesAndRefusesToOverwrite()
    {
        var (missing, _, missingError) = Run("new", "japan.jourfin", "--name", "Spring in Japan");
        Assert.Equal(2, missing);
        Assert.Contains("--storage portable", missingError, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("japan.jourfin")));

        var (exit, output, error) = Run("new", "japan.jourfin", "--name", "Spring in Japan", "--storage", "portable");
        Assert.Equal(0, exit);
        Assert.Empty(error);
        Assert.StartsWith("Created Spring in Japan at ", output, StringComparison.Ordinal);
        Assert.Empty(await ProjectFile.ValidateAsync(_temp.File("japan.jourfin"), TestContext.Current.CancellationToken));
        Assert.False(File.Exists(ProjectLock.PathOf(_temp.File("japan.jourfin"))));

        var before = await File.ReadAllBytesAsync(_temp.File("japan.jourfin"), TestContext.Current.CancellationToken);
        var (again, againOut, againError) = Run("new", "japan.jourfin", "--name", "Other", "--storage", "linked");
        Assert.Equal(2, again);
        Assert.Empty(againOut);
        Assert.Contains("nothing was overwritten", againError, StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(_temp.File("japan.jourfin"), TestContext.Current.CancellationToken));

        var (quiet, quietOut, _) = Run("--quiet", "new", "quiet.jourfin", "--name", "Kyoto", "--storage", "linked");
        Assert.Equal(0, quiet);
        Assert.Empty(quietOut);
    }

    [Fact]
    public async Task NewFromATripLinksItWithAChapterPerDay()
    {
        var trip = Path.Combine(_temp.Path, "Spring in Japan");
        await Jourfin.Tests.Trips.TripFixtures.SpringInJapanAsync(trip, TestContext.Current.CancellationToken);
        var (exit, output, error) = Run("new", "japan.jourfin", "--storage", "linked", "--from-trip", trip);
        Assert.True(exit == 0, error);
        Assert.StartsWith("Created Spring in Japan at ", output, StringComparison.Ordinal);
        Assert.Empty(await ProjectFile.ValidateAsync(_temp.File("japan.jourfin"), TestContext.Current.CancellationToken));
        var info = JsonNode.Parse(Run("info", "japan.jourfin", "--json").Out)!;
        Assert.Equal(8, info["chapters"]!.GetValue<int>());
        Assert.Single(info["trips"]!.AsArray());

        var (notATrip, _, notATripError) = Run("new", "other.jourfin", "--storage", "linked", "--from-trip", _temp.Path);
        Assert.Equal(2, notATrip);
        Assert.Contains("travel.yaml", notATripError, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("other.jourfin")));
    }

    [Fact]
    public void NewWaitsForAnotherWriter()
    {
        using var held = ProjectLock.TryAcquire(_temp.File("busy.jourfin"), SystemClock.Instance.GetCurrentInstant()).Lock;
        var (exit, _, error) = Run("new", "busy.jourfin", "--name", "Osaka", "--storage", "portable");
        Assert.Equal(4, exit);
        Assert.Contains("is open in another Jourfin", error, StringComparison.Ordinal);
    }

    [Fact]
    public void InfoDescribesASampleAsTextAndAsJson()
    {
        var (exit, output, _) = Run("info", Sample("minimal.jourfin"));
        Assert.Equal(0, exit);
        Assert.StartsWith("Spring in Japan\n", output, StringComparison.Ordinal);
        Assert.Contains("Outputs   Photo book 1", output, StringComparison.Ordinal);
        Assert.Contains("Library   1 photos, 0 videos", output, StringComparison.Ordinal);

        var (jsonExit, json, _) = Run("info", "--json", Sample("minimal.jourfin"));
        Assert.Equal(0, jsonExit);
        var schema = JsonSchema.FromText("""
            {
              "type": "object",
              "required": ["id", "title", "format", "created_with", "created", "modified", "mode", "trips", "outputs", "photos", "videos", "tracks", "chapters", "assets", "size"],
              "properties": {
                "id": { "type": "string", "format": "uuid" }, "title": { "type": "string" }, "format": { "const": "jourfin/1.1" },
                "mode": { "enum": ["portable", "linked"] }, "trips": { "type": "array" },
                "outputs": { "type": "object", "additionalProperties": { "type": "integer" } },
                "created_with": { "type": "string" }, "created": { "type": "string" }, "modified": { "type": "string" },
                "photos": { "type": "integer" }, "videos": { "type": "integer" }, "tracks": { "type": "integer" },
                "chapters": { "type": "integer" }, "assets": { "type": "integer" }, "size": { "type": "integer" }
              },
              "additionalProperties": false
            }
            """);
        var node = JsonNode.Parse(json)!;
        Assert.True(schema.Evaluate(node).IsValid, json);
        Assert.Equal(1, (int)node["outputs"]!["photobook"]!);
        Assert.Equal("Fotobuch 1", Run("info", Sample("minimal.jourfin"), "--lang", "de").Out.Split('\n').First(l => l.Contains("Ausgaben", StringComparison.Ordinal)).Split("  ", StringSplitOptions.RemoveEmptyEntries)[^1].Trim());
    }

    [Fact]
    public async Task MissingFilesAndOtherFilesExitWithThree()
    {
        Assert.Equal(3, Run("info", "nothing.jourfin").Exit);
        await File.WriteAllTextAsync(_temp.File("notes.jourfin"), "Pack the rail passes.", TestContext.Current.CancellationToken);
        var (exit, output, error) = Run("validate", "notes.jourfin");
        Assert.Equal(3, exit);
        Assert.Empty(output);
        Assert.Contains("is not a Jourfin project", error, StringComparison.Ordinal);
    }

    [Fact]
    public void ASoundFileValidatesSilently()
    {
        var (exit, output, error) = Run("validate", Sample("unknown-extensions.jourfin"));
        Assert.Equal(0, exit);
        Assert.Empty(output);
        Assert.Empty(error);
        Assert.Equal("minimal.jourfin: no problems found.\n", Run("validate", "--verbose", Sample("minimal.jourfin")).Out);
    }

    [Fact]
    public void ProblemsAreListedWithExitOneAndAsJson()
    {
        var source = Path.Combine(_temp.Path, "broken");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(source, Path.GetRelativePath(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), file));
            if (target.Contains("assets", StringComparison.Ordinal)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        FormatSupport.Pack(source, _temp.File("broken.jourfin"));

        var (exit, output, _) = Run("validate", "broken.jourfin");
        Assert.Equal(1, exit);
        Assert.StartsWith("error: A file the project needs is missing: Fushimi Inari Taisha.png.", output, StringComparison.Ordinal);
        Assert.Contains("[asset.missing]", Run("validate", "--verbose", "broken.jourfin").Out, StringComparison.Ordinal);
        Assert.StartsWith("Fehler: Eine Datei, die das Projekt braucht, fehlt", Run("validate", "broken.jourfin", "--lang", "de").Out, StringComparison.Ordinal);

        var (jsonExit, json, _) = Run("validate", "--json", "broken.jourfin");
        Assert.Equal(1, jsonExit);
        var node = JsonNode.Parse(json)!;
        Assert.False((bool)node["valid"]!);
        var diagnostic = node["diagnostics"]![0]!;
        Assert.Equal("asset.missing", (string)diagnostic["code"]!);
        Assert.Equal("error", (string)diagnostic["severity"]!);
        Assert.StartsWith("A file the project needs is missing", (string)diagnostic["message"]!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--mcp", "0.4")]
    [InlineData("--from-trip", "0.2")]
    public void ReservedArgumentsSayWhenTheyCome(string argument, string version)
    {
        var (exit, output, error) = Run(argument, "somewhere");
        Assert.Equal(2, exit);
        Assert.Empty(output);
        Assert.Equal($"{argument} comes in version {version}.\n", error);
    }

    [Fact]
    public void WrongUseExitsWithTwo()
    {
        Assert.Equal(2, Run("import", "x").Exit);
        Assert.Equal(2, Run("info").Exit);
        Assert.Equal(2, Run("new", "x.jourfin", "--name", "Nara", "--storage", "cloud").Exit);
        Assert.Equal(2, RunWith(new() { ["JOURFIN_DESKTOP"] = _temp.File("missing-desktop") }, "--open", Sample("minimal.jourfin")).Exit);
    }

    [Fact]
    public void ATemplatePackageIsValidatedAndPreviewed()
    {
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "broken");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "template.yaml"), "id: alex.pages.broken\nkind: page\nversion: 1\nname: {en: Broken}\nlayout:\n  grid: {columns: [1fr], rows: [1fr]}\n  slots:\n    - {id: one, element: photo, area: {column: 2, row: 1}}\n");
        var (exit, output, _) = Run("template", "validate", folder, "--verbose");
        Assert.Equal(1, exit);
        Assert.Contains("[one]", output, StringComparison.Ordinal);
        Assert.Contains("template.area", output, StringComparison.Ordinal);

        var text = Path.Combine(FormatSupport.Root, "templates", "pages", "text");
        Assert.Equal(0, Run("template", "validate", text).Exit);
        var copy = Path.Combine(temp.Path, "text");
        Directory.CreateDirectory(copy);
        File.Copy(Path.Combine(text, "template.yaml"), Path.Combine(copy, "template.yaml"));
        Assert.Equal(0, Run("template", "preview", copy).Exit);
        Assert.Equal(File.ReadAllText(Path.Combine(text, "preview.svg")), File.ReadAllText(Path.Combine(copy, "preview.svg")));
    }
}
