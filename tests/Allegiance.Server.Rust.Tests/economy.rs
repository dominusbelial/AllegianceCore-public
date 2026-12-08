//! RS-H48 economy behavioural tests: the payday cadence and payout, the
//! donate/request refusals and messages, bucket debits with the refund cap,
//! the chain-resolved auto-donate with its leadership pass, and the wire
//! bytes of every announcement. The full byte-for-byte C#/Rust proof lives
//! in `tools/rs-economy-oracle/check.py`; this target pins the same behaviour
//! at the unit level (and re-runs the frozen scripted fixture through the
//! oracle driver so a corpus change cannot silently diverge).
use allegiance_server::{
    rules::economy,
    rules::economy::{
        AutoDonateOutcome, BucketDonateOutcome, Economy, PaydayOutcome, PlayerDonateOutcome,
        RequestMoneyOutcome, WorldConfig,
    },
    wire::{self, messages_036_069::MoneyChange, messages_113_166::Payday},
};
use wire::frame;

fn world() -> Economy {
    let mut cfg = WorldConfig::empty();
    cfg.payday_interval = 60.0;
    cfg.income_per_payday = 600.0;
    cfg.starting_money_per_side = 16000.0;
    cfg.allow_developments = true;
    cfg.sides[0].id = 0;
    cfg.sides[0].civ_income = 0.125;
    cfg.sides[0].civ_bonus = 0.15;
    cfg.sides[1].id = 1;
    cfg.side_count = 2;
    cfg.players[0].conn = 700;
    cfg.players[0].ship_id = 10000;
    cfg.players[0].side = 0;
    cfg.players[0].wallet = 5000;
    cfg.players[1].conn = 701;
    cfg.players[1].ship_id = 10001;
    cfg.players[1].side = 0;
    cfg.players[1].wallet = 3000;
    cfg.players[2].conn = 702;
    cfg.players[2].ship_id = 10002;
    cfg.players[2].side = 1;
    cfg.players[2].wallet = 1000;
    cfg.player_count = 3;
    cfg.buckets[0].side = 0;
    cfg.buckets[0].id = 2;
    cfg.buckets[0].item_type = 3;
    cfg.buckets[0].dev_id = 1;
    cfg.buckets[0].price = 72000;
    cfg.buckets[0].time_to_build = 600;
    cfg.buckets[0].can_buy = true;
    for g in cfg.buckets[0].gas.iter_mut() {
        *g = 1.0;
    }
    cfg.bucket_count = 1;
    let mut engine = Economy::new(cfg);
    engine.set_started(true);
    engine.side_mut(0).unwrap().leader = 10000;
    engine
}

/// Decode one packed packet into (fmid, message bytes).
fn unpack(packet: &[u8]) -> (u16, Vec<u8>) {
    let frame = frame::Frame::unpack(packet).unwrap();
    let messages: Vec<_> = frame.messages().collect();
    assert_eq!(messages.len(), 1);
    let m = messages[0];
    ((m[2] as u16) | ((m[3] as u16) << 8), m.to_vec())
}

#[test]
fn initial_payday_seeds_treasury_and_pays_out_with_remainder() {
    let mut e = world();
    e.initial_payday(100.0);
    // fsmission.cpp:2004 — (long)(16000 × (1 + 0.15)) = 18400; the payout
    // splits by the side's player count and keeps the remainder.
    assert_eq!(e.events()[0].income, 18400);
    assert_eq!(
        e.events()[0].outcome,
        PaydayOutcome::Paid {
            delta: 9200,
            count: 2
        }
    );
    assert_eq!(e.side(0).unwrap().money, 0);
    assert_eq!(e.player(0).unwrap().wallet, 5000 + 9200);
    assert_eq!(e.player(1).unwrap().wallet, 3000 + 9200);
    // Side 1: one player, 16000 × 1.0.
    assert_eq!(
        e.events()[1].outcome,
        PaydayOutcome::Paid {
            delta: 16000,
            count: 1
        }
    );
    assert_eq!(e.player(2).unwrap().wallet, 17000);
    // fsmission.cpp:2253 — the cadence anchors at start + interval.
    assert_eq!(e.next_payday(), 160.0);
    // The PAYDAY(114) bytes went to the side's peers only.
    let payday: Vec<_> = e
        .messages()
        .iter()
        .filter(|m| unpack(&m.bytes[..m.len]).0 == 114)
        .collect();
    assert_eq!(payday.len(), 3);
    assert_eq!(unpack(&payday[0].bytes[..payday[0].len]).0, 114);
    let (_, body) = unpack(&payday[0].bytes[..payday[0].len]);
    let decoded = Payday::decode(&body).unwrap();
    assert_eq!(decoded.d_money, 9200);
}

#[test]
fn periodic_payday_arms_once_and_keeps_phase() {
    let mut e = world();
    e.initial_payday(100.0);
    e.clear_events();
    e.tick(159.9);
    assert!(e.events().is_empty());
    e.tick(160.0); // fires exactly ON the armed time (>= gate)
    assert_eq!(e.events().len(), 2);
    assert_eq!(e.events()[0].income, 675); // 600 × 1.125, truncated
    assert_eq!(e.events()[1].income, 600);
    assert_eq!(e.next_payday(), 220.0); // += interval, never re-anchored
    // A duplicate tick at the same time is a no-op (Mission.cs guard).
    e.clear_events();
    e.tick(160.0);
    assert!(e.events().is_empty());
}

#[test]
fn bucket_donate_caps_at_owed_and_refunds_the_excess() {
    let mut e = world();
    e.initial_payday(0.0);
    e.clear_messages();
    e.player_mut(0).unwrap().wallet = 100000;
    // bucketigc.h:281-293 — an oversized donation invests only the balance.
    let outcome = e.bucket_donate(0, 2, 80000);
    assert_eq!(outcome, BucketDonateOutcome::Ok { spent: 72000 });
    assert_eq!(e.player(0).unwrap().wallet, 100000 - 72000);
    // The refund (8000) goes to the donor alone; the spend (-72000) to the
    // side group; the BUCKET_STATUS(65) with the side group.
    let changes: Vec<_> = e
        .messages()
        .iter()
        .filter(|m| unpack(&m.bytes[..m.len]).0 == 60)
        .collect();
    assert_eq!(changes.len(), 3); // 2 side-group spend + 1 donor refund
    let (_, refund) = unpack(&changes[2].bytes[..changes[2].len]);
    let mc = MoneyChange::decode(&refund).unwrap();
    assert_eq!(mc.d_money, 8000);
    assert_eq!(mc.sid_from, economy::NA);
    // Insufficient funds refuses without touching state (FedSrv.CPP:7148).
    let mut poor = world();
    poor.player_mut(0).unwrap().wallet = 100;
    assert_eq!(
        poor.bucket_donate(0, 2, 200),
        BucketDonateOutcome::RefusedFunds
    );
    assert!(poor.messages().is_empty());
    // An unbuyable bucket refunds everything (FedSrv.CPP:7152, 7199).
    let mut blocked = world();
    blocked.initial_payday(0.0);
    blocked.clear_messages();
    blocked.bucket_mut(0, 2).unwrap().can_buy = false;
    assert_eq!(
        blocked.bucket_donate(0, 2, 500),
        BucketDonateOutcome::Ok { spent: 0 }
    );
    assert_eq!(blocked.player(0).unwrap().wallet, 14200);
}

#[test]
fn player_donate_gates_and_bounce_back() {
    let mut e = world();
    e.initial_payday(0.0);
    e.clear_messages();
    // Wrong side, not allied → the no-op echo to the sender alone.
    assert_eq!(e.player_donate(0, 10002, 100), PlayerDonateOutcome::Echo);
    let (_, echo) = unpack(&e.messages()[0].bytes[..e.messages()[0].len]);
    let mc = MoneyChange::decode(&echo).unwrap();
    assert_eq!(mc.sid_to, 10000);
    assert_eq!(mc.sid_from, economy::NA);
    assert_eq!(e.player(1).unwrap().wallet, 12200); // untouched
    e.clear_messages();
    // Allied (both sides need a group; the donor's NA refuses, igc.h:4301)
    // → the real transfer with both side-group relays.
    e.side_mut(0).unwrap().ally_group = 0;
    e.side_mut(1).unwrap().ally_group = 0;
    assert_eq!(
        e.player_donate(0, 10002, 100),
        PlayerDonateOutcome::OkTransfer
    );
    assert_eq!(e.player(0).unwrap().wallet, 14100);
    assert_eq!(e.player(2).unwrap().wallet, 17100);
    // Cross-side: the recipient's side group (1 peer) AND the donor's side
    // group (2 peers) — three MONEY_CHANGE(60) relays (FedSrv.CPP:7242-7245).
    assert_eq!(e.messages().len(), 3);
    e.clear_messages();
    // Non-positive and insufficient refusals change nothing.
    assert_eq!(
        e.player_donate(0, 10002, 0),
        PlayerDonateOutcome::RefusedNonPositive
    );
    assert_eq!(
        e.player_donate(0, 10002, 1_000_000),
        PlayerDonateOutcome::RefusedFunds
    );
    assert!(e.messages().is_empty());
}

#[test]
fn auto_donate_resolves_chains_and_passes_leadership() {
    let mut e = world();
    e.initial_payday(0.0);
    e.clear_messages();
    // p0 donates to p1 with a 5000 gift — and the donation-confidence check
    // (FedSrv.CPP:5560-5658) passes leadership to the most-donated-to player.
    assert_eq!(
        e.auto_donate(0, 10001, 5000),
        AutoDonateOutcome::LeaderPassed { to: 10001 }
    );
    assert_eq!(e.player(0).unwrap().wallet, 14200 - 5000);
    assert_eq!(e.player(1).unwrap().wallet, 12200 + 5000);
    assert_eq!(e.side(0).unwrap().leader, 10001);
    // The AUTODONATE(116) + SET_WINGID(106) + SET_TEAM_LEADER(121) frames.
    let kinds: Vec<u16> = e
        .messages()
        .iter()
        .map(|m| unpack(&m.bytes[..m.len]).0)
        .collect();
    assert_eq!(kinds.iter().filter(|k| **k == 116).count(), 2); // side group
    assert!(kinds.contains(&106) && kinds.contains(&121));
    e.clear_messages();
    // A non-leader toggle refuses (FedSrv.CPP:5531-5532).
    assert_eq!(
        e.auto_donate(0, 10001, -1),
        AutoDonateOutcome::RefusedNotLeader
    );
    // The (new) leader p1 donates at p0: p0 already donates at p1 ("us"), so
    // p0's donation is cleared silently and p1 points at p0 — then the
    // confidence check passes leadership back to p0.
    assert_eq!(
        e.auto_donate(1, 10000, 0),
        AutoDonateOutcome::LeaderPassed { to: 10000 }
    );
    assert_eq!(e.player(0).unwrap().donate_to, economy::NA);
    assert_eq!(e.player(1).unwrap().donate_to, 10000);
    assert_eq!(e.side(0).unwrap().leader, 10000);
    e.clear_messages();
    // The leader-only toggle (now p0) stops p1's donation.
    assert_eq!(
        e.auto_donate(0, 10001, -1),
        AutoDonateOutcome::Ok(economy::AutoDonateChange::ToggleOff)
    );
    assert_eq!(e.player(1).unwrap().donate_to, economy::NA);
}

#[test]
fn request_money_forwards_without_transferring() {
    let mut e = world();
    e.initial_payday(0.0);
    e.clear_messages();
    // No auto-donate target and no richer teammate → silently dropped.
    assert_eq!(
        e.request_money(2, 50, -1),
        RequestMoneyOutcome::DroppedNoRecipient
    );
    assert!(e.messages().is_empty());
    // p0's richest OTHER teammate is p1 (12200 > 99).
    assert_eq!(
        e.request_money(0, 100, 7),
        RequestMoneyOutcome::Forwarded { to: 10001 }
    );
    let (_, forward) = unpack(&e.messages()[0].bytes[..e.messages()[0].len]);
    let req = allegiance_server::wire::messages_167_200::RequestMoney::decode(&forward).unwrap();
    assert_eq!(req.amount, 100);
    assert_eq!(req.ship_id_request, 10000);
    assert_eq!(req.hid_for, 7);
    // The forward never moves money.
    assert_eq!(e.player(0).unwrap().wallet, 14200);
    assert_eq!(e.player(1).unwrap().wallet, 12200);
    assert_eq!(
        e.request_money(0, 0, -1),
        RequestMoneyOutcome::RefusedNonPositive
    );
}

#[test]
fn give_side_money_pays_out_at_once_and_zero_is_a_noop() {
    let mut e = world();
    e.initial_payday(0.0);
    e.clear_events();
    // fsmission.cpp:1777-1787 — accrue then pay out immediately.
    assert_eq!(e.give_side_money(0, 5000), 5000);
    assert_eq!(e.events()[0].income, 5000);
    assert_eq!(
        e.events()[0].outcome,
        PaydayOutcome::Paid {
            delta: 2500,
            count: 2
        }
    );
    assert_eq!(e.side(0).unwrap().money, 0);
    e.clear_events();
    assert_eq!(e.give_side_money(1, 0), 0);
    assert!(e.events().is_empty());
}

#[test]
fn frozen_scripted_fixture_runs_end_to_end() {
    #[path = "../../tools/rs-economy-oracle/driver.rs"]
    mod driver;
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/economy");
    let script: serde_json::Value =
        serde_json::from_slice(&std::fs::read(root.join("scripted.script.json")).unwrap()).unwrap();
    let trace = driver::run(&script);
    let lines: Vec<&str> = trace.lines().collect();
    // 34 scripted steps, each dumping its state block.
    assert_eq!(
        lines
            .iter()
            .filter(|l| l.starts_with("step|33|cmd|"))
            .count(),
        1
    );
    assert!(trace.contains("step|4|payday|0|18400|paid:9200"));
    assert!(trace.contains("step|8|cmd|bucketdonate|funds"));
    assert!(trace.contains("step|12|cmd|bucketdonate|ok"));
    // The team-money bucket completes at t = 730 → DEV_COMPLETED(8).
    assert!(trace.contains("step|32|msg|700|060008000100efa4cb44"));
    // The donation-confidence leadership passes (both directions).
    assert!(trace.contains("step|21|cmd|autodonate|leader:10001"));
    assert!(trace.contains("step|22|cmd|autodonate|leader:10000"));
}
