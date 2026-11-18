using CsCheck;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Core;

public sealed class SuggestionTests
{
    private static Suggestion<string> Proposal(string title) => new(title, SuggestionBasis.Trip, 0.8, "Suggestion.ChapterFromTripDays");

    [Fact]
    public void AValueFollowsItsSuggestionUntilSomeoneOverridesIt()
    {
        var title = Suggested<string>.Of(Proposal("Kyoto"));
        title = title.WithSuggestion(Proposal("Kyoto and Arashiyama"));
        Assert.Equal("Kyoto and Arashiyama", title.Value);
        Assert.False(title.IsOverridden);
    }

    [Fact]
    public void AnOverrideSurvivesNewSuggestionsAndKeepsThemAsHistory()
    {
        var title = Suggested<string>.Of(Proposal("Kyoto")).Override("Temples of Kyoto", CommandOrigin.User);
        title = title.WithSuggestion(Proposal("Kyoto and Arashiyama"));
        Assert.Equal("Temples of Kyoto", title.Value);
        Assert.Equal(CommandOrigin.User, title.OverriddenBy);
        Assert.Equal("Kyoto and Arashiyama", title.Suggestion!.Value);

        var reset = title.UseSuggestion();
        Assert.Equal("Kyoto and Arashiyama", reset.Value);
        Assert.False(reset.IsOverridden);
    }

    [Fact]
    public void ARebuildCannotOverride() =>
        Assert.Throws<ArgumentException>(() => Suggested<string>.Of(Proposal("Kyoto")).Override("Nara", CommandOrigin.Rebuild));

    [Fact]
    public void AManualValueWithoutSuggestionStaysWhenReset()
    {
        var title = Suggested<string>.Manual("Nara", CommandOrigin.Assistant);
        Assert.Equal(title, title.UseSuggestion());
    }

    [Fact]
    public void AnyNumberOfSuggestionsAfterAnOverrideLeaveTheOverride()
    {
        Gen.String.List[1, 10].Sample(proposals =>
        {
            var title = Suggested<string>.Of(Proposal("Kyoto")).Override("Temples of Kyoto", CommandOrigin.Assistant);
            foreach (var p in proposals) title = title.WithSuggestion(Proposal(p));
            return title.Value == "Temples of Kyoto" && title.Suggestion!.Value == proposals[^1];
        });
    }

    [Fact]
    public void ARenamedChapterKeepsItsTitleThroughARebuildAndUndoRestoresTheSuggestion()
    {
        var bus = new CommandBus(Japan());
        var kyoto = IdOf<Chapter>(20);
        bus.Execute(new RenameChapter(kyoto, "Temples of Kyoto"));
        var result = bus.Execute(new ApplySuggestions([new ChapterProposal(kyoto, Title: Proposal("Kyoto, Day 3 and 4"))]) { Origin = CommandOrigin.Rebuild });
        Assert.True(result.Succeeded);
        var chapter = bus.Document.Storyboard.Chapters.First(c => c.Id == kyoto);
        Assert.Equal("Temples of Kyoto", chapter.Title.Value);
        Assert.Equal("Kyoto, Day 3 and 4", chapter.Title.Suggestion!.Value);

        bus.Undo();
        bus.Undo();
        Assert.Equal(Suggested<string>.Of(new Suggestion<string>("Kyoto", SuggestionBasis.Trip, 0.9, "Suggestion.ChapterFromTripDays")),
            bus.Document.Storyboard.Chapters.First(c => c.Id == kyoto).Title);
    }
}
