using System.Reflection;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Core;

public sealed class ModelTests
{
    [Fact]
    public void CoreReferencesOnlyNodaTimeAndTheBaseLibrary()
    {
        var references = typeof(Project).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.All(references, name => Assert.True(name == "NodaTime" || name.StartsWith("System", StringComparison.Ordinal) || name == "netstandard", name));
        Assert.Contains("NodaTime", references);
    }

    [Fact]
    public void ALibraryItemOnPagesCannotBeRemovedAndTheDiagnosticSaysWhere()
    {
        var project = Japan();
        var calendar = new Production
        {
            Id = IdOf<Production>(31),
            Kind = ProductionKind.Calendar,
            Title = "Japan 2028",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(297, 420),
            Pages = [new Page { Id = IdOf<Page>(45), Elements = [new PhotoElement { Id = IdOf<Element>(60), Frame = new Rect(0, 0, 297, 210), Media = IdOf<MediaItem>(10) }] }],
        };
        project = new AddProduction(calendar).Apply(project).Document;

        Assert.Equal(2, project.ReferenceCount(IdOf<MediaItem>(10)));
        Assert.Equal(
            [new MediaUsage(IdOf<Production>(30), IdOf<Page>(40), IdOf<Element>(50)), new MediaUsage(IdOf<Production>(31), IdOf<Page>(45), IdOf<Element>(60))],
            project.UsedIn(IdOf<MediaItem>(10)));

        var refused = Assert.Single(new RemoveMedia(IdOf<MediaItem>(10)).Validate(project));
        Assert.Equal(DiagnosticCodes.MediaInUse, refused.Code);
        Assert.Equal(Severity.Error, refused.Severity);
        Assert.Equal(IdOf<MediaItem>(10).Value, refused.Subject);
        Assert.Equal("Diagnostic.MediaInUse", refused.MessageKey);
        Assert.Equal(["Spring in Japan, Japan 2028", "2"], refused.Arguments);
    }

    [Fact]
    public void AnItemThatOnlyAChapterChoseCannotBeRemovedEither()
    {
        var project = new RemovePage(IdOf<Page>(41)).Apply(Japan()).Document;
        Assert.Equal(0, project.ReferenceCount(IdOf<MediaItem>(12)));
        var refused = Assert.Single(new RemoveMedia(IdOf<MediaItem>(12)).Validate(project));
        Assert.Equal(DiagnosticCodes.MediaChosen, refused.Code);
        Assert.Equal(["Nara"], refused.Arguments);
    }

    [Fact]
    public void AnUnusedItemLeavesTheLibraryAndStopsBeingSuggested()
    {
        var project = Japan();
        Assert.Equal(0, project.ReferenceCount(IdOf<MediaItem>(13)));
        var applied = new RemoveMedia(IdOf<MediaItem>(13)).Apply(project);
        Assert.DoesNotContain(applied.Document.Library, m => m.Id == IdOf<MediaItem>(13));
        Assert.Empty(applied.Document.Storyboard.Chapters[0].Candidates);
        Assert.Equal(project, applied.Inverse.Apply(applied.Document).Document);
    }

    [Fact]
    public void RemovingAPageKeepsItsPhotosInTheLibrary()
    {
        var project = new RemovePage(IdOf<Page>(40)).Apply(Japan()).Document;
        Assert.Contains(project.Library, m => m.Id == IdOf<MediaItem>(10));
        Assert.Equal(0, project.ReferenceCount(IdOf<MediaItem>(10)));
    }

    [Fact]
    public void ProjectsCompareByContent()
    {
        Assert.Equal(Japan(), Japan());
        Assert.NotEqual(Japan(), Japan() with { Library = Japan().Library.RemoveAt(3) });
    }

    [Fact]
    public void ANewIdIsAVersion7Uuid()
    {
        var id = Id<Page>.New();
        Assert.Equal(7, id.Value.Version);
        Assert.Equal(id, Id<Page>.Parse(id.ToString()));
    }

    [Fact]
    public void APerspectiveTransformMapsPoints()
    {
        var shift = Transform3.Identity with { M31 = 10, M32 = 5 };
        Assert.Equal((11.0, 7.0), shift.Apply(1, 2));
        var tilt = Transform3.Identity with { M13 = 0.001 };
        var (x, _) = tilt.Then(shift).Apply(100, 0);
        Assert.Equal(100 / 1.1 + 10, x, 6);
        Assert.Equal(Transform3.Identity, Transform3.Identity.Then(Transform3.Identity));
    }

    [Fact]
    public void MillimetresConvertToPixels() => Assert.Equal(new Pixels(3508), new Millimetres(297).ToPixels(300) with { Value = Math.Round(new Millimetres(297).ToPixels(300).Value) });

    [Fact]
    public void EveryEntityKeepsUnknownData()
    {
        var entities = typeof(IEntity).Assembly.GetTypes().Where(t => typeof(IEntity).IsAssignableFrom(t) && !t.IsInterface);
        Assert.All(entities, t => Assert.NotNull(t.GetProperty(nameof(IEntity.Extensions), BindingFlags.Public | BindingFlags.Instance)));
    }
}
