"""Use read-only H44 fixture plumbing in H56's own scratch; production rules
are unchanged. The primary and pristine drivers both reference production Core.
The primary server adds observation-only receipt callbacks to its scratch copy.
"""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2];HERE=Path(__file__).resolve().parent
s=(ROOT/'tools/rs-jobs-econ-oracle/prepare.py').read_text().replace('.scratch/rs-h46a','.scratch/rs-h56')
exec(compile(s,'h46-fixture-plumbing-read-only','exec'),{'__file__':str(HERE/'prepare.py')})
s=(ROOT/'src/Allegiance.Server/Server.Dispatch.cs').read_text()
# Observe existing branch bodies, never replace a predicate or state write.
for old,new in [
 ('EnsurePeerUpdate(from).DroppedPreGame++;','FlightProbe.Receipt?.Invoke(from.Value,"not-started");'),
 ('EnsurePeerUpdate(from).DroppedBoarded++;','FlightProbe.Receipt?.Invoke(from.Value,"boarded");'),
 ('EnsurePeerUpdate(from).DroppedNotInCluster++;','FlightProbe.Receipt?.Invoke(from.Value,"not-flying");'),
 ('peerUpdate.DroppedCookie++;','FlightProbe.Receipt?.Invoke(from.Value,"cookie");'),
 ('if (legacy)\n                            {','FlightProbe.Receipt?.Invoke(from.Value,"accepted");'),
 ('{ pu.DroppedReplay++; return; }','FlightProbe.Receipt?.Invoke(from.Value,"replay");'),
 ('if (pu.LastPoseAt == SimNow) { pu.DroppedSameTick++; return; }','FlightProbe.Receipt?.Invoke(from.Value,"same-tick");'),
 ('pu.OutOfDate++;','FlightProbe.Receipt?.Invoke(from.Value,"out-of-date");'),
 ('pu.Invalid++;','FlightProbe.Receipt?.Invoke(from.Value,"invalid");'),
 ('pu.Accepted++;','FlightProbe.Receipt?.Invoke(from.Value,"accepted");'),
 ('pu.Rejected++;','FlightProbe.Receipt?.Invoke(from.Value,"corrected");'),
]:
 assert s.count(old)==1,(old,s.count(old))
 if 'return;'in old:s=s.replace(old,old.replace('return;',new+' return;'))
 else:s=s.replace(old,old+'\n                            '+new)
p=ROOT/'.scratch/rs-h56/server/Server.Dispatch.cs';p.write_text(s)

# Decode failure and no-ship observations are placed at existing diagnostics.
p=ROOT/'.scratch/rs-h56/server/Server.Dispatch.cs';s=p.read_text()
s=s.replace('Console.WriteLine($"[wire] bad SHIP_UPDATE from {from}: {e.Message}");','FlightProbe.Receipt?.Invoke(from.Value,"malformed");\n                    Console.WriteLine($"[wire] bad SHIP_UPDATE from {from}: {e.Message}");')
s=s.replace('if (_peerShipUpdate.TryGetValue(from, out var orphanPu)) orphanPu.DroppedNoShip++;','FlightProbe.Receipt?.Invoke(from.Value,"no-ship");\n                        if (_peerShipUpdate.TryGetValue(from, out var orphanPu)) orphanPu.DroppedNoShip++;')
p.write_text(s)

s=(ROOT/'src/Allegiance.Server/Server.ShipCommands.cs').read_text()
needle='    private bool StartBuildIfLegal(ConnectionId from, Ship commander, Ship target, OrderChange req)\n    {'
assert s.count(needle)==1
s=s.replace(needle,needle+'\n        FlightProbe.Owner?.Invoke(from.Value,commander.Id,target.Id,"build");')
(ROOT/'.scratch/rs-h56/server/Server.ShipCommands.cs').write_text(s)

p=ROOT/'.scratch/rs-h56/server/Server.ShipCommands.cs';s=p.read_text()
needle='    private void FireMountedExpendable(Ship ship, MountedPart part, double now)\n    {'
assert s.count(needle)==1
s=s.replace(needle,needle+'\n        FlightProbe.Owner?.Invoke((uint)ship.Id,ship.Id,ship.Id,"expendable");');p.write_text(s)

# H56B fixture-only dispatch and wallet observations.
import production_prepare
production_prepare.prepare()
