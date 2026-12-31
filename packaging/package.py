#!/usr/bin/env python3
"""Build self-contained player bundles and installers (Python 3.11+)."""
import argparse
import datetime
import os
import hashlib
import json
import lzma
import plistlib
import re
import stat
from pathlib import Path, PurePosixPath
import shutil
import subprocess
import sys
import tarfile
import tempfile
import urllib.request
import zipfile

REPO = Path(__file__).resolve().parents[1]
PROJECT = REPO / 'src/Allegiance.ClientCore.MonoGame/Allegiance.ClientCore.MonoGame.csproj'
LIMIT = 2 * 1024**3

# Prefixes excluded from the updater manifest (must match UpdateFeed.ExcludedPrefixes
# and UpdateFeed.StateDir in src/Allegiance.Update/UpdateManifestBuilder.cs).
_EXCLUDED_MANIFEST_PREFIXES = ('autoupdate/', 'packs/', 'hd/')


def app_dir(bundle, destination):
    """Wrap the exact portable payload; keep its inventory byte-for-byte."""
    payload = destination / 'usr/lib/AllegianceCore'
    # Hard links, not copies: the AppDir sits next to the bundle on the same disk,
    # and a second 1.5 GB copy ran the GitHub runner out of space (run 39713861483).
    shutil.copytree(bundle, payload, copy_function=os.link)
    shutil.copyfile(REPO / 'packaging/AppRun', destination / 'AppRun')
    (destination / 'AppRun').chmod(0o755)
    shutil.copyfile(REPO / 'packaging/allegiance-appimage.desktop', destination / 'allegiance.desktop')
    shutil.copyfile(REPO / 'packaging/allegiance.svg', destination / 'allegiance.svg')
    (destination / '.DirIcon').symlink_to('allegiance.svg')


def installer(bundle, artifact, args):
    if args.rid == 'linux-x64':
        appdir = bundle.parent / 'AllegianceCore.AppDir'
        app_dir(bundle, appdir)
        # Pin both build tool and runtime outside this script. Never fetch a
        # runtime implicitly during packaging or require FUSE on build hosts.
        env = dict(os.environ, ARCH='x86_64', APPIMAGE_EXTRACT_AND_RUN='1', VERSION=args.version)
        run(args.appimagetool, '--runtime-file', args.appimage_runtime.resolve(),
            appdir, artifact, env=env)
        artifact.chmod(0o755)
    elif args.rid == 'win-x64':
        license_page = bundle.parent / 'installer-license.txt'
        license_page.write_text('\n\n'.join(
            f'===== {name} =====\n\n{(bundle / name).read_text(encoding="utf-8")}'
            for name in ('LICENSE', 'NOTICE', 'CREDITS.md', 'README-PLAYERS.txt')), encoding='utf-8-sig')
        run(args.iscc, f'/DBundleDir={bundle}', f'/DLicensePage={license_page}',
            f'/DAppVersion={args.version}', f'/DOutputDir={artifact.parent}',
            f'/DOutputName={artifact.stem}', REPO / 'packaging/windows.iss')


def record_artifact(pending, output, args, unpacked, manifest_count, pins):
    if pending.stat().st_size >= LIMIT:
        raise ValueError('Artifact exceeds GitHub 2 GiB limit; split before publishing')
    artifact = output / pending.name
    pending.replace(artifact)
    (output / (artifact.name + '.sha256')).write_text(f'{checksum(artifact)}  {artifact.name}\n')
    (output / (artifact.name + '.json')).write_text(json.dumps({
        'rid': args.rid, 'version': args.version, 'archiveBytes': artifact.stat().st_size,
        'unpackedBytes': unpacked, 'artworkFiles': manifest_count, 'sources': pins}, indent=2) + '\n')
    print(f'Created {artifact}: {artifact.stat().st_size:,} bytes; unpacked {unpacked:,} bytes')


def emit_artifacts(bundle, staging, output, args, manifest_count, pins):
    unpacked = sum(p.stat().st_size for p in bundle.rglob('*') if p.is_file())
    if args.format in ('portable', 'all') or args.rid == 'osx-arm64':
        archive = staging / (bundle.name + ('.tar.xz' if args.rid == 'linux-x64' else '.zip'))
        archive_bundle(bundle, archive, args.rid)
        record_artifact(archive, output, args, unpacked, manifest_count, pins)
    if args.format in ('installer', 'all') and args.rid != 'osx-arm64':
        suffix = '.AppImage' if args.rid == 'linux-x64' else '-setup.exe'
        artifact = staging / (bundle.name + suffix)
        installer(bundle, artifact, args)
        record_artifact(artifact, output, args, unpacked, manifest_count, pins)


def validate_args(args):
    if not re.fullmatch(r'\d{1,5}\.\d{1,5}\.\d{1,5}(?:\.\d{1,5})?', args.version) or any(
            int(part) > 65535 for part in args.version.split('.')):
        raise ValueError('--version must have 3 or 4 numeric components, each <= 65535')
    if args.from_portable and (args.rid == 'osx-arm64' or args.format != 'installer'):
        raise ValueError('--from-portable requires --format installer and a Linux or Windows RID')
    if args.rid == 'linux-x64' and args.format in ('installer', 'all'):
        if not args.appimage_runtime or not args.appimage_runtime.is_file():
            raise ValueError('--appimage-runtime must name a downloaded, pinned x86_64 runtime')


def from_portable(args, output):
    """Repackage a trusted local/CI portable artifact on the native installer host."""
    # Reuse extraction/mode handling and verify both outer and payload checksums.
    import smoke
    archive = args.from_portable.resolve()
    expected = archive.with_name(archive.name + '.sha256').read_text().split()[0]
    if checksum(archive) != expected:
        raise ValueError('Portable artifact checksum mismatch')
    with tempfile.TemporaryDirectory(prefix='player-installer-', dir=output) as staging:
        stage = Path(staging)
        bundle = smoke.extract(archive, stage)
        if bundle.name != f'Allegiance-{args.rid}':
            raise ValueError('Portable artifact RID does not match --rid')
        validate_content(bundle)
        for line in (bundle / 'bundle-files.sha256').read_text().splitlines():
            digest, name = line.split('  ', 1)
            validate_inventory_path(name)
            if checksum(bundle / name) != digest:
                raise ValueError(f'Payload checksum mismatch: {name}')
        emit_artifacts(bundle, stage, output, args, len(paths(bundle / 'artwork-manifest.txt')),
                       json.loads((bundle / 'sources.json').read_text()))


def validate_inventory_path(name):
    p = PurePosixPath(name)
    if p.is_absolute() or '..' in p.parts or '\\' in name or ':' in name:
        raise ValueError(f'Unsafe inventory path: {name}')


def drop_foreign_programs(bundle: Path, rid: str) -> None:
    """A Windows bundle built on Linux gets the bot programs twice (NETSDK1152 above): the .exe and the build machine's own."""
    if rid != 'win-x64':
        return
    for name in ('Allegiance.Bot', 'allegiance-mcp'):
        if (bundle / f'{name}.exe').is_file():
            (bundle / name).unlink(missing_ok=True)


def mac_app(bundle):
    """Keep runtime and assets together in Resources for executable-relative lookup."""
    contents = bundle / 'AllegianceCore.app/Contents'
    resources = contents / 'Resources'
    resources.mkdir(parents=True)
    for path in list(bundle.iterdir()):
        if path.name != 'AllegianceCore.app':
            shutil.move(str(path), resources / path.name)
    macos = contents / 'MacOS'
    macos.mkdir()
    launcher = macos / 'Allegiance'
    launcher.write_text('#!/bin/sh\nset -eu\n'
                        'cd -- "$(dirname -- "$0")/../Resources"\n'
                        'exec ./Allegiance "$@"\n')
    launcher.chmod(0o755)
    (resources / 'Allegiance').chmod(0o755)
    shutil.copyfile(REPO / 'packaging/allegiance.icns', resources / 'allegiance.icns')
    with (contents / 'Info.plist').open('wb') as stream:
        plistlib.dump({
            'CFBundleName': 'AllegianceCore',
            'CFBundleDisplayName': 'AllegianceCore',
            'CFBundleIdentifier': 'org.allegiancecore.client',
            'CFBundleExecutable': 'Allegiance',
            'CFBundlePackageType': 'APPL',
            'CFBundleIconFile': 'allegiance.icns',
            'CFBundleShortVersionString': '1.0',
            'CFBundleVersion': '1',
            'LSMinimumSystemVersion': '14.0',
            'NSHighResolutionCapable': True,
            'CFBundleURLTypes': [{'CFBundleURLName': 'org.allegiancecore.join',
                                  'CFBundleURLSchemes': ['allegiance'],
                                  'CFBundleTypeRole': 'Viewer'}],
        }, stream)
    # Instructions are also visible without opening the application package.
    shutil.copyfile(resources / 'README-PLAYERS.txt', bundle / 'README-PLAYERS.txt')


def archive_bundle(bundle, archive, rid):
    if rid in ('win-x64', 'osx-arm64'):
        # Unix modes in external_attr survive Finder/ditto/unzip extraction.
        with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            for path in sorted(bundle.rglob('*')):
                z.write(path, path.relative_to(bundle.parent))
    else:
        # The bot driver has its own copy of .NET. With the artwork at the end both copies lie within
        # xz's window, so the second one costs almost nothing. Unpacking needs 128 MiB of memory.
        window = [{'id': lzma.FILTER_LZMA2, 'preset': 6, 'dict_size': 128 << 20}]
        with lzma.open(archive, 'wb', filters=window) as packed, tarfile.open(fileobj=packed, mode='w|') as tar:
            tar.add(bundle, arcname=bundle.name, recursive=False)
            for path in sorted(bundle.iterdir(), key=lambda p: (p.name in ('artwork', 'planets', 'remodel'), p.name)):
                tar.add(path, arcname=f'{bundle.name}/{path.name}')


def required_content():
    # Fixed SoundManager beds/cues must all load: one missing XNB prevents its
    # remaining initialization. Music's optional real beds are intentionally
    # excluded. Scanning the live manager catches new references after merges.
    sound_manager = REPO / 'src/Allegiance.ClientCore.Game/Audio/SoundManager.cs'
    sounds = set(re.findall(r'"Sounds/([A-Za-z0-9_]+)"', sound_manager.read_text()))
    return ['HUD.xnb', 'HUDLarge.xnb', 'quickchat.mdl', 'sounddef.mdl', 'Menu/menu-background.jpg'] + [
        f'Sounds/{name}.xnb' for name in sorted(sounds)]


def validate_content(bundle):
    for name in required_content():
        if not (bundle / 'Content' / name).is_file():
            raise ValueError(f'Compiled content missing: Content/{name}')


def run(*args, **kwargs):
    subprocess.run([str(a) for a in args], check=True, **kwargs)


def paths(manifest):
    result = []
    for line in manifest.read_text().splitlines():
        name = line.strip()
        if not name or name.startswith('#'):
            continue
        p = PurePosixPath(name)
        if p.is_absolute() or '..' in p.parts or '\\' in name or ':' in name:
            raise ValueError(f'Unsafe manifest path: {name}')
        if name in result:
            raise ValueError(f'Duplicate manifest path: {name}')
        result.append(name)
    if not result:
        raise ValueError('Empty artwork manifest')
    return result


def source(name, override, cache, pins):
    pin = pins[name]
    root = override.resolve() if override else cache / name
    if not override:
        if not (root / '.git').exists():
            root.mkdir(parents=True, exist_ok=True)
            run('git', 'init', root)
            run('git', '-C', root, 'remote', 'add', 'origin', pin['url'])
        run('git', '-C', root, 'fetch', '--depth=1', 'origin', pin['commit'])
        run('git', '-C', root, 'checkout', '--detach', pin['commit'])
    head = subprocess.check_output(['git', '-C', str(root), 'rev-parse', 'HEAD'], text=True).strip()
    if head != pin['commit']:
        raise ValueError(f'{name} checkout must be at {pin["commit"]}, got {head}')
    run('git', '-C', root, 'diff', '--quiet', 'HEAD', '--')
    tracked = subprocess.check_output(['git', '-C', str(root), 'ls-tree', '-r', '--name-only', '-z', 'HEAD']).decode().split('\0')
    return root, set(filter(None, tracked))


# The planets that come with the game: which maps each world has (PlanetPack.Has in the client).
PLANET_MAPS = {'haven': 'color height mask cloud thin', 'tempest': 'color height mask cloud thin flow',
               'ember': 'color height mask cloud', 'rust': 'color height mask cloud thin rough',
               'shatter': 'color height rough ring'}


def planet_files():
    return ['LICENSE'] + [f'{world}/{name}.dds' for world, names in PLANET_MAPS.items() for name in names.split()]


def planets(override, cache, pins):
    """The half-size planets: a folder, or the pinned release archive. None as long as nothing is pinned."""
    root = override
    if root is None:
        pin = pins.get('planets')
        if pin is None:
            print('WARNING: no planets in this bundle: sources.json pins none and --planets-path is not given')
            return None
        cache.mkdir(parents=True, exist_ok=True)
        archive = cache / f'planets-{pin["sha256"]}.zip'
        if not archive.is_file() or checksum(archive) != pin['sha256']:
            partial = archive.with_suffix('.part')
            with urllib.request.urlopen(pin['url'], timeout=120) as reply, partial.open('wb') as stream:
                shutil.copyfileobj(reply, stream)
            if checksum(partial) != pin['sha256']:
                partial.unlink()
                raise ValueError('Planet archive checksum mismatch')
            partial.replace(archive)
        root = cache / 'planets'
        shutil.rmtree(root, ignore_errors=True)
        with zipfile.ZipFile(archive) as z:
            if sorted(z.namelist()) != sorted(planet_files()):
                raise ValueError('Planet archive holds other files than expected')
            z.extractall(root)
    missing = [name for name in planet_files() if not (root / name).is_file()]
    if missing:
        raise ValueError(f'Planet files missing: {", ".join(missing)}')
    return root


def copy(root, name, dest, tracked):
    if name not in tracked or not (root / name).is_file() or (root / name).is_symlink():
        raise ValueError(f'Missing or untracked pinned asset: {name}')
    target = dest / name
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / name, target)


def checksum(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def _octal_mode(path):
    """Unix file mode as a 3-digit octal string, matching UpdateManifestBuilder.ModeToOctal."""
    if os.name == 'nt':
        return '644'
    return f'{stat.S_IMODE(os.stat(path).st_mode):03o}'


def build_installed_manifest(bundle, version):
    """Build the autoupdate/installed.json payload for a freshly packaged bundle.

    The schema matches Allegiance.Update.UpdateManifest so the client resolves
    the packaged version immediately, and the updater can compute deltas and
    obsolete files correctly on the first upgrade.
    """
    files = []
    for path in sorted(bundle.rglob('*')):
        if not path.is_file():
            continue
        rel = path.relative_to(bundle).as_posix()
        if any(rel.startswith(prefix) for prefix in _EXCLUDED_MANIFEST_PREFIXES):
            continue
        files.append({
            'path': rel,
            'size': path.stat().st_size,
            'sha256': checksum(path),
            'unixMode': _octal_mode(path),
        })
    return {
        'version': version,
        'generatedAtUtc': datetime.datetime.now(datetime.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ'),
        'files': files,
    }


def write_installed_manifest(bundle, version):
    """Write <bundle>/autoupdate/installed.json with a full file manifest."""
    manifest = build_installed_manifest(bundle, version)
    state_dir = bundle / 'autoupdate'
    state_dir.mkdir(parents=True, exist_ok=True)
    (state_dir / 'installed.json').write_text(json.dumps(manifest, separators=(',', ':')) + '\n')


def ship_feed_key(bundle):
    """The public half of the release key: with it the game accepts our signed updates and remodel packs, and only ours."""
    key = (REPO / 'packaging/feed-public.pem').read_text()
    if 'BEGIN PUBLIC KEY' not in key or 'PRIVATE' in key:
        raise ValueError('packaging/feed-public.pem must hold a public key and nothing else')
    (bundle / 'autoupdate').mkdir(parents=True, exist_ok=True)
    (bundle / 'autoupdate/feed-public.pem').write_text(key)


def build(args):
    validate_args(args)
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    if args.from_portable:
        from_portable(args, output)
        return
    pins = json.loads((REPO / 'packaging/sources.json').read_text())
    art, art_files = source('artwork', args.artwork_path, output / 'sources', pins)
    planet_root = planets(args.planets_path, output / 'sources', pins)
    run(sys.executable, REPO / 'packaging/generate-manifest.py', '--artwork', art, '--check')
    manifest = paths(REPO / 'packaging/artwork-manifest.txt')
    with tempfile.TemporaryDirectory(prefix='player-bundle-', dir=output) as staging:
        bundle = Path(staging) / f'Allegiance-{args.rid}'
        # The server is a managed embedded library here. Disable the server
        # executable's AOT default throughout this graph, including cross-RID builds.
        publish = ['dotnet', 'publish', str(PROJECT), '-c', 'Release', '-r', args.rid,
                   '--self-contained', 'true', '-o', str(bundle), '-m:1',
                   '-p:AutoRestoreMGCBTool=false', '-p:NuGetAudit=false', '-p:PublishAot=false',
                   # P1114: Allegiance.SinglePlayer references the allegiance-mcp and Allegiance.Bot
                   # executables as libraries, so their apphost/deps/runtimeconfig files arrive twice
                   # (RID and RID-less) and the SDK stops with NETSDK1152. The client never launches
                   # them from here (the bot driver is published separately into bot-driver/ below),
                   # so either copy is fine.
                   '-p:ErrorOnDuplicatePublishOutputFiles=false']
        if args.nuget_source:
            publish += [f'-p:RestoreSources={args.nuget_source}']
        tool = ['dotnet', 'tool', 'restore']
        if args.nuget_source:
            tool += ['--add-source', args.nuget_source, '--ignore-failed-sources']
        run(*tool, cwd=REPO)
        run(*publish, cwd=REPO)
        # P727: the embedded server arrives through the game project reference;
        # publish the headless supervisor and all of its dependencies beside it.
        bots = ['dotnet', 'publish', str(REPO / 'tools/allegiance-mcp/allegiance-mcp.csproj'),
                '-c', 'Release', '-r', args.rid, '--self-contained', 'true',
                '-o', str(bundle / 'bot-driver'), '-m:1', '-p:NuGetAudit=false', '-p:PublishAot=false']
        if args.nuget_source:
            bots += [f'-p:RestoreSources={args.nuget_source}']
        run(*bots, cwd=REPO)
        for name in ('Allegiance.Server.dll', 'Allegiance.SinglePlayer.dll'):
            if not (bundle / name).is_file():
                raise ValueError(f'Skirmish assembly missing: {name}')
        if not (bundle / 'benchmarks/battle.alr').is_file():
            raise ValueError('Bundled benchmark battle missing')
        drop_foreign_programs(bundle, args.rid)
        # Rename only the apphost; its embedded managed entry point stays intact.
        original = bundle / ('Allegiance.ClientCore.MonoGame.exe' if args.rid == 'win-x64' else 'Allegiance.ClientCore.MonoGame')
        original.rename(bundle / ('Allegiance.exe' if args.rid == 'win-x64' else 'Allegiance'))
        for name in manifest:
            copy(art, name, bundle / 'artwork', art_files)
        copy(art, 'LICENSE', bundle / 'artwork', art_files)
        for name in planet_files() if planet_root else ():
            target = bundle / 'planets' / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(planet_root / name, target)
        if args.remodel_path:
            if not (args.remodel_path / 'hd/manifest.json').is_file() or any(p.is_symlink() for p in args.remodel_path.rglob('*')):
                raise ValueError('--remodel-path must be a cooked pack: hd/manifest.json and no links')
            shutil.copytree(args.remodel_path, bundle / 'remodel')
        for name in ('LICENSE', 'NOTICE', 'CREDITS.md'):
            shutil.copyfile(REPO / name, bundle / name)
        for name in ('README-PLAYERS.txt', 'artwork-manifest.txt', 'artwork-roots.txt'):
            shutil.copyfile(REPO / 'packaging' / name, bundle / name)
        shutil.copyfile(REPO / 'packaging/sources.json', bundle / 'sources.json')
        for name in ('catalogue.json', 'ship-art.json'):
            target = bundle / 'assets/ships' / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(REPO / 'assets/ships' / name, target)
        files = {'win-x64': ['play.bat', 'play.ps1'],
                 'linux-x64': ['allegiance.sh', 'install-desktop.sh', 'allegiance.desktop', 'allegiance.svg'],
                 'osx-arm64': []}[args.rid]
        for name in files:
            shutil.copyfile(REPO / 'packaging' / name, bundle / name)
        if args.rid == 'linux-x64':
            (bundle / 'allegiance.sh').chmod(0o755)
            (bundle / 'install-desktop.sh').chmod(0o755)
            (bundle / 'Allegiance').chmod(0o755)
        # Validate that compiled content actually made it through dotnet publish.
        validate_content(bundle)
        inventory = []
        for folder in ('artwork', 'planets', 'remodel', 'Content', 'bot-driver', 'showcase-plans'):
            for p in sorted((bundle / folder).rglob('*')):
                if p.is_file():
                    inventory.append(f'{checksum(p)}  {p.relative_to(bundle).as_posix()}\n')
        (bundle / 'bundle-files.sha256').write_text(''.join(inventory))
        # P969 — every released bundle must report its own version. The client
        # resolves it from autoupdate/installed.json; dev builds keep the 0.0.0
        # fallback that an untouched tree would return anyway. Write this after
        # the packaging-only inventory so the manifest is a complete, consistent
        # picture of the files that ship.
        ship_feed_key(bundle)
        write_installed_manifest(bundle, args.version)
        if args.rid == 'osx-arm64':
            mac_app(bundle)
        emit_artifacts(bundle, Path(staging), output, args, len(manifest), pins)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--rid', choices=['linux-x64', 'win-x64', 'osx-arm64'], required=True)
    parser.add_argument('--output', type=Path, default=REPO / 'dist')
    parser.add_argument('--format', choices=['portable', 'installer', 'all'], default='portable',
                        help='macOS always emits its existing .app ZIP')
    parser.add_argument('--version', default='0.0.0', help='Numeric release version for installer upgrades')
    parser.add_argument('--from-portable', type=Path, help='Trusted bundle + adjacent .sha256; installer only')
    parser.add_argument('--iscc', default='iscc', help='Inno Setup compiler (or a Wine wrapper)')
    parser.add_argument('--appimagetool', default='appimagetool')
    parser.add_argument('--appimage-runtime', type=Path, help='Pinned type2-runtime runtime-x86_64')
    parser.add_argument('--artwork-path', type=Path)
    parser.add_argument('--planets-path', type=Path, help='Folder with the half-size planets and their LICENSE')
    parser.add_argument('--remodel-path', type=Path, help='Complete edition: a cooked remodel pack that goes into the bundle')
    parser.add_argument('--nuget-source', help='Offline NuGet source, e.g. ~/.nuget/packages')
    build(parser.parse_args())
