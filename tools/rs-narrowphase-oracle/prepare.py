"""Instrument a scratch Core, never production sources."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def prepare():
    path=ROOT/'.scratch/rs-h38/core';path.mkdir(parents=True,exist_ok=True)
    text=(ROOT/'src/Allegiance.Core/Collision/NarrowPhase.cs').read_text()
    text=text.replace('    private const double Epsilon', '    public static readonly long[] TraceCounters=new long[10];\n    private const double Epsilon')
    for i,name in enumerate(['TestPairWindow','HullCollide','IntervalCollide','DoGilbert','Johnson2','Johnson3','Johnson4']):
        # Insert into function body, not the earlier call site.
        start=text.index(' '+name+'(',text.index('private static') if name!='TestPairWindow' else text.index('private static CollisionTest'))
        while not ('private static' in text[text.rfind('\n',0,start-1)+1:start]):
            start=text.index(' '+name+'(',start+1)
        brace=text.index('{',start);text=text[:brace+1]+f'\n        TraceCounters[{i}]++;'+text[brace+1:]
    text=text.replace('if (denom == 0.0) break;','if (denom == 0.0) { TraceCounters[7]++; break; }')
    text=text.replace('if (direction.X == 0f && direction.Y == 0f && direction.Z == 0f) return true;','if (direction.X == 0f && direction.Y == 0f && direction.Z == 0f) { TraceCounters[8]++; return true; }')
    text=text.replace('return IntervalCollide(tStart, tMiddle','return IntervalCollide(tStart, tMiddle')
    (path/'NarrowPhase.cs').write_text(text)
if __name__=='__main__':prepare()
