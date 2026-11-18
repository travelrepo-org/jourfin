using CsCheck;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Tests.Generators;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Core;

public sealed class CommandBusTests
{
    [Fact]
    public void UndoAndRedoWalkTheHistoryWithLabels()
    {
        var start = Japan();
        var bus = new CommandBus(start);
        var events = new List<DocumentChanged>();
        bus.Changed += (_, e) => events.Add(e);

        Assert.True(bus.Execute(new SetProjectTitle("Kyoto and Nara")).Succeeded);
        Assert.True(bus.Execute(new RenameChapter(IdOf<Chapter>(21), "Deer of Nara")).Succeeded);
        var edited = bus.Document;
        Assert.Equal("Command.RenameChapter", bus.UndoLabelKey);

        bus.Undo();
        Assert.Equal("Command.RenameChapter", bus.RedoLabelKey);
        Assert.Equal("Command.RenameProject", bus.UndoLabelKey);
        bus.Undo();
        Assert.Equal(start, bus.Document);
        Assert.False(bus.CanUndo);

        bus.Redo();
        bus.Redo();
        Assert.Equal(edited, bus.Document);
        Assert.Equal([ChangeKind.Do, ChangeKind.Do, ChangeKind.Undo, ChangeKind.Undo, ChangeKind.Redo, ChangeKind.Redo], events.Select(e => e.Kind));
        Assert.All(events, e => Assert.NotEmpty(e.Touched));
        Assert.Equal(IdOf<Chapter>(21).Value, Assert.Single(events[1].Touched));
    }

    [Fact]
    public void ANewCommandClearsRedo()
    {
        var bus = new CommandBus(Japan());
        bus.Execute(new SetProjectTitle("Kyoto"));
        bus.Undo();
        bus.Execute(new SetProjectTitle("Nara"));
        Assert.False(bus.CanRedo);
    }

    [Fact]
    public void ARefusedCommandChangesNothingAndLeavesNoStep()
    {
        var start = Japan();
        var bus = new CommandBus(start);
        var raised = false;
        bus.Changed += (_, _) => raised = true;
        var result = bus.Execute(new RemoveMedia(IdOf<MediaItem>(10)));
        Assert.False(result.Succeeded);
        Assert.Equal(DiagnosticCodes.MediaInUse, Assert.Single(result.Diagnostics).Code);
        Assert.Equal(start, bus.Document);
        Assert.False(bus.CanUndo);
        Assert.False(raised);
    }

    [Fact]
    public void AGroupIsOneUndoStepWithItsLabel()
    {
        var start = Japan();
        var bus = new CommandBus(start);
        using (bus.BeginGroup("Command.Rebuild"))
        {
            bus.Execute(new SetProjectTitle("Japan"));
            using (bus.BeginGroup("Command.Inner"))
            {
                bus.Execute(new MoveChapter(IdOf<Chapter>(21), IdOf<Chapter>(20)));
                bus.Execute(new RemovePage(IdOf<Page>(41)));
            }
            bus.Execute(new RemoveChapter(IdOf<Chapter>(21)));
        }
        var rebuilt = bus.Document;
        Assert.Equal("Command.Rebuild", bus.UndoLabelKey);
        bus.Undo();
        Assert.Equal(start, bus.Document);
        Assert.False(bus.CanUndo);
        bus.Redo();
        Assert.Equal(rebuilt, bus.Document);
    }

    [Fact]
    public void AnEmptyGroupLeavesNoStep()
    {
        var bus = new CommandBus(Japan());
        using (bus.BeginGroup("Command.Rebuild"))
        {
            bus.Execute(new RemovePage(IdOf<Page>(99)));
        }
        Assert.False(bus.CanUndo);
    }

    [Fact]
    public void CreatingAProjectCanBeUndone()
    {
        var bus = new CommandBus(CreateProject.Blank);
        Assert.True(bus.Execute(new CreateProject(IdOf<Project>(1), " Spring in Japan ", StorageMode.Linked, Created, "Jourfin 0.1.0", IdOf<MediaSource>(2))).Succeeded);
        Assert.Equal("Spring in Japan", bus.Document.Title);
        Assert.Equal(StorageMode.Linked, bus.Document.Mode);
        Assert.Equal(SourceKind.Added, Assert.Single(bus.Document.Sources).Kind);
        bus.Undo();
        Assert.Equal(CreateProject.Blank, bus.Document);
    }

    [Fact]
    public void UndoingEverythingReturnsToTheStartAndRedoingEverythingReturnsToTheEnd()
    {
        Gen.Select(CommandGen.Session, Gen.Int[0, 2]).Sample((session, startWith) =>
        {
            var start = startWith == 0 ? CreateProject.Blank : Japan();
            if (startWith == 0) start = new CreateProject(IdOf<Project>(1), "Spring in Japan", StorageMode.Portable, Created, "Jourfin 0.1.0", IdOf<MediaSource>(2)).Apply(start).Document;
            var bus = new CommandBus(start);
            foreach (var op in session) bus.Execute(CommandGen.Make(bus.Document, op));
            var end = bus.Document;
            while (bus.CanUndo) bus.Undo();
            if (bus.Document != start) return false;
            while (bus.CanRedo) bus.Redo();
            return bus.Document == end;
        }, iter: 1000);
    }

    [Fact]
    public void EveryRefusalLeavesTheDocumentAsItWas()
    {
        CommandGen.Session.Sample(session =>
        {
            var bus = new CommandBus(Japan());
            foreach (var op in session)
            {
                var before = bus.Document;
                var result = bus.Execute(CommandGen.Make(before, op));
                if (!result.Succeeded && bus.Document != before) return false;
                if (result.Succeeded && !IdsAreUnique(bus.Document)) return false;
            }
            return true;
        }, iter: 500);
    }

    private static bool IdsAreUnique(Project project)
    {
        var ids = project.Productions.SelectMany(p => p.Pages.SelectMany(page => page.Elements.Select(e => e.Id.Value).Prepend(page.Id.Value)).Prepend(p.Id.Value))
            .Concat(project.Library.Select(m => m.Id.Value)).Concat(project.Storyboard.Chapters.Select(c => c.Id.Value)).Concat(project.Trips.Select(t => t.Id.Value)).ToList();
        return ids.Count == ids.Distinct().Count();
    }
}
