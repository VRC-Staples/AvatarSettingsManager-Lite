#!/usr/bin/env python3
"""Build the per-project stable VPM feed. The shared beta feed is independent."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import re
from urllib.request import Request, urlopen
import zipfile


PACKAGE = 'com.staples.asm-lite'
REPO = 'VRC-Staples/AvatarSettingsManager-Lite'
FEED = 'https://VRC-Staples.github.io/AvatarSettingsManager-Lite/index.json'
RELEASES = f'https://api.github.com/repos/{REPO}/releases'
STABLE = re.compile(r'[0-9]+\.[0-9]+\.[0-9]+')


def download(url):
    request = Request(url, headers={'User-Agent': 'ASM-Lite-stable-listing', 'Cache-Control': 'no-cache'})
    with urlopen(request, timeout=45) as response:
        return response.read()


def releases():
    page = 1
    while True:
        batch = json.loads(download(f'{RELEASES}?per_page=100&page={page}'))
        yield from batch
        if len(batch) < 100:
            return
        page += 1


def entry(release, version):
    filename = f'{PACKAGE}-{version}.zip'
    url = f'https://github.com/{REPO}/releases/download/{version}/{filename}'
    matches = [a for a in release['assets'] if a['name'] == filename]
    if len(matches) != 1 or matches[0]['browser_download_url'] != url:
        raise ValueError(f'Expected one versioned ZIP for {version}')
    data = download(url)
    digest = hashlib.sha256(data).hexdigest()
    if matches[0]['digest'] != 'sha256:' + digest:
        raise ValueError(f'GitHub asset checksum mismatch for {version}')
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        if archive.namelist().count('package.json') != 1:
            raise ValueError(f'Expected a single root manifest for {version}')
        manifest = json.loads(archive.read('package.json'))
    if manifest['name'] != PACKAGE or manifest['version'] != version:
        raise ValueError(f'Package identity mismatch for {version}')
    return dict(manifest, url=url, zipSHA256=digest)


def build(site, expected=None):
    # Do not take version-to-URL bindings from the template generator: it also sees nightly ZIPs.
    feed = json.loads(download(FEED))
    if (feed['id'] != PACKAGE + '.listing' or feed['url'].lower() != FEED.lower()
            or set(feed['packages']) != {PACKAGE}):
        raise ValueError('Unexpected published listing identity')
    previous = feed['packages'][PACKAGE]['versions']
    versions = {}
    for release in releases():
        version = release['tag_name']
        if release['draft'] or release['prerelease'] or not STABLE.fullmatch(version):
            continue
        if version in versions:
            raise ValueError(f'Duplicate stable version {version}')
        item = entry(release, version)
        if version in previous:
            prior = previous[version]
            if item.get('vpmDependencies') != prior.get('vpmDependencies'):
                raise ValueError(f'Dependencies changed for published version {version}')
            if (prior['url'] == item['url'] and prior['zipSHA256'] != item['zipSHA256']
                    and version != expected):
                raise ValueError(f'Unexpected change to released bytes for {version}')
        versions[version] = item
    if not versions or previous.keys() - versions.keys():
        raise ValueError('Refusing to drop published versions')
    ordered = sorted(versions, key=lambda v: tuple(map(int, v.split('.'))), reverse=True)
    latest = ordered[0]
    if expected and latest != expected:
        raise ValueError('Latest stable version does not match the release job')
    html = (site / 'index.html').read_text(encoding='utf-8')
    js = (site / 'app.js').read_text(encoding='utf-8')
    urls = re.findall(r'data-package-url="([^"]+)"', html)
    if len(urls) != 1 or re.findall(r'^\s*version:\s*"([^"]+)"', js, re.MULTILINE) != [latest]:
        raise ValueError('Rendered website does not identify the latest stable release')
    stable_url = versions[latest]['url']
    if urls[0] != stable_url:
        if urls[0] != f'https://github.com/{REPO}/releases/download/nightly/{PACKAGE}-nightly.zip':
            raise ValueError('Unexpected website download target')
        html = html.replace(f'data-package-url="{urls[0]}"', f'data-package-url="{stable_url}"')
        (site / 'index.html').write_text(html, encoding='utf-8')
    feed['packages'][PACKAGE]['versions'] = {v: versions[v] for v in ordered}
    (site / 'index.json').write_text(json.dumps(feed, indent=2) + '\n', encoding='utf-8')
    print(f'Validated {len(ordered)} stable releases; latest {latest}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('site', type=Path)
    parser.add_argument('--expected')
    args = parser.parse_args()
    build(args.site, args.expected)
