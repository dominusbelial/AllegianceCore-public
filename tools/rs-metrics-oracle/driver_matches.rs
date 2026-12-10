use super::*;
use m::receipts as r;
pub fn run(root: &J, c: &mut Context) {
    let mut matchup = r::Matchup {
        number: 0,
        seed: 0,
        goals: String::new(),
        sides: (0..i(root, "worldSides", 1))
            .map(|j| (j as i16, 0, String::new(), None))
            .collect(),
        homes: String::new(),
        map: String::new(),
        cap: f(root, "cap", 0.),
    };
    for step in arr(root, "steps") {
        let line = match s(step, "op", "") {
            "match" => {
                matchup.number = i(step, "match", 0);
                matchup.seed = i(step, "seed", 0) as i32;
                matchup.goals = s(step, "goals", "").into();
                matchup.homes = s(step, "homes", "").into();
                matchup.map = s(step, "map", "").into();
                matchup.assembled(0)
            }
            "over" => matchup.game_over(
                0,
                step.get("winner").and_then(J::as_i64).map(|n| n as i16),
                i(step, "peers", 0) as usize,
                i(step, "packetBytes", 0) as usize,
            ),
            "armed" => r::finale_armed(
                s(step, "epoch", ""),
                i(step, "side", 0) as i16,
                f(step, "deadline", 0.),
                i(step, "timeout", 0) as i32,
            ),
            "deadline" => r::finale_deadline(
                i(step, "winner", 0) as i16,
                s(step, "criterion", ""),
                s(step, "values", ""),
                s(step, "epoch", ""),
                Some(i(step, "side", 0) as i16),
            ),
            "cap" => r::finale_cap(
                i(step, "winner", 0) as i16,
                s(step, "criterion", ""),
                s(step, "values", ""),
                f(step, "elapsed", 0.),
            ),
            _ => panic!("match op"),
        };
        writeln!(c.out.stdout, "{line}").unwrap();
    }
}
