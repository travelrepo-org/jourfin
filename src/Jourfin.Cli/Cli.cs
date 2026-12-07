using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jourfin.Application;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format;
using NodaTime;
using NodaTime.Text;

namespace Jourfin.Cli;

/// <summary>Exit codes, stable for scripts.</summary>
internal static class Exit
{
    public const int Done = 0;
    public const int Problems = 1;
    public const int Usage = 2;
    public const int NotAProject = 3;
    public const int Locked = 4;
}

/// <summary>
/// The <c>jourfin</c> command line. It parses arguments, calls the use cases of <c>Jourfin.Application</c>
/// and prints their results; it has no logic of its own. Data goes to standard output, errors to standard
/// error, and every text comes from the strings, so <c>--lang de</c> answers in German.
/// </summary>
internal sealed class Cli(TextWriter output, TextWriter error, IClock clock)
{
    private Strings _s = Strings.For(null);
    private bool _quiet;
    private bool _verbose;
    private bool _json;
    private bool _color;

    public async Task<int> RunAsync(string[] args, CancellationToken cancellation)
    {
        var rest = new List<string>();
        string? lang = null;
        var help = false;
        var version = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--lang" when i + 1 < args.Length:
                    lang = args[++i];
                    break;
                case "--quiet" or "-q":
                    _quiet = true;
                    break;
                case "--verbose" or "-v":
                    _verbose = true;
                    break;
                case "--json":
                    _json = true;
                    break;
                case "--help" or "-h":
                    help = true;
                    break;
                case "--version":
                    version = true;
                    break;
                default:
                    rest.Add(args[i]);
                    break;
            }
        }
        _s = Strings.For(lang ?? Environment.GetEnvironmentVariable("JOURFIN_LANG"));
        _color = !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null;

        if (version)
        {
            var name = $"{AppInfo.NameAndVersion} \u201c{AppInfo.CodeName}\u201d";
            output.WriteLine(AppInfo.Commit is { } commit ? $"{name} ({commit})" : name);
            return Exit.Done;
        }
        if (help || rest.Count == 0 || rest[0] == "help")
        {
            output.Write(Help());
            return rest.Count == 0 && !help ? Exit.Usage : Exit.Done;
        }

        var command = rest[0];
        var operands = rest.Skip(1).ToList();
        return command switch
        {
            "new" => await NewAsync(operands, cancellation),
            "info" => await InfoAsync(operands, cancellation),
            "validate" => await ValidateAsync(operands, cancellation),
            "template" => Template(operands),
            "export" => await ExportAsync(operands, cancellation),
            "--mcp" => await Jourfin.Infrastructure.McpLauncher.RunAsync(operands, cancellation),
            "--from-trip" => Later("0.2", "--from-trip"),
            "--open" => Open(operands),
            _ => Usage(_s.Format("Cli.UnknownCommand", command)),
        };
    }

    // ---- commands ----

    private async Task<int> NewAsync(List<string> operands, CancellationToken cancellation)
    {
        string? name = null;
        string? storage = null;
        string? trip = null;
        var files = new List<string>();
        for (var i = 0; i < operands.Count; i++)
        {
            switch (operands[i])
            {
                case "--name" when i + 1 < operands.Count:
                    name = operands[++i];
                    break;
                case "--storage" when i + 1 < operands.Count:
                    storage = operands[++i];
                    break;
                case "--from-trip" when i + 1 < operands.Count:
                    trip = operands[++i];
                    break;
                case var o when o.StartsWith('-'):
                    return Usage(_s.Format("Cli.UnknownOption", o));
                default:
                    files.Add(operands[i]);
                    break;
            }
        }
        if (files.Count != 1) return Usage(_s["Cli.New.NeedsFile"]);
        if (trip is not null && !Jourfin.Trip.TripReader.IsTrip(trip)) return Usage(_s.Format("Cli.New.NotATrip", trip));
        if (string.IsNullOrWhiteSpace(name) && trip is not null) name = Path.GetFileName(Path.GetFullPath(trip).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(name)) return Usage(_s["Cli.New.NeedsName"]);
        StorageMode mode;
        switch (storage)
        {
            case "portable":
                mode = StorageMode.Portable;
                break;
            case "linked":
                mode = StorageMode.Linked;
                break;
            default:
                return Usage(_s["Cli.New.NeedsStorage"]);
        }

        var outcome = await new CreateProjectUseCase(clock).RunAsync(files[0], name, mode, cancellation);
        if (!outcome.Succeeded) return Fail(outcome.Diagnostics);
        var saved = outcome.Value!;
        if (trip is not null)
        {
            // Link the trip: its snapshot and one chapter per day, saved into the new file.
            var opened = await ProjectWorkspace.OpenAsync(saved.Origin.Path, clock, cancellation: cancellation);
            if (!opened.Succeeded) return Fail(opened.Diagnostics);
            using var workspace = opened.Value!;
            try
            {
                var linked = await new Jourfin.Application.Trips.TripLinks(workspace, clock).LinkAsync(trip, cancellation);
                if (!linked.Applied) return Fail(linked.Problems);
            }
            catch (TravelRepo.Core.DomainException e)
            {
                error.WriteLine(_s.Format("Cli.New.TripUnreadable", e.Message));
                return Exit.Problems;
            }
            await workspace.SaveAsync(cancellation);
        }
        if (_json)
        {
            WriteJson(new JsonObject { ["path"] = saved.Origin.Path, ["id"] = saved.Document.Id.ToString(), ["title"] = saved.Document.Title, ["mode"] = Mode(saved.Document.Mode) });
        }
        else if (!_quiet)
        {
            output.WriteLine(_s.Format("Cli.New.Created", saved.Document.Title, saved.Origin.Path, _s[ModeKey(saved.Document.Mode)]));
        }
        return Exit.Done;
    }

    private async Task<int> InfoAsync(List<string> operands, CancellationToken cancellation)
    {
        if (operands.Count != 1 || operands[0].StartsWith('-')) return Usage(_s["Cli.NeedsOneFile"]);
        var outcome = await new InspectProjectUseCase().RunAsync(operands[0], cancellation);
        if (!outcome.Succeeded) return Fail(outcome.Diagnostics);
        var info = outcome.Value!;
        if (_json)
        {
            WriteJson(new JsonObject
            {
                ["id"] = info.Id.ToString("D"),
                ["title"] = info.Title,
                ["format"] = info.Format,
                ["created_with"] = info.CreatedWith,
                ["created"] = InstantPattern.ExtendedIso.Format(info.Created),
                ["modified"] = InstantPattern.ExtendedIso.Format(info.Modified),
                ["mode"] = Mode(info.Mode),
                ["trips"] = new JsonArray(info.Trips.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()),
                ["outputs"] = new JsonObject(info.Outputs.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => KeyValuePair.Create(o.Key, (JsonNode?)JsonValue.Create(o.Value)))),
                ["photos"] = info.Photos,
                ["videos"] = info.Videos,
                ["tracks"] = info.Tracks,
                ["chapters"] = info.Chapters,
                ["assets"] = info.Assets,
                ["size"] = info.Size,
            });
            return Exit.Done;
        }
        var rows = new List<(string Label, string Value)>
        {
            (_s["Cli.Info.Format"], $"{info.Format} · {info.CreatedWith}"),
            (_s["Cli.Info.Storage"], _s[ModeKey(info.Mode)]),
            (_s["Cli.Info.Created"], Date(info.Created)),
            (_s["Cli.Info.Saved"], Date(info.Modified)),
            (_s["Cli.Info.Outputs"], info.Outputs.Count == 0 ? _s["Cli.None"] : string.Join(", ", info.Outputs.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => $"{KindName(o.Key)} {o.Value}"))),
            (_s["Cli.Info.Library"], _s.Format("Cli.Info.LibraryCounts", info.Photos, info.Videos)),
            (_s["Cli.Info.Trips"], info.Trips.Count == 0 ? _s["Cli.None"] : string.Join(", ", info.Trips)),
            (_s["Cli.Info.Chapters"], info.Chapters.ToString(_s.Culture)),
            (_s["Cli.Info.Tracks"], info.Tracks.ToString(_s.Culture)),
            (_s["Cli.Info.Size"], Size(info.Size)),
        };
        output.WriteLine(Bold(info.Title));
        var width = rows.Max(r => r.Label.Length);
        foreach (var (label, value) in rows) output.WriteLine($"  {label.PadRight(width)}  {value}");
        return Exit.Done;
    }

    private async Task<int> ValidateAsync(List<string> operands, CancellationToken cancellation)
    {
        if (operands.Count != 1 || operands[0].StartsWith('-')) return Usage(_s["Cli.NeedsOneFile"]);
        var found = await new ValidateProjectUseCase().RunAsync(operands[0], cancellation);
        var code = ExitFor(found);
        if (_json)
        {
            WriteJson(new JsonObject
            {
                ["valid"] = found.All(d => d.Severity != Severity.Error),
                ["diagnostics"] = new JsonArray(found.Select(d => (JsonNode)new JsonObject
                {
                    ["code"] = d.Code,
                    ["severity"] = d.Severity.ToString().ToLowerInvariant(),
                    ["subject"] = d.Subject?.ToString("D"),
                    ["message"] = Message(d),
                    ["arguments"] = new JsonArray(d.Arguments.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
                }).ToArray()),
            });
            return code;
        }
        if (code == Exit.NotAProject) return Fail(found);
        foreach (var d in found)
        {
            if (_quiet && d.Severity != Severity.Error) continue;
            output.WriteLine($"{Label(d.Severity)} {Message(d)}{(_verbose ? $" [{d.Code}]" : "")}");
        }
        if (found.Count == 0 && _verbose) output.WriteLine(_s.Format("Cli.Validate.Clean", Path.GetFileName(operands[0])));
        return code;
    }

    /// <summary>
    /// <c>jourfin export &lt;file&gt;</c> exports a production (OUTPUTS.md §5): the problems first, then the files. Errors stop it
    /// unless <c>--force</c>. Pictures go in without their metadata, so no location leaves with them.
    /// </summary>
    private async Task<int> ExportAsync(List<string> operands, CancellationToken cancellation)
    {
        string? file = null, which = null, target = null;
        var options = new Jourfin.Core.Abstractions.OutputOptions { Language = _s.Language };
        var force = false;
        for (var i = 0; i < operands.Count; i++)
        {
            switch (operands[i])
            {
                case "--production" when i + 1 < operands.Count:
                    which = operands[++i];
                    break;
                case "--output" or "-o" when i + 1 < operands.Count:
                    target = operands[++i];
                    break;
                case "--dpi" when i + 1 < operands.Count && int.TryParse(operands[i + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var dpi) && dpi is >= 72 and <= 1200:
                    options = options with { MaxDpi = dpi };
                    i++;
                    break;
                case "--screen":
                    options = options with { Screen = true };
                    break;
                case "--crop-marks":
                    options = options with { CropMarks = true };
                    break;
                case "--force":
                    force = true;
                    break;
                case var o when o.StartsWith('-'):
                    return Usage(_s.Format("Cli.UnknownOption", o));
                default:
                    if (file is not null) return Usage(_s["Cli.NeedsOneFile"]);
                    file = operands[i];
                    break;
            }
        }
        if (file is null) return Usage(_s["Cli.NeedsOneFile"]);
        var opened = await ProjectWorkspace.OpenAsync(file, clock, cancellation: cancellation);
        if (!opened.Succeeded) return Fail(opened.Diagnostics);
        using var workspace = opened.Value!;
        var productions = workspace.Document.Productions;
        var production = which is null
            ? productions.FirstOrDefault(p => p.Kind == ProductionKind.PhotoBook) ?? productions.FirstOrDefault()
            : productions.FirstOrDefault(p => p.Id.Value.ToString("D") == which || string.Equals(p.Title, which, StringComparison.OrdinalIgnoreCase));
        if (production is null) return Usage(_s.Format("Cli.Export.NoProduction", which ?? Path.GetFileName(file)));
        var store = new Jourfin.Infrastructure.LocalStore();
        using var cache = new Jourfin.Infrastructure.MediaCache(Path.Combine(store.Root, "cache"));
        var templates = new Jourfin.Templates.TemplateCatalog(null, Path.Combine(store.Root, "templates"));
        var decoder = Jourfin.Media.FfmpegLocator.Find() is { } tools ? new Jourfin.Media.FfmpegDecoder(tools) : null;
        using var exports = new Jourfin.Application.Outputs.Exports(workspace, cache, decoder, templates);
        if (exports.For(production) is null) return Usage(_s.Format("Cli.Export.NoOutput", production.Title));
        target ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, production.Title + ".pdf");
        var progress = _quiet || _json ? null : new Progress<Jourfin.Core.Abstractions.OutputProgress>(p => error.Write($"\r{_s.Format("Cli.Export.Progress", p.Page, p.Pages)}"));
        var outcome = await exports.ExportAsync(production.Id, options, target, progress, force, cancellation);
        if (progress is not null) error.WriteLine();
        if (_json)
        {
            WriteJson(new JsonObject
            {
                ["exported"] = outcome.Value is not null,
                ["files"] = new JsonArray((outcome.Value ?? []).Select(f => (JsonNode?)JsonValue.Create(f)).ToArray()),
                ["diagnostics"] = new JsonArray(outcome.Diagnostics.Select(d => (JsonNode)new JsonObject
                {
                    ["code"] = d.Code,
                    ["severity"] = d.Severity.ToString().ToLowerInvariant(),
                    ["subject"] = d.Subject?.ToString("D"),
                    ["message"] = Message(d),
                }).ToArray()),
            });
            return outcome.Value is null ? Exit.Problems : Exit.Done;
        }
        foreach (var d in outcome.Diagnostics)
        {
            if (_quiet && d.Severity != Severity.Error || d.Severity == Severity.Info && !_verbose) continue;
            (d.Severity == Severity.Error ? error : output).WriteLine($"{Label(d.Severity)} {Message(d)}{(_verbose ? $" [{d.Code}]" : "")}");
        }
        if (outcome.Value is null)
        {
            error.WriteLine(_s["Cli.Export.Stopped"]);
            return Exit.Problems;
        }
        foreach (var written in outcome.Value) output.WriteLine(_s.Format("Cli.Export.Written", written));
        return Exit.Done;
    }

    /// <summary>
    /// <c>jourfin template validate &lt;folder&gt;</c> checks a template package against its schema and the semantic checks
    /// (TEMPLATES.md §10); <c>jourfin template preview &lt;folder&gt;</c> writes its gallery preview <c>preview.svg</c>.
    /// </summary>
    private int Template(List<string> operands)
    {
        if (operands.Count != 2 || operands[0] is not ("validate" or "preview")) return Usage(_s["Cli.Template.Usage"]);
        var folder = operands[1];
        if (Jourfin.Templates.TemplateCatalog.ReadPackage(folder, Jourfin.Templates.TemplateOrigin.User) is not { } package)
        {
            error.WriteLine(_s.Format("Cli.Template.NotAPackage", folder));
            return Exit.NotAProject;
        }
        if (operands[0] == "preview")
        {
            if (package.Kind is not ("page" or "element"))
            {
                error.WriteLine(_s.Format("Cli.Template.NoPreview", package.Id, package.Kind));
                return Exit.Usage;
            }
            var file = Path.Combine(folder, "preview.svg");
            File.WriteAllText(file, Jourfin.Templates.TemplateChecks.Preview(Jourfin.Templates.PageTemplate.From(package)));
            if (!_quiet) output.WriteLine(_s.Format("Cli.Template.Previewed", file));
            return Exit.Done;
        }
        var problems = new List<(string Code, string? Slot, string Message)>();
        try
        {
            var json = Jourfin.Format.Schemas.ToJson(Jourfin.Format.Yaml.YamlTree.Parse(package.Files["template.yaml"]))!;
            problems.AddRange(Jourfin.Format.Schemas.Check("template", json).Select(f => ("template.schema", (string?)null, f)));
        }
        catch (Jourfin.Format.Yaml.ProjectFormatException e)
        {
            problems.Add(("template.schema", null, e.Message));
        }
        problems.AddRange(Jourfin.Templates.TemplateChecks.Check(package).Select(p => (p.Code, p.Slot, p.Message)));
        if (_json)
        {
            WriteJson(new JsonObject
            {
                ["id"] = package.Id,
                ["valid"] = problems.Count == 0,
                ["problems"] = new JsonArray(problems.Select(p => (JsonNode)new JsonObject { ["code"] = p.Code, ["slot"] = p.Slot, ["message"] = p.Message }).ToArray()),
            });
        }
        else
        {
            foreach (var p in problems) output.WriteLine($"{Label(Severity.Error)} {(p.Slot is null ? "" : $"[{p.Slot}] ")}{p.Message}{(_verbose ? $" [{p.Code}]" : "")}");
            if (problems.Count == 0 && !_quiet) output.WriteLine(_s.Format("Cli.Template.Valid", package.Id));
        }
        return problems.Count == 0 ? Exit.Done : Exit.Problems;
    }

    private int Later(string version, string argument)
    {
        error.WriteLine(_s.Format("Cli.ComesLater", argument, version));
        return Exit.Usage;
    }

    private int Open(List<string> operands)
    {
        if (operands.Count != 1) return Usage(_s["Cli.NeedsOneFile"]);
        var desktop = Environment.GetEnvironmentVariable("JOURFIN_DESKTOP")
            ?? Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Jourfin.Desktop.exe" : "Jourfin.Desktop");
        if (!File.Exists(desktop))
        {
            error.WriteLine(_s["Cli.Open.NoDesktop"]);
            return Exit.Usage;
        }
        Process.Start(new ProcessStartInfo(desktop) { ArgumentList = { "--open", Path.GetFullPath(operands[0]) }, UseShellExecute = false });
        return Exit.Done;
    }

    // ---- output ----

    private string Help() => string.Join('\n',
    [
        _s.Format("Cli.Help.Title", AppInfo.Version),
        "",
        _s["Cli.Help.Usage"],
        "",
        _s["Cli.Help.Commands"],
        $"  new <file> --name <name> --storage portable|linked [--from-trip <folder>]",
        $"      {_s["Cli.Help.New"]}",
        $"      {_s["Cli.Help.Portable"]}",
        $"      {_s["Cli.Help.Linked"]}",
        $"      {_s["Cli.Help.FromTrip"]}",
        $"  info <file> [--json]",
        $"      {_s["Cli.Help.Info"]}",
        $"  validate <file> [--json]",
        $"      {_s["Cli.Help.Validate"]}",
        $"  export <file> [--production <title>] [--output <pdf>] [--screen] [--crop-marks] [--dpi <n>] [--force] [--json]",
        $"      {_s["Cli.Help.Export"]}",
        $"  template validate <folder> [--json]",
        $"      {_s["Cli.Help.TemplateValidate"]}",
        $"  template preview <folder>",
        $"      {_s["Cli.Help.TemplatePreview"]}",
        "",
        _s["Cli.Help.Options"],
        $"  --lang en|de   {_s["Cli.Help.Lang"]}",
        $"  --quiet        {_s["Cli.Help.Quiet"]}",
        $"  --verbose      {_s["Cli.Help.Verbose"]}",
        $"  --version      {_s["Cli.Help.Version"]}",
        $"  --help         {_s["Cli.Help.Help"]}",
        "",
        _s["Cli.Help.Later"],
        _s["Cli.Help.ExitCodes"],
        "",
    ]);

    private int Usage(string message)
    {
        error.WriteLine(message);
        error.WriteLine(_s["Cli.SeeHelp"]);
        return Exit.Usage;
    }

    private int Fail(ValueList<Diagnostic> diagnostics)
    {
        foreach (var d in diagnostics.Where(d => d.Severity == Severity.Error)) error.WriteLine($"{Label(Severity.Error)} {Message(d)}");
        return ExitFor(diagnostics);
    }

    private static int ExitFor(ValueList<Diagnostic> diagnostics)
    {
        if (diagnostics.Any(d => d.Code is FormatCodes.FileNotFound or FormatCodes.NotZip or FormatCodes.NotJourfin)) return Exit.NotAProject;
        if (diagnostics.Any(d => d.Code == ProjectCodes.Locked)) return Exit.Locked;
        if (diagnostics.Any(d => d.Code == ProjectCodes.FileExists)) return Exit.Usage;
        return diagnostics.Any(d => d.Severity == Severity.Error) ? Exit.Problems : Exit.Done;
    }

    private string Message(Diagnostic d) => _s.Has(d.MessageKey) || Strings.For("en").Has(d.MessageKey)
        ? _s.Format(d.MessageKey, d.Arguments.Cast<object?>().ToArray())
        : $"{d.Code}: {string.Join(", ", d.Arguments)}";

    private string Label(Severity severity)
    {
        var text = _s[severity switch { Severity.Error => "Cli.Error", Severity.Warning => "Cli.Warning", _ => "Cli.Note" }];
        if (!_color) return text;
        var code = severity switch { Severity.Error => "31", Severity.Warning => "33", _ => "36" };
        return $"\u001b[{code}m{text}\u001b[0m";
    }

    private string Bold(string text) => _color ? $"\u001b[1m{text}\u001b[0m" : text;

    private void WriteJson(JsonNode node) =>
        output.WriteLine(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

    private string Date(Instant instant) =>
        instant.InUtc().ToString(_s.Language == "de" ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm", _s.Culture) + " UTC";

    private string Size(long bytes) => bytes switch
    {
        < 1024 => _s.Format("Cli.Size.Bytes", bytes),
        < 1024 * 1024 => _s.Format("Cli.Size.KB", bytes / 1024.0),
        < 1024L * 1024 * 1024 => _s.Format("Cli.Size.MB", bytes / (1024.0 * 1024)),
        _ => _s.Format("Cli.Size.GB", bytes / (1024.0 * 1024 * 1024)),
    };

    private string KindName(string kind) => _s.Has($"Kind.{kind}") || Strings.For("en").Has($"Kind.{kind}") ? _s[$"Kind.{kind}"] : kind;

    private static string ModeKey(StorageMode mode) => mode == StorageMode.Portable ? "StorageMode.Portable" : "StorageMode.Linked";

    private static string Mode(StorageMode mode) => mode == StorageMode.Portable ? "portable" : "linked";
}
