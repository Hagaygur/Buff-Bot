import copy
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile

from package import (
    UPDATE_SOURCE_URL,
    compute_feed_sequence,
    iter_source_files,
    sign_update_metadata,
    validate_dh5_archive,
    write_update_metadata,
)
from sign_dh5 import _find_openssl, _run_quiet, _tool_env, package_dh5
from version import bump, classify, code_changed, commit_level


class VersionTests(unittest.TestCase):
    def setUp(self):
        self.old = {'schema': 1, 'compatibility': {'settings.schema': 'v1'},
                    'features': {'queue.priority': 'Essential>Optional>PreFight'}}
        self.new = copy.deepcopy(self.old)

    def test_unchanged_patch(self):
        self.assertEqual(classify(self.old, self.new)[0], 'patch')

    def test_breaking_contract_major(self):
        self.new['compatibility']['settings.schema'] = 'v2'
        self.assertEqual(classify(self.old, self.new)[0], 'major')

    def test_removed_feature_major(self):
        del self.new['features']['queue.priority']
        self.assertEqual(classify(self.old, self.new)[0], 'major')

    def test_added_feature_minor(self):
        self.new['features']['sound'] = True
        self.assertEqual(classify(self.old, self.new)[0], 'minor')

    def test_changed_feature_minor(self):
        self.new['features']['queue.priority'] = 'Custom'
        self.assertEqual(classify(self.old, self.new)[0], 'minor')

    def test_added_compatible_field_minor(self):
        self.new['compatibility']['hud.style'] = 'CompactPill'
        self.assertEqual(classify(self.old, self.new)[0], 'minor')

    def test_major_wins(self):
        self.new['features']['new'] = 1
        self.new['compatibility']['settings.schema'] = 'v2'
        self.assertEqual(classify(self.old, self.new)[0], 'major')

    def test_schema_change_rejected(self):
        self.new['schema'] = 2
        with self.assertRaises(ValueError):
            classify(self.old, self.new)

    def test_versions(self):
        self.assertEqual(bump('v1.2.3', 'major'), '2.0.0')
        self.assertEqual(bump('v1.2.3', 'minor'), '1.3.0')
        self.assertEqual(bump('v1.2.3', 'patch'), '1.2.4')

    def test_commit_declarations(self):
        for msg in ['feat!: remove field', 'fix(config)!: migration', 'fix: x\n\nBREAKING CHANGE: y']:
            self.assertEqual(commit_level(msg), 'major')
        self.assertEqual(commit_level('feat(hud): add mode'), 'minor')
        self.assertEqual(commit_level('fix: color'), 'patch')


class GitWorkflowTests(unittest.TestCase):
    def test_release_sequence_and_rerun(self):
        script = Path(__file__).with_name('version.py').resolve()
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)

            def git(*args):
                return subprocess.check_output(['git', *args], cwd=root, text=True, timeout=30).strip()

            git('init', '-q')
            git('config', 'user.name', 'Version test')
            git('config', 'user.email', 'test@example.invalid')
            (root / 'dist').mkdir()
            current = {'schema': 1, 'compatibility': {'schema.field': 'Int32'}, 'features': {'queue': 'yes'}}

            def calculate(base='', tag_floor=''):
                (root / 'dist/contracts.json').write_text(json.dumps(current), encoding='utf-8')
                output = root / 'github-output'
                output.write_text('', encoding='utf-8')
                env = dict(os.environ, GITHUB_OUTPUT=str(output))
                args = [sys.executable, str(script)]
                if base:
                    args += ['--base', base]
                if tag_floor:
                    args += ['--tag-floor', tag_floor]
                subprocess.run(args, cwd=root, env=env, check=True, capture_output=True, timeout=30)
                result = json.loads((root / 'dist/version.json').read_text(encoding='utf-8'))
                self.assertIn(f'publish={str(result["publish"]).lower()}', output.read_text(encoding='utf-8').splitlines())
                return result['version']

            def commit(message, code=True):
                if code:
                    (root / 'src').mkdir(exist_ok=True)
                    with (root / 'src/Plugin.cs').open('a', encoding='utf-8') as source:
                        source.write('// ' + message + '\n')
                    git('add', 'src/Plugin.cs')
                git('commit', '--allow-empty', '-qm', message)

            def baseline(tag):
                git('tag', tag)
                (root / 'dist/previous-contracts.json').write_text(json.dumps(current), encoding='utf-8')

            commit('initial')
            self.assertEqual(calculate(), '1.0.0')
            baseline('v1.0.0')
            self.assertEqual(calculate('v1.0.0'), '1.0.0')
            self.assertTrue(json.loads((root / 'dist/version.json').read_text(encoding='utf-8'))['publish'])
            (root / 'README.md').write_text('Documentation only', encoding='utf-8')
            git('add', 'README.md')
            commit('feat!: rewrite documentation', code=False)
            self.assertEqual(calculate('v1.0.0'), '1.0.0')
            self.assertFalse(json.loads((root / 'dist/version.json').read_text(encoding='utf-8'))['publish'])
            commit('fix: colors')
            self.assertEqual(calculate('v1.0.0'), '1.0.1')
            self.assertTrue(json.loads((root / 'dist/version.json').read_text(encoding='utf-8'))['publish'])
            baseline('v1.0.1')
            current['features']['new-mode'] = 'enabled'
            commit('new mode')
            self.assertEqual(calculate('v1.0.1'), '1.1.0')
            baseline('v1.1.0')
            current['compatibility']['schema.field'] = 'String'
            commit('schema migration')
            self.assertEqual(calculate('v1.1.0'), '2.0.0')

    def test_tag_floor_bumps_above_orphan_tag(self):
        script = Path(__file__).with_name('version.py').resolve()
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)

            def git(*args):
                return subprocess.check_output(['git', *args], cwd=root, text=True, timeout=30).strip()

            git('init', '-q')
            git('config', 'user.name', 'Orphan tag test')
            git('config', 'user.email', 'test@example.invalid')
            (root / 'dist').mkdir()
            (root / 'src').mkdir()
            (root / 'src/Plugin.cs').write_text('class Plugin {}\n', encoding='utf-8')
            git('add', 'src/Plugin.cs')
            git('commit', '-qm', 'initial')
            git('tag', 'v1.0.0')
            base_contracts = {'schema': 1, 'compatibility': {'schema.field': 'Int32'}, 'features': {'queue': 'yes'}}
            (root / 'dist/previous-contracts.json').write_text(json.dumps(base_contracts), encoding='utf-8')

            # Simulate orphan v1.0.1 tag without release assets
            (root / 'README.md').write_text('docs', encoding='utf-8')
            git('add', 'README.md')
            git('commit', '-qm', 'docs only')
            git('tag', 'v1.0.1')

            (root / 'src/Plugin.cs').write_text('class Plugin { int x; }\n', encoding='utf-8')
            git('add', 'src/Plugin.cs')
            git('commit', '-qm', 'fix: bug')
            (root / 'dist/contracts.json').write_text(json.dumps(base_contracts), encoding='utf-8')
            subprocess.run(
                [sys.executable, str(script), '--base', 'v1.0.0', '--tag-floor', 'v1.0.1'],
                cwd=root, check=True, capture_output=True, timeout=30,
            )
            self.assertEqual(json.loads((root / 'dist/version.json').read_text(encoding='utf-8'))['version'], '1.0.2')

            new_contracts = copy.deepcopy(base_contracts)
            new_contracts['features']['theme'] = 'EberronGold'
            (root / 'dist/contracts.json').write_text(json.dumps(new_contracts), encoding='utf-8')
            subprocess.run(
                [sys.executable, str(script), '--base', 'v1.0.0', '--tag-floor', 'v1.0.1'],
                cwd=root, check=True, capture_output=True, timeout=30,
            )
            self.assertEqual(json.loads((root / 'dist/version.json').read_text(encoding='utf-8'))['version'], '1.1.0')


class CodeReleaseTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.git('init', '-q')
        self.git('config', 'user.name', 'Release policy test')
        self.git('config', 'user.email', 'test@example.invalid')
        self.write('src/Plugin.cs', 'class Plugin {}')
        self.commit('initial')
        self.git('tag', 'v1.0.0')
        git_patch = patch('version.git', side_effect=self.git)
        git_patch.start()
        self.addCleanup(git_patch.stop)
        head_patch = patch('version._head_commit', side_effect=lambda: self.git('rev-parse', 'HEAD'))
        head_patch.start()
        self.addCleanup(head_patch.stop)

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.root, text=True, timeout=30).strip()

    def write(self, path, text):
        destination = self.root / path
        destination.parent.mkdir(parents=True, exist_ok=True)
        destination.write_text(text, encoding='utf-8')

    def commit(self, message):
        self.git('add', '-A')
        self.git('commit', '-qm', message)

    def test_non_plugin_changes_do_not_release(self):
        for path in ('README.md', 'docs/guide.md', 'tests/Test.cs', 'ci/version.py',
                     '.github/workflows/build.yml', 'src/BuffBot.csproj',
                     'src/VoK.BuffBot.metadata', 'src-dh5/BuffBot.Dh5.csproj'):
            self.write(path, 'changed')
        self.commit('feat!: non-plugin changes')
        self.assertFalse(code_changed('v1.0.0'))

    def test_src_dh5_changes_trigger_release(self):
        self.write('src-dh5/Dh5Plugin.cs', 'class Dh5Plugin {}')
        self.commit('feat: add dh5 plugin')
        self.assertTrue(code_changed('v1.0.0'))

    def test_edit_followed_by_docs_still_releases(self):
        self.write('src/Plugin.cs', 'class Plugin { int value; }')
        self.commit('fix: code')
        self.write('README.md', 'later docs')
        self.commit('docs: update')
        self.assertTrue(code_changed('v1.0.0'))

    def test_new_nested_source_releases(self):
        self.write('src/Nested/New.cs', 'class New {}')
        self.commit('feat: new code')
        self.assertTrue(code_changed('v1.0.0'))

    def test_deleted_source_releases(self):
        self.git('rm', 'src/Plugin.cs')
        self.commit('remove code')
        self.assertTrue(code_changed('v1.0.0'))

    def test_renamed_source_releases(self):
        self.git('mv', 'src/Plugin.cs', 'src/Renamed.cs')
        self.commit('rename code')
        self.assertTrue(code_changed('v1.0.0'))

    def test_reverted_source_does_not_release(self):
        self.write('src/Plugin.cs', 'class Plugin { int value; }')
        self.commit('fix: code')
        self.git('revert', '--no-edit', 'HEAD')
        self.assertFalse(code_changed('v1.0.0'))

    def test_first_release_requires_source(self):
        self.assertTrue(code_changed(''))
        self.git('rm', 'src/Plugin.cs')
        self.write('README.md', 'docs only')
        self.commit('remove code')
        self.assertFalse(code_changed(''))

    def test_publisher_skips_build_only_before_using_git_or_github(self):
        self.write('dist/version.json', json.dumps({'publish': False}))
        script = Path(__file__).with_name('release.py').resolve()
        environment = dict(os.environ, PATH='')
        result = subprocess.run([sys.executable, str(script)], cwd=self.root,
                                env=environment, check=True, capture_output=True, text=True, timeout=30)
        self.assertIn('Build only', result.stdout)


class PackagingSecurityAndDocsTests(unittest.TestCase):
    def test_package_allowlist_covers_tracked_repository_files(self):
        repo_root = Path(__file__).resolve().parent.parent
        if not (repo_root / '.git').exists():
            return
        tracked = set(
            subprocess.check_output(['git', 'ls-files'], cwd=repo_root, text=True, timeout=30).splitlines()
        )
        packaged = {rel.as_posix() for rel, _ in iter_source_files(repo_root)}
        missing = sorted(tracked - packaged)
        self.assertEqual(missing, [], f'Tracked files missing from ci/package.py allowlist: {missing}')

    def test_no_private_keys_or_pfx_tracked_or_packaged(self):
        repo_root = Path(__file__).resolve().parent.parent
        if not (repo_root / '.git').exists():
            return
        tracked = subprocess.check_output(['git', 'ls-files'], cwd=repo_root, text=True, timeout=30).splitlines()
        packaged = [rel.as_posix() for rel, _ in iter_source_files(repo_root)]
        for file_list in (tracked, packaged):
            for rel in file_list:
                lower = rel.lower()
                self.assertFalse(lower.endswith(('.key', '.pfx')), f'Forbidden secret file extension: {rel}')
                self.assertFalse(Path(lower).name.startswith('signing.'), f'Forbidden signing file: {rel}')
                self.assertNotIn('.sdk-cache/', lower, f'SDK cache leaked: {rel}')
                self.assertNotEqual(Path(lower).name, 'src.zip', f'src.zip leaked: {rel}')
                full = repo_root / rel
                if full.is_file() and full.suffix.lower() not in {'.png', '.sig', '.zip'}:
                    text = full.read_text(encoding='utf-8', errors='ignore')
                    self.assertNotRegex(text, r'-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----', f'Private key header in {rel}')
        # Also scan all non-git repo files (excluding .sdk-cache) for stray .key/.pfx files.
        for path in repo_root.rglob('*'):
            rel = path.relative_to(repo_root)
            if '.git' in rel.parts or '.sdk-cache' in rel.parts:
                continue
            if path.is_file():
                self.assertFalse(path.suffix.lower() in {'.key', '.pfx'}, f'Stray secret file in repo: {rel}')

    def test_readme_documents_all_settings(self):
        repo_root = Path(__file__).resolve().parent.parent
        settings_src = (repo_root / 'src/Settings.cs').read_text(encoding='utf-8')
        settings_class_src = settings_src.split('public sealed class SettingsStore', 1)[0]
        readme = (repo_root / 'README.md').read_text(encoding='utf-8')
        properties = re.findall(
            r'\bpublic\s+(?!static\b|const\b|void\b|Settings\b)[\w<>?.\[\]]+\s+(\w+)\s*\{\s*get;\s*(?:set;|init;)\s*\}',
            settings_class_src,
        )
        self.assertGreaterEqual(len(properties), 25, f'Expected >= 25 public Settings properties, got {properties}')
        missing = [prop for prop in properties if prop not in readme]
        self.assertEqual(missing, [], f'Settings properties missing from README.md: {missing}')
        for required in (
            'Core (Always On)', 'Secondary (Nice to Have)', 'Pre-Fight (Combat Prep)',
            'CompactPill', 'ChipStrip', 'RadialRing',
            'EberronGold', 'CannithArcane', 'FeywildTwilight',
            'dh4-plugin.zip', 'dh5-plugin.zip', '/bb',
            '2b33003c-5e26-40b2-9097-b14c2e7c66ca',
            '38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB',
        ):
            self.assertIn(required, readme, f'Expected {required} documented in README.md')

    def test_sign_dh5_requires_key_unless_allow_unsigned(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            inp = root / 'in'
            inp.mkdir()
            (inp / 'VoK.BuffBot.dll').write_bytes(b'MZ-dummy')
            (inp / 'VoK.BuffBot.deps.json').write_text('{}', encoding='utf-8')
            out = root / 'out.zip'
            with patch.dict(os.environ, {'DH_AUTHOR_KEY_FILE': '', 'DH_AUTHOR_KEY_B64': '', 'DH5_AUTHOR_KEY_B64': ''}, clear=False):
                with self.assertRaisesRegex(RuntimeError, 'DH 5 signing key is required'):
                    package_dh5(inp, out, '1.0.0', root / 'missing.ent', root / 'missing.sig', allow_unsigned=False)
                package_dh5(inp, out, '1.0.0', root / 'missing.ent', root / 'missing.sig', allow_unsigned=True)
            with zipfile.ZipFile(out) as archive:
                self.assertEqual(
                    sorted(archive.namelist()),
                    ['VoK.BuffBot.deps.json', 'VoK.BuffBot.dll', 'plugin.metadata'],
                )
                meta = json.loads(archive.read('plugin.metadata').decode('utf-8'))
                self.assertEqual(meta['UpdateSource'], UPDATE_SOURCE_URL)
            validate_dh5_archive(out, '1.0.0')
            with self.assertRaisesRegex(AssertionError, 'exact 8 root entries'):
                validate_dh5_archive(out, '1.0.0', require_signed=True)

    def test_write_update_metadata_emits_valid_sha512_feed(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            dh5_zip = root / 'BuffBot-1.0.1-dh5-plugin.zip'
            payload_bytes = b'PK\x03\x04dh5-plugin-update-feed-test'
            dh5_zip.write_bytes(payload_bytes)
            expected_sha512 = hashlib.sha512(payload_bytes).hexdigest().upper()

            out_path = root / 'dist' / 'plugin.metadata'
            written = write_update_metadata(dh5_zip, '1.0.1', output_path=out_path)
            self.assertEqual(written, out_path)

            feed = json.loads(out_path.read_text(encoding='utf-8'))
            self.assertEqual(feed['PluginName'], 'Buff Bot')
            self.assertEqual(feed['ProductInfoUrl'], 'https://github.com/Hagaygur/Buff-Bot')
            self.assertEqual(feed['UpdateSource'], UPDATE_SOURCE_URL)
            self.assertEqual(feed['CurrentVersion'], '1.0.1.0')
            self.assertEqual(feed['Sequence'], 1000001)
            self.assertIsNone(feed['MinimumVersion'])
            self.assertEqual(len(feed['AllowedVersions']), 1)
            entry = feed['AllowedVersions'][0]
            self.assertEqual(entry['Version'], '1.0.1.0')
            self.assertEqual(
                entry['Url'],
                'https://github.com/Hagaygur/Buff-Bot/releases/download/v1.0.1/BuffBot-1.0.1-dh5-plugin.zip',
            )
            self.assertEqual(len(entry['Checksum']), 128)
            self.assertEqual(entry['Checksum'], expected_sha512)
            self.assertEqual(entry['Checksum'], entry['Checksum'].upper())

    def test_compute_feed_sequence_monotonic(self):
        self.assertEqual(compute_feed_sequence('1.0.0'), 1_000_000)
        self.assertEqual(compute_feed_sequence('1.0.1'), 1_000_001)
        self.assertEqual(compute_feed_sequence('1.1.0'), 1_001_000)
        self.assertEqual(compute_feed_sequence('2.0.0'), 2_000_000)
        ordered = [compute_feed_sequence(v) for v in ('0.9.9', '1.0.0', '1.0.1', '1.0.2', '1.1.0', '1.2.3', '2.0.0')]
        self.assertEqual(ordered, sorted(set(ordered)))
        for bad in ('v1.1.0', '1.1', '1.1.0.0', '1.1000.0', '1.0.1000', 'abc'):
            with self.assertRaises(ValueError):
                compute_feed_sequence(bad)

    def test_sign_update_metadata_rsa_sha256_and_require_signed(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            dh5_zip = root / 'BuffBot-1.1.0-dh5-plugin.zip'
            dh5_zip.write_bytes(b'PK\x03\x04dh5-signed-feed-test')
            meta_path = write_update_metadata(dh5_zip, '1.1.0', output_path=root / 'dist' / 'plugin.metadata')
            self.assertEqual(json.loads(meta_path.read_text(encoding='utf-8'))['Sequence'], 1_001_000)

            with patch.dict(os.environ, {'DH_AUTHOR_KEY_FILE': '', 'DH_AUTHOR_KEY_B64': '', 'DH5_AUTHOR_KEY_B64': ''}, clear=False):
                self.assertIsNone(sign_update_metadata(meta_path, key_file=None, require_signed=False))
                self.assertFalse((root / 'dist' / 'plugin.metadata.sig').exists())
                with self.assertRaisesRegex(RuntimeError, 'DH 5 signing key is required'):
                    sign_update_metadata(meta_path, key_file=None, require_signed=True)

            # Generate an ephemeral RSA-2048 key and verify real RSA-SHA256 signing + tamper rejection.
            openssl = _find_openssl()
            env = _tool_env()
            key_path = root / 'ephemeral.key'
            pub_path = root / 'ephemeral.pem'
            _run_quiet([openssl, 'genpkey', '-algorithm', 'RSA', '-pkeyopt', 'rsa_keygen_bits:2048', '-out', str(key_path)], env)
            pub_pem = _run_quiet([openssl, 'pkey', '-in', str(key_path), '-pubout'], env)
            pub_path.write_bytes(pub_pem)

            sig_path = sign_update_metadata(meta_path, key_file=str(key_path), require_signed=True)
            self.assertEqual(sig_path, root / 'dist' / 'plugin.metadata.sig')
            self.assertTrue(sig_path.is_file())
            self.assertGreater(sig_path.stat().st_size, 0)

            # Independent verification passes on original bytes and fails on tampered bytes.
            _run_quiet(
                [openssl, 'dgst', '-sha256', '-verify', str(pub_path), '-signature', str(sig_path), str(meta_path)],
                env,
            )
            tampered = root / 'dist' / 'plugin.metadata.tampered'
            tampered.write_bytes(meta_path.read_bytes() + b' ')
            verify_tampered = subprocess.run(
                [openssl, 'dgst', '-sha256', '-verify', str(pub_path), '-signature', str(sig_path), str(tampered)],
                env=env, capture_output=True, shell=False, timeout=30,
            )
            self.assertNotEqual(verify_tampered.returncode, 0, 'Tampered metadata must fail RSA-SHA256 verification')


if __name__ == '__main__':
    unittest.main()
