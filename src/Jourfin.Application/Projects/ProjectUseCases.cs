using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using NodaTime;

namespace Jourfin.Application.Projects;

/// <summary>Codes of problems the use cases report beside the format's.</summary>
public static class ProjectCodes
{
    /// <summary>A file is already where a new project should go.</summary>
    public const string FileExists = "file.exists";

    /// <summary>Another process has the project open for writing.</summary>
    public const string Locked = "file.locked";

    /// <summary>The project is open read-only in this window.</summary>
    public const string ReadOnly = "file.read-only";

    /// <summary>The message key of a code.</summary>
    /// <param name="code">The code.</param>
    public static string Key(string code) => FormatCodes.Key(code);
}

/// <summary>The outcome of a use case: a value, or the problems that stopped it.</summary>
/// <param name="Value">The value when it worked.</param>
/// <param name="Diagnostics">Problems; an error means it did not work.</param>
/// <typeparam name="T">The value type.</typeparam>
public sealed record Outcome<T>(T? Value, ValueList<Diagnostic> Diagnostics)
{
    /// <summary>Whether it worked.</summary>
    public bool Succeeded => Diagnostics.All(d => d.Severity != Severity.Error);

    /// <summary>A value without problems.</summary>
    /// <param name="value">The value.</param>
    public static Outcome<T> Ok(T value) => new(value, []);

    /// <summary>A problem instead of a value.</summary>
    /// <param name="diagnostic">The problem.</param>
    public static Outcome<T> Fail(Diagnostic diagnostic) => new(default, [diagnostic]);
}

/// <summary>Creates an empty project file, as "New project" in the window and <c>jourfin new</c> do.</summary>
/// <param name="clock">The clock for the created time.</param>
public sealed class CreateProjectUseCase(IClock clock)
{
    /// <summary>Creates the file. Nothing is overwritten.</summary>
    /// <param name="path">The new file.</param>
    /// <param name="title">The project's name.</param>
    /// <param name="mode">The storage mode the user chose.</param>
    /// <param name="cancellation">Stops the creation.</param>
    public async Task<Outcome<SavedProject>> RunAsync(string path, string title, StorageMode mode, CancellationToken cancellation = default)
    {
        path = Path.GetFullPath(path);
        if (File.Exists(path)) return Outcome<SavedProject>.Fail(Error(ProjectCodes.FileExists, path));
        var now = clock.GetCurrentInstant();
        var (held, owner, _) = ProjectLock.TryAcquire(path, now);
        if (held is null) return Outcome<SavedProject>.Fail(Error(ProjectCodes.Locked, path, owner?.Host ?? "", owner?.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""));
        using (held)
        {
            var bus = new CommandBus(CreateProject.Blank);
            var created = bus.Execute(new CreateProject(Id<Project>.New(), title, mode, now, AppInfo.NameAndVersion, Id<MediaSource>.New()));
            if (!created.Succeeded) return new Outcome<SavedProject>(null, created.Diagnostics);
            var saved = await ProjectFile.SaveAsync(bus.Document, path, new SaveOptions { Now = now }, cancellation);
            return Outcome<SavedProject>.Ok(saved);
        }
    }

    private static Diagnostic Error(string code, params string[] arguments) => Diagnostic.Error(code, null, ProjectCodes.Key(code), arguments);
}

/// <summary>Describes a project file without loading its media, as <c>jourfin info</c> does.</summary>
public sealed class InspectProjectUseCase
{
    /// <summary>Reads the manifest and counts.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Stops the read.</param>
    public async Task<Outcome<ProjectInfo>> RunAsync(string path, CancellationToken cancellation = default)
    {
        try
        {
            return Outcome<ProjectInfo>.Ok(await ProjectFile.InfoAsync(path, cancellation));
        }
        catch (ProjectFileException e)
        {
            return Outcome<ProjectInfo>.Fail(e.Diagnostic);
        }
    }
}

/// <summary>Checks a project file: container, schemas and meaning, as <c>jourfin validate</c> and the problems list do.</summary>
public sealed class ValidateProjectUseCase
{
    /// <summary>Every problem found; empty for a sound file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Stops the check.</param>
    public Task<ValueList<Diagnostic>> RunAsync(string path, CancellationToken cancellation = default) => ProjectFile.ValidateAsync(path, cancellation);
}
