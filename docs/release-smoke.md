# Release smoke check

Before publishing a feature release (x.y.0), go through this list on a fresh system per platform with the
packages the release workflow built (a pre-release such as `v0.2.0-rc.1` serves for this). A patch release needs
only the platforms its change touches. The automated tests and the CI install job are evidence for what they
cover; they do not replace these checks. Use only synthetic projects: the fixtures in `tests/fixtures`, the
samples in `samples/` and projects made from the sample trip "Spring in Japan". Never a real trip or real photos.

## Every platform

1. Install with the one-line command from [install.md](install.md) and `--version v<tag>`. The script says
   "is installed"; `jourfin --version` prints the version and the code name.
2. Start Jourfin. On a computer where it never ran, no What's new appears. Install the release over the previous
   one: What's new appears once with the highlights in the interface language, and not on the next start. The
   menu's **What's new in Jourfin** and About → **Version history** list every release.
3. Create a portable project and a linked one; reopen both after quitting. Open `samples/unknown-extensions.jourfin`
   and save it after a change; `jourfin validate` reports no new problems.
4. Open a `.jourfin` file from the file manager and a `jourfin://` link; both reach the running app or start it.
5. With Jourfold installed, "Open in Jourfin" on a trip starts Jourfin with the trip (docs/jourfold-integration.md).
6. Keyboard only: the start screen, the sidebar, Ctrl+K, Settings and About. Light, Dark and System; English and
   German; 100 %, 150 % and 200 % scaling.
7. Settings → General → **Check now** answers (on a GitHub build); turning the daily check off removes the notice
   from the start screen.
8. Run the install command again: it says "reinstalled" or "updated from … to …". Uninstall: the app, the
   command, the menu entry and the launcher file are gone; the projects remain.

## Linux: GNOME and KDE

Do the list on both desktops (X11 or XWayland is the baseline). Check the menu entry and its icon, file
associations in the file manager, the system file pickers, the title bar controls, focus and theme changes. Also
install the `.deb` on a Debian or Ubuntu system and start Jourfin from the menu.

## Windows 11

Do the list with the installer from `install.ps1` and once with `jourfin-setup-win-x64.exe` run by hand. Check the
Start menu entry, **Settings > Apps** (version and uninstall), that `jourfin` works in a new terminal and is gone
from `PATH` after uninstalling, and Narrator on the start screen.

## macOS

Do the list on Apple silicon (and on Intel when a Mac is at hand). Check that Launchpad and Spotlight find
Jourfin, the app menu (About, What's new, Settings), that `.jourfin` files open by double-click, and VoiceOver on
the start screen. Unpacking the `.tar.gz` by hand shows the Gatekeeper prompt described in install.md; the
install script avoids it.

## Record

Write down the OS and version, the desktop environment, the package hash from `SHA256SUMS`, display scaling and
anything that failed, in the release pull request or its issue, before publishing the release.
