use super::*;
use allegiance_server::broadcast::pose::AgeWindow;
pub fn run(root: &J, c: &mut Context) {
    let mut cadence = m::cadence::Cadence::new(
        f(root, "now", 0.),
        f(root, "minHz", 2.),
        b(root, "tiers", false),
    );
    for step in arr(root, "steps") {
        let peer = i(step, "peer", 0) as u32;
        match s(step, "op", "") {
            "observe" => {
                let mut ages = AgeWindow::default();
                let mut tiers = AgeWindow::default();
                for (key, window) in [("ages", &mut ages), ("tierAges", &mut tiers)] {
                    for row in arr(step, key) {
                        window.record_band(
                            row[0].as_i64().unwrap() as usize,
                            row[1].as_f64().unwrap(),
                            row[2].as_bool().unwrap_or(false),
                        );
                    }
                }
                cadence.add(
                    peer,
                    &ages,
                    &tiers,
                    m::cadence::Counts {
                        pairs: i(step, "pairs", 0) as u64,
                        older1: i(step, "older1", 0) as u64,
                        older3: i(step, "older3", 0) as u64,
                        packet_bytes: i(step, "packetBytes", 0),
                        extra_bytes: i(step, "extraBytes", 0),
                        promotions: i(step, "promotions", 0),
                        messages: std::array::from_fn(|j| {
                            step["messages"][j].as_i64().unwrap_or(0)
                        }),
                    },
                );
            }
            "retire" => cadence.retire(peer),
            "report" => {
                writeln!(c.out.stdout, "{}", cadence.report(f(step, "now", 0.))).unwrap();
            }
            _ => panic!("cadence op"),
        }
    }
}
