"""Build instrumentation into scratch copies, never production C# files.

Only insertion sites and out-of-scope body stubs are changed. Stage ordering,
loop snapshots/rechecks, flags, model/ship clocks, motion and TiDi stay original.
Every replacement asserts its match count to fail closed on source drift.
"""
from pathlib import Path
import hashlib

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
SCRATCH = ROOT / '.scratch/rs-h36'


def replace(text, old, new, count=1):
    assert text.count(old) == count, (old, text.count(old), count)
    return text.replace(old, new)


def prepare():
    shadow = SCRATCH / 'core'
    shadow.mkdir(parents=True, exist_ok=True)
    core = ROOT / 'src/Allegiance.Core'
    observed = {}
    for name in ['Model/Sector.cs', 'Model/Mission.cs', 'Sim/Ship.cs', 'Sim/Ship.TickOrder.cs']:
        source = (core / name).read_text(encoding='utf-8-sig')
        observed[name] = hashlib.sha256((core / name).read_bytes()).hexdigest()
        if name == 'Model/Sector.cs':
            begin = source.index('    public void Update(double timeUpdate)')
            end = source.index('    internal void ResolveRipcordCountdowns', begin)
            head, body, tail = source[:begin], source[begin:end], source[end:]
            body = replace(body, 'LastUpdate = timeUpdate;', 'LastUpdate = timeUpdate;\n        StageProbe.Emit("prepare", this, -1, timeUpdate, dt);')
            stages = {
                'ResolveConsumedRockVisibility()':'consumedRockVisibility',
                'ResolveCombatCollisions(timeUpdate, (float)dt)':'combat',
                'ResolveShipAsteroidCollisions(timeUpdate, (float)dt)':'asteroidCollisions',
                'ResolveShipShipCollisions(timeUpdate, (float)dt)':'shipCollisions',
                'ResolveShipStationCollisions(timeUpdate, (float)dt)':'stationCollisions',
                'ResolveNativeCollisionQueue(timeUpdate, (float)dt)':'collisionQueue',
                'ResolveMineDetonations(timeUpdate, (float)dt)':'mines',
                'ResolveAlephCollisions(timeUpdate, (float)dt)':'aleph',
                'ResolveDockCollisions(timeUpdate)':'dock',
                'ResolveMining(timeUpdate, (float)dt)':'mining',
                'ResolveBuildingEffects(timeUpdate)':'building',
                'ResolveRipcordCountdowns((float)dt)':'ripcord',
                'ResolveRescueEvents()':'rescue',
                'ResolveStationRescueEvents()':'stationRescue',
                'ResolveProbeRescueEvents((float)dt)':'probeRescue',
                'ResolveCarrierLandings()':'carrierLanding',
                'ResolveTreasurePickups(timeUpdate, (float)dt)':'treasure',
                'ResolveCrossSideVisibility()':'visibility',
            }
            for call, stage in stages.items():
                body = replace(body, call+';', f'StageProbe.Emit("{stage}", this, -1, timeUpdate, dt);')
            body = replace(body, 'ResolveStationRegen((float)dt);', 'StageProbe.Emit("stationRegen", this, -1, timeUpdate, dt);', 2)
            body = replace(body, 'ResolveWarpBombDetonations(timeUpdate);', '{ StageProbe.Emit("warpBombs", this, -1, timeUpdate, dt); ResolveWarpBombDetonations(timeUpdate); }')
            body = replace(body, 'CompleteNativeMovement(timeUpdate);', '{ StageProbe.Emit("completeMovement", this, -1, timeUpdate, dt); CompleteNativeMovement(timeUpdate); }')
            for method, stage in [('PreplotMove','preplot'), ('ExecutePlottedMove','execute')]:
                call = f'ship.{method}(timeUpdate);'
                body = replace(body, call, f'{{ StageProbe.Emit("{stage}", this, ship.Id, timeUpdate, timeUpdate-ship.LastUpdate); {call} }}')
            body = replace(body, 'ship.PlotMove(timeUpdate)', 'StageProbe.Plot(this, ship, timeUpdate)')
            body = replace(body, 'try { model.Update(timeUpdate); }', 'try { StageProbe.Emit("model", this, model.Id, timeUpdate, timeUpdate-model.LastUpdate); model.Update(timeUpdate); }')
            body = replace(body, 'if (Mission is { PhaseObserver: { } modelObserver })', 'StageProbe.Emit("modelBoundary", this, -1, timeUpdate, dt);\n        if (Mission is { PhaseObserver: { } modelObserver })')
            body = replace(body, 'if (Mission is { PhaseObserver: { } resolutionObserver })', 'StageProbe.Emit("resolutionBoundary", this, -1, timeUpdate, dt);\n        if (Mission is { PhaseObserver: { } resolutionObserver })')
            source = head + body + tail
            # Leave original sorted queue insertion/draining intact; only replace
            # the damage body. Timer tokens are synthetic missile expendable IDs.
            start = source.index('        if (warp.Warp.Position is not { Length: 3 } p) return;', source.index('private static void DetonateWarpBomb'))
            stop = source.index('\n    }', start)
            source = source[:start] + '        StageProbe.Emit("timer", sector, bomb.MissileType.ExpendableTypeId, bomb.TimeExplosion, 0);' + source[stop:]
        elif name == 'Model/Mission.cs':
            source = replace(source, 'DamageClock.Update(now);', 'StageProbe.Emit("rulesBoundary", null, -1, now, 0);\n        StageProbe.Emit("damageClock", null, -1, now, 0);\n        DamageClock.Update(now);')
            source = replace(source, '            RefreshSideVisibility();', '            StageProbe.Emit("sideVisibility", null, -1, now, 0);')
            source = replace(source, '            double treasureElapsed = PaydayInterval + now - NextPaydayTime;', '            StageProbe.Emit("payday", null, -1, now, 0);\n            double treasureElapsed = PaydayInterval + now - NextPaydayTime;')
        elif name == 'Sim/Ship.cs':
            begin = source.index('    protected override void OnUpdate(double now, double dt)')
            head, body = source[:begin], source[begin:]
            body = replace(body, '        // P788c:', '        StageProbe.Emit("ship.timers", Sector, Id, now, dt);\n        // P788c:')
            for call, stage in [('PreplotMoveCore(now);','preplot'), ('ExecuteMove(now - dt, now);','execute')]:
                body = replace(body, call, f'StageProbe.Emit("{stage}", Sector, Id, now, dt); {call}')
            body = replace(body, 'if (PlotMoveCore(now, dt)) return;', 'StageProbe.Emit("plot", Sector, Id, now, dt);\n            if (StageProbe.Stopped(this) || PlotMoveCore(now, dt)) return;')
            stages = [('if (TryPerformLayerLay(now)) return;', 'layerArrival'),
                ('        // P461', 'energy'), ('AdvanceFlightMounts((float)dt);','mounts'),
                ('UpdateCloak((float)dt);','cloak'), ('UpdateMountedWeapons(now, dt);','weapons'),
                ('UpdateShield((float)dt);','shield'), ('UpdateDispensers(now);','dispensers'),
                ('UpdateMountedMissileLock((float)dt);','missileLock'),
                ('if ((StateM & ShipControlState.MissileFire) != 0)','missileFire'),
                ('UpdateAfterburner((float)dt);','afterburner'), ('ApplyOutOfBoundsDamage(now, (float)dt);','bounds'),
                ('        // shipIGC.cpp:408-423.', 'crowding')]
            for call, stage in stages:
                body = replace(body, call, f'StageProbe.Emit("{stage}", Sector, Id, now, dt);\n        {call}')
            body = replace(body, 'if (Mission?.NativeShipPhasesEnabled != true) ValidateNpcPlan(now);',
                'if (Mission?.NativeShipPhasesEnabled != true) { StageProbe.Emit("validatePlan", Sector, Id, now, dt); ValidateNpcPlan(now); }')
            body = replace(body, 'Console.WriteLine($"[oxygen]', 'Console.Error.WriteLine($"[oxygen]')
            source = head + body
        (shadow / Path(name).name).write_text(source)
    return observed

if __name__ == '__main__': prepare()
