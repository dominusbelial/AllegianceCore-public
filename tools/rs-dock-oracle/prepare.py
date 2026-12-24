"""Observation-only scratch copies; no production source is edited."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def put(path,source):
 p=ROOT/'.scratch/rs-h43'/path;p.parent.mkdir(parents=True,exist_ok=True);p.write_text(source)
def replace(s,a,b):
 assert s.count(a)==1,(a,s.count(a))
 return s.replace(a,b)
s=(ROOT/'src/Allegiance.Core/Sim/Ship.cs').read_text()
s=replace(s,'_stationId = value;','_stationId = value;\n            Allegiance.Core.DockProbe.Membership?.Invoke(this,value);')
s=replace(s,'_childShips.Add(child);','_childShips.Add(child);\n            Allegiance.Core.DockProbe.Passenger?.Invoke(this,child,true);')
a='''if (_childShips.Remove(child))
            // P173: raise on the parent'''
s=replace(s,a,'''if (_childShips.Remove(child)) {
            Allegiance.Core.DockProbe.Passenger?.Invoke(this,child,false);
            // P173: raise on the parent''')
a='RaiseLoadoutChange(null, LoadoutChange.RemovePassenger);'
s=replace(s,a,a+'\n        }')
put('core/Ship.cs',s)
s=(ROOT/'src/Allegiance.Core/Sim/Weapon.cs').read_text()
s=replace(s,'public void SetGunner(Ship? pship) => _gunner = pship;','public void SetGunner(Ship? pship) { _gunner = pship; Allegiance.Core.DockProbe.Gunner?.Invoke(this,pship); }')
put('core/Weapon.cs',s)
s=(ROOT/'src/Allegiance.Core/Model/Sector.cs').read_text()
a=s.index('    private bool ResolveDockCollisionsCore(');b=s.index('\n    /// <summary>',a)
body=s[a:b]
# Replace only observation points on original branches. No mirrored decisions.
for old,reason in [
 ('if (ship.Dead) continue;', 'Dead'),
 ('if (ship.ParentShip is not null) continue;', 'Boarded'),
 ('if (ship.Mission is null) continue;', 'NoMission'),
 ('if (ship.StationId is not null) continue;', 'Docked'),
 ('if (ship.SideId is not { } side) continue;', 'NoSide'),
 ('if (!ship.IsNpc && now - ship.LastWarpTime < WarpCooldownSeconds) continue;', 'WarpDebounce'),
 ('if (now - ship.LastLaunchTime < launchCooldown) continue;', 'LaunchDebounce'),
 ('if (rt is null) continue;', 'NoType'),
 ('if (!rt.Type.HasCapability(LandingAbilityFor(ship))) continue;', 'Capability'),
 ('if (!ship.HullType.HasCapability(DataHullTypeIGC.HabmBoard)) continue;', 'WrongSide'),
 ('if (rt.ShieldFraction >= DownedShieldFraction) continue;', 'ShieldsUp'),
 ('if (!rt.InGarage(ship, ship.Position, bay)) continue;', 'Outside'),
 ('if (!atContact && dx * dx + dy * dy + dz * dz > contactRadius * contactRadius) continue;', 'Outside'),
]:
 if old not in body:raise AssertionError(old)
 # Early ship guards have no station variable in scope.
 target='onlyStation?.StationId ?? (short)-1' if reason in ['Dead','Boarded','NoMission','Docked','NoSide','WarpDebounce','LaunchDebounce'] else 'station.StationId'
 body=body.replace(old,old.replace('continue;',f'{{ Allegiance.Core.DockProbe.Deny?.Invoke(ship,"{reason}",{target}); continue; }}'))
old='''&& dx * dx + dy * dy + dz * dz > DockRadius * DockRadius) continue;'''
body=replace(body,old,old.replace('continue;','{ Allegiance.Core.DockProbe.Deny?.Invoke(ship,"Outside",station.StationId); continue; }'))
s=s[:a]+body+s[b:];put('core/Sector.cs',s)
s=(ROOT/'src/Allegiance.Server/Server.Docking.cs').read_text()
# Board and leave diagnostic reasons at their original refusal returns.
start=s.index('    private bool PerformBoard(');end=s.index('\n    /// <summary>',start)
b=s[start:end]
reasons=['SelfBoard','Guard','NotPlayer','NotDocked','Full']
# Guard's exact reason is observed from the actual guard's operands only.
parts=b.split('return false;');assert len(parts)==6
b=parts[0]
for i,tail in enumerate(parts[1:]):
 reason='boarder.Dead || carrier.Dead ? "Dead" : carrier.ParentShip is not null ? "Boarded" : boarder.Mission != carrier.Mission ? "NoMission" : "WrongSide"' if reasons[i]=='Guard' else '"'+reasons[i]+'"'
 b+=f'Allegiance.Core.DockProbe.Deny?.Invoke(boarder,{reason},carrier.Id); return false;'+tail
# Inline single-line guards need braces to retain original conditional return.
b=b.replace('|| boarder.SideId != carrier.SideId) Allegiance.Core.DockProbe.Deny', '|| boarder.SideId != carrier.SideId) { Allegiance.Core.DockProbe.Deny')
b=b.replace('"WrongSide",carrier.Id); return false;', '"WrongSide",carrier.Id); return false; }')
b=b.replace('&& CanUseAdminCheats(kv.Key, boarder))) Allegiance.Core.DockProbe.Deny','&& CanUseAdminCheats(kv.Key, boarder))) { Allegiance.Core.DockProbe.Deny')
b=b.replace('"Full",carrier.Id); return false;', '"Full",carrier.Id); return false; }')
s=s[:start]+b+s[end:]
put('server/Server.Docking.cs',s)
# Compose the already-proved H35-H42 driver with H43 on the SAME C# Mission,
# Ship instances, site chain and RNG. Generated proof plumbing stays ignored.
s=(ROOT/'tools/rs-expendable-oracle/World.cs').read_text().replace('sealed class World:IIgcSite','sealed partial class CombatWorld:IIgcSite').replace('public World(JsonElement root,Trace trace)','public CombatWorld(JsonElement root,Trace trace)')
s=s.replace('Allegiance.Server.Server notices','ProofNotifications.Server notices')
s=replace(s,'var raw=bytes.ToArray();', '''foreach(var sh in root.GetProperty("ships").EnumerateArray()) Add(IgcObjectType.HullType,Convert.FromHexString(sh.GetProperty("hull").GetString()!));
        Add(IgcObjectType.HullType,Convert.FromHexString(root.GetProperty("lifepod").GetString()!));
        foreach(var st in root.GetProperty("stations").EnumerateArray()) Add(IgcObjectType.StationType,Convert.FromHexString(st.GetProperty("type").GetString()!));
        var raw=bytes.ToArray();''')
s=replace(s,'Add(IgcObjectType.Civilization,civ);','BinaryPrimitives.WriteInt16LittleEndian(civ.AsSpan(260),DataHullTypeIGC.Decode(Convert.FromHexString(root.GetProperty("lifepod").GetString()!)).HullId);Add(IgcObjectType.Civilization,civ);')
a='public void KillShipEvent(double now,IShipIgc ship,IModelIgc? launcher,float amount,Vector3 p1,Vector3 p2)=>Trace.Add("killed",Id(ship),Id(launcher),Trace.F(amount),Trace.D(now),Trace.V(p1),Trace.V(p2));'
b='''public void KillShipEvent(double now,IShipIgc ship,IModelIgc? launcher,float amount,Vector3 p1,Vector3 p2) {
        if(ship is Ship sh && sh.KillingHit.Kind==HitKind.Oxygen) Dock?.KillShipEvent(now,ship,launcher,amount,p1,p2);
        else Trace.Add("killed",Id(ship),Id(launcher),Trace.F(amount),Trace.D(now),Trace.V(p1),Trace.V(p2));
    }'''
s=replace(s,a,b);put('chain/CombatWorld.cs',s)
put('chain/Notifications.cs',(ROOT/'tools/rs-expendable-oracle/Notifications.cs').read_text().replace('namespace Allegiance.Server;','namespace ProofNotifications;'))
put('chain/NotificationsBody.cs',(ROOT/'src/Allegiance.Server/Server.ProbeNotifications.cs').read_text().replace('namespace Allegiance.Server;','namespace ProofNotifications;'))
# H42's observation only blast entry, included in the combined transcript.
p=ROOT/'.scratch/rs-h43/core/Sector.cs';s=p.read_text();a='public void ResolveExplosion(Explosion e, double now)\n    {';s=replace(s,a,a+'\n        Allegiance.Core.ExpendableProbe.Blast?.Invoke(e);');p.write_text(s)
