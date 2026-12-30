"""Compare executable Lean decisions to the actual C# and Python decision paths."""

from itertools import product, zip_longest
import os
from pathlib import Path
import runpy
import shutil
import sys
import xml.etree.ElementTree as ET

KIT = Path(__file__).resolve().parent
ROOT = KIT.parents[2]
EDITOR = ROOT / 'Packages/com.staples.asm-lite/Editor'
PROJECT = ROOT / 'Tools/ci/unity-project'


def declaration(file, start, stop):
    source = (EDITOR / file).read_text(encoding='utf-8-sig')
    if source.count(start) != 1:
        raise ValueError(f'Cannot uniquely extract {start} from {file}')
    begin = source.index(start)
    return source[begin:source.index(stop, begin)]


def csharp(work, run):
    work.mkdir()
    for path in (KIT / 'Probe.cs', KIT / 'Probe.csproj',
                 KIT.parent / 'direct-delivery-rollback/global.json',
                 KIT.parent / 'direct-delivery-rollback/NuGet.Config',
                 EDITOR / 'ASMLiteParameterBackupPresetResolver.cs', EDITOR / 'AsmLiteWindowActionModel.cs',
                 PROJECT / 'UnityManaged/UnityEngine.CoreModule.dll',
                 PROJECT / 'Packages/com.vrchat.avatars/Runtime/VRCSDK/Plugins/VRCSDK3A.dll'):
        shutil.copyfile(path, work / path.name)
    # Only restore enclosing scopes. No replacement logic, Unity calls or hand-written SDK constants.
    state = declaration('ASMLiteInstallationState.cs', 'internal enum ASMLiteInstallationState',
                        'internal static class ASMLiteInstallationStateService')
    actions = declaration('ASMLiteWindow.cs', 'internal enum AsmLiteWindowAction',
                          'internal AsmLiteActionHierarchy GetActionHierarchyContract()')
    budget = declaration('ASMLiteBuilder.ParameterBudget.cs', 'internal readonly struct ASMLiteParameterBudget',
                         'internal ASMLiteBuildDiagnosticResult ToDiagnostic()')
    (work / 'Decisions.cs').write_text('using VRC.SDK3.Avatars.ScriptableObjects;\nnamespace ASMLite.Editor;\n'
        + state + 'class ASMLiteWindow {\n' + actions + '}\n' + budget + '}\n', encoding='utf-8')
    local = ROOT / '.venv/dotnet/dotnet.exe'
    dotnet = str(local) if local.is_file() else 'dotnet'
    env = dict(os.environ, DOTNET_CLI_HOME=str(work), DOTNET_NOLOGO='1', DOTNET_CLI_TELEMETRY_OPTOUT='1',
               DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1', DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1')
    run([dotnet, 'build', 'Probe.csproj', '--disable-build-servers', '-v:q'], work, env=env)
    return run([dotnet, 'bin/Debug/net8.0/Probe.dll'], work, env=env).splitlines()


def nunit():
    validate = runpy.run_path(str(ROOT / 'Tools/ci/validators/verify-unity-editmode-results.py'))['validate_passing_nunit_xml']
    for n, p, f, s, i, strict in product(range(4), range(4), range(2), range(2), range(2), (False, True)):
        for sparse in (False, True):
            root = ET.Element('test-run', total=str(n), passed=str(p), failed=str(f))
            if sparse:
                if s:
                    ET.SubElement(root, 'test-case', result='Skipped')
                if i:
                    ET.SubElement(root, 'test-case', result='Inconclusive')
            else:
                root.attrib.update(skipped=str(s), inconclusive=str(i))
            try:
                validate(root, forbid_skipped_tests=strict, forbid_inconclusive_tests=strict)
                ok = True
            except RuntimeError:
                ok = False
            yield 'C ' + f'{n} {p} {f} {s} {i} {strict} {sparse} {ok}'.lower()


def pipeline(work, run):
    # Exercise the actual verifier across invocations. Only the runner allocates
    # fresh paths; neither a prior XML nor a prior 133 marker is current evidence.
    passed = '<test-run total="1" passed="1"/>'
    marker = "Assertion failed on expression: 'm_ErrorCode == MDB_MAP_FULL || !HasAbortingErrors()'"
    evidence = {}
    for name, code, xml, log, expected, diagnostic in (
        ('fresh', 133, passed, marker, 0, 'unity-teardown-warning'),
        ('staleXml', 0, None, None, 1, 'Missing NUnit XML'),
        ('staleLog', 133, passed, None, 1, 'did not match'),
        ('partial', 0, '<test-run total="2" passed="1" failed="0" skipped="0"/>', None, 1,
         'inconsistent outcome counts'),
    ):
        stage = work / name
        stage.mkdir()
        if xml:
            (stage / 'results.xml').write_text(xml, encoding='utf-8')
        if log:
            (stage / 'unity.log').write_text(log, encoding='utf-8')
        output = run([sys.executable, '-B', str(ROOT / 'Tools/ci/validators/verify-unity-editmode-results.py'),
                      '--unity-exit-code', str(code), '--run-dir', name, '--publish-results', 'published.xml',
                      '--publish-log', 'published.log', '--forbid-skipped-tests', '--forbid-inconclusive-tests'],
                     work, expected=expected)
        if diagnostic not in output:
            raise ValueError(f'{name}: unexpected Unity verifier outcome: {output}')
        evidence[name] = output.strip()
    return evidence


def compare(evidence, work, run):
    outputs = [(evidence / (name + '.log')).read_text(encoding='utf-8').splitlines() for name in ('Gates', 'Discovery')]
    expected = [line for rows, prefixes in ((outputs[0], ('B ', 'A ')), (outputs[1], ('E ',)), (outputs[0], ('C ',)))
                for line in rows if line.startswith(prefixes)]
    observed = csharp(work / 'probe', run) + list(nunit())
    (evidence / 'implementation.log').write_text('\n'.join(observed) + '\n', encoding='utf-8')
    for a, b in zip_longest(expected, observed):
        if a != b:
            raise ValueError(f'Differential counterexample: Lean {a!r}, implementation {b!r}')
    counts = {key: sum(s.startswith(key + ' ') for s in observed) for key in 'ABCE'}
    if counts != {'A': 84, 'B': 60, 'C': 512, 'E': 48} or len(set(observed)) != len(observed):
        raise ValueError(f'Incomplete or duplicate decision corpus: {counts}')
    return counts
