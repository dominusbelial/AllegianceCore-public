"""Linux one-CPU P1051 benchmark. Run with an unused loopback port pair and a fresh output directory."""
import argparse
import json
import os
from pathlib import Path
import statistics
import subprocess
import time


def cpu_tree(pid):
    """Read only this owned host and its current descendants, excluding the sampler."""
    result = {}
    pending = [pid]
    while pending:
        current = pending.pop()
        if current in result:
            continue
        base = Path('/proc') / str(current)
        try:
            fields = (base / 'stat').read_text().rsplit(')', 1)[1].split()
            result[current] = int(fields[11]) + int(fields[12])
            for file in (base / 'task').glob('*/children'):
                pending.extend(map(int, file.read_text().split()))
        except FileNotFoundError:
            continue
    return result


def sample(args, size):
    folder = args.out / str(size)
    folder.mkdir(parents=True, exist_ok=False)
    log = folder / 'host.log'
    env = dict(os.environ, DOTNET_gcServer='0', DOTNET_PROCESSOR_COUNT='1',
               ALLEGIANCE_BROADCAST_PARALLEL_BUILD='0', ALLEGIANCE_BOT_COMPUTE_THREADS='1')
    cpu = min(os.sched_getaffinity(0))
    with log.open('w') as output:
        host = subprocess.Popen(['taskset', '-c', str(cpu), 'dotnet', args.host, args.art,
                                 args.generation, folder, '--bots', str(size), '--seconds', '480',
                                 '--https-port', str(args.port), '--lobby-port', str(args.port + 1)],
                                stdout=output, stderr=subprocess.STDOUT, env=env)
        try:
            until = time.monotonic() + 300
            while not (folder / 'battle-ready').exists():
                if host.poll() is not None or time.monotonic() >= until:
                    raise RuntimeError(f'See {log} for startup result')
                time.sleep(.2)
            time.sleep(20)
            with log.open() as sample_log:
                sample_log.seek(0, 2)
                start = time.monotonic()
                before = cpu_tree(host.pid)
                time.sleep(30)
                after = cpu_tree(host.pid)
                elapsed = time.monotonic() - start
                samples = [line.split()[1:] for line in sample_log if line.startswith('[p1109]')]
            assert before.keys() == after.keys(), 'worker set changed during measurement'
            ticks = sorted(float(s[0]) for s in samples)
            per_tick = 1000 / os.sysconf('SC_CLK_TCK') / len(ticks)
            result = dict(size=size, seconds=elapsed, samples=len(ticks), tickMeanMs=statistics.mean(ticks),
                          tickP95Ms=ticks[(95*len(ticks)+99)//100-1],
                          hostCpuMsPerPass=(after[host.pid]-before[host.pid])*per_tick,
                          childCpuMsPerPass=sum(after[p]-before[p] for p in after if p != host.pid)*per_tick,
                          sectors=int(samples[0][1]), flyingRange=[min(int(s[2]) for s in samples),max(int(s[2]) for s in samples)])
            (folder / 'result.json').write_text(json.dumps(result, indent=2)+'\n')
            print(result, flush=True)
        finally:
            (folder / 'stop').touch()
            host.wait(timeout=60)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ('host','art','generation','out'):
        parser.add_argument(field, type=lambda s: Path(s).resolve())
    parser.add_argument('port', type=int)
    args = parser.parse_args()
    for size in (1, 5, 10):
        sample(args, size)
