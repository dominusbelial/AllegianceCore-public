#!/usr/bin/env python3
"""Strict independent C# / real Rust world graph, all scalar fields as bits."""
import argparse
import fcntl
import gzip
import json
from pathlib import Path
from harness import ROOT, HERE, FIXTURES, CRATE, CS, run
from check import difference, mutant

WORK=ROOT/'.scratch/rs-h69d/live-world'
CASES=('live-world','live-mining','live-construction','live-miner','live-miner-native','live-resources','live-clocks','live-contacts','live-contested','live-warp','live-research','live-dock','live-mining-contact','live-bounds','live-crowded','live-rescue','live-rescue-cross-sector','live-rescue-refused','live-station-rescue','live-friendly-dock-contact','live-station-research','live-station-research-contact','live-recycled-launcher','live-construction-seen','live-signatures','live-burnout-order','live-burnout-native','live-global-contact-order','live-treasure-drift','live-treasure-awards','live-treasure-contested','live-treasure-flags','live-treasure-chunks','live-treasure-regen','live-treasure-fire-regen','live-treasure-wire-space','live-lethal-global-contact','live-lethal-expiry','live-lethal-station','live-lethal-rock','live-lethal-station-contact','live-kill-credit','live-lethal-bounds','live-friendly-contact-immunity','live-nanite-legacy','live-nanite-native','live-nanite-turn','live-nanite-bomber','live-nanite-station-legacy','live-nanite-station-native','live-nanite-warp-legacy','live-nanite-warp-native','live-nanite-invalid-target','live-mine-expiry','live-mine-moving','live-mine-worst','live-mine-blast','live-mine-expiry-blast-order','live-mine-recycled-launcher','live-mine-native','live-mine-inactive','live-mine-exported-map','live-loot-kill','live-loot-ammo','live-loot-fuel','live-flag-secure','live-flag-secure-refused','live-dock-restock','live-board-refund','live-capture','live-carrier-relaunch','live-wingman-resupply','live-repair-allied','live-alliance-visibility','live-auto-ripcord')

def controls():
    for name,old,new,file,case,field in (
        ('live-exported-active-flag','stages::Sector::new(s.data.cluster_id, now, 128)','{let mut sector=stages::Sector::new(s.data.cluster_id, now, 128);sector.active=s.data.active;sector}','server/live.rs','live-mine-exported-map','eye'),
        ('live-dropped-mine-pass','state.mine_contacts(event, &mut mine_scratch[si]);','// deliberate lost H42 contact pass','server/live.rs','live-mine-moving','mineEvents'),
        ('live-opaque-mine-spark-seed','mine.value.id = mine.wire as i64 as u64;','// deliberate opaque identity instead of wire spark seed','server/live/mines.rs','live-mine-worst','p2'),
        ('live-late-mine-expiry','state.mine_models(now, self.rounds[self.round_cursor].order);','// deliberate expiry after later projectile group','server/live/combat.rs','live-mine-expiry-blast-order','fraction'),
        ('live-dropped-energy','eq.recharge_energy(dt);','let _ = dt; // deliberate skipped energy', 'server/live/ships.rs','live-world','energy'),
        ('live-early-miner-plan','"preplot" if mission.native_ship_phases','"preplot"', 'server/live.rs','live-miner','ships'),
        ('live-dropped-dock-sale','.dock_sale(world, ship, station, &mut self.jobs_site);','.job(ship); // deliberate omitted sale','server/live/docking.rs','live-dock','money'),
        ('live-post-model-rounds','sectors[si].before_model(state, mission, event);','// deliberate late round update','server/live.rs','live-burnout-order','shield'),
        ('live-reversed-global-contacts','for hit in hits {','for hit in hits.iter().rev() {','server/live/combat.rs','live-global-contact-order','damage'),
        ('live-lost-retired-launcher','return retired.get(&id).map(|s| {','return None::<&RetiredSource>.map(|s| {','server/live/combat.rs','live-recycled-launcher','projectiles'),
        ('live-dropped-repair-plot','self.repair_plot(index, e);','// deliberate lost post-navigation repair plot','server/live/navigation.rs','live-nanite-legacy','turns'),
        ('live-lost-nanite-bonus','actor.support.credit.add(fraction);','actor.support.credit.add(fraction * 0.5);','server/live/combat.rs','live-nanite-bomber','repair'),
        ('live-lost-personal-warp-scan','if !self.personal {','if true { // deliberate periodic-only route lookup','server/live/navigation.rs','live-nanite-warp-native','position'),
        ('live-uncredited-ship-contact','launcher: dealer(\n                &self.state.ships,\n                &self.state.retired_sources,\n                &self.state.experience,\n                source,\n            ),','launcher: None, // deliberate missing ship collision attacker','server/live/combat.rs','live-friendly-contact-immunity','fraction'),
        ('live-last-hitter-credit' ,'credit,\n            hit: event.hit,','credit:event.hit.launcher,\n            hit: event.hit,','server/live/combat.rs','live-kill-credit','credit'),
        ('live-dropped-sector-retirement' ,'self.retire_damage_target(target);','// deliberate lost IGC target removal','server/live/combat.rs','live-lethal-global-contact','ships'),
        ('live-dropped-treasure-drain' ,'if stage == "treasurePickups" {','if false { // deliberate lost H24 award drain','server/live/docking.rs','live-treasure-awards','money'),
        ('live-frozen-treasure-model','treasure.update(now, false);','// deliberate frozen treasure trajectory','server/live/treasure.rs','live-treasure-drift','clock'),
        ('live-treasure-private-ids','let wire = self.object_ids.allocate();','let wire = self.treasures.mission.sectors[si].treasures[ti].data.object_id;','server/live/treasure.rs','live-treasure-fire-regen','id'),
        ('live-dropped-rescue-drain','if !matches!(stage, "rescues" | "stationRescues") {','if true { // deliberate lost host drain','server/live/docking.rs','live-rescue','station'),
        ('live-loot-no-parts','for (part_id, amount) in parts {','for (part_id, amount) in parts.iter().copied().take(0) { // deliberate lost part rolls','server/live/loot.rs','live-loot-kill','treasures'),
        ('live-loot-no-flag','if self.outside_universe(position) {','if true { // deliberate lost flag jettison','server/live/loot.rs','live-loot-kill','treasures'),
        ('live-secure-kept-flag','self.actors[index].treasure.flag = None;','// deliberate lost flag clear','server/live/docking.rs','live-flag-secure','ships'),
        ('live-secure-no-counter','if crate::sim::treasure::secure_flag(','if true || crate::sim::treasure::secure_flag(','server/live/docking.rs','live-flag-secure','sideFlags'),
        ('live-refund-lost','fn refund(&mut self, world: &mut dock::World, ship: u64) {','fn refund(&mut self, world: &mut dock::World, ship: u64) {\n        return; // deliberate lost RefundHardware credit','server/live/docking.rs','live-board-refund','wallet'),
        ('live-restock-lost','s.fraction = 1.0;','// deliberate lost restock hull reset','server/live/docking.rs','live-dock-restock','fraction'),
        ('live-capture-lost','self.base_captures[index] += 1;','// deliberate lost side base-capture counter','server/live/docking.rs','live-capture','baseCaptures'),
        ('live-resupply-lost','let mut target = self.repair_goal(index).or_else(|| self.plan_goal(index));','let mut target = self.repair_goal(index); // deliberate lost resupply goto','server/live/navigation.rs','live-wingman-resupply','ships'),
        ('live-alliance-blind','sides_friendly(&self.sides, &self.allied_pairs, ship.side, s.side),\n                    live: s.live,\n                    present: true,','ship.side.is_some() && s.side == ship.side, // deliberate strict same-side\n                    live: s.live,\n                    present: true,','server/live/support.rs','live-repair-allied','repairTarget'),
        ('live-ripcord-off','allow_ripcord: (npc || autopilot) && unparented,','allow_ripcord: false, // deliberate lost automatic ripcord request','server/live/navigation.rs','live-auto-ripcord','ships'),
    ):
        binary=mutant(name,old,new,file_name=file,live_example=True)
        actual=json.loads(run([binary,FIXTURES/(case+'.json')],timeout=30))
        expected=json.loads(gzip.decompress((HERE/'goldens'/(case+'.json.gz')).read_bytes()))
        diff=difference(expected,actual,'world')
        assert diff and field in diff and not diff.endswith('missing'),f'{name}: wrong/missing control divergence: {diff}'
        print(f'NEGATIVE_CONTROL {name} caught scenario={case} first_divergence={diff}',flush=True)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    parser.add_argument('--skip-controls',action='store_true',help='development only')
    args=parser.parse_args()
    WORK.mkdir(parents=True,exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','process_live_world'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    count=0
    # One lease keeps this short suite together; builds and compiled controls
    # stay outside it. Never wrap check.py itself in flock.
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        for case in CASES:
            fixture=FIXTURES/(case+'.json')
            rust=json.loads(run([CRATE/'target/debug/examples/process_live_world',fixture],timeout=30))
            csharp=json.loads(run(['dotnet',CS,'live-world',fixture],timeout=30))
            (WORK/(case+'.rust.json')).write_text(json.dumps(rust,indent=2)+'\n')
            (WORK/(case+'.csharp.json')).write_text(json.dumps(csharp,indent=2)+'\n')
            diff=difference(csharp,rust,'world')
            if diff:
                raise AssertionError(f'scenario={case} first_divergence={diff}')
            expected=HERE/'goldens'/(case+'.json.gz')
            encoded=(json.dumps(csharp,sort_keys=True,separators=(',',':'))+'\n').encode()
            if args.write:
                # Readers (focused Rust tests) may use an already complete
                # reference while explicit regeneration verifies identical bits.
                pending=expected.with_name(expected.name+'.tmp')
                pending.write_bytes(gzip.compress(encoded,mtime=0))
                pending.replace(expected)
            else:
                assert gzip.decompress(expected.read_bytes())==encoded, f'{case}: persistent C# reference differs'
            count+=len(csharp)
            print(f'{case}: snapshots={len(csharp)} raw state/shot records exact',flush=True)
    if not args.skip_controls: controls()
    print(f'PROCESS_LIVE_WORLD_PASS scenarios={len(CASES)} snapshots={count}',flush=True)

if __name__=='__main__': main()
