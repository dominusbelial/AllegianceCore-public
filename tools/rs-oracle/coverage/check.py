#!/usr/bin/env python3
"""Strict RS-H69B declaration/config/command/parser/direction accountability.

--write refreshes observations only after every current identity has an
explicit assignment in the versioned manifest. It never gives new functions
the ownership of their containing file. No production/shared file is pinned.
"""
from __future__ import annotations

import argparse
import ast
from collections import Counter
import csv
import fcntl
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from owners import GROUPS, RUST, proposal

ROOT = Path(__file__).resolve().parents[3]
HERE = Path(__file__).resolve().parent
WORK = ROOT / '.scratch/rs-h69b/coverage'
MANIFEST = HERE / 'manifest.v1.json.gz'
DLL = HERE / 'bin/Debug/net10.0/coverage-scan.dll'
CONFIG_DLL = ROOT / 'tools/rs-oracle/config-dump/bin/Debug/net10.0/config-dump.dll'
PARSERS = {
    'tools/ws-load-report.py': 'report',
    'tools/p819-side-bias-proof/audit.py': 'audit;position_audit',
    'tools/p819-side-bias-proof/transits.py': 'analyze',
    'tools/p819-side-bias-proof/matchups.py': 'tally',
    'tools/p819-side-bias-proof/summarize.py': 'summarize',
    'tools/p907-scheduling-proof/run-cost.py': 'existing ingestion block',
    'tools/p907-scheduling-proof/LocalHostProof.cs': 'Run metrics.log crash-log filter',
    'tools/p928-allocation-proof/summarize.py': 'showcase',
    'scripts/allegiance-index.py': 'read_servers',
    'tools/play-report.py': 'aggregate',
    'scripts/p604b-repro.sh': 'tickprof grep and CSV awk',
    'scripts/p605-ab.sh': 'TW= through printf parser block',
    'scripts/p619c-ab.sh': 'embedded Python parser',
}


def encode(value):
    return (json.dumps(value, sort_keys=True, separators=(',', ':'), ensure_ascii=False) + '\n').encode()


def dotnet(*args):
    # Only actual .NET invocations lease the tier lock, never a check.py.
    with open('/tmp/allegiance-test-tiers.lock', 'a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        result = subprocess.run(['dotnet', *map(str, args)], cwd=ROOT, capture_output=True)
    if result.returncode:
        raise RuntimeError(result.stdout.decode(errors='replace')[-2000:] + result.stderr.decode(errors='replace')[-2000:])
    return result.stdout


def read_csv(name):
    with (ROOT / 'docs/plans/rust-server/ledger' / name).open(newline='') as source:
        return list(csv.DictReader(source))


def declarations(scan):
    return {row['id']: row for row in scan['declarations']}


def validate_declarations(scan, manifest):
    actual = declarations(scan)
    expected = manifest['declarations']
    missing = sorted(actual.keys() - expected.keys())
    removed = sorted(expected.keys() - actual.keys())
    if missing:
        raise ValueError('UNOWNED_DECLARATION ' + missing[0] + f' ({len(missing)} total)')
    if removed:
        raise ValueError('STALE_DECLARATION ' + removed[0] + f' ({len(removed)} total)')
    if len(actual) != len(scan['declarations']):
        raise ValueError('duplicate declaration identities')
    for identity, owner in expected.items():
        if owner not in manifest['owners']:
            raise ValueError('unknown owner: ' + identity)
    if scan['files'] != manifest['files']:
        raise ValueError('tracked C# file inventory differs (including declaration-free files)')


def wire_rows():
    rust = {row['id']: row for row in read_csv('wire-coverage.csv')}
    rows = {}
    for item in read_csv('wire.csv'):
        wire_id = item['id']
        if wire_id not in rust:
            raise ValueError('wire id lacks Rust coverage: ' + wire_id)
        coverage = rust[wire_id]
        for direction in item['declared_direction']:
            if direction not in 'CS':
                raise ValueError('unexplained wire direction ' + direction)
            identity = wire_id + ':' + ('C2S' if direction == 'C' else 'S2C')
            rows[identity] = dict(message=item['message'], status=item['status'],
                session=item['owning_rs_h'], module=coverage['rust_declaration'],
                disposition='excluded' if item['status'] in ('inactive', 'codec-only') else 'owned',
                reason=(item['note'] or 'Historical inactive/no dedicated producer; codec retained.')
                    if item['status'] in ('inactive', 'codec-only') else 'Declared direction; codec ownership is separate from runtime dispatch proof.')
    return rows


def parser_rows():
    rows = {}
    for path, entry in PARSERS.items():
        source = ROOT / path
        if not source.is_file():
            raise ValueError('missing unchanged parser ' + path)
        names = []
        if path.endswith('.py'):
            tree = ast.parse(source.read_text())
            # Include helpers and launcher functions conservatively. A new
            # parser function cannot hide in an already listed consumer file.
            names = sorted({node.name for node in ast.walk(tree) if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef))})
            for name in entry.split(';'):
                if ' ' not in name and name not in names:
                    raise ValueError(f'missing parser entry point {path}:{name}')
        elif path.endswith('.sh'):
            tree = source.read_text()
            if path.endswith('p619c-ab.sh'):
                names = sorted({node.name for node in ast.walk(ast.parse(tree.split("<<'PY'", 1)[1].split('\nPY', 1)[0]))
                    if isinstance(node, ast.FunctionDef)})
            else:
                names = [line.split('=', 1)[0] for line in tree.splitlines()
                    if line.startswith(('TW=', 'tick_mean=', 'tick_p95=', 'tick_max=', 'simthr='))]
        else:
            names = ['Run/metrics.log-filter']
            if '"metrics.log"' not in source.read_text():
                raise ValueError('missing LocalHostProof parser')
        rows[path] = dict(entry=entry, declarations=names, owner='metrics')
    # H66 adds consumers by naming paths in its unchanged parser driver.
    driver = ast.parse((ROOT / 'tools/rs-metrics-oracle/parsers.py').read_text())
    named = {node.value for node in ast.walk(driver) if isinstance(node, ast.Constant) and isinstance(node.value, str)
        and node.value.startswith(('tools/', 'scripts/')) and node.value.endswith(('.py', '.sh', '.cs'))}
    if named - rows.keys():
        raise ValueError('H66 consumer lacks owner: ' + ', '.join(sorted(named - rows.keys())))
    return rows


def config_rows(schema):
    manifest = json.loads((ROOT / 'tools/rs-oracle/config/manifest.v1.json').read_text())
    properties = {row['id']: row for row in manifest['settings'] if row['kind'] == 'property'}
    result, findings = {}, []
    for type_name, members in sorted(schema['types'].items()):
        for name, facts in sorted(members.items()):
            identity = type_name + '.' + name[0].upper() + name[1:]
            row = properties.get(identity)
            if row is None:
                findings.append(dict(id=identity, owner='RS-H17', reason='C# setting missing from Rust support/refusal manifest; may be silently ignored.'))
            result[identity] = dict(facts, owner='config', status=row['status'] if row else 'MISSING',
                consumer=row['consumer'] if row else 'RS-H17', path=row['path'] if row else None)
    for identity in properties.keys() - result.keys():
        findings.append(dict(id=identity, owner='RS-H17', reason='Rust manifest property absent from current C# reflection schema.'))
    contracts = {}
    for row in read_csv('config.csv'):
        identity = row['kind'] + ':' + row['owner_class'] + '.' + row['name']
        if identity in contracts:
            raise ValueError('duplicate config ledger identity ' + identity)
        contracts[identity] = dict(owner='config', cli=row['cli_labels'], env=row['env_names'])
    bindings = json.loads((ROOT / 'tools/rs-oracle/config/bindings.json').read_text())
    # Inventory every environment name and every target path independently.
    return result, contracts, bindings, sorted(findings, key=lambda r: r['id'])


def consumers():
    result = {}
    for row in read_csv('consumers.csv'):
        name = row['consumer']
        embedded = row['owning_rs_h'] == 'unassigned' and row['retained_or_ported'] == 'retained C#'
        if row['owning_rs_h'] == 'unassigned' and not embedded:
            raise ValueError('UNOWNED_CONSUMER ' + name)
        result[name] = dict(session='RS-H69B' if embedded else row['owning_rs_h'],
            disposition='excluded' if embedded else 'owned',
            reason=GROUPS['embedded-host']['reason'] if embedded else row['notes'],
            sources=row['sources'], contract=row['contract_surface'])
    return result


def snapshot(scan, schema, assignments, owners):
    settings, contracts, bindings, findings = config_rows(schema)
    operator_manifest = json.loads((ROOT / 'tools/rs-oracle/config/manifest.v1.json').read_text())['settings']
    declared_env = {row['id'].split('.', 1)[1] for row in operator_manifest if row['kind'] == 'environment'}
    declared_cli = {row['id'].split('.')[-1] for row in operator_manifest if row['kind'] == 'override-label'}
    actual_cli = {row['name'] for row in scan['declarations'] if row['kind'] == 'cli-label'}
    if actual_cli != declared_cli:
        raise ValueError('CLI label absent from source/manifest: ' + ', '.join(sorted(actual_cli ^ declared_cli)))
    omitted_env = {}
    for row in scan['declarations']:
        if row['kind'] == 'config-input' and row['name'] not in declared_env:
            owner = owners[assignments[row['id']]]
            omitted_env[row['name']] = dict(owner=assignments[row['id']], disposition=owner['disposition'], reason=owner['reason'])
            if owner['disposition'] != 'excluded':
                findings.append(dict(id=row['name'], owner='RS-H17', reason='Source environment input is absent from support/refusal manifest.'))
    return dict(version=1, scope='All tracked Server and Core named declarations; Core is a conservative superset of reachable rules.',
        files=scan['files'], owners=owners, declarations=assignments,
        settings=settings, configContracts=contracts, environmentBindings=bindings, findings=findings, omittedEnvironment=omitted_env,
        console={name: 'admin' for name in scan['commands']}, wire=wire_rows(), consumers=consumers(), parsers=parser_rows())


def initial_assignments(scan):
    """Explicit review/bootstrap helper; never invoked by strict or --write."""
    owners = dict(GROUPS)
    codec_owners = {}
    directions = wire_rows()
    for row in read_csv('wire.csv'):
        wire_id = int(row['id'])
        module = directions[str(wire_id) + ':' + ('C2S' if 'C' in row['declared_direction'] else 'S2C')]['module']
        key = 'wire-' + row['owning_rs_h']
        # A session's multiple codec sheets share the owning wire module.
        owners.setdefault(key, dict(session=row['owning_rs_h'], module=module,
            disposition='owned', reason='Codec layout/direction owner from the wire crosswalk; runtime rule and activation are separate.'))
        for cite in row['codec_sources'].split(';'):
            path = cite.strip().split(':')[0]
            if path:
                codec_owners[path] = key
    owners['wire-support'] = dict(session='RS-H08', module=RUST + 'wire.rs', disposition='owned', reason='Shared packet framing, CRC, bounded wire readers/writers and envelope support.')
    assignments = {}
    for entry in scan['declarations']:
        key = proposal(entry)
        if key == 'wire':
            key = 'metrics' if Path(entry['path']).stem == 'CaptureStream' else codec_owners.get(entry['path'], 'wire-support')
        assignments[entry['id']] = key
    return assignments, owners


def controls(manifest):
    with tempfile.TemporaryDirectory(prefix='coverage-control-', dir=WORK) as temp:
        overlay = Path(temp) / 'overlay.cs'
        path = 'src/Allegiance.Server/Server.QuickPlay.cs'
        overlay.write_text((ROOT / path).read_text() + '\n#if COVERAGE_UNOWNED_CONTROL\npublic sealed partial class Server { public static int CoverageUnownedControlAddedResponsibility() => 69; }\n#endif\n')
        scan = json.loads(dotnet(DLL, ROOT, '--overlay', path, overlay))
        try:
            validate_declarations(scan, manifest)
        except ValueError as error:
            if 'UNOWNED_DECLARATION' not in str(error) or 'CoverageUnownedControl' not in str(error):
                raise
            print('NEGATIVE_CONTROL unowned-csharp-function caught field=declarations AddedResponsibility (real Roslyn overlay; inactive conditional branch)')
        else:
            raise ValueError('unowned C# function control survived')
        path = 'src/Allegiance.Server/ServerConfig.cs'
        text = (ROOT / path).read_text()
        anchor = 'public bool QuickPlayBalance { get; set; }'
        if text.count(anchor) != 1:
            raise ValueError('setting control anchor drift')
        overlay.write_text(text.replace(anchor, 'public bool CoverageUnownedSetting { get; set; }\n    ' + anchor))
        scan = json.loads(dotnet(DLL, ROOT, '--overlay', path, overlay))
        try:
            validate_declarations(scan, manifest)
        except ValueError as error:
            if 'UNOWNED_DECLARATION' not in str(error) or 'CoverageUnownedSetting' not in str(error):
                raise
            print('NEGATIVE_CONTROL unowned-csharp-setting caught field=declarations CoverageUnownedSetting (real Roslyn overlay)')
        else:
            raise ValueError('unowned C# setting control survived')


def owned_files():
    return {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
        for path in sorted(HERE.rglob('*')) if path.is_file() and path.suffix in ('.py', '.cs', '.csproj', '.md')
        and not any(part in ('bin', 'obj', '__pycache__') for part in path.relative_to(HERE).parts)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--no-build', action='store_true')
    args = parser.parse_args()
    WORK.mkdir(parents=True, exist_ok=True)
    if not args.no_build:
        for project in (HERE / 'coverage-scan.csproj', ROOT / 'tools/rs-oracle/config-dump/config-dump.csproj'):
            dotnet('build', project, '-p:NuGetAudit=false', '-v:q')
    scan = json.loads(dotnet(DLL, ROOT))
    schema = json.loads(dotnet(CONFIG_DLL, '--schema'))
    manifest = json.loads(gzip.decompress(MANIFEST.read_bytes()))
    validate_declarations(scan, manifest)
    current = snapshot(scan, schema, manifest['declarations'], manifest['owners'])
    for key, owner in current['owners'].items():
        if not owner.get('reason', '').strip() or not owner.get('session', '').startswith('RS-H'):
            raise ValueError('unexplained owner/exclusion ' + key)
        if owner['disposition'] == 'owned' and not (ROOT / owner['module']).is_file():
            raise ValueError('missing Rust owner module ' + key + ': ' + owner['module'])
    # Settings, parsers, console verbs, wire directions and consumer contracts
    # also need an explicit reviewed identity before --write can refresh facts.
    for category in ('settings', 'configContracts', 'environmentBindings', 'console', 'wire', 'consumers', 'parsers'):
        if set(current[category]) != set(manifest[category]):
            raise ValueError('UNOWNED_OR_STALE_' + category + ' ' + str(sorted(set(current[category]) ^ set(manifest[category]))))
    if args.write:
        MANIFEST.write_bytes(gzip.compress(encode(current), mtime=0))
        (HERE / 'owned.json').write_bytes(encode(owned_files()))
    else:
        if current != manifest:
            for key in current:
                if current[key] != manifest[key]:
                    raise ValueError('coverage manifest drift: ' + key)
        if json.loads((HERE / 'owned.json').read_text()) != owned_files():
            raise ValueError('owned coverage source receipt differs; review and --write')
    controls(manifest)
    counts = Counter(manifest['owners'][owner]['disposition'] for owner in manifest['declarations'].values())
    kinds = Counter(row['kind'] for row in scan['declarations'])
    summary = dict(files=len(scan['files']), declarations=len(scan['declarations']), kinds=dict(kinds),
        disposition=dict(counts), unowned=0, unexplainedExclusions=0, settings=len(current['settings']),
        configContracts=len(current['configContracts']), environmentBindings=len(current['environmentBindings']),
        console=len(current['console']), wireDirections=len(current['wire']), consumers=len(current['consumers']),
        parserFiles=len(current['parsers']), settingsFindings=current['findings'])
    summary['parserEntryPoints'] = sum(len(entry['entry'].split(';')) for entry in current['parsers'].values())
    (WORK / 'summary.json').write_bytes(encode(summary))
    print('COVERAGE_AUDIT_PASS ' + json.dumps(summary, sort_keys=True))


if __name__ == '__main__':
    try:
        main()
    except (ValueError, AssertionError, RuntimeError) as error:
        print('COVERAGE_AUDIT_FAIL ' + str(error), file=sys.stderr)
        sys.exit(1)
