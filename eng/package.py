#!/usr/bin/env python3
"""Publish the self-contained desktop app and the jourfin command line with the notices. Run with Python 3.

  python3 eng/package.py --rid linux-x64      (linux-x64, linux-arm64, win-x64, win-arm64, osx-arm64, osx-x64)

Kept in step with Jourfold's eng/package.py. The version comes from Directory.Build.props (eng/version.py). The
window (Jourfin.Desktop) and the command line (jourfin) are published into one folder, so `jourfin --open` finds the
window next to it. ARM64 packages can be built on x64 machines. macOS packages are a Jourfin.app bundle in a .tar.gz;
they are signed ad hoc only when built on a Mac (notarisation comes in 0.6). Linux also gets a .deb when dpkg-deb is
available; Windows a .zip, from which eng/windows.iss builds the installer.

ffmpeg: every package bundles the pinned ffmpeg fallback in `ffmpeg/` (docs/OUTPUTS.md §4, ADR-005), from a release of
https://github.com/travelrepo-org/ffmpeg (a fork of BtbN/FFmpeg-Builds that builds and publishes them with sources,
licences and checksums). `python3 eng/package.py --fetch-ffmpeg <rid> <folder>` only fetches it, for CI and tests.
"""
from pathlib import Path
import argparse, plistlib, re, shutil, subprocess, sys, tarfile

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / 'eng'))
import version as versions  # noqa: E402

# The pinned ffmpeg release of travelrepo-org/ffmpeg, and each runtime's archive with its SHA-256.
FFMPEG_RELEASE = 'n9.0.2-61-gd59078794d-jourfin.2'
FFMPEG = {
    'linux-x64': ('ffmpeg-linux64-gpl.tar.xz', 'bbf35dfd5ae09e402e05598c21744a04189b0821148b1d22784eb30bf5170db2'),
    'linux-arm64': ('ffmpeg-linuxarm64-gpl.tar.xz', 'ad35cae4fb0dff691dbb0664898ff5ef73201b98e9128311961dc325e552f69a'),
    'win-x64': ('ffmpeg-win64-gpl.zip', '25cf0c16c17eddf7a0afaf9718eb6268fddf179868464847aadce4ac0ff1c337'),
    'win-arm64': ('ffmpeg-winarm64-gpl.zip', '6ba7ff370975e320ce3c544f393a19212e60dba0b25152d160b566195c9debed'),
    'osx-arm64': ('ffmpeg-macosarm64-lgpl.tar.xz', 'b1a72d04dfa2166b6f59a08b43aa32e5cc42b2431ecb37436054eac387d14366'),
    'osx-x64': ('ffmpeg-macos64-lgpl.tar.xz', '96b9d8d3cdba3bc0acf76c1ed813075589009cc00616d749f817d104ca910a90'),
}
DEB_ARCH = {'linux-x64': 'amd64', 'linux-arm64': 'arm64'}
RIDS = ['linux-x64', 'linux-arm64', 'win-x64', 'win-arm64', 'osx-arm64', 'osx-x64']


def publish(dotnet, project, rid, folder):
    subprocess.run([dotnet, 'publish', str(root / 'src' / project), '-c', 'Release', '-p:NuGetLockFilePath=obj/packages.publish.lock.json',
                    '-r', rid, '--self-contained', 'true', '-o', str(folder)], check=True)


def fetch_ffmpeg(rid, folder):
    """Downloads the pinned ffmpeg for a runtime, checks its SHA-256 and unpacks ffmpeg, ffprobe and the licence into
    folder (bin/ffmpeg, bin/ffprobe, LICENSE.txt). Downloads are cached in artifacts/.ffmpeg."""
    import hashlib, io, urllib.request, zipfile
    if rid not in FFMPEG:
        raise SystemExit(f'No pinned ffmpeg for {rid}.')
    name, digest = FFMPEG[rid]
    cache = root / 'artifacts' / '.ffmpeg'
    cache.mkdir(parents=True, exist_ok=True)
    archive = cache / name
    if not archive.exists() or hashlib.sha256(archive.read_bytes()).hexdigest() != digest:
        url = f'https://github.com/travelrepo-org/ffmpeg/releases/download/{FFMPEG_RELEASE}/{name}'
        with urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'Jourfin build'}), timeout=300) as r:
            archive.write_bytes(r.read())
    data = archive.read_bytes()
    if hashlib.sha256(data).hexdigest() != digest:
        raise SystemExit(f'{name}: SHA-256 does not match the pinned value.')
    folder = Path(folder)
    (folder / 'bin').mkdir(parents=True, exist_ok=True)
    wanted = {'ffmpeg', 'ffmpeg.exe', 'ffprobe', 'ffprobe.exe', 'LICENSE.txt'}
    if name.endswith('.zip'):
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            members = [(m, z.read(m)) for m in z.namelist() if Path(m).name in wanted]
    else:
        with tarfile.open(fileobj=io.BytesIO(data), mode='r:xz') as t:
            members = [(m.name, t.extractfile(m).read()) for m in t.getmembers() if m.isfile() and Path(m.name).name in wanted]
    for member, content in members:
        leaf = Path(member).name
        target = folder / ('LICENSE.txt' if leaf == 'LICENSE.txt' else 'bin/' + leaf)
        target.write_bytes(content)
        if leaf.startswith('ff') and not leaf.endswith('.exe'):
            target.chmod(0o755)
    (folder / 'SOURCE.txt').write_text(f'ffmpeg {FFMPEG_RELEASE}, built and published with its corresponding source at\n'
                                       f'https://github.com/travelrepo-org/ffmpeg/releases/tag/{FFMPEG_RELEASE}\n')
    return folder


def bundle_ffmpeg(rid, folder):
    """Bundles the pinned ffmpeg fallback for the runtime into folder/ffmpeg."""
    fetch_ffmpeg(rid, Path(folder) / 'ffmpeg')


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('--rid', default='linux-x64', choices=RIDS)
    p.add_argument('--dotnet', default='dotnet')
    p.add_argument('--fetch-ffmpeg', nargs=2, metavar=('RID', 'FOLDER'), help='only fetch the pinned ffmpeg for RID into FOLDER')
    a = p.parse_args()
    if a.fetch_ffmpeg:
        print(fetch_ffmpeg(*a.fetch_ffmpeg))
        return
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
