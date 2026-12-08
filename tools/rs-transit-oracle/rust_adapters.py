"""Read-only H42 adapter snapshots plus the one H44 clock handoff accessor."""
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
HERE=Path(__file__).resolve().parent

def expected():
 driver=(ROOT/'tools/rs-expendable-oracle/driver.rs').read_text().replace('#[path = "live.rs"]','#[path = "combat_live.rs"]')
 live=(ROOT/'tools/rs-expendable-oracle/live.rs').read_text()
 needle='''            ship.inputs =
                l.eq.inputs_with(motion::HullStats::from_hull(&l.eq.hull, [1.0; 4]));'''
 assert live.count(needle)==1
 live=live.replace(needle,needle+'\n            ship.inputs.ripcording = l.eq.inputs.ripcording;')
 live+='''\nimpl LiveShip {
    pub(super) fn rebase_clock(&mut self) {
        self.stages.model_mut(self.handle).unwrap().last_update = self.eq.last_update;
    }
}
'''
 return {'combat_driver.rs':driver,'combat_live.rs':live}
def sync():
 for name,source in expected().items():
  p=HERE/name
  if not p.exists()or p.read_text()!=source:p.write_text(source)
def verify():
 for name,source in expected().items():assert (HERE/name).read_text()==source,'read-only H42 adapter snapshot drift: '+name
if __name__=='__main__':sync()
