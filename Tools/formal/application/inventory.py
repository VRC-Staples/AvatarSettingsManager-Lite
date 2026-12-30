"""Report the verification boundary for each Git-visible source; never accept drift implicitly."""

from hashlib import sha256
import json
from pathlib import Path
import subprocess

KIT = Path(__file__).resolve().parent
ROOT = KIT.parents[2]
SOURCE = {'.cs', '.py', '.sh', '.ps1', '.cmd', '.js', '.cjs', '.mjs', '.ts', '.css', '.uss', '.html',
          '.yml', '.yaml', '.asmdef', '.csproj', '.json', '.ndjson', '.tla', '.lean', '.cfg', '.config'}
# Each row is an obligation, not a claim that the file implements the model.
# Only the named decision slices run directly under differential.py.
OBLIGATIONS = {
    'actions': 'Lifecycle/Gates: action hierarchy, disclosure, confirmation and budget gates; UI rendering is outside the model',
    'budget': 'Gates: measured count arithmetic and blocking; merged SDK estimates are inputs',
    'resolver': 'Discovery/Gates: exact and ambiguous exclusions; differential corpus uses ASCII parameter keys',
    'generation': 'Discovery/Slots/Presets: distinct selected names, menu capacity, isolated drivers, typed defaults; not Unity serialization',
    'toggle': 'Naming/Discovery: assignment order, occupied keys and projection after candidate discovery; not reflection or SessionState',
    'lifecycle': 'Lifecycle/Delivery: action, installation and commit state; not native Undo or editor callbacks',
    'transaction': 'Delivery and separate direct-delivery-rollback checker: verify before commit, restore or surface failure',
    'assets': 'Ownership/Delivery: graph identity, ownership checks, restoration; file system and AssetDatabase are assumptions',
    'migration': 'Ownership: migration and continuity rules; serialized schema detection remains a Unity obligation',
    'smoke': 'Smoke: sequencing, restart and evidence; actual processes, IO and UI require live tests',
    'recovery': 'Recovery: admission and preservation of unrelated objects during cleanup; native identity is assumed',
    'nunit': 'Gates/Pipeline: positive summaries and report provenance; full XML parser and process behavior are not proved',
    'selection': 'Executable suite validator: static default selection obligations; not NUnit discovery',
    'listing': 'Listing and app.test.cjs: selected download handler; not browser integration, markup or rendering',
    'external': 'Excluded third-party implementation or CI project configuration; dependency versions/inputs only',
    'tests': 'Executable test or fixture, not itself proved; Unity suites require a separate authorized run',
    'infrastructure': 'Build, release, packaging or metadata boundary; no claim about external systems or shell execution',
    'support': 'Diagnostics, icons, view styling or assembly glue; presentation and external contracts not proved',
    'checker': 'Verification infrastructure in the trusted base, not a product theorem',
}


def digest(path):
    return sha256(path.read_bytes().replace(b'\r\n', b'\n')).hexdigest()


def paths():
    output = subprocess.check_output(['git', 'ls-files', '-co', '--exclude-standard', '-z', '--', '.',
                                      ':!Test Project', ':!Tools/formal/application'], cwd=ROOT)
    for name in sorted(set(output.decode().split('\0')) - {''}):
        if Path(name).suffix.lower() in SOURCE or name.startswith('bin/'):
            yield name


def inventory():
    manifest = json.loads((KIT / 'sources.json').read_text(encoding='utf-8'))
    current = set(paths())
    registered = {}
    drift = []
    for group, members in manifest.items():
        for name, signature in members.items():
            if group not in OBLIGATIONS or name in registered:
                raise ValueError(f'Unknown or duplicate obligation: {group} {name}')
            registered[name] = group
            if name not in current or not (ROOT / name).is_file():
                drift.append(f'missing {name}')
            elif signature and digest(ROOT / name) != signature:
                drift.append(f'review {group}: {name}')
            elif not signature and group not in {'tests', 'support', 'external', 'infrastructure'}:
                raise ValueError(f'Missing contract hash: {name}')
    drift.extend('unclassified ' + name for name in sorted(current - registered.keys()))
    if drift:
        raise ValueError('Source drift; review contracts before repinning:\n' + '\n'.join(drift))
    return {key: {'obligation': OBLIGATIONS[key], 'files': len(files), 'pinned': sum(bool(x) for x in files.values())}
            for key, files in manifest.items()}


if __name__ == '__main__':
    # Candidate fingerprints only. Deliberately no automatic review/update mode.
    for path in paths():
        print(digest(ROOT / path), path)
