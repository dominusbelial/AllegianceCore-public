"""Compose original H35-H43 proof plumbing read-only; add observations only."""
from pathlib import Path
import rust_adapters
rust_adapters.sync()
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent
SCRATCH=ROOT/'.scratch/rs-h44'
def put(path,s):
 p=SCRATCH/path;p.parent.mkdir(parents=True,exist_ok=True);p.write_text(s)
def replace(s,a,b):
 assert s.count(a)==1,(a,s.count(a))
 return s.replace(a,b)
# The earlier prepare script writes only our ignored scratch after relocation.
s=(ROOT/'tools/rs-dock-oracle/prepare.py').read_text().replace('.scratch/rs-h43','.scratch/rs-h44')
exec(compile(s,'dock-prepare-read-only','exec'),{'__file__':str(HERE/'prepare.py')})
s=(SCRATCH/'core/Sector.cs').read_text()
s=replace(s,'_models.Add(model);','_models.Add(model);\n        if(model is Ship addedShip) Allegiance.Core.TransitProbe.Member?.Invoke(addedShip,Id,true);')
s=replace(s,'if (!_models.Remove(model)) return false;','if (!_models.Remove(model)) return false;\n        if(model is Ship removedShip) Allegiance.Core.TransitProbe.Member?.Invoke(removedShip,Id,false);')
s=replace(s,'ship.NumWarpReEntryBlocks++;','ship.NumWarpReEntryBlocks++;\n                Allegiance.Core.TransitProbe.Deny?.Invoke(ship,"Guard");')
put('core/Sector.cs',s)
s=(ROOT/'src/Allegiance.Server/ServerHost.cs').read_text()
a=s.index('    public void HitWarpEvent(');b=s.index('\n    /// <summary>',a);body=s[a:b]
body=replace(body,'return;\n        }\n        var oldSector', 'Allegiance.Core.TransitProbe.Deny?.Invoke(sh,sh.Dead?"Dead":"Missing"); return;\n        }\n        var oldSector')
body=replace(body,'if (!sh.WarpReady) return;','if (!sh.WarpReady) { Allegiance.Core.TransitProbe.Deny?.Invoke(sh,"NotReady"); return; }')
body=replace(body,'return;\n        }\n\n        // 1-3.', 'Allegiance.Core.TransitProbe.Deny?.Invoke(sh,"Mass"); return;\n        }\n\n        // 1-3.')
body=replace(body,'return;\n        }\n\n        // Native fsship.cpp:74','Allegiance.Core.TransitProbe.Deny?.Invoke(sh,"NoSector"); return;\n        }\n\n        // Native fsship.cpp:74')
body=replace(body,'sh.LastArrivalWarpId = partner.Warp.WarpId;', 'sh.LastArrivalWarpId = partner.Warp.WarpId;\n        Allegiance.Core.TransitProbe.Exit?.Invoke(sh,rw.Warp.WarpId,exit.Error,exit.RollRateDelta);')
s=s[:a]+body+s[b:];put('server/ServerHost.cs',s)
s=(SCRATCH/'server/Server.Docking.cs').read_text()
a=s.index('    private void HandleRipcordRequest(');b=s.index('\n    /// <summary>',a);body=s[a:b]
# Insert diagnostic labels at existing original return sites, preserving branches.
body=body.replace('return;','Allegiance.Core.TransitProbe.Deny?.Invoke(ship,mission is null?"NoMission":"NotStarted"); return;',1)
for reason in ['NoSide','Boarded','Docked','NoRipcord']:
 # The flag has a single-line guard between Docked and NoRipcord.
 if reason=='NoRipcord':body=body.replace('if (ship.Flag is not null) return;','if (ship.Flag is not null) { Allegiance.Core.TransitProbe.Deny?.Invoke(ship,"Flag"); return; }')
 # Find the next uninstrumented standalone return.
 lines=body.splitlines();idx=next(i for i,line in enumerate(lines)if line.strip()=='return;');label='ship.Sector is null?"NoSector":"Docked"'if reason=='Docked'else '"'+reason+'"'
 lines[idx]=lines[idx].replace('return;',f'Allegiance.Core.TransitProbe.Deny?.Invoke(ship,{label}); return;');body='\n'.join(lines)+'\n'
s=s[:a]+body+s[b:]
a=s.index('    private void RequestRipcordCore(');b=s.index('\n    /// <summary>',a);body=s[a:b]
body=replace(body,'ship.SetRipcordModel(null);','ship.SetRipcordModel(null);\n                Allegiance.Core.TransitProbe.Ripcord?.Invoke(ship,"cancel");')
body=replace(body,'ship.ResetRipcordTimeLeft();','ship.ResetRipcordTimeLeft();\n            Allegiance.Core.TransitProbe.Start?.Invoke(ship,anchor,target.Id,firstActivation);')
body=replace(body,'if (from is { } f) SendPeer(f, FedPacket.Pack(new[] { new RipcordDenied().Encode() }));','Allegiance.Core.TransitProbe.Deny?.Invoke(ship,"NoAnchor");\n            if (from is { } f) SendPeer(f, FedPacket.Pack(new[] { new RipcordDenied().Encode() }));')
s=s[:a]+body+s[b:]
a=s.index('    private void PerformRipcordTeleport(');b=s.index('\n    /// <summary>',a);body=s[a:b]
body=replace(body,'var ripSec = rip.Sector;', 'Allegiance.Core.TransitProbe.Ripcord?.Invoke(rip,"energy-abort");\n                var ripSec = rip.Sector;')
body=replace(body,'StrategyEvent(rip, "completed:ripcord", rip.HullType.HullId);','StrategyEvent(rip, "completed:ripcord", rip.HullType.HullId);\n        Allegiance.Core.TransitProbe.Ripcord?.Invoke(rip,"teleport");')
s=s[:a]+body+s[b:];put('server/Server.Docking.cs',s)
# Reuse original dock adapter in this session only; extend it via a partial.
s=(ROOT/'tools/rs-dock-oracle/World.cs').read_text().replace('sealed class World:IIgcSite','sealed partial class World:IIgcSite')
s=s.replace('CapturePackets();trace.Enabled=true;', 'CapturePackets();trace.Enabled=true;SetupTransit(root);')
a=s.index('  var clusters=new[]{');b=s.index('\n',a)
s=s[:a]+'  var clusters=Enumerable.Range(0,root.TryGetProperty("sectorCount",out var sectorCount)?sectorCount.GetInt32():2).Select(i=>DataClusterIGC.Decode(new byte[92])with{ClusterId=(short)i,Name="Synthetic sector",Active=true}).ToArray();'+s[b:]

put('chain/DockWorld.cs',s)

# Second mission sector supplies actual transit membership without changing the
# read-only H42 combat adapter's original sector-0 pass.
p=SCRATCH/'chain/CombatWorld.cs';s=p.read_text();s=replace(s,'MissionMap.FromLists([cluster],[],[],rocks)','MissionMap.FromLists([cluster, cluster with {ClusterId=1,Name="Synthetic remote"}],[],[],rocks)');p.write_text(s)
