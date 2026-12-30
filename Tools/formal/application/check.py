"""Run from the repository with Python 3.11+: python -B Tools/formal/application/check.py.

Requires Lean 4.37.1, Java 17, the pinned .venv/formal/tla2tools.jar, Node,
and the rollback kit's .NET SDK. No Unity launch, network, or baseline writes.
"""

from concurrent.futures import ThreadPoolExecutor, as_completed
from datetime import datetime, timezone
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

import differential
from inventory import KIT, ROOT, digest, inventory

JAR = ROOT / '.venv/formal/tla2tools.jar'
TLC_SHA = '660e7b331afbf57249801377f8352d12d953c838bf94e1dedd6b4c42bc6766c8'
LEAN = '4.37.1'
FAULT = {
    'Delivery': 'BackupsPreservedUntilCommit', 'Lifecycle': 'DetachRequiresVerifiedDelivery',
    'Recovery': 'AbsentTreeDeletionRequiresOwnership', 'Smoke': 'CompletedRunArtifactsRetained',
    'Pipeline': 'Fresh', 'Listing': 'OneTransfer', 'Presets': 'Isolated',
}
EXTRA_CONTROLS = {
    'Pipeline': {'SkipLogIsolation': 'FreshLog', 'AllowPartial': 'Complete'},
    'Listing': {'WrongRow': 'OneTransfer', 'MissingHandler': 'OneTransfer'},
    'Lifecycle': {'SkipBudget': 'ExecutionBudget', 'LoseDelivery': 'RecoveryPreservesPriorDelivery'},
    'Delivery': {'SkipVendorizedRestore': 'NoUnrestoredVendorizedMenu',
                 'SkipWorkingRestore': 'NoUnrestoredWorkingMenu', 'SkipReferenceCheck': 'CommittedLinksResolve'},
    'Recovery': {'DeleteUnownedCoveredTree': 'AllTreeDeletionRequiresOwnership',
                 'SkipSharedDirectoryComparison': 'SharedDirectoryPresent'},
    'Smoke': {'FaultExposeFailedResult': 'VisibleReferencesResolve',
              'FaultAcknowledgeRefusal': 'RefusalNotAcknowledged', 'FaultDispatchAfterShutdown': 'ShutdownIsTerminal'},
}
# Review obligations independently of the input fingerprints and search size.
OBLIGATIONS = {
    'Delivery': ('TypeOK BackupsPreservedUntilCommit CommitRequiresVerifiedDelivery '
                 'ReportedRollbackRestoresCapturedBoundary RecoveryFailsClosed FailureKeepsPrefab '
                 'NoUnrestoredVendorizedMenu NoUnrestoredWorkingMenu CommittedLinksResolve', 'EventuallyTerminates'),
    'Lifecycle': ('TypeOK HierarchySeparatesAttachment AdmissionRespectsUI ExecutionBudget FailureOutcomes '
                  'DetachRequiresVerifiedDelivery CommitsReachExpectedMode PendingCanAdvance RecoveryPreservesPriorDelivery', 'PendingResolves'),
    'Recovery': ('AbsentTreeDeletionRequiresOwnership SharedAndForeignParentPreserved PreflightAndTreeRefusal '
                 'ColdChecksDoNotEdit ClearanceRequiresMatch AdmissionRequiresReceipt NoEmptyResetBypass '
                 'AllTreeDeletionRequiresOwnership SharedDirectoryPresent', 'UsefulProgress'),
    'Smoke': ('TypeOK PollOrder DurableCommandsNotPending ReviewHasResult CompletedRunArtifactsRetained '
              'VisibleReferencesResolve RefusalNotAcknowledged ShutdownIsTerminal', ''),
    'Pipeline': ('Fresh FreshLog Passing Complete', 'Finished'),
    'Listing': ('OneTransfer HiddenUnarmed', 'EventuallyArmed'),
    'Presets': ('Isolated Unselected Loaded Cleared', 'Resolved'),
}
MUTATIONS = {
    'Naming': ('Nat := if rank = 0 then 2 else rank + 2', 'Nat := if rank = 0 then 2 else rank + 1', 'publishedPreferred'),
    'Gates': ('extra > limit', 'extra ≥ limit', 'room'),
    'Discovery': ('else p :: fresh (p.1 :: seen) ps', 'else p :: fresh seen ps', 'fresh_nodup'),
    'Slots': ('| .reset => typedDefault (kind p) (defaults p)', '| .reset => x.live p', 'reset_defaults'),
    'Ownership': ('expected == some active && vendorized', 'expected.isSome && vendorized',
                  'removeFolderRefusesOtherOwner'),
}
EXTRA_MUTATIONS = {
    'Gates': [('skipped + inconclusive = total', 'skipped + inconclusive ≤ total', 'accounted')],
    'Discovery': [
        ('names.filter fun name => !blank name',
         '(names.filter fun name => !blank name).map (fun name => name.trimAscii.toString)', 'mem_persistExclusions'),
        ('names.filter fun name => !blank name',
         '(names.filter fun name => !blank name).map (fun name => name.replace "//" "/")',
         'resolved_exclusion_filters_only_exact_key'),
    ],
    'Slots': [
        ('cell != .old && cell != .assigned && compatible', 'compatible',
         'guarded_overlapping_save_load', 'guarded_overlapping_reset_load'),
        ('cell != .old && cell != .assigned && compatible', 'cell != .old && cell != .assigned',
         'incompatible_legacy_is_inert'),
    ],
    'Ownership': [
        ('attached && references && layout', '(attached || references) && layout', 'legacyUpgradeRequiresEvidence'),
        ('original :: restoreLinks saved changed', 'true :: restoreLinks saved changed', 'rollbackRestoresMixedLinks'),
        ('inbound.contains folder || savedOwner', 'savedOwner', 'outsideReferencePreserved'),
        ('inbound.contains folder || savedOwner', 'inbound.contains folder', 'savedOwnerPreserved'),
    ],
}


def run(args, cwd, *, env=None, expected=0, log=None):
    result = subprocess.run(args, cwd=cwd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, encoding='utf-8', errors='replace', env=env, timeout=90)
    if log is not None:
        log.write_text(result.stdout, encoding='utf-8')
    if result.returncode != expected:
        raise ValueError(f'{args[0]} returned {result.returncode} in {cwd.name}:\n{result.stdout[-2500:]}')
    return result.stdout


def replace_once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f'Expected exactly one mutation site: {old}')
    return text.replace(old, new)


def lean_binary():
    # Do not run an Elan proxy: if the requested toolchain is missing it can
    # download one. CI prepends a verified unpacked distribution to PATH.
    exe = 'lean.exe' if os.name == 'nt' else 'lean'
    home = Path(os.environ.get('ELAN_HOME', Path.home() / '.elan'))
    candidate = shutil.which('lean')
    if candidate and Path(candidate).parent != home / 'bin':
        binary = Path(candidate).resolve()
    else:
        binary = home / 'toolchains' / ('leanprover--lean4---v' + LEAN) / 'bin' / exe
    if not binary.is_file() or not (binary.parent.parent / 'lib/lean/Init.olean').is_file():
        raise ValueError(f'Lean {LEAN} must already be installed and on PATH, not an installer shim')
    return str(binary)


def obligations(name, cfg):
    actual = {'invariants': [], 'properties': []}
    sections = {'INVARIANT': 'invariants', 'INVARIANTS': 'invariants', 'PROPERTY': 'properties', 'PROPERTIES': 'properties'}
    section = None
    for line in cfg.splitlines():
        tokens = line.split()
        if not tokens:
            continue
        if tokens[0] in sections:
            section = sections[tokens.pop(0)]
        elif tokens[0] in ('SPECIFICATION', 'CONSTANT', 'CHECK_DEADLOCK'):
            if tokens[0] == 'CHECK_DEADLOCK' and tokens[1:] != ['TRUE']:
                raise ValueError(f'{name}: deadlock check disabled')
            section = None
            continue
        if not section:
            raise ValueError(f'{name}: unregistered configuration: {line}')
        actual[section].extend(tokens)
    if [sorted(names) for names in actual.values()] != [sorted(s.split()) for s in OBLIGATIONS[name]]:
        raise ValueError(f'{name}: unexpected TLC obligations: {actual}')
    return actual


def model(name, temp, evidence):
    spec = KIT / 'tla' / (name + '.tla')
    cfg = spec.with_suffix('.cfg').read_text(encoding='utf-8')
    bug = FAULT[name]
    checked = obligations(name, cfg)
    variants = [('clean', cfg, None), ('fault', replace_once(cfg, 'CONSTANT Fault = FALSE',
                                                           'CONSTANT Fault = TRUE'), bug)]
    for flag, invariant in EXTRA_CONTROLS.get(name, {}).items():
        variants.append((flag, replace_once(cfg, f'CONSTANT {flag} = FALSE', f'CONSTANT {flag} = TRUE'), invariant))
    record = {'controls': {}, 'checked': checked, 'baseline': 'bounded model'}
    for variant, config, violation in variants:
        work = temp / (name + '-' + variant)
        work.mkdir()
        shutil.copyfile(spec, work / spec.name)
        (work / (name + '.cfg')).write_text(config, encoding='utf-8')
        output = run(['java', '-XX:+UseParallelGC', '-Xmx768m', '-cp', str(JAR), 'tlc2.TLC', '-workers', '1',
                      '-fp', '0', '-cleanup', '-config', name + '.cfg', spec.name], work,
                     expected=12 if violation else 0, log=evidence / (work.name + '.log'))
        if violation:
            states = re.findall(r'^State (\d+):', output, re.M)
            if f'Invariant {violation} is violated' not in output or len(states) < 2:
                raise ValueError(f'{work.name}: missing counterexample to {violation}: {output[-1000:]}')
            witness = {'violated': violation, 'traceLength': len(states), 'log': work.name + '.log'}
            record['controls'][variant] = witness
        else:
            match = re.search(r'([\d,]+) states generated, ([\d,]+) distinct states found, 0 states left on queue', output)
            if not match or 'Model checking completed. No error has been found.' not in output:
                raise ValueError(f'Incomplete TLC search: {output[-1400:]}')
            generated, distinct = [int(n.replace(',', '')) for n in match.groups()]
            if distinct < 2:
                raise ValueError('No state transition reached')
            record.update(generated=generated, distinct=distinct)
    return record


def proof(name, temp, evidence):
    work = temp / name
    work.mkdir()
    path = KIT / 'lean' / (name + '.lean')
    text = path.read_text(encoding='utf-8')
    statements = list(re.finditer(r'^theorem (\w+)', text, re.M))
    if not statements or re.search(r'^\s*(?:axiom|opaque|unsafe|sorry|admit)\b|\bnative_decide\b', text, re.M):
        raise ValueError('Unreviewed Lean declaration or missing theorems in ' + name)
    args = [lean_binary(), '-DwarningAsError=true']
    local = work / path.name
    local.write_text(text, encoding='utf-8')
    output = run(args + (['--run'] if name in {'Gates', 'Discovery'} else []) + [path.name], work,
                 log=evidence / (name + '.log'))
    used = {}
    for m in statements:
        theorem = name + '.' + m[1]
        dependency = re.search(rf"'{re.escape(theorem)}' (?:does not depend on any axioms|depends on axioms:\s*\[([^\]]+)\])", output)
        if not dependency:
            raise ValueError(f'Missing axiom report: {theorem}')
        axioms = sorted((dependency[1] or '').replace(',', ' ').split())
        if set(axioms) - {'propext', 'Classical.choice', 'Quot.sound'}:
            raise ValueError(f'{theorem} uses unexpected axioms: {axioms}')
        used[theorem] = axioms
    rejected = []
    for old, new, *targets in (MUTATIONS[name], *EXTRA_MUTATIONS.get(name, ())):
        local.write_text(replace_once(text, old, new), encoding='utf-8')
        logfile = name + '-' + targets[0] + '-fault.log'
        log = run(args + [path.name], work, expected=1, log=evidence / logfile)
        failures = re.findall(r'\.lean:(\d+):\d+: error[^\n]*: (.*)', log)
        for target in targets:
            start = next(m.start() for m in statements if m[1] == target)
            next_decl = re.search(r'\n(?:theorem |def |end |#print )', text[start:])
            first = text.count('\n', 0, start) + 1
            last = first + text[start:start + next_decl.start()].count('\n')
            if not any(first <= int(line) <= last and msg.startswith(('unsolved goals', 'omega could not prove the goal'))
                       for line, msg in failures):
                raise ValueError(f'No proof failure for {target}: {log[:1200]}')
        rejected.append({'from': old, 'to': new, 'theorems': targets, 'log': logfile})
    return {'theorems': used, 'rejectedChanges': rejected}


def inputs():
    files = {p.relative_to(KIT).as_posix(): digest(p) for p in sorted(KIT.rglob('*'))
             if p.is_file() and p.name != 'contracts.json' and p.suffix in {'.lean', '.tla', '.cfg', '.py', '.csproj', '.cs', '.json'}}
    for path in ('UnityManaged/UnityEngine.CoreModule.dll', 'Packages/com.vrchat.avatars/Runtime/VRCSDK/Plugins/VRCSDK3A.dll'):
        dll = differential.PROJECT / path
        files[dll.relative_to(ROOT).as_posix()] = sha256(dll.read_bytes()).hexdigest()
    if {p.stem for p in (KIT / 'lean').glob('*.lean')} != MUTATIONS.keys():
        raise ValueError('Every Lean module requires a checked proof and mutant')
    for ext in ('tla', 'cfg'):
        if {p.stem for p in (KIT / 'tla').glob('*.' + ext)} != FAULT.keys():
            raise ValueError('Every TLC module requires a configuration and fault control')
    return files


def check(evidence, report):
    report['inventory'] = inventory()
    report['inputs'] = inputs()
    contracts = json.loads((KIT / 'contracts.json').read_text(encoding='utf-8'))
    if contracts['inputs'] != report['inputs']:
        raise ValueError('Formal inputs changed; review statements, obligations and controls before updating contracts.json')
    if sha256(JAR.read_bytes()).hexdigest() != TLC_SHA:
        raise ValueError('Unexpected TLC jar; use GitHub tlaplus/tlaplus release asset 949717512')
    report['tools'] = {'jar': TLC_SHA, 'lean': run([lean_binary(), '--version'], ROOT).strip(),
                       'java': run(['java', '-version'], ROOT).splitlines()[0]}
    if f'version {LEAN},' not in report['tools']['lean'] or 'version "17.' not in report['tools']['java']:
        raise ValueError(f'Expected Lean {LEAN} and Java 17, got {report["tools"]}')
    report['checks'] = {}
    errors = []
    with TemporaryDirectory(dir=evidence.parent) as tmp, ThreadPoolExecutor(max_workers=3) as pool:
        jobs = {pool.submit(fn, name, Path(tmp), evidence): name
                for fn, names in [(model, FAULT), (proof, MUTATIONS)] for name in names}
        for future in as_completed(jobs):
            name = jobs[future]
            try:
                record = future.result()
                report['checks'][name] = record
                if name in FAULT:
                    if record['distinct'] != contracts['distinct'][name]:
                        raise ValueError('Unexpected reachable state count')
                    print(name, record['distinct'], 'distinct states;', len(record['controls']), 'synthetic controls rejected')
                else:
                    print(name, len(record['theorems']), 'theorems;', len(record['rejectedChanges']), 'mutants rejected')
            except (ValueError, OSError, subprocess.SubprocessError) as exc:
                errors.append(f'{name}: {exc}')
        if errors:
            raise ValueError('\n'.join(errors))
        report['comparisons'] = differential.compare(evidence, Path(tmp), run)
        print('Decision comparisons:', report['comparisons'])
        report['pipeline'] = differential.pipeline(Path(tmp), run)
        print('Unity report controls:', ', '.join(report['pipeline']))
    report['selection'] = run([sys.executable, '-B', 'Tools/ci/test-suites/validate-suites.py'], ROOT).strip()
    report['listing'] = run(['node', 'Website/app.test.cjs'], ROOT).strip()
    if inputs() != report['inputs'] or inventory() != report['inventory']:
        raise ValueError('Source or verification inputs changed during this run')


def main():
    stamp = datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S.%fZ')
    evidence = ROOT / '.planning/formal-application/runs' / stamp
    evidence.mkdir(parents=True)
    report = {'started': stamp, 'status': 'incomplete'}
    try:
        check(evidence, report)
        report['status'] = 'checks passed'
        print(report['status'])
        return 0
    except (ValueError, OSError, subprocess.SubprocessError) as exc:
        report['error'] = str(exc)
        print(exc, file=sys.stderr)
        return 1
    finally:
        receipt = evidence / 'result.json'
        receipt.write_text(json.dumps(report, indent=2, sort_keys=True) + '\n', encoding='utf-8')
        print('Receipt:', receipt)


if __name__ == '__main__':
    sys.exit(main())
