#!/usr/bin/env python3
"""MA-033 - how often and how fast do bots finish a match?

  tools/conquest-baseline.py run --out DIR [--set FILE] [--passes 2] [--only ID,ID] [--early-strikes]
  tools/conquest-baseline.py report PASS_DIR...            rebuild the CSV and tables from saved events
  tools/conquest-baseline.py compare BASE_CSV NEW_CSV      is the difference larger than the spread?

`run` plays every match of the set file without a window, several at a time, each in its own process
(tools/p1007-skirmish-proof --whole-match, the host the Skirmish menu uses). Needs a build and
ALLEGIANCE_ARTWORK_PATH. Standard library only.
"""
import argparse
import csv
import json
import math
import os
from pathlib import Path
import re
import shutil
import statistics
import subprocess
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parent.parent
PROOF = ROOT / 'tools/p1007-skirmish-proof/bin/Debug/net10.0'
DEFAULT_SET = ROOT / 'tools/conquest-baseline-set.json'
SIZES = {'Small': '5v5', 'Medium': '15v15', 'Large': '30v30', 'Epic': '60v60', 'Grand': '200v200'}
# The bots give a strike wave at most 3 x 90 s (tools/allegiance-mcp/ResearchTactics.cs, EndWave "timeout").
STRIKE_SECONDS = 300
COLUMNS = ['pass', 'match', 'map', 'seed', 'size', 'races', 'speed', 'ended', 'rule', 'winner', 'length_s',
           'first_strike_s', 'strikes', 'strikes_failed', 'strikes_open', 'strikes_aborted',
           'first_station_hit_s', 'stations_attacked', 'stations_lost', 'ships_lost', 'ships_lost_side0',
           'ships_lost_side1', 'drones_lost', 'bot_cpu_s', 'bot_cpu_ms_per_pilot_s', 'decision_cpu_s',
           'clock_rate', 'late_reply_s', 'error']
# What the spread and the comparison look at: matches where something happened at all, then averages.
YES_NO = {'conquest': 'Matches ended by conquest', 'any_strike': 'Matches with a strike', 'any_base_lost': 'Matches where a base fell'}
MEASURES = [*YES_NO.items(), ('length_s', 'Match length, s (time limit = the cap)'),
            ('first_strike_s', 'First strike, s (none = the cap)'), ('strikes', 'Strikes launched'),
            ('strikes_failed', 'Strikes that failed'), ('stations_attacked', 'Stations attacked'),
            ('stations_lost', 'Stations lost'), ('ships_lost', 'Ships lost'),
            ('bot_cpu_ms_per_pilot_s', 'Bot processor time, ms per pilot and second')]


def load_set(path):
    data = json.loads(Path(path).read_text())
    ids = [m['id'] for m in data['matches']]
    if len(set(ids)) != len(ids):
        raise ValueError('match ids must be unique')
    for m in data['matches']:
        if m['size'] not in SIZES or len(m['races']) != 2:
            raise ValueError(f"match {m['id']}: unknown size or not two races")
    return data


def strikes(events, length, capped):
    """Launched strikes from the bots' own log, judged by what the server saw happen to the target."""
    commits, aborted = [], 0
    for e in events:
        if e['kind'] != 'bot' or not e['line'].startswith('[strike] '):
            continue
        if ' abort ' in e['line']:
            aborted += 1
        elif ' commit ' in e['line']:
            commits.append((e['t'], int(re.search(r'side=(\d+)', e['line'])[1]),
                            int(re.search(r'target=station#(-?\d+)', e['line'])[1])))
    lost = [e for e in events if e['kind'] == 'station-lost']
    failed = still_open = 0
    for i, (t, side, target) in enumerate(commits):
        until = min([t + STRIKE_SECONDS] + [c[0] for c in commits[i + 1:] if c[1] == side])
        if any(e['station'] == target and e['bySide'] == side and t - 1 <= e['t'] <= until for e in lost):
            continue
        if until > length and capped:
            still_open += 1   # the cap stopped the match first: neither a success nor a failure
        else:
            failed += 1
    return [c[0] for c in commits], failed, still_open, aborted


def summarize(match, speed, events):
    """One CSV row from one match's events."""
    row = dict.fromkeys(COLUMNS, '')
    speed = match.get('speed', speed)
    row.update(match=match['id'], map=match['map'].removesuffix('.igc'), seed=match['seed'], size=SIZES[match['size']],
               races='-'.join(map(str, match['races'])), speed=speed)
    end = next((e for e in events if e['kind'] == 'end'), None)
    if end is None:
        row['ended'] = 'failed'
        row['error'] = next((e['error'] for e in events if e['kind'] == 'failed'), 'no result')
        return row
    length = end['t']
    late = next((round(e['t']) for e in events if e['kind'] == 'late-reply'), '')
    events = [e for e in events if e.get('t', 0) <= length]
    launched, failed, still_open, aborted = strikes(events, length, end['rule'] == 'runner cap')
    hits = [e for e in events if e['kind'] == 'station-hit']
    ships = [e for e in events if e['kind'] == 'ship-lost' and not e['pod']]
    pilots = [e for e in ships if not e['drone']]
    winner = re.search(r'iSideWinner=(\d+|NA)', end['gameOver'] or '')
    bots = sum(next(e for e in events if e['kind'] == 'config')['bots'])
    row.update(ended=end['how'], rule=end['rule'], winner=winner[1] if winner else '',
               length_s=round(length), first_strike_s=round(launched[0]) if launched else '', strikes=len(launched),
               strikes_failed=failed, strikes_open=still_open, strikes_aborted=aborted,
               first_station_hit_s=round(hits[0]['t']) if hits else '',
               stations_attacked=len({e['station'] for e in hits}),
               stations_lost=sum(e['kind'] == 'station-lost' for e in events), ships_lost=len(pilots),
               ships_lost_side0=sum(e['side'] == 0 for e in pilots), ships_lost_side1=sum(e['side'] == 1 for e in pilots),
               drones_lost=len(ships) - len(pilots), bot_cpu_s=round(end['botCpuSeconds'], 1),
               bot_cpu_ms_per_pilot_s=round(1000 * end['botCpuSeconds'] / length / bots, 2),
               decision_cpu_s=round(end['decisionCpuMs'] / 1000, 1), clock_rate=round(length / end['wall'], 3), late_reply_s=late)
    return row


def read_events(path):
    return [json.loads(line) for line in path.read_text().splitlines()] if path.exists() else []


def write_csv(path, rows):
    with open(path, 'w', newline='') as f:
        writer = csv.DictWriter(f, COLUMNS, lineterminator='\n')
        writer.writeheader()
        writer.writerows(rows)


def read_csv(path):
    with open(path, newline='') as f:
        return list(csv.DictReader(f))


def table(rows):
    out = ['| Pass | Match | Ended | Length | First strike | Strikes (failed) | Bases attacked | Bases lost | Ships lost | Bot CPU, s |',
           '|---|---|---|---:|---:|---:|---:|---:|---:|---:|']
    for r in rows:
        out.append(f"| {r['pass']} | {r['match']} | {r['ended']} | {clock(r['length_s'])} | {clock(r['first_strike_s'])} | "
                   f"{r['strikes']} ({r['strikes_failed']}) | {r['stations_attacked']} | {r['stations_lost']} | {r['ships_lost']} | {r['bot_cpu_s']} |")
    return '\n'.join(out)


def clock(seconds):
    return '–' if seconds == '' else f'{int(seconds) // 60}:{int(seconds) % 60:02d}'


def value(row, measure, cap):
    if measure == 'conquest':
        return float(row['ended'] == 'conquest')
    if measure in ('any_strike', 'any_base_lost'):
        return float(float(row['strikes' if measure == 'any_strike' else 'stations_lost']) > 0)
    if measure == 'length_s':
        return float(row['length_s']) if row['ended'] == 'conquest' else float(cap)
    if measure == 'first_strike_s':
        return float(cap) if row[measure] == '' else float(row[measure])
    return float(row[measure])


def t_quantile(p, df):
    """Student t quantile by bisection on the numerically integrated density."""
    c = math.gamma((df + 1) / 2) / (math.sqrt(df * math.pi) * math.gamma(df / 2))

    def upper(x, n=400):
        h = x / n
        f = [c * (1 + (i * h) ** 2 / df) ** (-(df + 1) / 2) for i in range(n + 1)]
        return .5 + h / 3 * (f[0] + f[-1] + 4 * sum(f[1:-1:2]) + 2 * sum(f[2:-1:2]))
    lo, hi = 0.0, 700.0
    for _ in range(60):
        mid = (lo + hi) / 2
        lo, hi = (mid, hi) if upper(mid, max(400, int(mid * 40))) < p else (lo, mid)
    return (lo + hi) / 2


def fisher_p(a, n, b, m):
    """Two-sided Fisher exact test: a of n against b of m."""
    total, k = n + m, a + b
    def prob(x):
        return math.comb(n, x) * math.comb(m, k - x) / math.comb(total, k)
    here = prob(a)
    return sum(prob(x) for x in range(max(0, k - m), min(n, k) + 1) if prob(x) <= here * (1 + 1e-9))


def conquests_needed(base, n, m):
    """Smallest count out of m that a comparison with `base` out of n would call an improvement (p < 0.05)."""
    return next((b for b in range(m + 1) if b * n > base * m and fisher_p(base, n, b, m) < .05), None)


def paired(first, second, measure, cap):
    """Per-match differences for matches both passes finished."""
    done = {r['match']: r for r in first if r['ended'] != 'failed'}
    return [(value(done[r['match']], measure, cap), value(r, measure, cap))
            for r in second if r['ended'] != 'failed' and r['match'] in done]


def spread(first, second, cap):
    """The two passes against each other. `Shows from` = the change of the set's average that one new pass
    against one old pass would find 4 times out of 5 (paired t test, 5 % false alarms), and never less than
    the two passes differ by themselves: machine load moves a whole pass, which a paired test cannot see."""
    out = ['| Measure (average per match) | Pass 1 | Pass 2 | Difference | Typical change of one match | Shows from |',
           '|---|---:|---:|---:|---:|---:|']
    for measure, label in MEASURES:
        pairs = paired(first, second, measure, cap)
        n = len(pairs)
        if measure in YES_NO:
            a, b = (int(sum(p[i] for p in pairs)) for i in (0, 1))
            needed = conquests_needed(a + b, 2 * n, n)
            flips = sum(x != y for x, y in pairs)
            out.append(f"| {label} | {a} of {n} | {b} of {n} | {b - a:+d} | {flips} of {n} differ | "
                       f"{'cannot show' if needed is None else f'{needed} of {n}'} |")
            continue
        a, b = (statistics.mean(p[i] for p in pairs) for i in (0, 1))
        sd = statistics.stdev(y - x for x, y in pairs)
        if sd == 0 and a == b:
            out.append(f'| {label} | {a:.1f} | {b:.1f} | +0.0 | none | never varied |')
            continue
        smallest = max(abs(b - a), (t_quantile(.975, n - 1) + t_quantile(.8, n - 1)) * sd / math.sqrt(n))
        mean = (a + b) / 2
        share = f' ({100 * smallest / mean:.0f} %)' if mean else ''
        out.append(f'| {label} | {a:.1f} | {b:.1f} | {b - a:+.1f} | ±{sd:.1f} | {smallest:.1f}{share} |')
    return '\n'.join(out)


def compare(base, new, cap):
    """A new pass (or several) against the baseline passes, averaged per match."""
    ids = sorted({r['match'] for r in base if r['ended'] != 'failed'} & {r['match'] for r in new if r['ended'] != 'failed'})
    if len(ids) < 2:
        raise ValueError('need at least two matches that both files finished')
    out = ['| Measure (average per match) | Baseline | New | Difference | Larger than the spread? |', '|---|---:|---:|---:|---|']
    for measure, label in MEASURES:
        old_values, new_values = ([[value(r, measure, cap) for r in rows if r['match'] == i and r['ended'] != 'failed'] for i in ids]
                                  for rows in (base, new))
        if measure in YES_NO:
            a, n, b, m = sum(map(sum, old_values)), sum(map(len, old_values)), sum(map(sum, new_values)), sum(map(len, new_values))
            p = fisher_p(int(a), n, int(b), m)
            out.append(f"| {label} | {a:.0f} of {n} | {b:.0f} of {m} | {100 * (b / m - a / n):+.0f} points | {'yes' if p < .05 else 'no'} (p={p:.2f}) |")
            continue
        old_means, new_means = ([statistics.mean(v) for v in values] for values in (old_values, new_values))
        differences = [y - x for x, y in zip(old_means, new_means)]
        mean, sd = statistics.mean(differences), statistics.stdev(differences)
        passes = [statistics.mean(value(r, measure, cap) for r in base if r['pass'] == p and r['match'] in ids and r['ended'] != 'failed')
                  for p in {r['pass'] for r in base if r['match'] in ids and r['ended'] != 'failed'}]
        limit = max(max(passes) - min(passes), t_quantile(.975, len(ids) - 1) * sd / math.sqrt(len(ids)))
        out.append(f"| {label} | {statistics.mean(old_means):.1f} | {statistics.mean(new_means):.1f} | {mean:+.1f} | "
                   f"{'yes' if abs(mean) > limit else 'no'} (needs {limit:.1f}) |")
    return '\n'.join(out)


def summarize_pass(directory, number):
    plan = json.loads((directory / 'set.json').read_text())
    rows = [dict(summarize(m, plan['speed'], read_events(directory / m['id'] / 'events.jsonl')), **{'pass': number})
            for m in plan['matches']]
    write_csv(directory / 'matches.csv', rows)
    return plan, rows


def report(directories):
    passes = [summarize_pass(Path(d), i + 1) for i, d in enumerate(directories)]
    text = [table([r for _, rows in passes for r in rows])]
    if len(passes) == 2:
        text += ['', spread(passes[0][1], passes[1][1], passes[0][0]['capSeconds'])]
    return '\n'.join(text)


def run_pass(plan, out, dotnet, scratch):
    """Plays the set, at most `parallel` matches at a time, in file order."""
    out.mkdir(parents=True)
    (out / 'set.json').write_text(json.dumps(plan, indent=2) + '\n')
    build = scratch / 'build'
    env = dict(os.environ, DOTNET_HOST_PATH=dotnet, ALLEGIANCE_PLAYER_SETTINGS=str(scratch / 'player.json'))   # never the real profile
    waiting, running = list(plan['matches']), {}
    began = time.monotonic()
    try:
        while waiting or running:
            while waiting and len(running) < plan['parallel']:
                m = waiting.pop(0)
                (out / m['id']).mkdir()
                with open(out / m['id'] / 'console.log', 'w') as log:
                    running[m['id']] = subprocess.Popen(
                        [dotnet, str(build / 'p1007-skirmish-proof.dll'), '--whole-match', '--output', str(out / m['id']),
                         '--driver', str(build / 'allegiance-mcp.dll'), '--map', m['map'], '--seed', str(m['seed']),
                         '--size', m['size'], '--speed', m.get('speed', plan['speed']),
                         '--civs', ','.join(map(str, m['races'])), '--cap-seconds', str(plan['capSeconds']),
                         '--early-strikes', 'on' if plan.get('earlyStrikes') else 'off'],
                        cwd=ROOT, env=env, stdout=log, stderr=subprocess.STDOUT)
                print(f"{(time.monotonic() - began) / 60:5.1f} min  start {m['id']}", flush=True)
            for name in [n for n, p in running.items() if p.poll() is not None]:
                code = running.pop(name).returncode
                print(f"{(time.monotonic() - began) / 60:5.1f} min  end   {name}{f' (exit {code})' if code else ''}", flush=True)
            time.sleep(1)
    finally:
        for process in running.values():
            process.terminate()
    print(f'pass took {(time.monotonic() - began) / 60:.1f} min', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest='command', required=True)
    run = commands.add_parser('run')
    run.add_argument('--out', required=True, type=Path)
    run.add_argument('--set', default=DEFAULT_SET, type=Path)
    run.add_argument('--passes', type=int, default=1)
    run.add_argument('--only', help='comma-separated match ids')
    run.add_argument('--early-strikes', action='store_true', help='MA-034: play with the EarlyBotStrikes bot option on')
    commands.add_parser('report').add_argument('directories', nargs='+')
    comparison = commands.add_parser('compare')
    comparison.add_argument('base', type=Path)
    comparison.add_argument('new', type=Path)
    comparison.add_argument('--set', default=DEFAULT_SET, type=Path)
    args = parser.parse_args()
    if args.command == 'report':
        print(report(args.directories))
    elif args.command == 'compare':
        print(compare(read_csv(args.base), read_csv(args.new), load_set(args.set)['capSeconds']))
    else:
        plan = load_set(args.set)
        if args.only:
            plan['matches'] = [m for m in plan['matches'] if m['id'] in args.only.split(',')]
        plan['earlyStrikes'] = args.early_strikes
        dotnet = os.environ.get('DOTNET', str(Path.home() / '.dotnet/dotnet'))
        directories = [args.out / f'pass{i + 1}' for i in range(args.passes)]
        with tempfile.TemporaryDirectory(prefix='conquest-') as scratch:
            # Every match of every pass runs the same build, whatever is rebuilt in this tree meanwhile.
            shutil.copytree(PROOF, Path(scratch) / 'build')
            for directory in directories:
                run_pass(plan, directory, dotnet, Path(scratch))
        text = report(directories)
        (args.out / 'summary.md').write_text(text + '\n')
        rows = [r for d in directories for r in read_csv(d / 'matches.csv')]
        write_csv(args.out / 'matches.csv', rows)
        print(text)
        return any(r['ended'] == 'failed' for r in rows)


if __name__ == '__main__':
    sys.exit(main())
