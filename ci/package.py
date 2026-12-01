"""Validate DH 4 + DH 5 plugin archives, build the source archive, and write SHA256SUMS.txt."""
import hashlib
import json
from pathlib import Path
import zipfile

PLUGIN_NAME = 'Buff Bot'
PRODUCT_INFO_URL = 'https://github.com/Hagaygur/Buff-Bot'
UPDATE_SOURCE_URL = f'{PRODUCT_INFO_URL}/releases/latest/download/plugin.metadata'
SOURCE_DIRS = ('src', 'src-dh5', 'tests', 'ci', '.github', '.vscode', 'docs')
SOURCE_FILES = (
    'README.md', 'INSTALL.txt', 'GITHUB.md', 'AGENTS.md', 'LICENSE.txt',
    'build.ps1', '.gitignore', 'BuffBot.sln', 'global.json',
    '.vsconfig', '.editorconfig', '.gitattributes',
)
EXCLUDED_DIRS = {'bin', 'obj', '__pycache__', '.sdk-cache', 'dist'}
EXCLUDED_SUFFIXES = {'.pyc', '.user', '.key', '.pfx'}
FORBIDDEN_NAMES = {'src.zip'}


def iter_source_files(repo_root=Path('.')):
    for directory in SOURCE_DIRS:
        base = repo_root / directory
        if not base.exists():
            continue
        for path in sorted(base.rglob('*')):
            rel = path.relative_to(repo_root)
            if (path.is_file()
                    and not set(rel.parts) & EXCLUDED_DIRS
                    and path.suffix.lower() not in EXCLUDED_SUFFIXES
                    and not path.name.lower().startswith('signing.')
                    and path.name not in FORBIDDEN_NAMES):
                yield rel, path
    for name in SOURCE_FILES:
        path = repo_root / name
        if path.is_file():
            yield Path(name), path


def validate_dh4_archive(plugin_path, version):
    expected = ['plugins/BuffBot/VoK.BuffBot.' + ext for ext in ('dll', 'deps.json', 'metadata')]
    with zipfile.ZipFile(plugin_path) as archive:
        if archive.namelist() != expected:
            raise AssertionError('DH 4 installer must contain exactly three runtime files, DLL first')
        if archive.testzip() is not None:
            raise AssertionError('DH 4 installer archive failed CRC check')
        metadata = json.loads(archive.read(expected[2]).decode('utf-8-sig'))
        if metadata['Version'] != version + '.0':
            raise AssertionError('DH 4 installer metadata version mismatch')


def validate_dh5_archive(plugin_path, version):
    required = {'VoK.BuffBot.dll', 'VoK.BuffBot.deps.json', 'plugin.metadata'}
    signed_set = required | {
        f'{PLUGIN_NAME}.entitlement',
        f'{PLUGIN_NAME}.entitlement.sig',
        f'{PLUGIN_NAME}.manifest',
        f'{PLUGIN_NAME}.manifest.sig',
        f'{PLUGIN_NAME}.pem',
    }
    with zipfile.ZipFile(plugin_path) as archive:
        if archive.testzip() is not None:
            raise AssertionError('DH 5 installer archive failed CRC check')
        names = archive.namelist()
        if not names or not required.issubset(names):
            raise AssertionError(f'DH 5 installer missing required root files: {names}')
        for name in names:
            if (name.startswith(('plugins/', './', '/'))
                    or '\\' in name or '..' in name
                    or name.lower().endswith(('.pdb', '.key', '.pfx'))
                    or Path(name).name.lower() == 'vok.sdk.dll'):
                raise AssertionError(f'Forbidden or non-canonical DH 5 archive entry: {name}')
        if f'{PLUGIN_NAME}.manifest' in names:
            if set(names) != signed_set:
                raise AssertionError(f'Signed DH 5 installer must have exact 8 root entries, got {sorted(names)}')
        elif set(names) != required:
            raise AssertionError(f'3-file DH 5 installer must have exact 3 root entries, got {sorted(names)}')
        metadata = json.loads(archive.read('plugin.metadata').decode('utf-8-sig'))
        if metadata['PluginName'] != PLUGIN_NAME:
            raise AssertionError('DH 5 plugin.metadata PluginName mismatch')
        if metadata['CurrentVersion'] != version + '.0':
            raise AssertionError('DH 5 plugin.metadata CurrentVersion mismatch')
        if metadata.get('UpdateSource') != UPDATE_SOURCE_URL:
            raise AssertionError('DH 5 plugin.metadata UpdateSource mismatch')


def write_update_metadata(dh5_plugin, version, output_path=Path('dist/plugin.metadata')):
    dh5_plugin = Path(dh5_plugin)
    output_path = Path(output_path)
    checksum = hashlib.sha512(dh5_plugin.read_bytes()).hexdigest().upper()
    payload = {
        'PluginName': PLUGIN_NAME,
        'ProductInfoUrl': PRODUCT_INFO_URL,
        'UpdateSource': UPDATE_SOURCE_URL,
        'CurrentVersion': f'{version}.0',
        'Sequence': 0,
        'MinimumVersion': None,
        'AllowedVersions': [
            {
                'Version': f'{version}.0',
                'Url': f'{PRODUCT_INFO_URL}/releases/download/v{version}/BuffBot-{version}-dh5-plugin.zip',
                'Checksum': checksum,
            }
        ],
    }
    output_path.parent.mkdir(parents=True, exist_ok=True)
    output_path.write_text(json.dumps(payload, indent=2) + '\n', encoding='utf-8')
    return output_path


def main():
    version = json.loads(Path('dist/version.json').read_text(encoding='utf-8'))['version']
    dh4_plugin = Path(f'dist/BuffBot-{version}-dh4-plugin.zip')
    dh5_plugin = Path(f'dist/BuffBot-{version}-dh5-plugin.zip')
    validate_dh4_archive(dh4_plugin, version)
    validate_dh5_archive(dh5_plugin, version)
    update_metadata = write_update_metadata(dh5_plugin, version)

    # Explicit source allowlist: never ship downloaded SDKs, build output, private keys, or git internals.
    source = Path(f'dist/BuffBot-{version}-source.zip')
    with zipfile.ZipFile(source, 'w', zipfile.ZIP_DEFLATED) as archive:
        for rel, path in iter_source_files(Path('.')):
            archive.write(path, rel.as_posix())

    files = [
        dh4_plugin,
        dh5_plugin,
        update_metadata,
        source,
        Path('dist/contracts.json'),
        Path('dist/version.json'),
    ]
    Path('dist/SHA256SUMS.txt').write_text(
        ''.join(f'{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}\n' for p in files),
        encoding='utf-8',
    )
    print('PASS DH 4 and DH 5 installers verified; plugin.metadata, source archive, and SHA256SUMS.txt created')


if __name__ == '__main__':
    main()
