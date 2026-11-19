#!/usr/bin/env python3
"""Publish the self-contained desktop app and the jourfin command line with the notices. Run with Python 3.

  python3 eng/package.py --rid linux-x64      (linux-x64, linux-arm64, win-x64, win-arm64, osx-arm64, osx-x64)

Kept in step with Jourfold's eng/package.py. The version comes from Directory.Build.props (eng/version.py). The
window (Jourfin.Desktop) and the command line (jourfin) are published into one folder, so `jourfin --open` finds the
window next to it. ARM64 packages can be built on x64 machines. macOS packages are a Jourfin.app bundle in a .tar.gz;
they are signed ad hoc only when built on a Mac (notarisation comes in 0.6). Linux also gets a .deb when dpkg-deb is
available; Windows a .zip, from which eng/windows.iss builds the installer.

ffmpeg: from 0.2 on, the pinned ffmpeg fallback is bundled into `ffmpeg/` of every package (docs/OUTPUTS.md §4,
docs/RELEASES.md §3). Until that milestone FFMPEG below is empty and nothing is bundled; bundle_ffmpeg() is the one
place to fill in, with the archive name and SHA-256 per runtime, as MinGit is pinned in Jourfold's script.
"""
from pathlib import Path
import argparse, plistlib, re, shutil, subprocess, sys, tarfile

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / 'eng'))
import version as versions  # noqa: E402

# Pinned ffmpeg builds per runtime: {rid: (url, sha256)}. Empty until 0.2.
FFMPEG = {}
DEB_ARCH = {'linux-x64': 'amd64', 'linux-arm64': 'arm64'}
RIDS = ['linux-x64', 'linux-arm64', 'win-x64', 'win-arm64', 'osx-arm64', 'osx-x64']


def publish(dotnet, project, rid, folder):
    subprocess.run([dotnet, 'publish', str(root / 'src' / project), '-c', 'Release', '-p:NuGetLockFilePath=obj/packages.publish.lock.json',
                    '-r', rid, '--self-contained', 'true', '-o', str(folder)], check=True)


def bundle_ffmpeg(rid, folder):
    """Bundles the pinned ffmpeg fallback for the runtime into folder/ffmpeg. Does nothing until FFMPEG is filled (0.2)."""
    if rid not in FFMPEG:
        return
    raise SystemExit('ffmpeg bundling is pinned in FFMPEG but not implemented yet; see docs/OUTPUTS.md §4.')


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--rid', default='linux-x64', choices=RIDS)
    p.add_argument('--dotnet', default='dotnet')
    a = p.parse_args()
    version = versions.read()
    windows, mac = a.rid.startswith('win-'), a.rid.startswith('osx-')
    package = root / 'artifacts' / ('jourfin-' + a.rid)
    if package.exists():
        shutil.rmtree(package)
    # On macOS everything the app needs sits next to its executable inside the bundle.
    app = package / 'Jourfin.app'
    out = app / 'Contents' / 'MacOS' if mac else package
    out.mkdir(parents=True)
    publish(a.dotnet, 'Jourfin.Desktop', a.rid, out)
    publish(a.dotnet, 'Jourfin.Cli', a.rid, out)
    bundle_ffmpeg(a.rid, out)
    notices = app / 'Contents' / 'Resources' if mac else out
    notices.mkdir(parents=True, exist_ok=True)
    for file in ['LICENSE', 'THIRD_PARTY_NOTICES.md']:
        shutil.copy2(root / file, notices / file)
    if (root / 'licenses').exists():
        shutil.copytree(root / 'licenses', notices / 'licenses', dirs_exist_ok=True)
    artifacts = root / 'artifacts'
    if windows:
        shutil.make_archive(str(artifacts / ('jourfin-' + a.rid)), 'zip', out)
    elif mac:
        shutil.copy2(root / 'assets/branding/jourfin.icns', notices / 'jourfin.icns')
        short = re.match(r'\d+\.\d+\.\d+', version).group(0)
        (app / 'Contents' / 'Info.plist').write_bytes(plistlib.dumps({
            'CFBundleName': 'Jourfin', 'CFBundleDisplayName': 'Jourfin', 'CFBundleIdentifier': 'dev.jourfold.jourfin',
            'CFBundleExecutable': 'Jourfin.Desktop', 'CFBundleIconFile': 'jourfin', 'CFBundlePackageType': 'APPL',
            'CFBundleShortVersionString': short, 'CFBundleVersion': short, 'CFBundleInfoDictionaryVersion': '6.0',
            'LSMinimumSystemVersion': '14.0', 'LSApplicationCategoryType': 'public.app-category.photography',
            'NSHighResolutionCapable': True, 'NSHumanReadableCopyright': 'Jourfin contributors, GPL-3.0-or-later',
            # jourfin:// links and .jourfin projects open in the app.
            'CFBundleURLTypes': [{'CFBundleURLName': 'Jourfin link', 'CFBundleURLSchemes': ['jourfin']}],
            'CFBundleDocumentTypes': [{'CFBundleTypeName': 'Jourfin project', 'CFBundleTypeRole': 'Editor', 'LSHandlerRank': 'Owner',
                                       'LSItemContentTypes': ['dev.jourfold.jourfin.project'], 'CFBundleTypeIconFile': 'jourfin'}],
            'UTExportedTypeDeclarations': [{'UTTypeIdentifier': 'dev.jourfold.jourfin.project', 'UTTypeDescription': 'Jourfin project',
                                            'UTTypeConformsTo': ['public.data', 'public.zip-archive'],
                                            'UTTypeTagSpecification': {'public.filename-extension': ['jourfin'],
                                                                       'public.mime-type': ['application/vnd.jourfin.project']}}],
        }))
        archive = artifacts / ('jourfin-' + a.rid + '.tar.gz')
        if sys.platform == 'darwin' and shutil.which('codesign'):
            # Every file next to the executable first, then the bundle (as in Jourfold's script).
            files = [str(f) for f in out.rglob('*') if f.is_file() and f != out / 'Jourfin.Desktop']
            for i in range(0, len(files), 200):
                signed = subprocess.run(['codesign', '--force', '--sign', '-', *files[i:i + 200]], capture_output=True, text=True)
                if signed.returncode != 0:
                    raise SystemExit(signed.stderr)
            subprocess.run(['codesign', '--force', '--sign', '-', str(app)], check=True)
            subprocess.run(['codesign', '--verify', '--strict', '--verbose=2', str(app)], check=True)
            subprocess.run(['tar', '-czf', str(archive), '-C', str(package), 'Jourfin.app'], check=True)
        else:
            with tarfile.open(archive, 'w:gz') as tar:
                tar.add(app, arcname='Jourfin.app')
    else:
        with tarfile.open(artifacts / ('jourfin-' + a.rid + '.tar.gz'), 'w:gz') as tar:
            tar.add(out, arcname='jourfin')
        if shutil.which('dpkg-deb'):
            arch = DEB_ARCH[a.rid]
            deb = artifacts / ('deb-' + arch)
            if deb.exists():
                shutil.rmtree(deb)
            opt = deb / 'opt/jourfin'
            opt.mkdir(parents=True)
            shutil.copytree(out, opt, dirs_exist_ok=True)
            (deb / 'DEBIAN').mkdir()
            (deb / 'DEBIAN/control').write_text(
                'Package: jourfin\nVersion: ' + version + '\nArchitecture: ' + arch + '\nMaintainer: Jourfin contributors\n'
                'Depends: libx11-6, libice6, libsm6, libfontconfig1, libglib2.0-0\nRecommends: ffmpeg\n'
                'Description: Photo books, slideshows, videos and calendars from TravelRepo trips\n')
            (deb / 'usr/bin').mkdir(parents=True)
            (deb / 'usr/bin/jourfin').symlink_to('/opt/jourfin/jourfin')
            (deb / 'usr/share/applications').mkdir(parents=True)
            (deb / 'usr/share/applications/jourfin.desktop').write_text(
                '[Desktop Entry]\nType=Application\nName=Jourfin\nExec=/opt/jourfin/Jourfin.Desktop %u\nIcon=jourfin\n'
                'Categories=Graphics;Photography;\nTerminal=false\nStartupWMClass=Jourfin\n'
                'MimeType=application/vnd.jourfin.project;x-scheme-handler/jourfin;\n')
            (deb / 'usr/share/mime/packages').mkdir(parents=True)
            (deb / 'usr/share/mime/packages/jourfin.xml').write_text(
                '<?xml version="1.0" encoding="UTF-8"?>\n<mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">\n'
                '  <mime-type type="application/vnd.jourfin.project">\n    <comment>Jourfin project</comment>\n'
                '    <sub-class-of type="application/zip"/>\n    <glob pattern="*.jourfin"/>\n  </mime-type>\n</mime-info>\n')
            icon = deb / 'usr/share/icons/hicolor/scalable/apps'
            icon.mkdir(parents=True)
            shutil.copy2(root / 'assets/branding/mark.svg', icon / 'jourfin.svg')
            subprocess.run(['dpkg-deb', '--root-owner-group', '--build', str(deb), str(artifacts / ('jourfin_' + version + '_' + arch + '.deb'))], check=True)
    exe = '.exe' if windows else ''
    assert (out / ('Jourfin.Desktop' + exe)).exists()
    assert (out / ('jourfin' + exe)).exists()
    assert (notices / 'THIRD_PARTY_NOTICES.md').exists()
    if mac:
        assert (app / 'Contents/Info.plist').exists() and (app / 'Contents/Resources/jourfin.icns').exists()
    print(package)


if __name__ == '__main__':
    main()
