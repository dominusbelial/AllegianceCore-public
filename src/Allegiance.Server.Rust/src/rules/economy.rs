//! RS-H48 — economy and paydays: player wallets and side treasuries, donate
//! and request, payroll/payday timing and amounts, bucket purchases/debits
//! and refunds — ported from the **C# oracle** (which is itself the port of
//! native Allegiance). The C# sources of record:
//!
//! * `src/Allegiance.Server/Server.Economy.cs` — the money handlers
//!   (OnPayday, HandleBucketDonate, HandlePlayerDonate, HandleAutoDonate +
//!   SetAutoDonate, HandleRequestMoney, GiveSideMoney, and the MONEY_CHANGE,
//!   BUCKET_STATUS and AUTODONATE broadcasts),
//! * `src/Allegiance.Server/PlayerWallet.cs` — the per-connection wallet,
//! * `src/Allegiance.Core/Model/Side.cs` (`Money` treasury, `Update` bucket
//!   pass), `src/Allegiance.Core/Model/Bucket.cs` (`AddMoney`/`Update`/
//!   `Complete`), `src/Allegiance.Core/Model/Mission.cs` (payday accrual,
//!   `ApplyStartingMoneyAndInitialPayday`, `StationIncomeFor`),
//! * native rules cited per rule below (`FedSrv/fsmission.cpp`,
//!   `FedSrv/fsship.cpp`, `Igc/bucketigc.h`, `Igc/sideigc.h`, `FedSrv.CPP`).
//!
//! Every rule below is tagged **[native]** (the rule exists identically in
//! native Allegiance) or **[C# port policy]** (a deliberate C#-side choice the
//! Rust port must mirror because C# is the oracle). Integer and float widths
//! and expression order match the C# exactly: wallets are 32-bit `i32`
//! (`AGCMoney`, AGCIDL.idl:246), side treasuries are 64-bit `i64` (the C#
//! widening of the native 32-bit `Money`, Side.cs `Money`), bucket
//! investments are `i64`, the payday income expression keeps its exact
//! f32-then-i64 cast order (Mission.cs payday block).
//!
//! Steady-state cost: no heap allocation. The engine owns fixed-capacity
//! arrays for sides/players/buckets and a reusable message pool; the packet
//! buffers are stack-written and copied into fixed records.

use crate::wire::{
    frame,
    messages::SideAttributeChange,
    messages_001_035::DevCompleted,
    messages_036_069::{BucketStatus, MoneyChange},
    messages_070_112::{SetWingId, SideTechChange},
    messages_113_166::{AutoDonateUpdate, Payday, SetTeamLeader},
    messages_167_200::RequestMoney,
};

/// The wire `NA` sentinel (`igc.h:471`).
pub const NA: i16 = -1;
/// `c_gaMax` — the named attribute factor count (igc.h:915).
pub const GA_COUNT: usize = 25;
/// `TechTreeBitMask.ByteCount` (TechTreeBitMask.cs:38).
pub const TECH_BYTES: usize = 50;
/// The `c_didTeamMoney` development id (igc.h:512, Mission.cs:656).
pub const TEAM_MONEY_DEV_ID: i16 = 1;

/// Fixed capacity: sides per mission (native side slots are 0..6).
pub const MAX_SIDES: usize = 8;
/// Fixed capacity: live player peers per mission.
pub const MAX_PLAYERS: usize = 64;
/// Fixed capacity: script-tracked buckets across all sides. Only buckets the
/// script funds or donates to can produce state; an unfunded, never-donated
/// bucket is inert (Bucket.Update is a no-op below `InvestedMoney > 0`,
/// bucketigc.h:44), so tracking the funded subset is behaviour-identical.
pub const MAX_BUCKETS: usize = 64;
/// Largest outbound packet any economy handler produces (the widest is a
/// 108-byte SIDE_ATTRIBUTE_CHANGE plus framing).
const MAX_PACKET: usize = 128;

/// Bucket item categories that carry money-visible behaviour
/// (`BucketItemType`, Bucket.cs).
pub const ITEM_SHIP_TYPE: u8 = 0;
pub const ITEM_DEVELOPMENT: u8 = 3;

/// One tracked construction bucket — the money/time state of
/// `Allegiance.Core.Model.Bucket` for the funded subset.
#[derive(Clone, Copy)]
pub struct Bucket {
    pub side: i16,
    pub id: i16,
    pub item_type: u8,
    /// The wrapped development id (BitDevelopment buckets only; else -1).
    pub dev_id: i16,
    pub price: i32,
    pub time_to_build: u32,
    /// `Side.CanBuy(bucket)` (sideigc.h:224-281) — the buy gate native feeds
    /// into the donation spend (`if (pside->CanBuy(pbucket))`, FedSrv.CPP:
    /// 7152). **[C# port policy]** the tech/station machinery behind the gate
    /// is frozen as a script input for the static world: the tape never
    /// changes techs or station ownership, so the gate is constant; the C#
    /// oracle asserts the frozen value against the live `CanBuy` (and the C#
    /// `AdjustBuckets` reconciliation never fires without a tech change,
    /// Side.cs `AdjustBucketsIfTechsChanged`).
    pub can_buy: bool,
    /// The development's `Gas` vector (attribute delta applied on completion,
    /// FedSrv.CPP:11270). All-ones = tech-only (DevelopmentLogic.IsTechOnly).
    pub gas: [f32; GA_COUNT],
    /// The development's `TtbmEffects` mask (applied on completion,
    /// sideigc.h:194-210).
    pub effects: [u8; TECH_BYTES],
    // ── invested state (Bucket.cs fields) ──
    pub invested_money: i64,
    pub invested_ms: i64,
    pub last_update: f64,
    pub completed: bool,
    pub completion_raised: bool,
    pub last_percent: i32,
}

impl Bucket {
    /// `Bucket.PercentComplete` (bucketigc.h:169-172).
    fn percent_complete(&self) -> i32 {
        if self.time_to_build > 0 {
            (self.invested_ms / (10 * self.time_to_build as i64)) as i32
        } else {
            0
        }
    }
}

/// One side's economy state — treasury plus the script-frozen attributes that
/// feed the payday formula.
#[derive(Clone, Copy)]
pub struct Side {
    pub id: i16,
    /// The accrued treasury — `Side.Money` (the C# widening of native
    /// `m_rgMoney[sideID]`, fsmission.cpp:61,3504).
    pub money: i64,
    /// Σ station-type income for the side (Mission.cs `StationIncomeFor`,
    /// fsmission.cpp:2538-2546). **[C# port policy]** frozen script input:
    /// station ownership never changes on the tape; the C# oracle recomputes
    /// it from the live map every payday tick and asserts equality.
    pub station_income: i64,
    /// The civilization's `IncomeMoney` multiplier (civ record).
    pub civ_income: f32,
    /// The civilization's `BonusMoney` (starting-treasury seed term).
    pub civ_bonus: f32,
    /// `Side.AllyGroup` (P190; NA = -1).
    pub ally_group: i16,
    /// `Side.GlobalAttributes` — the 25 named factors (sideigc.h:332-352).
    pub ga: [f32; GA_COUNT],
    /// `Side.DevelopmentTechs` (sideigc.h:172-185).
    pub dev_techs: [u8; TECH_BYTES],
    /// `Side.LeaderShipId` (NA = none).
    pub leader: i16,
}

/// One live player peer — the wallet + auto-donate relationship of
/// `PlayerWallet` (P197) seated on a side.
#[derive(Clone, Copy)]
pub struct Player {
    pub conn: u32,
    pub ship_id: i16,
    pub side: i16,
    /// `PlayerWallet.Money` — 32-bit like native `Money` (AGCIDL.idl:246).
    pub wallet: i32,
    /// `PlayerWallet.AutoDonateTarget` — the ship this player's payday income
    /// is donated to (NA = keeps their own earnings).
    pub donate_to: i16,
}

/// One outbound packet recorded by the engine: recipient connection + the
/// exact `FedPacket.Pack` framing bytes.
#[derive(Clone, Copy)]
pub struct Message {
    pub conn: u32,
    pub len: usize,
    pub bytes: [u8; MAX_PACKET],
}

/// The static world inputs (frozen script facts the C# oracle asserts against
/// the live production state).
pub struct WorldConfig {
    /// `c_fcidSecondsBetweenPaydays` (igc.h:65, fsmission.cpp:2253/2516).
    pub payday_interval: f64,
    /// `c_fcidIncome` — the base per-payday income (fsmission.cpp:2523).
    pub income_per_payday: f32,
    /// `c_fcidStartingMoney` — the per-side starting-money multiplier
    /// (fsmission.cpp:1992).
    pub starting_money_per_side: f32,
    /// Whether the payday accrual block runs (`bAllowDevelopments`,
    /// fsmission.cpp:2520; the C# `AllowDevelopments &&
    /// TreasureParameters.AllowDevelopments` gate, Mission.cs payday block).
    pub allow_developments: bool,
    pub sides: [Side; MAX_SIDES],
    pub side_count: usize,
    pub players: [Player; MAX_PLAYERS],
    pub player_count: usize,
    pub buckets: [Bucket; MAX_BUCKETS],
    pub bucket_count: usize,
}

impl WorldConfig {
    /// A zeroed configuration (the driver fills the arrays in place).
    pub fn empty() -> WorldConfig {
        WorldConfig {
            payday_interval: 0.0,
            income_per_payday: 0.0,
            starting_money_per_side: 0.0,
            allow_developments: true,
            sides: zeroed_sides(),
            side_count: 0,
            players: zeroed_players(),
            player_count: 0,
            buckets: zeroed_buckets(),
            bucket_count: 0,
        }
    }
}

fn zeroed_sides() -> [Side; MAX_SIDES] {
    [Side {
        id: 0,
        money: 0,
        station_income: 0,
        civ_income: 0.0,
        civ_bonus: 0.0,
        ally_group: NA,
        ga: [0.0; GA_COUNT],
        dev_techs: [0; TECH_BYTES],
        leader: NA,
    }; MAX_SIDES]
}

fn zeroed_players() -> [Player; MAX_PLAYERS] {
    [Player {
        conn: 0,
        ship_id: 0,
        side: 0,
        wallet: 0,
        donate_to: NA,
    }; MAX_PLAYERS]
}

fn zeroed_buckets() -> [Bucket; MAX_BUCKETS] {
    [Bucket {
        side: 0,
        id: 0,
        item_type: 0,
        dev_id: NA,
        price: 0,
        time_to_build: 0,
        can_buy: false,
        gas: [0.0; GA_COUNT],
        effects: [0; TECH_BYTES],
        invested_money: 0,
        invested_ms: 0,
        last_update: 0.0,
        completed: false,
        completion_raised: false,
        last_percent: 0,
    }; MAX_BUCKETS]
}

/// The economy engine: the whole RS-H48 money model with a reusable message
/// pool. All handlers mirror the C# entrypoints named on each method.
pub struct Economy {
    /// The frozen world configuration (the driver reads it for the dump).
    pub cfg: WorldConfig,
    /// `Mission.NextPaydayTime` (fsmission.cpp:2253): 0 = not yet armed.
    next_payday: f64,
    /// `Mission.LastUpdate` — the `now == LastUpdate` no-op guard
    /// (Mission.cs Update).
    last_update: f64,
    /// The stage gate — every handler refuses unless `Started`
    /// (FedSrv.CPP:5517, 7139, 7215; fsmission.cpp:2514).
    started: bool,
    msgs: Vec<Message>,
    /// The most recent payday events (reused storage).
    events: Vec<PaydayEvent>,
    /// Scratch buffer for one encoded message.
    enc: [u8; MAX_PACKET],
    /// Scratch buffer for one packed packet.
    pkt: [u8; MAX_PACKET],
}

impl Economy {
    pub fn new(cfg: WorldConfig) -> Economy {
        Economy {
            cfg,
            next_payday: 0.0,
            last_update: 0.0,
            started: false,
            msgs: Vec::new(),
            events: Vec::new(),
            enc: [0; MAX_PACKET],
            pkt: [0; MAX_PACKET],
        }
    }

    /// Flip the stage gate on (the driver sets Stage = Started before the
    /// first step; every handler's stage refusal is exercised by the tape's
    /// pre-start steps, so the flag starts false).
    pub fn set_started(&mut self, started: bool) {
        self.started = started;
    }

    /// The recorded outbound packets in emission order (never empty between
    /// drains).
    pub fn messages(&self) -> &[Message] {
        &self.msgs
    }

    /// Drain the message pool (capacity is retained — no reallocation).
    pub fn clear_messages(&mut self) {
        self.msgs.clear();
    }

    /// Drain the payday-event record (capacity retained).
    pub fn clear_events(&mut self) {
        self.events.clear();
    }

    pub fn next_payday(&self) -> f64 {
        self.next_payday
    }

    pub fn side(&self, id: i16) -> Option<&Side> {
        self.cfg.sides[..self.cfg.side_count]
            .iter()
            .find(|s| s.id == id)
    }

    pub fn side_mut(&mut self, id: i16) -> Option<&mut Side> {
        self.cfg.sides[..self.cfg.side_count]
            .iter_mut()
            .find(|s| s.id == id)
    }

    pub fn player(&self, idx: usize) -> Option<&Player> {
        self.cfg
            .players
            .get(idx)
            .filter(|_| idx < self.cfg.player_count)
    }

    pub fn player_mut(&mut self, idx: usize) -> Option<&mut Player> {
        self.cfg
            .players
            .get_mut(idx)
            .filter(|_| idx < self.cfg.player_count)
    }

    pub fn player_by_ship(&self, ship_id: i16) -> Option<usize> {
        (0..self.cfg.player_count).find(|&i| self.cfg.players[i].ship_id == ship_id)
    }

    pub fn bucket_mut(&mut self, side: i16, id: i16) -> Option<&mut Bucket> {
        self.cfg.buckets[..self.cfg.bucket_count]
            .iter_mut()
            .find(|b| b.side == side && b.id == id)
    }

    // ── framing helpers ────────────────────────────────────────────────────

    fn encode<M: EncodeMsg>(&mut self, msg: &M) {
        let n = msg.encode(&mut self.enc).expect("economy message fits");
        debug_assert_eq!(n, M::FIXED_SIZE);
    }

    fn send_encoded(&mut self, conn: u32, len: usize) {
        let n = frame::pack_into(&[&self.enc[..len]], &mut self.pkt).expect("economy packet fits");
        let mut rec = Message {
            conn,
            len: n,
            bytes: [0; MAX_PACKET],
        };
        rec.bytes[..n].copy_from_slice(&self.pkt[..n]);
        self.msgs.push(rec);
    }

    /// The side-group fan-out — `CFSSide::FromIGC(pside)->GetGroup()` analogue
    /// (mission + side scoped, Server.cs side-group broadcasts).
    fn send_side_group(&mut self, side: i16, len: usize) {
        for i in 0..self.cfg.player_count {
            if self.cfg.players[i].side == side {
                let conn = self.cfg.players[i].conn;
                self.send_encoded(conn, len);
            }
        }
    }

    /// The whole-mission fan-out — `GetGroupMission()` (FedSrv.CPP:11317).
    fn send_mission(&mut self, len: usize) {
        for i in 0..self.cfg.player_count {
            let conn = self.cfg.players[i].conn;
            self.send_encoded(conn, len);
        }
    }

    fn send_player(&mut self, idx: usize, len: usize) {
        let conn = self.cfg.players[idx].conn;
        self.send_encoded(conn, len);
    }

    // ── payday (fsmission.cpp:2294-2326 payout; 2514-2552 accrual) ─────────

    /// `Mission.ApplyStartingMoneyAndInitialPayday` (Mission.cs P443;
    /// fsmission.cpp:1992-2004, 2253, 2278): seed every side's treasury with
    /// `StartingMoneyPerSide × (fStartingMoney + civ.BonusMoney)` and run the
    /// payout once per side, then anchor the cadence at `now + interval`.
    /// The per-side events land in the engine's event record
    /// ([`Economy::events`]).
    pub fn initial_payday(&mut self, now: f64) {
        self.events.clear();
        for s in 0..self.cfg.side_count {
            // StartingMoneyFor (fsmission.cpp:1992-2002): the fStartingMoney
            // ≤ 0 guard yields 0.
            let seed = if self.cfg.starting_money_per_side <= 0.0 {
                0
            } else {
                // (long)(StartingMoneyPerSide * (multiplier + BonusMoney)) —
                // f32 multiply, truncate toward zero (fsmission.cpp:2004).
                let m = self.cfg.starting_money_per_side;
                let bonus = self.cfg.sides[s].civ_bonus;
                (m * (1.0f32 + bonus)) as i64
            };
            self.cfg.sides[s].money = seed;
            let outcome = self.payout(self.cfg.sides[s].id);
            self.events.push(PaydayEvent {
                side: self.cfg.sides[s].id,
                income: seed,
                outcome,
            });
        }
        self.next_payday = now + self.cfg.payday_interval;
    }

    /// `CFSMission::GiveSideMoney` (fsmission.cpp:1777-1787): a zero amount is
    /// a no-op; a negative amount clamps to 0; otherwise accrue into the
    /// treasury and pay out at once. The event lands in the engine's event
    /// record; the return is the treasury delta actually applied.
    pub fn give_side_money(&mut self, side: i16, money: i64) -> i64 {
        self.events.clear();
        if money == 0 {
            return 0;
        }
        let money = if money < 0 { 0 } else { money };
        if let Some(s) = self.side_mut(side) {
            s.money += money;
        }
        let outcome = self.payout(side);
        self.events.push(PaydayEvent {
            side,
            income: money,
            outcome,
        });
        money
    }

    /// The payday events raised by the most recent `initial_payday` /
    /// `give_side_money` / `tick` (reused storage — no steady-state
    /// allocation).
    pub fn events(&self) -> &[PaydayEvent] {
        &self.events
    }

    /// The payout half — `CFSMission::DoPayday(IsideIGC*)`
    /// (fsmission.cpp:2294-2326) via `Server.OnPayday` (Server.Economy.cs):
    /// split the treasury by the side's player count (integer division),
    /// broadcast `PAYDAY(114)` to the side's peers, drain `delta·np` leaving
    /// only the remainder, and credit each player's share to their resolved
    /// auto-donate target (or themselves), clamped to `[0, int.MaxValue]`.
    pub fn payout(&mut self, side: i16) -> PaydayOutcome {
        let count = (0..self.cfg.player_count)
            .filter(|&i| self.cfg.players[i].side == side)
            .count();
        // fsmission.cpp:2298-2299 — a side with zero players accrues but
        // never pays out (the divide-by-zero guard).
        if count == 0 {
            return PaydayOutcome::NoPlayers;
        }
        let Some(si) = self.cfg.sides[..self.cfg.side_count]
            .iter()
            .position(|s| s.id == side)
        else {
            return PaydayOutcome::NoSide;
        };
        let delta_long = self.cfg.sides[si].money / count as i64;
        if delta_long <= 0 {
            return PaydayOutcome::NoDelta;
        }
        // fsmission.cpp:2301-2307 — PAYDAY(114) to the side's peers; native
        // Money is 32-bit (AGCIDL.idl:246), so the C# `(int)` cast wraps.
        let delta = delta_long as i32;
        let m = Payday { d_money: delta };
        self.encode(&m);
        let len = Payday::FIXED_SIZE;
        for i in 0..self.cfg.player_count {
            if self.cfg.players[i].side == side {
                let conn = self.cfg.players[i].conn;
                self.send_encoded(conn, len);
            }
        }
        // fsmission.cpp:2309 — keep the remainder (< np) in the treasury.
        self.cfg.sides[si].money -= delta_long * count as i64;
        // fsmission.cpp:2310-2324 — the per-player wallet credit; the C# port
        // deliberately sends NO MONEY_CHANGE at payday (the PAYDAY(114) gross
        // share is the announcement).
        for i in 0..self.cfg.player_count {
            // fsmission.cpp:2310-2324 — only THIS side's ships are credited
            // (the C# second pass filters on SideId + mission).
            if self.cfg.players[i].side != side {
                continue;
            }
            let donate = self.cfg.players[i].donate_to;
            let receiver = if donate == NA {
                i
            } else {
                match self.player_by_ship(donate) {
                    Some(r) => r,
                    None => continue,
                }
            };
            let w = &mut self.cfg.players[receiver].wallet;
            let sum = (*w as i64 + delta as i64).clamp(0, i32::MAX as i64);
            *w = sum as i32;
        }
        PaydayOutcome::Paid {
            delta,
            count: count as i32,
        }
    }

    /// The economy slice of `Mission.Update` (Mission.cs payday block;
    /// fsmission.cpp:2514-2552): the once-per-update side (bucket) pass, then
    /// the payday arm/fire. Payday events (if any) land in the engine's event
    /// record ([`Economy::events`]).
    ///
    /// The `now == LastUpdate` no-op guard and the monotonic clock are the
    /// Mission.cs contract; the stage gate and the lazy arm match
    /// fsmission.cpp:2253. Bucket advancement is the `CsideIGC::Update`
    /// bucket leg (sideigc.h:43-49 → bucketigc.h:40-74).
    pub fn tick(&mut self, now: f64) {
        self.events.clear();
        if now == self.last_update {
            return; // nothing to do (Mission.cs `now == LastUpdate` guard)
        }
        self.last_update = now;
        if !self.started {
            return;
        }
        // The side pass — advance every funded bucket (sideigc.h:43-49).
        self.advance_buckets(now);
        // fsmission.cpp:2253 — seed lazily on the first Started tick.
        if self.next_payday == 0.0 {
            self.next_payday = now + self.cfg.payday_interval;
        }
        if now < self.next_payday {
            return;
        }
        // fsmission.cpp:2519 — keep phase (+= interval, never re-anchor).
        self.next_payday += self.cfg.payday_interval;
        if !self.cfg.allow_developments {
            // fsmission.cpp:2520 — no accrual, but the cadence still advances.
            return;
        }
        // fsmission.cpp:2536 + 2538-2546 — accrue each side's income and pay
        // it out, interleaved per side in side order (the C# payday block;
        // DoPayday() at fsmission.cpp:2551).
        for s in 0..self.cfg.side_count {
            let base = self.cfg.sides[s];
            // (long)(IncomePerPayday * (1.0f + IncomeMoney)) + station income:
            // the f32 product truncates toward zero BEFORE the i64 add
            // (fsmission.cpp:2536). ShowcaseIncomeMultiplier = 1 is exact.
            let income = (base.civ_income + 1.0f32) * self.cfg.income_per_payday;
            let income = income as i64 + base.station_income;
            if let Some(side) = self.side_mut(base.id) {
                side.money += income;
            }
            let outcome = self.payout(base.id);
            self.events.push(PaydayEvent {
                side: base.id,
                income,
                outcome,
            });
        }
    }

    /// The per-bucket time leg — `CbucketIGC::Update` (bucketigc.h:40-74):
    /// time accrues only while money is invested, clamps to the
    /// money-proportional share `mim` (bucketigc.h:58-61), completes when
    /// money-full AND time-full coincide (bucketigc.h:51), and notifies the
    /// integer percent transitions (which the host relays as
    /// `BUCKET_STATUS(65)`, Server.OnBucketChanged).
    fn advance_buckets(&mut self, now: f64) {
        for b in 0..self.cfg.bucket_count {
            let invested = self.cfg.buckets[b].invested_money;
            if invested > 0 {
                let ttbms = self.cfg.buckets[b].time_to_build as i64 * 1000;
                if self.cfg.buckets[b].invested_ms < ttbms {
                    let mut delta_ms = (now - self.cfg.buckets[b].last_update) * 1000.0;
                    if delta_ms < 0.0 {
                        delta_ms = 0.0;
                    }
                    self.cfg.buckets[b].invested_ms += delta_ms as i64;
                    if self.cfg.buckets[b].invested_money >= self.cfg.buckets[b].price as i64
                        && self.cfg.buckets[b].invested_ms >= ttbms
                    {
                        self.complete_bucket(b, now);
                    }
                    // bucketigc.h:58-60 — time never runs ahead of money.
                    let price = self.cfg.buckets[b].price;
                    if price > 0 {
                        let mim = 1000
                            * ((self.cfg.buckets[b].invested_money
                                * self.cfg.buckets[b].time_to_build as i64)
                                / price as i64);
                        if self.cfg.buckets[b].invested_ms > mim {
                            self.cfg.buckets[b].invested_ms = mim;
                        }
                    }
                    let percent = self.cfg.buckets[b].percent_complete();
                    if self.cfg.buckets[b].last_percent != percent {
                        self.cfg.buckets[b].last_percent = percent;
                        self.bucket_status_broadcast(self.cfg.buckets[b].side, b);
                    }
                }
            }
            self.cfg.buckets[b].last_update = now;
        }
    }

    /// `CbucketIGC::Complete` (bucketigc.h:188-261) + the host's
    /// `DevelopmentCompleted` flow (FedSrv.CPP:11259-11276,
    /// Server.Economy.cs `CompleteDevelopment`). Development buckets apply the
    /// effect techs (genuinely-new bits only, sideigc.h:194-210), announce
    /// `DEV_COMPLETED(8)` to the side group and — unless tech-only — multiply
    /// the side's attribute set and announce `SIDE_ATTRIBUTE_CHANGE(76)`
    /// whole-mission. The prosperity game-over arm is out of scope (the tape
    /// never enables prosperity; the C# oracle asserts it).
    fn complete_bucket(&mut self, b: usize, _now: f64) {
        if self.cfg.buckets[b].completion_raised {
            return; // fire once (bucketigc.h:190)
        }
        self.cfg.buckets[b].completion_raised = true;
        if self.cfg.buckets[b].item_type == ITEM_DEVELOPMENT {
            self.complete_development(b);
        }
        // Non-development buckets keep the one-shot contract (Bucket.Complete:
        // only drone/station types reset; ship-type detection stays completed).
        self.cfg.buckets[b].completed = true;
    }

    fn complete_development(&mut self, b: usize) {
        let bucket_side = self.cfg.buckets[b].side;
        let dev_id = self.cfg.buckets[b].dev_id;
        let effects = self.cfg.buckets[b].effects;
        let gas = self.cfg.buckets[b].gas;
        // sideigc.h:194-210 — OR in only genuinely-new bits.
        let mut new_techs = false;
        if let Some(side) = self.side_mut(bucket_side) {
            if effects.iter().zip(side.dev_techs).any(|(e, d)| e & !d != 0) {
                new_techs = true;
            }
            if new_techs {
                for (d, e) in side.dev_techs.iter_mut().zip(effects) {
                    *d |= e;
                }
                // FedSrv.CPP:11283 — SIDE_TECH_CHANGE to the side's own group,
                // stage-gated on Started (always true here).
                let m = SideTechChange {
                    side_id: bucket_side,
                    ttbm_developments: side.dev_techs,
                };
                self.encode(&m);
                self.send_side_group(bucket_side, SideTechChange::FIXED_SIZE);
            }
        }
        // FedSrv.CPP:11262-11266 — DEV_COMPLETED to the side's own group,
        // unconditional.
        let m = DevCompleted { dev_id };
        self.encode(&m);
        self.send_side_group(bucket_side, DevCompleted::FIXED_SIZE);
        // FedSrv.CPP:11270 + DevelopmentLogic.IsTechOnly — the attribute delta
        // (element-wise multiply, igc.h:935-946) unless every factor is 1.
        let tech_only = gas.iter().all(|&g| g == 1.0f32);
        if !tech_only && let Some(side) = self.side_mut(bucket_side) {
            for (g, d) in side.ga.iter_mut().zip(gas) {
                *g *= d;
            }
            let m = SideAttributeChange {
                side_id: bucket_side,
                gas_attributes: side.ga,
            };
            self.encode(&m);
            // FedSrv.CPP:11317 — whole mission, unconditional.
            self.send_mission(SideAttributeChange::FIXED_SIZE);
        }
    }

    /// `BUCKET_STATUS(65)` — side group, or whole mission for the team-money
    /// development (FedSrv.CPP:7190-7196, P551).
    fn bucket_status_broadcast(&mut self, side: i16, b: usize) {
        let bucket = &self.cfg.buckets[b];
        let team_money = bucket.item_type == ITEM_DEVELOPMENT && bucket.dev_id == TEAM_MONEY_DEV_ID;
        let m = BucketStatus {
            time_total: bucket.invested_ms as u32,
            side_id: side,
            money_total: bucket.invested_money as i32,
            i_bucket: bucket.id,
        };
        self.encode(&m);
        if team_money {
            self.send_mission(BucketStatus::FIXED_SIZE);
        } else {
            self.send_side_group(side, BucketStatus::FIXED_SIZE);
        }
    }

    // ── FM_C_BUCKET_DONATE(64) — FedSrv.CPP:7137-7211 / P198 ───────────────

    /// The bucket-donation handler (`HandleBucketDonate`, Server.Economy.cs):
    /// the per-player wallet gate (FedSrv.CPP:7148), the `CanBuy` spend gate
    /// (FedSrv.CPP:7152), the bucket's cap-at-owed refund semantics
    /// (bucketigc.h:281-293), the side-wide spend `MONEY_CHANGE(60)`
    /// (FedSrv.CPP:7162-7168), `BUCKET_STATUS(65)` (FedSrv.CPP:7183-7196) and
    /// the excess refund `MONEY_CHANGE(60)` to the donor alone
    /// (FedSrv.CPP:7199-7208).
    pub fn bucket_donate(
        &mut self,
        from: usize,
        bucket_id: i16,
        money_given: i32,
    ) -> BucketDonateOutcome {
        if !self.started {
            return BucketDonateOutcome::RefusedStage; // FedSrv.CPP:7139
        }
        let (side_id, wallet) = match self.player(from) {
            Some(p) => (p.side, p.wallet),
            None => return BucketDonateOutcome::RefusedNoPlayer,
        };
        if self.side(side_id).is_none() {
            return BucketDonateOutcome::RefusedNoSide;
        }
        let Some(b) = self.cfg.buckets[..self.cfg.bucket_count]
            .iter()
            .position(|b| b.side == side_id && b.id == bucket_id)
        else {
            return BucketDonateOutcome::RefusedNoBucket; // FedSrv.CPP:7145-7147
        };
        if money_given < 0 {
            return BucketDonateOutcome::RefusedNegative; // native trap, FedSrv.CPP:7149
        }
        // P198 — the donating PLAYER's wallet, not the side treasury
        // (FedSrv.CPP:7148, pfsPlayer->GetMoney() >= moneyGiven).
        if wallet < money_given {
            return BucketDonateOutcome::RefusedFunds;
        }
        let ship_id = self.cfg.players[from].ship_id;
        let mut refund = money_given as i64;
        if self.cfg.buckets[b].can_buy {
            // bucketigc.h:281-293 — invest only what the bucket still needs.
            let price = self.cfg.buckets[b].price as i64;
            let mut amount = money_given as i64;
            let leftover = price - self.cfg.buckets[b].invested_money - amount;
            if leftover < 0 {
                amount += leftover;
            }
            self.cfg.buckets[b].invested_money += amount;
            refund -= amount;
            let spent = amount as i32;
            self.cfg.players[from].wallet = self.cfg.players[from].wallet.wrapping_sub(spent);
            // FedSrv.CPP:7162-7168 — the spend MONEY_CHANGE(60) to the whole
            // side, negative delta, sidTo == sidFrom == the donor's ship.
            let m = MoneyChange {
                d_money: -spent,
                sid_to: ship_id,
                sid_from: ship_id,
            };
            self.encode(&m);
            self.send_side_group(side_id, MoneyChange::FIXED_SIZE);
            // FedSrv.CPP:7183-7196 — BUCKET_STATUS(65); mission-wide for the
            // team-money development.
            self.bucket_status_broadcast(side_id, b);
        }
        // FedSrv.CPP:7199-7208 — the explicit refund to the donor alone.
        if refund > 0 {
            let m = MoneyChange {
                d_money: refund as i32,
                sid_to: ship_id,
                sid_from: NA,
            };
            self.encode(&m);
            self.send_player(from, MoneyChange::FIXED_SIZE);
        }
        BucketDonateOutcome::Ok {
            spent: money_given as i64 - refund,
        }
    }

    // ── FM_C_PLAYER_DONATE(67) — FedSrv.CPP:7213-7262 / P203 ───────────────

    /// The manual player-to-player gift (`HandlePlayerDonate`): the positive-
    /// amount and funds refusals (FedSrv.CPP:7220-7221), the same-side/allied
    /// gate (`IsideIGC::AlliedSides`, igc.h:4297-4304), the redundant second
    /// funds re-test (FedSrv.CPP:7234), the recipient overflow validation, the
    /// real transfer with the `MONEY_CHANGE(60)` side-group relays
    /// (FedSrv.CPP:7236-7245), and the no-op bounce-back echo to the sender
    /// alone (FedSrv.CPP:7247-7256).
    pub fn player_donate(
        &mut self,
        from: usize,
        to_ship: i16,
        money_given: i32,
    ) -> PlayerDonateOutcome {
        if !self.started {
            return PlayerDonateOutcome::RefusedStage; // FedSrv.CPP:7215-7216
        }
        let Some(p) = self.player(from) else {
            return PlayerDonateOutcome::RefusedNoPlayer;
        };
        let (donor_side, ship_id, wallet) = (p.side, p.ship_id, p.wallet);
        if money_given <= 0 {
            // Softened TrapHackBoot (FedSrv.CPP:7220) — log-and-ignore.
            return PlayerDonateOutcome::RefusedNonPositive;
        }
        if wallet < money_given {
            // Softened TrapHackBoot (FedSrv.CPP:7221) — the initial hard gate.
            return PlayerDonateOutcome::RefusedFunds;
        }
        // FindShipAnySide (Server.Docking.cs:2216) — the recipient by wire id,
        // any side.
        let target = self.player_by_ship(to_ship);
        let target_side = target.map(|t| self.cfg.players[t].side);
        let same_side = target_side == Some(donor_side);
        let allied = match target_side {
            Some(ts) => self.allied(donor_side, ts),
            None => false,
        };
        // The redundant-looking second check (FedSrv.CPP:7234) — ported
        // faithfully. NOTE: native's guard skips the receiver itself
        // (`!ReferenceEquals(recipient.Ship, live.Ship)`, FedSrv.CPP:7235):
        // a self-donation passes the gate and transfers (net zero) with the
        // full broadcast fan-out — ported exactly.
        if let (Some(t), true) = (target, same_side || allied) {
            if self.cfg.players[t].ship_id != ship_id {
                let recv_wallet = self.cfg.players[t].wallet;
                if recv_wallet < 0 || recv_wallet as i64 + money_given as i64 > i32::MAX as i64 {
                    return PlayerDonateOutcome::RefusedOverflow; // FedSrv.CPP:7235 guard
                }
            }
            // FedSrv.CPP:7236-7240 — the real transfer.
            self.cfg.players[from].wallet = self.cfg.players[from].wallet.wrapping_sub(money_given);
            self.cfg.players[t].wallet = self.cfg.players[t].wallet.wrapping_add(money_given);
            let m = MoneyChange {
                d_money: money_given,
                sid_to: to_ship,
                sid_from: ship_id,
            };
            self.encode(&m);
            // Cross-side/allied: also tell the recipient's side group
            // (FedSrv.CPP:7242-7243; the same-side duplicate collapses to one
            // send — documented C# port policy, PlayerDonate P203).
            if allied && target_side != Some(donor_side) {
                self.send_side_group(target_side.unwrap(), MoneyChange::FIXED_SIZE);
            }
            // Always tell the sender's own side group (FedSrv.CPP:7245).
            self.send_side_group(donor_side, MoneyChange::FIXED_SIZE);
            PlayerDonateOutcome::OkTransfer
        } else {
            // FedSrv.CPP:7247-7256 — the no-op bounce-back: sidTo = the
            // sender's own ship, sidFrom = NA, sender alone.
            let m = MoneyChange {
                d_money: money_given,
                sid_to: ship_id,
                sid_from: NA,
            };
            self.encode(&m);
            self.send_player(from, MoneyChange::FIXED_SIZE);
            PlayerDonateOutcome::Echo
        }
    }

    /// `IsideIGC::AlliedSides` (igc.h:4297-4304) over the port's AllyGroup
    /// model: same side → true; either absent → false; donor's group NA →
    /// false; else equal group values.
    fn allied(&self, a: i16, b: i16) -> bool {
        if a == b {
            return true;
        }
        let (Some(sa), Some(sb)) = (self.side(a), self.side(b)) else {
            return false;
        };
        if sa.ally_group == NA {
            return false;
        }
        sa.ally_group == sb.ally_group
    }

    // ── FM_C_AUTODONATE(112) — FedSrv.CPP:5516-5658 / P197 ─────────────────

    /// The auto-donate handler (`HandleAutoDonate` + `SetAutoDonate`, the port
    /// of `CFSPlayer::SetAutoDonate`, fsship.cpp:1293-1352): amount validation
    /// and the wallet clamp, the leader-only `amount == -1` toggle, the
    /// chain-resolution of the target, the one-time gift transfer, the
    /// `AUTODONATE(116)` side-group broadcast and the donation-confidence
    /// leadership pass (`PickNewLeader`, FedSrv.CPP:13981-14024 → `SetLeader`,
    /// fsmission.cpp:1533-1553: SET_WINGID(106) side group + SET_TEAM_LEADER(
    /// 121) whole mission).
    pub fn auto_donate(
        &mut self,
        from: usize,
        sid_donate_to: i16,
        amount_in: i32,
    ) -> AutoDonateOutcome {
        if !self.started {
            return AutoDonateOutcome::RefusedStage; // FedSrv.CPP:5517-5518
        }
        let Some(p) = self.player(from) else {
            return AutoDonateOutcome::RefusedNoPlayer;
        };
        let (side_id, ship_id, wallet) = (p.side, p.ship_id, p.wallet);
        let mut amount = amount_in;
        if amount < -1 || (amount >= 0 && wallet < 0) {
            return AutoDonateOutcome::RefusedAmount; // FedSrv.CPP:5523-5525
        }
        if amount >= 0 {
            // FedSrv.CPP:5525-5532 — the upper clamp, never a negative
            // conversion, never clamping the -1 sentinel.
            amount = amount.min(wallet);
        }
        let is_leader = self.side(side_id).map(|s| s.leader == ship_id) == Some(true);
        if amount == -1 && !is_leader {
            return AutoDonateOutcome::RefusedNotLeader; // FedSrv.CPP:5531-5532
        }
        // ResolveDonateTarget (FedSrv.CPP:5535-5544): NA/self/non-live/
        // cross-side → null. Kept as the target's SHIP id (the SetAutoDonate
        // surface resolves live peers itself).
        let target_ship: Option<i16> = if sid_donate_to == NA || sid_donate_to == ship_id {
            None
        } else {
            self.player_by_ship(sid_donate_to)
                .filter(|&t| self.cfg.players[t].side == side_id)
                .map(|t| self.cfg.players[t].ship_id)
        };
        let changed: AutoDonateChange;
        let c: usize;
        if amount == -1 {
            let Some(t) = self
                .player_by_ship(sid_donate_to)
                .filter(|&t| self.cfg.players[t].side == side_id)
            else {
                return AutoDonateOutcome::RefusedNoTarget; // FedSrv.CPP:5548
            };
            // Toggle: stop a current donation, else point at the leader.
            if self.cfg.players[t].donate_to != NA {
                if !self.set_auto_donate(t, None, 0) {
                    return AutoDonateOutcome::RefusedGift;
                }
                changed = AutoDonateChange::ToggleOff;
            } else {
                if !self.set_auto_donate(t, Some(ship_id), 0) {
                    return AutoDonateOutcome::RefusedGift;
                }
                changed = AutoDonateChange::ToggleOn { to: ship_id };
            }
            c = t;
        } else {
            if !self.set_auto_donate(from, target_ship, amount) {
                return AutoDonateOutcome::RefusedGift;
            }
            changed = AutoDonateChange::Set;
            c = from;
        }
        // ── donation-confidence leadership check (FedSrv.CPP:5560-5658) ──
        let csid = self.cfg.players[c].side;
        let leader = match self.side(csid) {
            Some(s) if s.leader != NA => s.leader,
            _ => return AutoDonateOutcome::Ok(changed),
        };
        // The leader must be a live player (LeaderShip, Server.Economy.cs).
        if self.player_by_ship(leader).is_none() {
            return AutoDonateOutcome::Ok(changed);
        }
        if self.cfg.players[c].donate_to == leader {
            return AutoDonateOutcome::Ok(changed);
        }
        let mut c_leader = 0i32;
        let mut c_other = 0i32;
        for i in 0..self.cfg.player_count {
            if self.cfg.players[i].side != csid {
                continue;
            }
            let t = self.cfg.players[i].donate_to;
            if t == NA {
                continue;
            }
            if t == leader {
                c_leader += 1;
            } else {
                c_other += 1;
            }
        }
        if c_leader < c_other {
            // PickNewLeader (FedSrv.CPP:13981-14024): first ship to strictly
            // exceed maxVotes wins; donations at the current leader are
            // ignored.
            let mut max_votes = c_leader;
            let mut best: i16 = NA;
            for i in 0..self.cfg.player_count {
                if self.cfg.players[i].side != csid {
                    continue;
                }
                let t = self.cfg.players[i].donate_to;
                if t == NA || t == leader {
                    continue;
                }
                // Count votes for t among non-leader-pointing donations.
                let mut votes = 0i32;
                for j in 0..self.cfg.player_count {
                    if self.cfg.players[j].side == csid && self.cfg.players[j].donate_to == t {
                        votes += 1;
                    }
                }
                if votes > max_votes {
                    max_votes = votes;
                    best = t;
                }
            }
            if best != NA && best != leader {
                self.set_leader(csid, best);
                return AutoDonateOutcome::LeaderPassed { to: best };
            }
        }
        AutoDonateOutcome::Ok(changed)
    }

    /// `Server.BroadcastSideAttributeChange` (FedSrv.CPP:11313-11318):
    /// announce the side's post-change attribute set to the whole mission,
    /// unconditional. Reached from the development-completion flow and (in
    /// this tape) from the scripted mid-sequence attribute change.
    pub fn broadcast_side_attributes(&mut self, side: i16) {
        let ga = match self.side(side) {
            Some(s) => s.ga,
            None => return,
        };
        let m = SideAttributeChange {
            side_id: side,
            gas_attributes: ga,
        };
        self.encode(&m);
        self.send_mission(SideAttributeChange::FIXED_SIZE);
    }

    /// `SetAutoDonate` (fsship.cpp:1293-1352): the cycle resolution, the
    /// optional one-time gift and the `AUTODONATE(116)` broadcast.
    fn set_auto_donate(&mut self, donor: usize, target: Option<i16>, amount: i32) -> bool {
        // fsship.cpp validation: a negative amount, or a positive gift the
        // donor cannot cover (or a negative wallet), refuses.
        let dw = self.cfg.players[donor].wallet;
        if amount < 0 || (amount > 0 && (dw < amount || dw < 0)) {
            return false;
        }
        let mut clear_target: Option<usize> = None;
        let mut resolved: Option<i16> = None;
        if let Some(t_ship) = target {
            let Some(t) = self.player_by_ship(t_ship).filter(|&t| t != donor) else {
                return false; // unresolvable target — the C# LiveOf(null) path
            };
            let target_donates_to = self.cfg.players[t].donate_to;
            if target_donates_to == NA {
                resolved = Some(t_ship);
            } else {
                match self.player_by_ship(target_donates_to) {
                    // They already donate to US — stop that first, then donate
                    // to them anyway (fsship.cpp:1313-1321).
                    Some(new_t)
                        if self.cfg.players[new_t].ship_id == self.cfg.players[donor].ship_id =>
                    {
                        clear_target = Some(t);
                        resolved = Some(t_ship);
                    }
                    // Chain resolution (fsship.cpp:1322-1326).
                    _ => resolved = Some(target_donates_to),
                }
            }
            if amount != 0 {
                // fsship.cpp:1336-1338 — the gift moves only when the resolved
                // receiver is a live player; an unresolvable receiver skips the
                // transfer silently (the C# `LiveOf(null)` path), it does not
                // refuse.
                if let Some(r) = resolved.and_then(|s| self.player_by_ship(s)) {
                    if self.cfg.players[r].ship_id == self.cfg.players[donor].ship_id
                        || self.cfg.players[r].wallet < 0
                        || self.cfg.players[r].wallet as i64 + amount as i64 > i32::MAX as i64
                    {
                        return false;
                    }
                    self.cfg.players[r].wallet = self.cfg.players[r].wallet.wrapping_add(amount);
                    self.cfg.players[donor].wallet =
                        self.cfg.players[donor].wallet.wrapping_sub(amount);
                }
            }
        }
        if let Some(ct) = clear_target {
            self.cfg.players[ct].donate_to = NA;
        }
        let donor_side = self.cfg.players[donor].side;
        self.cfg.players[donor].donate_to = resolved.unwrap_or(NA);
        // fsship.cpp:1350-1352 — AUTODONATE(116) to the donor's side group.
        let m = AutoDonateUpdate {
            sid_donate_by: self.cfg.players[donor].ship_id,
            sid_donate_to: resolved.unwrap_or(NA),
            amount,
        };
        self.encode(&m);
        self.send_side_group(donor_side, AutoDonateUpdate::FIXED_SIZE);
        true
    }

    /// `SetLeader` (fsmission.cpp:1533-1553): wing 0 + side-group SET_WINGID(
    /// 106), then SET_TEAM_LEADER(121) whole-mission. The command-time score
    /// bookkeeping (TransferCommandTime, fsmission.cpp:1470,1480) is inert
    /// under a constant sim clock (no wall-clock moves on the tape) and is
    /// deliberately not modelled — reported in the receipt.
    fn set_leader(&mut self, side: i16, new_leader: i16) {
        if let Some(s) = self.side_mut(side) {
            s.leader = new_leader;
        }
        let m = SetWingId {
            ship_id: new_leader,
            wing_id: 0,
            b_commanded: true,
        };
        self.encode(&m);
        self.send_side_group(side, SetWingId::FIXED_SIZE);
        let m = SetTeamLeader {
            side_id: side,
            ship_id: new_leader,
        };
        self.encode(&m);
        self.send_mission(SetTeamLeader::FIXED_SIZE);
    }

    // ── FM_CS_REQUEST_MONEY(182) — FedSrv.CPP:5361-5406 / P199 ─────────────

    /// The money request (`HandleRequestMoney`): **never transfers money** —
    /// it forwards the request (with `shipidRequest` filled in) to exactly one
    /// recipient: the sender's auto-donate target when their wallet covers the
    /// amount, else the richest OTHER same-side teammate (native's `>` scan
    /// from `moneyMax = amount - 1`, ties resolve to the first). No recipient
    /// → silently dropped (FedSrv.CPP:5398 has no else). The chat-budget
    /// charge (FedSrv.CPP:5370) is asserted never to bite on the tape (the
    /// C# driver counts charges against the live budget).
    pub fn request_money(&mut self, from: usize, amount: i32, hid_for: i16) -> RequestMoneyOutcome {
        if !self.started {
            return RequestMoneyOutcome::RefusedStage; // FedSrv.CPP:5363-5364
        }
        let Some(p) = self.player(from) else {
            return RequestMoneyOutcome::RefusedNoPlayer;
        };
        let (side_id, ship_id) = (p.side, p.ship_id);
        if amount <= 0 {
            // Softened TrapHackBoot (FedSrv.CPP:5368) — log-and-ignore.
            return RequestMoneyOutcome::RefusedNonPositive;
        }
        // Resolve the recipient (FedSrv.CPP:5377-5395).
        let mut recipient: Option<usize> = None;
        let ad = p.donate_to;
        if ad != NA
            && let Some(&a) = self.player_by_ship(ad).as_ref()
            && self.cfg.players[a].wallet >= amount
        {
            recipient = Some(a);
        }
        if recipient.is_none() {
            // The richest OTHER teammate, EXCLUDING the sender; the too-poor
            // auto-donate target is kept only when nobody else beats amount-1
            // (the recipient stays None then — the target holds < amount).
            let mut money_max = amount - 1;
            let mut richest: Option<usize> = None;
            for i in 0..self.cfg.player_count {
                if self.cfg.players[i].side != side_id || i == from {
                    continue;
                }
                let w = self.cfg.players[i].wallet;
                if w > money_max {
                    money_max = w;
                    richest = Some(i);
                }
            }
            recipient = richest;
        }
        let Some(r) = recipient else {
            // FedSrv.CPP:5398 — silently dropped: no reply, no error.
            return RequestMoneyOutcome::DroppedNoRecipient;
        };
        let m = RequestMoney {
            amount,
            ship_id_request: ship_id,
            hid_for,
        };
        self.encode(&m);
        self.send_player(r, RequestMoney::FIXED_SIZE);
        RequestMoneyOutcome::Forwarded {
            to: self.cfg.players[r].ship_id,
        }
    }
}

/// The payday outcome tokens (mirrors the C# `OnPayday` branches).
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum PaydayOutcome {
    /// fsmission.cpp:1780 — a zero amount is a no-op.
    Zero,
    /// fsmission.cpp:2298-2299 — zero players: keep the treasury.
    NoPlayers,
    /// fsmission.cpp:2301 — delta ≤ 0: nothing to pay.
    NoDelta,
    NoSide,
    Paid {
        delta: i32,
        count: i32,
    },
}

/// One payday accrual + payout event (Mission.cs payday block).
#[derive(Debug, Clone, Copy)]
pub struct PaydayEvent {
    pub side: i16,
    pub income: i64,
    pub outcome: PaydayOutcome,
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum BucketDonateOutcome {
    Ok { spent: i64 },
    RefusedStage,
    RefusedNoPlayer,
    RefusedNoSide,
    RefusedNoBucket,
    RefusedNegative,
    RefusedFunds,
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum PlayerDonateOutcome {
    OkTransfer,
    Echo,
    RefusedStage,
    RefusedNoPlayer,
    RefusedNonPositive,
    RefusedFunds,
    RefusedSelf,
    RefusedOverflow,
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum AutoDonateChange {
    Set,
    ToggleOn { to: i16 },
    ToggleOff,
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum AutoDonateOutcome {
    Ok(AutoDonateChange),
    RefusedStage,
    RefusedNoPlayer,
    RefusedAmount,
    RefusedNotLeader,
    RefusedNoTarget,
    RefusedGift,
    LeaderPassed { to: i16 },
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub enum RequestMoneyOutcome {
    Forwarded { to: i16 },
    RefusedStage,
    RefusedNoPlayer,
    RefusedNonPositive,
    DroppedNoRecipient,
}

/// The fixed-size encode surface the engine borrows from the schema
/// declarations (the generated `encode` methods satisfy it).
pub trait EncodeMsg {
    const FIXED_SIZE: usize;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError>;
}

impl EncodeMsg for Payday {
    const FIXED_SIZE: usize = Payday::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        Payday::encode(self, out)
    }
}
impl EncodeMsg for MoneyChange {
    const FIXED_SIZE: usize = MoneyChange::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        MoneyChange::encode(self, out)
    }
}
impl EncodeMsg for BucketStatus {
    const FIXED_SIZE: usize = BucketStatus::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        BucketStatus::encode(self, out)
    }
}
impl EncodeMsg for AutoDonateUpdate {
    const FIXED_SIZE: usize = AutoDonateUpdate::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        AutoDonateUpdate::encode(self, out)
    }
}
impl EncodeMsg for RequestMoney {
    const FIXED_SIZE: usize = RequestMoney::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        RequestMoney::encode(self, out)
    }
}
impl EncodeMsg for DevCompleted {
    const FIXED_SIZE: usize = DevCompleted::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        DevCompleted::encode(self, out)
    }
}
impl EncodeMsg for SideTechChange {
    const FIXED_SIZE: usize = SideTechChange::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        SideTechChange::encode(self, out)
    }
}
impl EncodeMsg for SideAttributeChange {
    const FIXED_SIZE: usize = SideAttributeChange::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        SideAttributeChange::encode(self, out)
    }
}
impl EncodeMsg for SetWingId {
    const FIXED_SIZE: usize = SetWingId::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        SetWingId::encode(self, out)
    }
}
impl EncodeMsg for SetTeamLeader {
    const FIXED_SIZE: usize = SetTeamLeader::FIXED_SIZE;
    fn encode(&self, out: &mut [u8]) -> Result<usize, crate::wire::schema::SchemaError> {
        SetTeamLeader::encode(self, out)
    }
}
