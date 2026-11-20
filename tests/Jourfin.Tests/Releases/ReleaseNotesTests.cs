using System.Diagnostics;
using Jourfin.Application;
using Jourfin.Tests.Format;

namespace Jourfin.Tests.Releases;

/// <summary>The release files, What's new once after an update, and the changelog script (docs/RELEASES.md §1, §4).</summary>
public sealed class ReleaseNotesTests
{
    public static readonly IReadOnlyList<ReleaseNote> Sample = ReleaseNotes.Parse(
    [
        """
        version: 0.1.0-rc.1
        date: 2027-04-01
        highlights:
          - icon: book-open
            en: "A first look."
            de: "Ein erster Blick."
        """,
        """
        # Release notes for Jourfin 0.1.0.
        version: 0.1.0
        date: 2027-04-20
        highlights:
          - icon: book-open
            en: "Projects for photo books, slideshows, videos and calendars,
              in one file."
            de: "Projekte für Fotobücher, Diashows, Videos und Kalender, in einer Datei."
        changes:
          - en: "The jourfin command creates, inspects and checks projects."
        fixes:
          - en: "Nothing yet."
            de: "Noch nichts."
        """,
        """
        version: 0.2.0
        date: 2027-06-01
        fixes:
          - en: "Only fixes."
        """,
        "title: not a release\n",
    ]);

    [Fact]
    public void ReleaseFilesAreReadNewestFirstWithEnglishWhereALanguageIsMissing()
    {
        Assert.Equal(["0.2.0", "0.1.0", "0.1.0-rc.1"], Sample.Select(r => r.Version));
        var release = Sample[1];
        Assert.Equal("2027-04-20", release.Date);
        Assert.Equal("book-open", release.Highlights[0].Icon);
        Assert.Equal("Projects for photo books, slideshows, videos and calendars, in one file.", release.Highlights[0].Text("en"));
        Assert.Equal("Projekte für Fotobücher, Diashows, Videos und Kalender, in einer Datei.", release.Highlights[0].Text("de"));
        Assert.Equal("The jourfin command creates, inspects and checks projects.", release.Changes[0].Text("de"));
        Assert.Equal(CodeNames.For("0.1.0"), release.CodeName);
    }

    [Fact]
    public void WhatsNewShowsOnceAfterAnUpdateAndNeverOnTheFirstStart()
    {
        // The very first start of Jourfin on this computer: nothing.
        Assert.Empty(ReleaseNotes.Since(Sample, seen: null, "0.1.0", usedBefore: false));
        // Used before, but by a version that did not record what it showed: the current release.
        Assert.Equal(["0.1.0"], ReleaseNotes.Since(Sample, seen: null, "0.1.0", usedBefore: true).Select(r => r.Version));
        // From the release candidate to the release.
        Assert.Equal(["0.1.0"], ReleaseNotes.Since(Sample, "0.1.0-rc.1", "0.1.0", usedBefore: true).Select(r => r.Version));
        // Already seen.
        Assert.Empty(ReleaseNotes.Since(Sample, "0.1.0", "0.1.0", usedBefore: true));
        // A release with fixes only has nothing to present.
        Assert.Empty(ReleaseNotes.Since(Sample, "0.1.0", "0.2.0", usedBefore: true));
        // Skipping several versions shows each one with something to say.
        Assert.Equal(["0.1.0", "0.1.0-rc.1"], ReleaseNotes.Since(Sample, "0.0.9", "0.2.0", usedBefore: true).Select(r => r.Version));
    }

    [Fact]
    public void TheBundledNotesAreTheReleaseFiles()
    {
        var files = Directory.EnumerateFiles(Path.Combine(FormatSupport.Root, "docs", "releases"), "*.yaml").Select(Path.GetFileNameWithoutExtension).Order().ToList();
        Assert.Equal(files, ReleaseNotes.All.Select(r => r.Version).Order());
    }

    [Fact]
    public void TheChangelogIsCurrentAndTheNotesAreValid()
    {
        var python = OperatingSystem.IsWindows() ? "python" : "python3";
        var start = new ProcessStartInfo(python, ["eng/changelog.py", "--check", "--unreleased"]) { WorkingDirectory = FormatSupport.Root, RedirectStandardError = true, RedirectStandardOutput = true };
        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("Python is not installed; CI runs the check itself.");
            return;
        }
        using (process)
        {
            var errors = process.StandardError.ReadToEnd();
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (errors.Contains("No module named 'yaml'", StringComparison.Ordinal)) Assert.Skip("PyYAML is not installed; CI runs the check itself.");
            Assert.True(process.ExitCode == 0, errors);
        }
    }
}
