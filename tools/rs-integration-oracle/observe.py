"""Observation-only disposable copy of the actual Rust main, no source edits.

The baseline executable is always driven as well. Its bytes must agree with
the observed copy before its RNG counts can support a parity assertion.
Only NetRandom public-operation logging, stream labels, and the named extra
draw control are inserted; the random values and all server rules are original.
"""
from pathlib import Path
import shutil
import sys
import re

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
WORK = ROOT / '.scratch/rs-h69b/integration'
CRATE = ROOT / 'src/Allegiance.Server.Rust'
sys.path.insert(0, str(ROOT / 'tools/rs-oracle'))
from mutant_manifest import filter_cargo_manifest


def replace_once(path, before, after):
    text = path.read_text()
    if text.count(before) != 1:
        raise ValueError(f'observation anchor drift: {path.name}: {before[:70]}')
    path.write_text(text.replace(before, after))


def prepare(extra_draw=False):
    target = WORK / ('extra-draw-crate' if extra_draw else 'observed-crate')
    shutil.copytree(CRATE / 'src', target / 'src', dirs_exist_ok=True)
    # Drop only the stripped workspace dev member. Keep every external version,
    # source and checksum byte-for-byte; the observed build still uses --locked.
    lock = (CRATE / 'Cargo.lock').read_text().replace(' "rs-journal",\n', '')
    lock = re.sub(r'\n\[\[package\]\]\nname = "rs-journal"\n.*?(?=\n\[\[package\]\]|\Z)', '', lock, flags=re.S)
    (target / 'Cargo.lock').write_text(lock)
    manifest = filter_cargo_manifest((CRATE / 'Cargo.toml').read_text())
    manifest = manifest.replace(', "../../tools/rs-journal"', '')
    (target / 'Cargo.toml').write_text(manifest)
    # Preserve the crate's three original include_str! contracts by copying
    # their bytes to the same relative location in the disposable layout.
    config = target.parent.parent / 'tools/rs-oracle/config'
    config.mkdir(parents=True, exist_ok=True)
    for name in ('schema.v1.json', 'manifest.v1.json', 'bindings.json'):
        shutil.copyfile(ROOT / 'tools/rs-oracle/config' / name, config / name)
    rng = target / 'src/data/net_random.rs'
    text = rng.read_text()
    before = '    inextp: usize,\n'
    if text.count(before) != 1:
        raise ValueError('NetRandom field observation anchor drift')
    text = text.replace(before, before + "    coverage_stream: &'static str,\n")
    text = text.replace('            inextp: 21,', '            inextp: 21,\n            coverage_stream: "unclassified",')
    for name in ('next_i32', 'next_double', 'next_max', 'next_range'):
        text = text.replace('pub fn ' + name + '(', 'fn coverage_raw_' + name + '(')
        text = text.replace('self.' + name + '(', 'self.coverage_raw_' + name + '(')
    text += '''
impl NetRandom {
    pub fn coverage_named(mut self, stream: &'static str) -> Self {
        self.coverage_stream = stream;
        self
    }
    fn coverage_record(&self, op: u32, a: i32, b: i32, bits: u64) {
        eprintln!("[h69b-rng] {} {} {} {} {:016x}", self.coverage_stream, op, a, b, bits);
    }
    pub fn next_i32(&mut self) -> i32 {
        let value = self.coverage_raw_next_i32();
        self.coverage_record(1, 0, 0, value as u32 as u64);
        value
    }
    pub fn next_double(&mut self) -> f64 {
        let value = self.coverage_raw_next_double();
        self.coverage_record(4, 0, 0, value.to_bits());
        value
    }
    pub fn next_max(&mut self, max: i32) -> Result<i32, RandomError> {
        let value = self.coverage_raw_next_max(max)?;
        self.coverage_record(2, max, 0, value as u32 as u64);
        Ok(value)
    }
    pub fn next_range(&mut self, min: i32, max: i32) -> Result<i32, RandomError> {
        let value = self.coverage_raw_next_range(min, max)?;
        self.coverage_record(3, min, max, value as u32 as u64);
        Ok(value)
    }
}
'''
    rng.write_text(text)
    world = target / 'src/server/world.rs'
    replace_once(world, 'NetRandom::new(input.options.population.mission_seed)',
        'NetRandom::new(input.options.population.mission_seed).coverage_named("mission")')
    # Both cold boot and rotation construct map streams. This anchor's count
    # is intentionally checked, so a new constructor cannot escape labeling.
    text = world.read_text()
    if text.count('NetRandom::new(seed)') != 2:
        raise ValueError('map constructor observation anchor drift')
    world.write_text(text.replace('NetRandom::new(seed)', 'NetRandom::new(seed).coverage_named("map")'))
    death = target / 'src/server/live/death.rs'
    # RS-H69L: boot builds the stream in Host::new; successors clone it.
    replace_once(death, 'Self::with_random(NetRandom::new(seed), lives)',
        'Self::with_random(NetRandom::new(seed).coverage_named("server"), lives)')
    select = target / 'src/rules/rotation/select.rs'
    for before, after in (
        ('self.civ_seed_stream = Some(NetRandom::new(seed));', 'self.civ_seed_stream = Some(NetRandom::new(seed).coverage_named("civ"));'),
        ('                let mut random = NetRandom::new(civ_seed);', '                let mut random = NetRandom::new(civ_seed).coverage_named("goals");'),
        ('        let mut random = NetRandom::new(civ_seed);', '        let mut random = NetRandom::new(civ_seed).coverage_named("civ");'),
        ('self.map_stream = Some(NetRandom::new(seed));', 'self.map_stream = Some(NetRandom::new(seed).coverage_named("rotation"));'),
    ):
        replace_once(select, before, after)
    file_map = target / 'src/data/file_map.rs'
    replace_once(file_map, 'super::net_random::NetRandom::new(o.civ_seed)',
        'super::net_random::NetRandom::new(o.civ_seed).coverage_named("civ")')
    rotation_world = target / 'src/rules/rotation/world.rs'
    replace_once(rotation_world, 'mission_rng: NetRandom::new(server_seed),',
        'mission_rng: NetRandom::new(server_seed).coverage_named("mission"),')
    replace_once(rotation_world, 'let mut map_rng = NetRandom::new(seed);',
        'let mut map_rng = NetRandom::new(seed).coverage_named("map");')
    loss = target / 'src/rules/loss.rs'
    replace_once(loss, 'mission_rng: NetRandom::new(mission_seed),',
        'mission_rng: NetRandom::new(mission_seed).coverage_named("mission"),')
    replace_once(loss, 'server_rng: NetRandom::new(server_seed),',
        'server_rng: NetRandom::new(server_seed).coverage_named("server"),')
    if extra_draw:
        # After population/seed choice, before admission: packet bytes in the
        # refusal fixture stay identical, but mission's draw position advances.
        replace_once(world, '            let key = owner.bring_up(boot);',
            '            let _ = random.next_i32(); // deliberate RS-H69B extra draw\n            let key = owner.bring_up(boot);')
    return target


STREAMS = ('mission', 'warp', 'map', 'civ', 'goals', 'cadence', 'timescale', 'cookie', 'rotation', 'server')


def read_draws(stderr):
    counts = dict.fromkeys(STREAMS, 0)
    draws = []
    for line in stderr.splitlines():
        if not line.startswith('[h69b-rng] '):
            continue
        _, stream, op, arg_a, arg_b, bits = line.split()
        if stream not in counts:
            raise ValueError('unclassified RNG stream observed: ' + stream)
        counts[stream] += 1
        draws.append(dict(stream=stream, operation=int(op), argumentA=int(arg_a), argumentB=int(arg_b), bits=bits))
    return dict(total=counts, draws=draws)
