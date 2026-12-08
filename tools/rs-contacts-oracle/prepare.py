"""Instrumentation-only scratch Core; production sources remain read-only."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def replace(s,a,b,count=1):
    assert s.count(a)==count,(a,s.count(a),count)
    return s.replace(a,b)
def prepare():
    out=ROOT/'.scratch/rs-h39/core';out.mkdir(parents=True,exist_ok=True)
    s=(ROOT/'src/Allegiance.Core/Collision/Separate.cs').read_text()
    s=replace(s,'return new Result(position1, position2, normal);','var result = new Result(position1, position2, normal); ContactProbe.Separation?.Invoke(a,b,result); return result;')
    (out/'Separate.cs').write_text(s)
    s=(ROOT/'src/Allegiance.Core/Model/Sector.cs').read_text()
    for signature in ['private void ResolveShipAsteroidCollision(double now, CollisionEvent ev, Ship ship, Asteroid ast)','private void ResolveShipShipCollision(double now, CollisionEvent ev, Ship ship1, Ship ship2, Separate.ProbeCache probeCache)','private void ResolveShipStationCollision(double now, CollisionEvent ev, Ship ship, Station station)']:
        s=replace(s,signature+'\n    {',signature+'\n    {\n        ContactProbe.Begin?.Invoke(now,ev);')
    s=replace(s,'if (velocity1 * normal >= 0f) return;','if (velocity1 * normal >= 0f) { ContactProbe.Debounced?.Invoke(); return; }',2)
    s=replace(s,'LastShipShipDebounced++;','ContactProbe.Debounced?.Invoke(); LastShipShipDebounced++;')
    for side,expr in [(True,'hp2 * damage1 / (hp2 + damage1)'),(False,'hp1 * damage2 / (hp1 + damage2)')]:
        # The fourth occurrence is station kill bookkeeping; it must not emit twice.
        first=s.index('private void ResolveShipAsteroidCollision')
        head,body=s[:first],s[first:]
        assert body.count(expr)==(3 if side else 4),(expr,body.count(expr))
        body=body.replace(expr,'ContactProbe.Amount('+str(side).lower()+', '+expr+')',3)
        s=head+body
    (out/'Sector.cs').write_text(s)
if __name__=='__main__':prepare()
