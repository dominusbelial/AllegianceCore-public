"""Observation-only scratch Core and verbatim compiled Server credit slices."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def replace(s,a,b):
    assert s.count(a)==1,(a,s.count(a))
    return s.replace(a,b)
def prepare():
    out=ROOT/'.scratch/rs-h41/core';out.mkdir(parents=True,exist_ok=True)
    s=(ROOT/'src/Allegiance.Core/Sim/Ship.cs').read_text()
    begin=s.index('    public DamageResult ReceiveDamage(');end=s.index('\n    /// <summary>',begin)
    body=s[begin:end]
    body=replace(body,'return DamageResult.NoDamage;', '{ FireProbe.Received?.Invoke(this,type,amount,now,launcher,DamageResult.NoDamage); return DamageResult.NoDamage; }')
    body=replace(body,'return dr;','FireProbe.Received?.Invoke(this,type,amount,now,launcher,dr); return dr;')
    (out/'Ship.cs').write_text(s[:begin]+body+s[end:])
    s=(ROOT/'src/Allegiance.Core/Model/Sector.cs').read_text()
    s=replace(s,'public void ResolveExplosion(Explosion e, double now)\n    {','public void ResolveExplosion(Explosion e, double now)\n    {\n        FireProbe.Explosion?.Invoke(e);')
    needle='// P623 — attribute the hit to the VICTIM'
    s=replace(s,needle,'FireProbe.Impact?.Invoke(ord,ship,ev,now,position1,position2,shipDr);\n                '+needle)
    (out/'Sector.cs').write_text(s)
    # Compile the original server loops unchanged. Only score storage, peer
    # transport and logging are replaced by observation stubs in this driver.
    s=(ROOT/'src/Allegiance.Server/Server.Combat.cs').read_text()
    begin=s.index('    private void AwardPartialKillShares(');end=s.index('\n    /// <summary>',begin)
    shares=s[begin:end]
    gate_begin=s.index('        bool killCredit = amount != 0')
    gate=s[gate_begin:s.index(';',gate_begin)+1]
    begin=s.index('        if (killMission is { } assistMission && victim.DamageTrack is { } track)')
    end=s.index('        Side? killsWinner',begin)
    assist=s[begin:end]
    prefix='''using ConnectionId=System.Int32;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
sealed class CreditProbe
{
    public sealed class Score(short id,Trace trace) {
        public void AddAssist()=>trace.Add("assist",id);
        public void KillShip(int victimClass,float share)=>trace.Add("share",id,Trace.F(share));
    }
    public sealed record Seat(Ship Ship,Score PlayerScore);
    readonly Dictionary<int,Seat> _peerShips=new();
    readonly Trace trace;
    public CreditProbe(IEnumerable<Ship> ships,Trace trace){this.trace=trace;foreach(var s in ships)_peerShips[s.Id]=new(s,new Score(s.Id,trace));}
    static bool AlliedSides(Mission m,short? a,short? b)=>a!=b && m.AreSidesFriendly(a,b);
    static int ClassifyVictim(Ship s)=>0;
    public void Award(Ship victim,Ship? launcher,float amount){var killMission=victim.Mission;
'''
    # Suppress console diagnostics outside canonical output, preserve the full
    # unchanged code in these methods (Console.Out redirected around invocation).
    generated=prefix+assist+'''        var killerSideId=launcher?.SideId;
        var killerSide=killMission?.Sides.FirstOrDefault(s=>s.Id==killerSideId);
        bool bLifepod=victim.HullType.HasCapability(Allegiance.Core.DataHullTypeIGC.HabmLifepod);
        __ORIGINAL_CREDIT_GATE__
        if(killCredit){
            if(launcher is {} attackingShip){
                if(_peerShips.ContainsKey(attackingShip.Id))trace.Add("credit",attackingShip.Id);
                AwardPartialKillShares(victim,killMission!);
                if(!AlliedSides(killMission!,attackingShip.SideId,victim.SideId)){
                    attackingShip.AddKillBonus();trace.Add("experience",attackingShip.Id,Trace.F(attackingShip.KillBonus));
                }
            }
            killerSide!.Kills++;trace.Add("sidekill",killerSide.Id,killerSide.Kills);
        }
    }
'''+shares+'\n}\n'
    (out/'CreditProbe.cs').write_text(generated.replace('__ORIGINAL_CREDIT_GATE__',gate))
if __name__=='__main__':prepare()
