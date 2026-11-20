#!/usr/bin/env bash
# Install or update Jourfin for the current user on Linux or macOS. Kept in step with Jourfold's install.sh.
#
#   curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash
#
# Options (append after `bash -s --` when piping):
#   --version vX.Y.Z   install a specific release instead of the latest
#   --uninstall        remove Jourfin; projects and settings are kept
#   --no-desktop       do not register the menu entry, file type and jourfin:// links (Linux)
#
# Environment:
#   JOURFIN_REPO           GitHub repository (owner/name) to download from
#   JOURFIN_DOWNLOAD_BASE  alternative base URL for the release files (mirrors, testing)
#   JOURFIN_INSTALL_DIR    application directory (default: ~/.local/share/jourfin-app on Linux,
#                          ~/Applications/Jourfin.app on macOS)
#   JOURFIN_BIN_DIR        directory for the `jourfin` command (default: ~/.local/bin)
#
# Nothing is installed system-wide and sudo is never used.
set -euo pipefail

# Release builds replace this marker with the repository that published them.
DEFAULT_REPO="@JOURFIN_REPOSITORY@"
ARCHIVE=""
tmp=""

say() { printf '%s\n' "$*"; }
usage() {
  cat <<'USAGE'
Install or update Jourfin for the current user.
  --version vX.Y.Z   install a specific release instead of the latest
  --uninstall        remove Jourfin; projects and settings are kept
  --no-desktop       do not register the menu entry, file type and links (Linux)
Environment: JOURFIN_REPO, JOURFIN_DOWNLOAD_BASE, JOURFIN_INSTALL_DIR, JOURFIN_BIN_DIR
USAGE
}
fail() { printf 'Jourfin installer: %s\n' "$*" >&2; exit 1; }
have() { command -v "$1" >/dev/null 2>&1; }

main() {
  local version="latest" uninstall=0 desktop=1
  while [ $# -gt 0 ]; do
    case "$1" in
      --version) [ $# -ge 2 ] || fail "--version needs a value, for example v0.2.0"; version="$2"; shift 2 ;;
      --version=*) version="${1#*=}"; shift ;;
      --uninstall) uninstall=1; shift ;;
      --no-desktop) desktop=0; shift ;;
      -h|--help) usage; exit 0 ;;
      *) fail "unknown option: $1" ;;
    esac
  done

  [ -n "${HOME:-}" ] || fail "HOME is not set."
  local system
  case "$(uname -s)" in
    Linux) system=linux ;;
    Darwin) system=osx ;;
    *) fail "this installer is for Linux and macOS. On Windows use install.ps1." ;;
  esac
  local data="${XDG_DATA_HOME:-$HOME/.local/share}"
  local dir bin="${JOURFIN_BIN_DIR:-$HOME/.local/bin}"
  # On macOS the application is a bundle in the user's own Applications folder, so no administrator rights are needed.
  if [ "$system" = osx ]; then dir="${JOURFIN_INSTALL_DIR:-$HOME/Applications/Jourfin.app}"; else dir="${JOURFIN_INSTALL_DIR:-$data/jourfin-app}"; fi

  if [ "$uninstall" -eq 1 ]; then
    uninstall_app "$dir" "$bin" "$data" "$system"
    return
  fi

  case "$(uname -m)" in
    x86_64|amd64) ARCHIVE="jourfin-$system-x64.tar.gz" ;;
    aarch64|arm64) ARCHIVE="jourfin-$system-arm64.tar.gz" ;;
    *) fail "Jourfin builds are available for x86-64 and ARM64; this machine is $(uname -m)." ;;
  esac
  have tar || fail "tar is required."
  have sha256sum || have shasum || fail "sha256sum or shasum is required to verify the download."
  have curl || have wget || fail "curl or wget is required."

  local base
  if [ -n "${JOURFIN_DOWNLOAD_BASE:-}" ]; then
    base="${JOURFIN_DOWNLOAD_BASE%/}"
  else
    local repo="${JOURFIN_REPO:-$DEFAULT_REPO}"
    case "$repo" in
      @*|"") fail "this copy of the installer does not name a repository. Use the install.sh attached to a Jourfin release, or set JOURFIN_REPO=owner/name." ;;
      */*) ;;
      *) fail "JOURFIN_REPO must look like owner/name, not '$repo'." ;;
    esac
    if [ "$version" = "latest" ]; then base="https://github.com/$repo/releases/latest/download"
    else base="https://github.com/$repo/releases/download/$version"; fi
  fi

  tmp="$(mktemp -d "${TMPDIR:-/tmp}/jourfin-install.XXXXXX")"
  trap 'rm -rf "$tmp"' EXIT

  say "Downloading Jourfin ($version)..."
  download "$base/$ARCHIVE" "$tmp/$ARCHIVE"
  download "$base/SHA256SUMS" "$tmp/SHA256SUMS"

  say "Verifying the download..."
  grep -E "[[:space:]]\*?$ARCHIVE\$" "$tmp/SHA256SUMS" > "$tmp/expected" || fail "SHA256SUMS does not list $ARCHIVE."
  if have sha256sum; then (cd "$tmp" && sha256sum -c --status expected)
  else (cd "$tmp" && shasum -a 256 -c -s expected); fi || fail "checksum mismatch. The download is incomplete or was altered; nothing was installed."

  mkdir -p "$tmp/unpacked"
  tar -xzf "$tmp/$ARCHIVE" -C "$tmp/unpacked"
  # The program folder inside the archive, and inside an installed copy: the bundle's Contents/MacOS on macOS.
  local unpacked program=""
  if [ "$system" = osx ]; then unpacked="$tmp/unpacked/Jourfin.app"; program="/Contents/MacOS"; else unpacked="$tmp/unpacked/jourfin"; fi
  [ -x "$unpacked$program/Jourfin.Desktop" ] && [ -x "$unpacked$program/jourfin" ] || fail "the archive does not contain the Jourfin application."
  local old new summary
  old="$(app_version "$dir$program")"; new="$(app_version "$unpacked$program")"
  if [ ! -d "$dir" ]; then
    say "Installing Jourfin ${new:-$version} to $dir..."; summary="Jourfin ${new:-$version} is installed."
  elif [ -z "$old" ] || [ -z "$new" ]; then
    say "Updating Jourfin in $dir..."; summary="Jourfin was updated${new:+ to $new}."
  elif [ "$old" = "$new" ]; then
    say "Reinstalling Jourfin $new in $dir..."; summary="Jourfin $new was reinstalled."
  elif [ "$(printf '%s\n' "$old" "$new" | sort -V | tail -n 1)" = "$new" ]; then
    say "Updating Jourfin from $old to $new..."; summary="Jourfin was updated from $old to $new."
  else
    say "Replacing Jourfin $old with the older $new..."; summary="Jourfin $old was replaced with $new."
  fi
  mkdir -p "$(dirname "$dir")"
  # Replace the previous version only after the new one is complete.
  rm -rf "$dir.new"
  mv "$unpacked" "$dir.new"
  if [ -d "$dir" ]; then rm -rf "$dir.old"; mv "$dir" "$dir.old"; fi
  mv "$dir.new" "$dir"
  rm -rf "$dir.old"

  if [ "$system" = osx ]; then prepare_mac_app "$dir"; fi

  # The jourfin command is the command line; `jourfin --open FILE` starts the window next to it.
  mkdir -p "$bin"
  ln -sfn "$dir$program/jourfin" "$bin/jourfin"

  # The launcher file Jourfold looks for, on every system; on Linux also the menu entry, file type and links.
  if [ "$system" = linux ] && [ "$desktop" -eq 1 ]; then
    "$dir/Jourfin.Desktop" --install-desktop >/dev/null || say "Note: the application could not be registered. Run '$dir/Jourfin.Desktop --install-desktop' later."
    have update-desktop-database && update-desktop-database "$data/applications" >/dev/null 2>&1 || true
    have update-mime-database && update-mime-database "$data/mime" >/dev/null 2>&1 || true
    have gtk-update-icon-cache && gtk-update-icon-cache -q -t "$data/icons/hicolor" >/dev/null 2>&1 || true
  else
    "$dir$program/Jourfin.Desktop" --write-launcher >/dev/null 2>&1 || true
  fi

  say ""
  if [ "$system" = osx ]; then say "$summary Start it from Launchpad, Spotlight or $dir."
  elif [ "$desktop" -eq 1 ]; then say "$summary Start it from your application menu, or open a project with: jourfin --open FILE"
  else say "$summary Open a project with: jourfin --open FILE"; fi
  case ":$PATH:" in
    *":$bin:"*) ;;
    *) say "Add $bin to your PATH to use the 'jourfin' command in a terminal." ;;
  esac
}

# macOS runs only signed programs on Apple silicon and checks downloaded ones with Gatekeeper. Jourfin is not
# notarized by Apple yet (0.6), so the installer signs the bundle for this Mac (ad hoc, as Xcode does for local builds)
# and removes the download mark a browser or AirDrop may have set. Registering the bundle lets .jourfin files and
# jourfin:// links open in it.
prepare_mac_app() {
  xattr -dr com.apple.quarantine "$1" 2>/dev/null || true
  find "$1/Contents/MacOS" -type f ! -path "$1/Contents/MacOS/Jourfin.Desktop" -exec codesign --force --sign - {} + >/dev/null 2>&1 || true
  { codesign --force --sign - "$1" && codesign --verify --strict "$1"; } >/dev/null 2>&1 \
    || say "Note: the application could not be signed for this Mac; macOS may refuse to open it."
  local register=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister
  [ -x "$register" ] && "$register" -f "$1" >/dev/null 2>&1 || true
}

# The version of the Jourfin application in a folder, read from the .NET dependency manifest that every release
# contains. Prints nothing when the folder holds no readable Jourfin.
app_version() {
  sed -n 's/.*"Jourfin\.Desktop\/\([^"]*\)".*/\1/p' "$1/Jourfin.Desktop.deps.json" 2>/dev/null | head -n 1 || true
}

download() {
  if have curl; then curl -fsSL --retry 3 -o "$2" "$1"
  else wget -q -O "$2" "$1"; fi || fail "could not download $1"
}

uninstall_app() {
  local dir="$1" bin="$2" data="$3" system="$4"
  [ -L "$bin/jourfin" ] && rm -f "$bin/jourfin"
  rm -rf "$dir" "$dir.new" "$dir.old"
  if [ -f "$data/applications/jourfin.desktop" ] && grep -qF "$dir/" "$data/applications/jourfin.desktop" 2>/dev/null; then
    rm -f "$data/applications/jourfin.desktop" "$data/icons/hicolor/256x256/apps/jourfin.png" "$data/mime/packages/jourfin.xml"
  fi
  # The launcher file tells Jourfold where Jourfin is; it goes when it points into the removed copy.
  local launcher
  if [ "$system" = osx ]; then launcher="$HOME/Library/Application Support/Jourfin/launcher.json"; else launcher="${JOURFIN_DATA_HOME:-$data/jourfin}/launcher.json"; fi
  if [ -f "$launcher" ] && grep -qF "$dir/" "$launcher" 2>/dev/null; then rm -f "$launcher"; fi
  say "Jourfin was removed. Your projects and settings were not touched."
}

main "$@"
