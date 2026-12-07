using Jourfin.Application.Media;
using Jourfin.Core;
using Jourfin.Core.Model;

namespace Jourfin.Desktop;

/// <summary>Linked originals that changed or went missing (gap round): checked when a project opens, fixed from the inspector.</summary>
public sealed partial class ShellModel
{
    /// <summary>Checks the linked originals in the background and shows what changed in the bell.</summary>
    public async Task CheckOriginalsAsync()
    {
        if (Workspace is not { } w || w.Document.Mode != StorageMode.Linked) return;
        var document = w.Document;
        var found = await Task.Run(() => Originals.CheckAllAsync(document, Cache));
        if (Workspace != w) return;
        w.OriginalChecks = found;
        Refresh();
    }

    /// <summary>"Use the new version" of a changed original.</summary>
    /// <param name="media">The item.</param>
    public async Task UseNewVersionAsync(Guid media)
    {
        if (Workspace is not { ReadOnly: false } w || w.Document.Library.FirstOrDefault(m => m.Id.Value == media) is not { } item) return;
        if (!await Originals.UseNewVersionAsync(w, Cache, item)) Interaction.Toast(Strings["OriginalUnreadable"]);
        bitmaps.Clear();
        await CheckOriginalsAsync();
    }

    /// <summary>"Re-link": the person picks where the original is now.</summary>
    /// <param name="media">The item.</param>
    public async Task RelinkAsync(Guid media)
    {
        if (Workspace is not { ReadOnly: false } w || w.Document.Library.FirstOrDefault(m => m.Id.Value == media) is not { } item) return;
        var files = await Interaction.PickMediaAsync();
        if (files.Count == 0) return;
        if (!Originals.Relink(w, item, files[0])) return;
        await CheckOriginalsAsync();
    }
}
