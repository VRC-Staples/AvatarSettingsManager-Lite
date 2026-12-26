import hashlib
import importlib.util
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile


SCRIPT = Path(__file__).resolve().parents[1] / 'build-stable-listing.py'
SPEC = importlib.util.spec_from_file_location('stable_listing', SCRIPT)
listing = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(listing)


class StableListingTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.site = Path(directory.name)
        self.package = 'com.staples.asm-lite'
        self.root = 'https://github.com/VRC-Staples/AvatarSettingsManager-Lite/releases/download/'
        self.nightly = self.root + 'nightly/com.staples.asm-lite-nightly.zip'
        self.url = self.root + '1.0.9/com.staples.asm-lite-1.0.9.zip'
        self.manifest = {'name': self.package, 'version': '1.0.9', 'vpmDependencies': {'dep': '>=1'}}
        self.previous = dict(self.manifest, url=self.nightly, zipSHA256='stale')
        self.feed = {'id': self.package + '.listing', 'url': listing.FEED,
                     'packages': {self.package: {'versions': {'1.0.9': self.previous}}}}
        self.releases = [{'tag_name': 'nightly', 'prerelease': True, 'draft': False},
                         {'tag_name': '1.0.9', 'prerelease': False, 'draft': False, 'assets': []}]
        (self.site / 'index.html').write_text(f'<a data-package-url="{self.nightly}">')
        (self.site / 'app.js').write_text('version: "1.0.9",')
        self.index = self.site / 'index.json'
        self.index.write_bytes(b'not yet published')

    def generate(self, *, corrupt=False):
        stream = io.BytesIO()
        with zipfile.ZipFile(stream, 'w') as archive:
            archive.writestr('package.json', json.dumps(self.manifest))
        data = stream.getvalue()
        digest = hashlib.sha256(data).hexdigest()
        if len(self.releases) > 1:
            self.releases[1]['assets'] = [{'name': self.url.split('/')[-1], 'browser_download_url': self.url,
                                           'digest': 'sha256:' + digest}]
        responses = {listing.FEED: json.dumps(self.feed), listing.RELEASES + '?per_page=100&page=1': json.dumps(self.releases),
                     self.url: data + b'changed' if corrupt else data}
        with patch.object(listing, 'download', side_effect=responses.__getitem__):
            listing.build(self.site)
        return digest

    def test_replaces_moving_url_and_stale_hash_even_when_nightly_appears_first(self):
        digest = self.generate()
        versions = json.loads(self.index.read_bytes())['packages'][self.package]['versions']
        self.assertEqual(versions, {'1.0.9': dict(self.manifest, url=self.url, zipSHA256=digest)})
        self.assertEqual((self.site / 'index.html').read_text(), f'<a data-package-url="{self.url}">')

    def test_mismatched_manifest_rejected_before_publication(self):
        for field, value in [('version', '1.1.0'), ('name', 'different'), ('vpmDependencies', {})]:
            with self.subTest(field=field), patch.dict(self.manifest, {field: value}), self.assertRaises(ValueError):
                self.generate()
            self.assertEqual(self.index.read_bytes(), b'not yet published')

    def test_changed_download_is_not_rehashed_into_listing(self):
        with self.assertRaisesRegex(ValueError, 'checksum'):
            self.generate(corrupt=True)
        self.assertEqual(self.index.read_bytes(), b'not yet published')

    def test_deleted_release_cannot_silently_drop_installed_version(self):
        self.releases.pop()
        with self.assertRaisesRegex(ValueError, 'drop'):
            self.generate()
        self.assertEqual(self.index.read_bytes(), b'not yet published')
