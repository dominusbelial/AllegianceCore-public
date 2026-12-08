"""An observation-only scratch Sector; production source is never edited."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
out=ROOT/'.scratch/rs-h42/core';out.mkdir(parents=True,exist_ok=True)
s=(ROOT/'src/Allegiance.Core/Model/Sector.cs').read_text()
a='public void ResolveExplosion(Explosion e, double now)\n    {'
assert s.count(a)==1
s=s.replace(a,a+'\n        ExpendableProbe.Blast?.Invoke(e);')
(out/'Sector.cs').write_text(s)
