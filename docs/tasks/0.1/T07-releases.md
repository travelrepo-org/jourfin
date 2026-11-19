# T07 Releases

Branch: `0.1/t07-releases`. Depends on: T01 (scripts, packaging, code names), T05 (the shell for What's
new and the update notice). Read: `docs/RELEASES.md` (all of it), Jourfold's `.github/workflows/release.yml`,
`eng/changelog.py`, `eng/version.py`, `install/install.sh`, `install/install.ps1`, `eng/windows.iss`,
`docs/install.md`, `docs/release-smoke.md`, `src/Jourfold.Desktop/ReleaseNotes.cs` and
`Dialogs.Releases.cs`, and the update check (`UpdateCheckTests`).

## Goal

Jourfin 0.1.0 is published the way every Jourfold release is: publish a GitHub release with the tag, and
the workflow checks, builds, writes the text and attaches packages and install scripts; the app shows what
is new. Every later version goes the same way.

## Scope

1. **Release notes.** `docs/releases/0.1.0.yaml` (highlights, changes, fixes; en and de), `eng/changelog.py`
   adapted (writes `CHANGELOG.md`, `--check`, `--release-body`), `CHANGELOG.md`, and the check in CI.
2. **Workflow.** `.github/workflows/release.yml` as Jourfold's: pre-release until the files are attached;
   tag, TravelRepo and notes checks before anything is built; the text below what the release says; the
   code-name title; three-OS build and test; packages for the six runtimes, `.deb`, `Jourfin.app`, the
   Windows installer; `SHA256SUMS` and the install scripts naming the repository; full release only for a
   tag without suffix; back to draft on any failure; `workflow_dispatch` to build a tag again.
3. **Install scripts.** `install/install.sh` and `install/install.ps1` from Jourfold, adapted (paths,
   names, the `jourfin` command, file type and URL scheme, the launcher file), with `--version`,
   `--no-desktop`, `--uninstall` and the `JOURFIN_*` variables; `docs/install.md`. A CI job installs the
   just-built packages from a local mirror on all three systems and runs `jourfin --version`.
4. **In the app.** The release files embedded in `Jourfin.Application`; What's new once after an update
   (not on the first start); Help → "What's new in Jourfin" and the About window's list of all releases;
   strings in en and de; headless tests for both and for the "once" rule.
5. **Update check.** `JourfinDistribution` (`github` in the release workflow only); the daily check with
   the start-screen notice (View release, Skip this version, Stop checking), Settings → General → Check for
   new versions and Check now; a test with a fake HTTP handler; nothing sent but name and version.
6. **Release smoke.** `docs/release-smoke.md`: what to check on a fresh Linux (GNOME and KDE), Windows
   and macOS before publishing a feature release.
7. **AGENTS.md** "Releases" section and `docs/development.md` ("To release, …") match `docs/RELEASES.md`.

## Out of scope

macOS notarisation and Windows code signing (0.6, needs certificates); store builds; the pinned ffmpeg
download in the packages (0.2).

## Acceptance

- A pre-release `v0.1.0-rc.1` published on GitHub ends as a pre-release named "Jourfin 0.1.0-rc.1
  “&lt;code name&gt;”" with the packages, `SHA256SUMS` and both scripts attached and the text from
  `docs/releases/0.1.0.yaml`; a release whose notes are missing goes back to draft and says why.
- `install.sh` installs and updates on Ubuntu and macOS, `install.ps1` on Windows (CI job and one manual
  run each); `--uninstall` removes the app and leaves projects alone.
- After installing 0.1.0 over 0.1.0-rc.1, the app shows What's new once; Help lists every release.
- `CHANGELOG.md` is generated and `eng/changelog.py --check` runs in CI.

## Assumptions while questions wait

The maintainer publishes releases by hand on GitHub, as for Jourfold; the workflow never creates a release
by itself.
