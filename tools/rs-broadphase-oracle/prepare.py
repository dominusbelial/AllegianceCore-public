"""Observe actual formation without executing H38/H39; production is read-only."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def prepare():
    text=(ROOT/'src/Allegiance.Core/Model/Sector.cs').read_text(encoding='utf-8-sig')
    assert text.count('detector.Detect(dt')==4
    text=text.replace('detector.Detect(dt','BroadphaseProbe.Detect(detector, dt')
    anchor='        // With one uniform velocity there can be no approach response'
    assert text.count(anchor)==1
    text=text.replace(anchor,'        BroadphaseProbe.Formed(detector);\n'+anchor)
    path=ROOT/'.scratch/rs-h37/core/Sector.cs';path.parent.mkdir(parents=True,exist_ok=True);path.write_text(text)
if __name__=='__main__':prepare()
