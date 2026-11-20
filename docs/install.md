# Installing Jourfin

Each Jourfin release on GitHub carries two small install scripts, `install.sh` for Linux and macOS and
`install.ps1` for Windows. They download the release for your system, check it against the published SHA-256
checksums and install it for your user account only. No administrator rights are needed.

The commands below install from the official repository, `travelrepo-org/jourfin`. Forks publish their own
scripts: the copies attached to a release always name the repository that built them.

## Linux

```sh
curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash
```

This installs the latest release to `~/.local/share/jourfin-app`, adds the `jourfin` command to `~/.local/bin`
and registers Jourfin in your application menu, together with the `.jourfin` file type and `jourfin://` links.
`jourfin --open FILE` opens a project in the window. Running the same command again updates Jourfin and reports
the change, for example `Jourfin was updated from 0.1.0 to 0.2.0.` The previous version is replaced only after the
new one has been downloaded, verified and unpacked.

Options go after `bash -s --`:

```sh
# a specific release
curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash -s -- --version v0.2.0
# install without the menu entry, file type and links
curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash -s -- --no-desktop
# remove Jourfin
curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash -s -- --uninstall
```

`JOURFIN_INSTALL_DIR` and `JOURFIN_BIN_DIR` change where the application and the command go.
`JOURFIN_DOWNLOAD_BASE` downloads from a mirror instead of GitHub; the mirror must serve the archive for the
system (`jourfin-linux-x64.tar.gz`, `jourfin-linux-arm64.tar.gz`, `jourfin-osx-arm64.tar.gz` or
`jourfin-osx-x64.tar.gz`) and `SHA256SUMS`. Builds are available for x86-64 and ARM64 (aarch64); the script picks
the one for your machine. If you prefer a package, the release also has `.deb` files for Debian and Ubuntu on
amd64 and arm64.

## macOS

Open Terminal and run the same command as on Linux:

```sh
curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash
```

This installs the latest release as `Jourfin.app` in the `Applications` folder of your home folder
(`~/Applications`), where Launchpad and Spotlight find it, and adds the `jourfin` command to `~/.local/bin`.
Running the command again updates Jourfin; `--version` and `--uninstall` work as on Linux. Builds are available
for Apple silicon and Intel Macs with macOS 14 (Sonoma) or newer.

Jourfin is not notarized by Apple yet. The script therefore signs the app for your Mac, the way Xcode does for
apps built on it, so macOS opens it without a warning. Files downloaded with a browser are checked by Gatekeeper
instead: if you unpack `jourfin-osx-arm64.tar.gz` yourself, macOS refuses to open the app until you allow it under
**System Settings > Privacy & Security > Open Anyway**.

## Windows

Open PowerShell and run:

```powershell
irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1 | iex
```

The script downloads the Jourfin setup for your processor (x64, or ARM64 on Windows on Arm), checks its checksum
and runs it silently. Jourfin appears in the Start menu and under **Settings > Apps**, where it can also be
uninstalled; `.jourfin` files and `jourfin://` links open in it, and the `jourfin` command works in new terminal
windows. Running the command again updates Jourfin, closes a running copy first and reports which version was
replaced by which.

Options:

```powershell
# a specific release
$env:JOURFIN_VERSION = 'v0.2.0'; irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1 | iex
# remove Jourfin
& ([scriptblock]::Create((irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1))) -Uninstall
```

Set `JOURFIN_ARCH` to `x64` or `arm64` to choose a build yourself. Jourfin needs 64-bit Windows 10 or Windows 11.
You can also download `jourfin-setup-win-x64.exe` or `jourfin-setup-win-arm64.exe` from the release page and run
it yourself, or use the portable `.zip` archives.

## With Jourfold

Installing writes a small launcher file into Jourfin's data folder, which Jourfold reads to offer "Open in
Jourfin" for a trip (docs/jourfold-integration.md). Uninstalling removes that file when it points to the copy
being removed.

## What is kept

Uninstalling removes the application only. Your `.jourfin` projects, your photos and Jourfin's settings stay
where they are.

## New versions

Copies installed from a GitHub release look for a newer release once a day, sending only the app's name and
version, and say so on the start screen. **Settings > General > Check for new versions** turns this off. Nothing
is downloaded by itself: run the install command again to update. After an update, Jourfin shows once what is
new; **What's new in Jourfin** in the menu lists every release.

## Reading the script first

Piping a script into a shell runs it straight away. To look at it before running it:

```sh
curl -fsSLO https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh
less install.sh
bash install.sh
```

On Windows, open the `install.ps1` link in a browser, or save it with `irm ... -OutFile install.ps1` and read it
before running `.\install.ps1`.

## For maintainers

[RELEASES.md](RELEASES.md) describes the whole release. In short:

1. Merge the release pull request from `release/<version>`, which sets `Version` in `Directory.Build.props` and
   adds `docs/releases/<version>.yaml` and `CHANGELOG.md`. The TravelRepo release `v<TravelRepoVersion>` must be
   published.
2. In GitHub, draft a new release with the tag `v<Version>` on `main` and publish it. Title and notes may stay
   empty, and ticking **Set as a pre-release** is optional; the workflow makes it one first anyway.
3. `.github/workflows/release.yml` checks the tag, the TravelRepo tag and the notes, names an untitled release
   after its code name (for example `Jourfin 0.1.0 “Golden Grouper”`), writes the notes below anything you wrote,
   builds and tests on three systems, packages x64 and ARM64 for Linux, Windows and macOS, compiles the Windows
   setups, writes `SHA256SUMS`, puts the repository into `install.sh` and `install.ps1` in place of
   `@JOURFIN_REPOSITORY@`, and attaches everything. Then the release becomes the latest full release.

If a check or build fails, the release goes back to draft and the run log says why; fix the problem and publish
the draft again. Tags with a suffix (for example `v0.2.0-rc.1`, with the same `Version` in
`Directory.Build.props`) stay pre-releases and use the notes of their release (`0.2.0.yaml`) unless they have a
file of their own; `releases/latest` skips them, so install them with `--version`. "Run workflow" rebuilds the
files of an already published release.

To test the Linux script without a release, serve a folder with the archive and a matching `SHA256SUMS`, as the
CI's install job does on all three systems:

```sh
python eng/package.py --rid linux-x64
cd artifacts && sha256sum jourfin-linux-x64.tar.gz > SHA256SUMS && python3 -m http.server 8765 &
JOURFIN_DOWNLOAD_BASE=http://127.0.0.1:8765 bash install/install.sh
```
