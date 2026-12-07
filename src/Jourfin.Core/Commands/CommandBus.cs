using Jourfin.Core.Model;

namespace Jourfin.Core.Commands;

/// <summary>Whether a change was done, undone or redone.</summary>
public enum ChangeKind
{
    /// <summary>A command ran.</summary>
    Do,

    /// <summary>A step was undone.</summary>
    Undo,

    /// <summary>A step was redone.</summary>
    Redo,
}

/// <summary>What changed in the document, for the views, the MCP server and the recovery journal.</summary>
/// <param name="Document">The document after the change.</param>
/// <param name="Command">The command that ran: the forward command, or for an undo the inverse.</param>
/// <param name="Kind">Done, undone or redone.</param>
/// <param name="Touched">The ids of the entities that changed, were added or were removed.</param>
public sealed record DocumentChanged(Project Document, IDocumentCommand Command, ChangeKind Kind, ValueList<Guid> Touched);

/// <summary>The outcome of running a command.</summary>
/// <param name="Succeeded">Whether the document changed.</param>
/// <param name="Diagnostics">Why it was refused, or warnings.</param>
public sealed record CommandResult(bool Succeeded, ValueList<Diagnostic> Diagnostics)
{
    internal static CommandResult Ok { get; } = new(true, []);

    internal static CommandResult Nothing { get; } = new(false, []);
}

/// <summary>
/// The one path every change takes: validate, apply, record the inverse, tell observers. Undo and redo
/// replay the recorded commands. Commands run inside <see cref="BeginGroup"/> become one undo step.
/// Not thread-safe; the host calls it from one thread.
/// </summary>
public sealed class CommandBus
{
    private readonly Stack<Step> _undo = new();
    private readonly Stack<Step> _redo = new();
    private List<(DocumentCommand Forward, DocumentCommand Inverse)>? _group;
    private string? _groupLabel;
    private int _groupDepth;

    /// <summary>A bus for a document.</summary>
    /// <param name="document">The document as opened or created.</param>
    public CommandBus(Project document) => Document = document;

    /// <summary>The current document.</summary>
    public Project Document { get; private set; }

    /// <summary>Raised after every change, also inside a group.</summary>
    public event EventHandler<DocumentChanged>? Changed;

    /// <summary>
    /// What follows a change, given the document before and after it, such as fusion's update of times and positions
    /// (GEO.md §5). It runs in the same undo step as the change, so undo takes both back; null or nothing to do adds
    /// nothing. It does not run for what it returned itself, nor on undo and redo, which replay the recorded step.
    /// </summary>
    public Func<Project, Project, DocumentCommand?>? Follow { get; set; }

    /// <summary>Whether there is a step to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>How many steps can be undone.</summary>
    public int UndoCount => _undo.Count;

    /// <summary>Whether there is a step to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The label key of the step undo would revert.</summary>
    public string? UndoLabelKey => CanUndo ? _undo.Peek().Forward.LabelKey : null;

    /// <summary>Who made the step that would be undone: the person, an assistant, or Jourfin itself.</summary>
    public CommandOrigin? UndoOrigin => CanUndo ? _undo.Peek().Forward.Origin : null;

    /// <summary>The label key of the step redo would repeat.</summary>
    public string? RedoLabelKey => CanRedo ? _redo.Peek().Forward.LabelKey : null;

    /// <summary>Validates and applies a command. A refused command changes nothing.</summary>
    /// <param name="command">The command.</param>
    public CommandResult Execute(DocumentCommand command)
    {
        var problems = command.Validate(Document);
        if (problems.Any(p => p.Severity == Severity.Error)) return new CommandResult(false, problems);
        var before = Document;
        var applied = command.Apply(Document);
        if (Follow?.Invoke(before, applied.Document) is { } follow && follow.Validate(applied.Document).All(p => p.Severity != Severity.Error))
        {
            var followed = follow.Apply(applied.Document);
            command = new CommandGroup(command.LabelKey, [command, follow]) { Origin = command.Origin };
            applied = new Applied(followed.Document, new CommandGroup(command.LabelKey, [followed.Inverse, applied.Inverse]) { Origin = command.Origin },
                applied.Touched.Concat(followed.Touched).Distinct().ToValueList());
        }
        Document = applied.Document;
        if (_group is not null) _group.Add((command, applied.Inverse));
        else _undo.Push(new Step(command, applied.Inverse));
        _redo.Clear();
        Changed?.Invoke(this, new DocumentChanged(Document, command, ChangeKind.Do, applied.Touched));
        return problems.Count == 0 ? CommandResult.Ok : new CommandResult(true, problems);
    }

    /// <summary>Reverts the last step.</summary>
    public CommandResult Undo()
    {
        if (_group is not null) throw new InvalidOperationException("Close the group before undoing.");
        if (!CanUndo) return CommandResult.Nothing;
        var step = _undo.Pop();
        var applied = step.Inverse.Apply(Document);
        Document = applied.Document;
        _redo.Push(step with { Inverse = applied.Inverse });
        Changed?.Invoke(this, new DocumentChanged(Document, step.Inverse, ChangeKind.Undo, applied.Touched));
        return CommandResult.Ok;
    }

    /// <summary>Repeats the last undone step.</summary>
    public CommandResult Redo()
    {
        if (_group is not null) throw new InvalidOperationException("Close the group before redoing.");
        if (!CanRedo) return CommandResult.Nothing;
        var step = _redo.Pop();
        var applied = step.Inverse.Apply(Document);
        Document = applied.Document;
        _undo.Push(step with { Inverse = applied.Inverse });
        Changed?.Invoke(this, new DocumentChanged(Document, step.Inverse, ChangeKind.Redo, applied.Touched));
        return CommandResult.Ok;
    }

    /// <summary>
    /// Starts a group: commands run until the returned handle is disposed become one undo step with this
    /// label. Groups nest; the outermost label wins. A group in which nothing ran leaves no step.
    /// </summary>
    /// <param name="labelKey">The string key of the step's label.</param>
    public IDisposable BeginGroup(string labelKey)
    {
        if (_groupDepth++ == 0)
        {
            _group = [];
            _groupLabel = labelKey;
        }
        return new GroupHandle(this);
    }

    private void EndGroup()
    {
        if (--_groupDepth > 0) return;
        var steps = _group!;
        _group = null;
        if (steps.Count == 0) return;
        var forward = new CommandGroup(_groupLabel!, steps.Select(s => s.Forward).ToValueList()) { Origin = steps[0].Forward.Origin };
        var inverse = new CommandGroup(_groupLabel!, Enumerable.Reverse(steps).Select(s => s.Inverse).ToValueList()) { Origin = forward.Origin };
        _undo.Push(new Step(forward, inverse));
    }

    // Inverse is the command that leaves the state at the other end of the step: before it on the undo
    // stack, after it on the redo stack.
    private sealed record Step(DocumentCommand Forward, DocumentCommand Inverse);

    private sealed class GroupHandle(CommandBus bus) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            bus.EndGroup();
        }
    }
}
