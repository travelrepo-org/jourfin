namespace Jourfin.Core;

/// <summary>What a suggestion was derived from.</summary>
public enum SuggestionBasis
{
    /// <summary>The file's own metadata, such as the 360° markers in its XMP or container.</summary>
    Metadata,

    /// <summary>The linked trip: its days, places, stays and transport legs.</summary>
    Trip,

    /// <summary>Clustering of capture times and positions, used without a trip.</summary>
    Clustering,

    /// <summary>Scoring of the media, such as time coverage, variety and sharpness.</summary>
    Score,

    /// <summary>The content itself, such as a map region fitted around the chapter's positions or a 2 : 1 picture taken for 360°.</summary>
    Content,

    /// <summary>A template's default.</summary>
    Template,
}

/// <summary>One proposal for a value, with what it is based on and why.</summary>
/// <param name="Value">The proposed value.</param>
/// <param name="Basis">What it was derived from.</param>
/// <param name="Confidence">How sure the derivation is, from 0 to 1.</param>
/// <param name="ReasonKey">A string key that explains the proposal in the interface, such as <c>Suggestion.ChapterFromTripDay</c>.</param>
/// <typeparam name="T">The value type.</typeparam>
public sealed record Suggestion<T>(T Value, SuggestionBasis Basis, double Confidence, string ReasonKey);

/// <summary>
/// A value Jourfin may propose and a person or an assistant may override. Everything derived (chapter titles
/// and boundaries, chosen media, map regions) is held this way. An override is never replaced by a newer
/// suggestion: <see cref="WithSuggestion"/> records the new proposal and keeps the overriding value, so a
/// rebuild, a re-import or "Update from trip" cannot undo what someone chose.
/// </summary>
/// <param name="Value">The value in effect.</param>
/// <param name="Suggestion">The latest proposal, kept even while overridden; null when nothing was ever proposed.</param>
/// <param name="OverriddenBy">Who set <paramref name="Value"/> by hand, or null while the value follows the suggestion.</param>
/// <typeparam name="T">The value type.</typeparam>
public sealed record Suggested<T>(T Value, Suggestion<T>? Suggestion = null, CommandOrigin? OverriddenBy = null)
{
    /// <summary>Whether a person or an assistant set the value.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsOverridden => OverriddenBy is not null;

    /// <summary>A value that follows a suggestion.</summary>
    /// <param name="suggestion">The proposal.</param>
    public static Suggested<T> Of(Suggestion<T> suggestion) => new(suggestion.Value, suggestion);

    /// <summary>A value set by hand with nothing proposed.</summary>
    /// <param name="value">The value.</param>
    /// <param name="by">Who set it.</param>
    public static Suggested<T> Manual(T value, CommandOrigin by = CommandOrigin.User) => new(value, null, Owner(by));

    /// <summary>The value set by hand; the suggestion stays as history.</summary>
    /// <param name="value">The new value.</param>
    /// <param name="by">Who set it. A rebuild does not override; it proposes through <see cref="WithSuggestion"/>.</param>
    public Suggested<T> Override(T value, CommandOrigin by) => this with { Value = value, OverriddenBy = Owner(by) };

    /// <summary>
    /// Records a new proposal. The value follows it unless it is overridden, in which case only the history
    /// changes.
    /// </summary>
    /// <param name="suggestion">The new proposal.</param>
    public Suggested<T> WithSuggestion(Suggestion<T> suggestion) =>
        IsOverridden ? this with { Suggestion = suggestion } : Of(suggestion);

    /// <summary>Back to the latest suggestion. Without one, the value stays and is treated as set by hand.</summary>
    public Suggested<T> UseSuggestion() => Suggestion is null ? this : Of(Suggestion);

    private static CommandOrigin Owner(CommandOrigin by) =>
        by == CommandOrigin.Rebuild ? throw new ArgumentException("A rebuild proposes values; it does not override them.", nameof(by)) : by;
}
