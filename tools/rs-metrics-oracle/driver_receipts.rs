use super::*;
use m::receipts::{self as r, playlog as pl};
use std::collections::BTreeMap;
pub fn run(root: &J, dir: &Path, c: &mut Context) {
    let mut skills = r::Skills::new(
        i(root, "match", 7),
        &arr(root, "sides")
            .iter()
            .map(|v| v.as_i64().unwrap() as i16)
            .collect::<Vec<_>>(),
    );
    let mut research = r::Research::default();
    let mut pods = r::Pods::default();
    let mut ships: BTreeMap<i16, r::Pod> = arr(root, "subjects")
        .iter()
        .map(|p| {
            let id = i(p, "id", 0) as i16;
            (
                id,
                r::Pod {
                    instance: id as u64,
                    ship: id,
                    side: Some(i(p, "side", 0) as i16),
                    sector: Some(i(p, "sector", 0) as i16),
                    hull: i(p, "hull", 1) as i16,
                    capabilities: if b(p, "lifepod", false) { 4 } else { 0 },
                    length: f(p, "length", 10.) as f32,
                    position: vec3(&p["pos"]),
                    velocity: vec3(&p["vel"]),
                    forward: [-0., -0., -1.],
                    up: [0., 1., 0.],
                    ..r::Pod::default()
                },
            )
        })
        .collect();
    let home = root.get("home").map(|h| r::Home {
        sector: i(h, "sector", 0) as i16,
        station: i(h, "id", 10) as i16,
        station_type: i(h, "type", 1) as i16,
        model: s(h, "model", "base").into(),
        radius: f(h, "radius", 100.) as f32,
        position: [0.; 3],
        forward: [0., 0., 1.],
        up: [0., 1., -0.],
    });
    for step in arr(root, "steps") {
        c.time(step);
        let side = step.get("side").and_then(J::as_i64).map(|n| n as i16);
        match s(step, "op", "") {
            "skill" => {
                for _ in 0..i(step, "count", 1) {
                    skills.record(side, i(step, "skill", 0) as usize);
                }
            }
            "damage" => {
                for _ in 0..i(step, "count", 1) {
                    skills.damage(side, b(step, "station", false), i(step, "type", 0) as u8);
                }
            }
            "skills" => skills.write(&mut c.out.stdout, b(step, "final", false)),
            "research" => {
                let development = r::Development {
                    side: 0,
                    civ: 0,
                    civ_name: "",
                    tech: i(step, "tech", 0) as i16,
                    name: s(step, "name", ""),
                };
                if b(root, "strategy", false) {
                    c.out.stdout.push_str(&r::strategy_research(
                        i(root, "match", 7),
                        i(root, "cookie", 0) as u32,
                        &development,
                        f(step, "sim", 0.),
                    ));
                }
                research.record(1, &development, f(step, "sim", 0.), &mut c.out.stdout);
            }
            "researchSummary" => {
                research.summary(1, i(step, "match", 7), &[(0, 0)], &mut c.out.stdout)
            }
            "begin" => {
                let p = ships.get_mut(&(i(step, "ship", 0) as i16)).unwrap();
                p.oxygen_deadline = step.get("deadline").map(|v| v.as_f64().unwrap());
                let sectors = [
                    r::PodSector {
                        id: 0,
                        destinations: vec![],
                    },
                    r::PodSector {
                        id: 1,
                        destinations: vec![],
                    },
                ];
                let stations: Vec<_> = home
                    .iter()
                    .map(|h| r::HomeCandidate {
                        home: h.clone(),
                        side: 0,
                        dead: false,
                        restart: true,
                    })
                    .collect();
                pods.begin_from_world(
                    p,
                    f(step, "sim", 0.),
                    &sectors,
                    &stations,
                    &mut c.out.stdout,
                );
            }
            "pod" => {
                let p = ships.get_mut(&(i(step, "ship", 0) as i16)).unwrap();
                if step.get("sector").is_some() {
                    p.sector = Some(i(step, "sector", 0) as i16);
                }
                if let Some(pos) = step.get("pos") {
                    p.position = vec3(pos);
                }
                if let Some(vel) = step.get("vel") {
                    p.velocity = vec3(vel);
                }
                let now = f(step, "sim", 0.);
                if let Some(outcome) = step.get("outcome") {
                    pods.end(p, now, outcome.as_str().unwrap(), &mut c.out.stdout);
                } else if b(step, "docked", false) {
                    pods.end(p, now, "docked", &mut c.out.stdout);
                    pods.sample_window(now, &mut c.out.stdout);
                } else {
                    pods.observe(p, now);
                    pods.sample_window(now, &mut c.out.stdout);
                }
            }
            "podWindow" => pods.flush(f(step, "sim", 0.), &mut c.out.stdout),
            "playlog" => playlog(step, dir, c),
            _ => panic!("receipt op"),
        }
    }
}
fn playlog(step: &J, dir: &Path, c: &mut Context) {
    // Flush prior receipt text before the existing writer prints its close receipt.

    if b(step, "failure", false) {
        std::fs::write(dir.join("blocked"), b"synthetic").unwrap();
    } else {
        std::fs::write(dir.join("plays-2025-01.jsonl"), b"old\n").unwrap();
    }
    let cfg = pl::Config {
        path: dir
            .join(if b(step, "failure", false) {
                "blocked/plays.jsonl"
            } else {
                "plays.jsonl"
            })
            .to_str()
            .unwrap()
            .into(),
        max_file_bytes: i(step, "maxBytes", 4096),
        ..pl::Config::default()
    };
    let (mut w, mut drain) = m::rotated::channel(&cfg).unwrap();
    for e in arr(step, "entries") {
        let civs = || {
            vec![
                pl::PlayCiv {
                    side: 0,
                    id: 1,
                    name: "Alpha<&>".into(),
                },
                pl::PlayCiv {
                    side: 1,
                    id: 3,
                    name: "Beta".into(),
                },
            ]
        };
        let start = pl::Time {
            millis: i(e, "startTicks", 0).div_euclid(10000),
        };
        let end = pl::Time {
            millis: i(e, "endTicks", 0).div_euclid(10000),
        };
        let entry = if s(e, "type", "") == "session" {
            pl::Entry::Session(pl::SessionEntry {
                start,
                end,
                seconds: f(e, "seconds", 0.),
                callsign: s(e, "callsign", "").into(),
                kind: s(e, "kind", "guest").into(),
                client: s(e, "client", "browser").into(),
                match_id: s(e, "id", "").into(),
                civs: civs(),
                side_civ: Some(pl::PlayCiv {
                    side: 0,
                    id: 1,
                    name: "Alpha<&>".into(),
                }),
                kills: i(e, "kills", 0) as i32,
                deaths: i(e, "deaths", 0) as i32,
                ejects: i(e, "ejects", 0) as i32,
                launched: b(e, "launched", false),
            })
        } else {
            pl::Entry::Match(pl::MatchEntry {
                match_id: s(e, "id", "").into(),
                start,
                end,
                civs: civs(),
                map: "synthetic".into(),
                humans: i(e, "humans", 2) as usize,
                bots: i(e, "bots", 1) as usize,
                winner: e.get("winner").and_then(J::as_i64).map(|v| v as i16),
            })
        };
        w.try_write(m::rotated::Receipt::precise(
            entry,
            i(e, "startTicks", 0),
            i(e, "endTicks", 0),
        ));
    }

    w.close();
    let fallback = pl::Time {
        millis: c.clock.unix_seconds * 1000,
    };
    let mut reads = 0;
    let mut clocks = arr(step, "clockTicks").iter();
    drain.drain_with_clock(
        || {
            reads += 1;
            clocks
                .next()
                .map(|v| pl::Time {
                    millis: v.as_i64().unwrap().div_euclid(10000),
                })
                .unwrap_or(fallback)
        },
        &mut c.out,
    );
    if step.get("clockTicks").is_some() {
        writeln!(c.state, "clock-reads|{reads}").unwrap();
    }
    drain.close_receipt(&mut c.out);
}
