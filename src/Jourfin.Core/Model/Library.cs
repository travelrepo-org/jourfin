namespace Jourfin.Core.Model;

/// <summary>One place a library item is shown.</summary>
/// <param name="Production">The production.</param>
/// <param name="Page">The page.</param>
/// <param name="Element">The element that shows it.</param>
public sealed record MediaUsage(Id<Production> Production, Id<Page> Page, Id<Element> Element);

/// <summary>Library rules: the library is the pool, productions reference it, nothing leaves it while used.</summary>
public static class Library
{
    /// <summary>Every element in every production that shows the item, in document order.</summary>
    /// <param name="project">The project.</param>
    /// <param name="media">The library item.</param>
    public static ValueList<MediaUsage> UsedIn(this Project project, Id<MediaItem> media)
    {
        var usages = new List<MediaUsage>();
        foreach (var production in project.Productions)
        {
            foreach (var page in production.Pages)
            {
                foreach (var element in page.Elements)
                {
                    if (element is MediaElement { Media: { } shown } && shown == media)
                    {
                        usages.Add(new MediaUsage(production.Id, page.Id, element.Id));
                    }
                }
            }
        }
        return usages.ToValueList();
    }

    /// <summary>How many elements show the item.</summary>
    /// <param name="project">The project.</param>
    /// <param name="media">The library item.</param>
    public static int ReferenceCount(this Project project, Id<MediaItem> media) => project.UsedIn(media).Count;

    /// <summary>
    /// Why the item cannot leave the library, or null when it can. The diagnostic names the productions and
    /// counts the pages that show it.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="media">The library item.</param>
    public static Diagnostic? CannotRemove(this Project project, Id<MediaItem> media)
    {
        var usages = project.UsedIn(media);
        if (usages.Count == 0) return null;
        // "Spring in Japan 3, 5": each production with the numbers of the pages that show it.
        var places = usages.GroupBy(u => u.Production).Select(g =>
        {
            var production = project.Productions.First(p => p.Id == g.Key);
            var numbers = g.Select(u => production.Pages.ToList().FindIndex(p => p.Id == u.Page) + 1).Distinct().Order();
            return production.Title + " " + string.Join(", ", numbers.Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        });
        var pages = usages.Select(u => u.Page).Distinct().Count();
        return DiagnosticCodes.Error(DiagnosticCodes.MediaInUse, media.Value,
            string.Join("; ", places), pages.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
