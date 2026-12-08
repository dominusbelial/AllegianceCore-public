//! Ship.SetCommand / CommandSlots.cs. Native Igc/shipIGC.h:721-790;
//! C# training-only four-slot lifetime/cascade is an explicit port policy.
use super::native::Waypoints;

pub type CommandId = i16;
pub const DO_NOTHING: i16 = -3;
pub const NONE: i16 = -1;
pub const DEFAULT: i16 = 0;
pub const ATTACK: i16 = 1;
pub const CAPTURE: i16 = 2;
pub const DEFEND: i16 = 3;
pub const PICKUP: i16 = 4;
pub const GOTO: i16 = 5;
pub const REPAIR: i16 = 6;
pub const JOIN: i16 = 7;
pub const MINE: i16 = 8;
pub const BUILD: i16 = 9;
pub const QUEUED: usize = 0;
pub const ACCEPTED: usize = 1;
pub const CURRENT: usize = 2;
pub const PLAN: usize = 3;
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Type {
    Ship,
    Station,
    Asteroid,
    Warp,
    Buoy,
    Probe,
    Mine,
    Treasure,
}
impl Type {
    pub fn object_type(self) -> i16 {
        match self {
            Self::Ship => 0,
            Self::Station => 1,
            Self::Mine => 3,
            Self::Probe => 4,
            Self::Asteroid => 5,
            Self::Warp => 7,
            Self::Treasure => 8,
            Self::Buoy => 9,
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Reference {
    pub handle: u64,
    pub kind: Type,
    pub wire_id: i16,
}
fn same(a: Option<Reference>, b: Option<Reference>) -> bool {
    match (a, b) {
        (None, None) => true,
        (Some(a), Some(b)) => a.handle == b.handle || a.kind == b.kind && a.wire_id == b.wire_id,
        _ => false,
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Command {
    pub target: Option<Reference>,
    pub id: CommandId,
}
impl Default for Command {
    fn default() -> Self {
        Self {
            target: None,
            id: NONE,
        }
    }
}
pub trait Site {
    fn consumer(&mut self, _slots: &mut Slots, _target: Reference, _add: bool) {}
    fn changed(&mut self, _slots: &mut Slots, _slot: usize, _command: Command) {}
    /// Translate the canonical plan into the owner's typed execution goals.
    /// It runs even on an identical plan write, before DronePlanChanged.
    fn reset_plan(&mut self, _slots: &mut Slots, _command: Command) {}
}
impl Site for () {}
#[derive(Clone, Debug)]
pub struct Slots {
    pub commands: [Command; 4],
    pub training: bool,
    pub npc: bool,
    pub pilot: u8,
    pub autopilot: bool,
    pub missile_lock: f32,
    pub fraction: f32,
    pub fraction_last_order: f32,
    pub last_update: f64,
    pub time_ran_away: f64,
    pub running_away: bool,
    pub getting_ammo: bool,
    pub check_cooldown: i32,
    pub target_first_not_seen: Option<f64>,
    pub drilling: bool,
    pub waypoints: Waypoints,
    pub queued_wire: (i16, i16),
    pub accepted_wire: (i16, i16),
    holds: u8,
}
impl Default for Slots {
    fn default() -> Self {
        Self {
            commands: [Command::default(); 4],
            training: false,
            npc: false,
            pilot: 10,
            autopilot: false,
            missile_lock: 0.0,
            fraction: 1.0,
            fraction_last_order: 1.0,
            last_update: 0.0,
            time_ran_away: 0.0,
            running_away: false,
            getting_ammo: false,
            check_cooldown: 0,
            target_first_not_seen: None,
            drilling: false,
            waypoints: Waypoints::default(),
            queued_wire: (-1, -1),
            accepted_wire: (-1, -1),
            holds: 0,
        }
    }
}
impl Slots {
    /// The quiet typed-goal setters and canonical plan writes share the same
    /// C# DronePlanChanged latches (shipIGC.h:749-763).
    pub fn plan_changed(&mut self) {
        if !self.npc {
            return;
        }
        self.check_cooldown = 0;
        self.target_first_not_seen = None;
        self.fraction_last_order = self.fraction;
        self.time_ran_away = self.last_update;
        self.running_away = false;
        self.getting_ammo = false;
    }
    /// Direct model-valued slot property: preserve command id and stay silent.
    /// Used by typed goal setters as well as by SetCommand. Acquire/release
    /// observes the OLD command id, before SetCommand assigns the replacement.
    pub fn replace_target(&mut self, slot: usize, target: Option<Reference>, site: &mut impl Site) {
        if slot > PLAN {
            return;
        }
        let old = self.commands[slot].target;
        if slot == CURRENT && !same(old, target) {
            self.missile_lock = 0.0;
        }
        self.commands[slot].target = target;
        if old.map(|t| t.handle) == target.map(|t| t.handle) {
            return;
        }
        let held = self.holds & (1 << slot) != 0;
        self.holds &= !(1 << slot);
        if self.training
            && let Some(t) = target
            && t.kind == Type::Buoy
        {
            site.consumer(self, t, true);
            self.holds |= 1 << slot;
        }
        if held {
            site.consumer(self, old.unwrap(), false);
        }
    }
    /// No legality check is hidden in SetCommand; dispatch owns acceptance.
    /// Multiplayer queued/plan writes are intentionally ignored by C#.
    pub fn set(&mut self, slot: usize, command: Command, site: &mut impl Site) {
        if slot > PLAN || !self.training && (slot == QUEUED || slot == PLAN) {
            return;
        }
        let old = self.commands[slot];
        self.replace_target(slot, command.target, site);
        self.commands[slot].id = command.id;
        let wire = command
            .target
            .map_or((-1, -1), |t| (t.kind.object_type(), t.wire_id));
        if slot == QUEUED {
            self.queued_wire = wire;
        }
        if slot == ACCEPTED {
            self.accepted_wire = wire;
        }
        if slot == ACCEPTED && self.training && self.autopilot && self.pilot < 10 {
            self.set(CURRENT, command, site);
            self.set(PLAN, command, site);
        } else if slot == PLAN {
            if self.pilot < 10 {
                self.drilling = false;
            }
            site.reset_plan(self, command);
            self.waypoints.reset();
            // Ship.DronePlanChanged is IsNpc-gated, including CheatPlayer NPCs.
            self.plan_changed();
            if self.pilot < 10 {
                self.drilling = false;
            }
        }
        if matches!(slot, ACCEPTED | CURRENT)
            && (old.id != command.id || !same(old.target, command.target))
        {
            site.changed(self, slot, command);
        }
    }
    pub fn set_autopilot(&mut self, value: bool, site: &mut impl Site) {
        self.autopilot = value;
        if self.training {
            self.set(
                PLAN,
                if value {
                    self.commands[CURRENT]
                } else {
                    Command::default()
                },
                site,
            );
        }
    }
    /// Completion is reference-based, unlike changed-event wire identity.
    /// shipIGC.cpp:2795-2807; unrelated retained accepted/queued slots survive.
    pub fn complete(&mut self, handle: u64, site: &mut impl Site) {
        if !self.training {
            return;
        }
        for slot in [QUEUED, ACCEPTED, CURRENT, PLAN] {
            if self.commands[slot]
                .target
                .is_some_and(|t| t.handle == handle)
            {
                self.set(slot, Command::default(), site);
            }
        }
    }
    /// WinTrek/trekigc.cpp:2773-2785, only the training player's cluster buoys.
    pub fn arrive(
        &mut self,
        cluster: i16,
        is_player: bool,
        mut buoy_cluster: impl FnMut(Reference) -> Option<(i16, bool)>,
        site: &mut impl Site,
    ) {
        if !self.training || !is_player {
            return;
        }
        for slot in [QUEUED, ACCEPTED, CURRENT, PLAN] {
            if self.commands[slot]
                .target
                .and_then(&mut buoy_cluster)
                .is_some_and(|(c, is_cluster)| is_cluster && c == cluster)
            {
                self.set(slot, Command::default(), site);
            }
        }
    }
    pub fn retire(&mut self, site: &mut impl Site) {
        if self.training {
            for slot in [QUEUED, ACCEPTED, CURRENT, PLAN] {
                self.set(slot, Command::default(), site);
            }
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Pilot {
    pub id: u64,
    pub mission: u64,
    pub pilot: u8,
    pub parent: bool,
    pub building: bool,
    pub drilling: bool,
    pub capabilities: i16,
    pub builder_mask: Option<i16>,
}
/// Preserve actual C# argument shapes: EquipmentTarget wrappers are different
/// from DataStationIGC/Asteroid/GotoOrder passed to IsLegalCommand.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Shape {
    Ship,
    StationData,
    Asteroid,
    GotoOrder,
    LayerBuild,
    Model,
}
#[derive(Clone, Copy, Debug)]
pub struct LegalTarget {
    pub id: u64,
    pub mission: u64,
    pub kind: Type,
    pub shape: Shape,
    pub friendly: bool,
    pub pilot: u8,
    pub in_space: bool,
    pub capabilities: i16,
    pub asteroid_mask: i16,
    pub can_mine: bool,
}
/// Ship.IsLegalCommand, native shipIGC.h:1604-1721. This table deliberately
/// does not invent a universal death/cloak/sector gate: movement's Present and
/// combat validation have different rules. H56 uses dispatch_legal instead.
pub fn legal(p: Pilot, cid: i16, t: Option<LegalTarget>) -> bool {
    let Some(t) = t else {
        return cid == DO_NOTHING;
    };
    if p.building
        || p.pilot == 6 && p.drilling
        || t.shape == Shape::Ship && (t.id == p.id || t.mission != p.mission)
    {
        return cid == DO_NOTHING;
    }
    let friendly = matches!(t.shape, Shape::Ship | Shape::StationData) && t.friendly;
    match cid {
        NONE => false,
        DEFAULT | GOTO => p.pilot >= 10 || t.shape != Shape::StationData || friendly,
        ATTACK => {
            (p.pilot == 2 || p.pilot >= 10)
                && !matches!(t.shape, Shape::GotoOrder | Shape::LayerBuild)
                && !friendly
                && (t.shape != Shape::Ship || t.pilot == 0 || t.in_space)
        }
        CAPTURE => p.pilot >= 10 && t.shape == Shape::StationData && !friendly,
        DEFEND => p.pilot == 2 || p.pilot >= 10,
        PICKUP => {
            (p.pilot == 2 || p.pilot >= 10)
                && !p.parent
                && t.shape == Shape::Ship
                && rescue_pair(p.capabilities, t.capabilities)
        }
        REPAIR => {
            (p.pilot == 2 || p.pilot >= 10)
                && matches!(t.shape, Shape::Ship | Shape::StationData)
                && friendly
        }
        JOIN => t.shape == Shape::Ship,
        BUILD => {
            if p.pilot == 5 {
                t.shape == Shape::LayerBuild
            } else {
                p.pilot == 6
                    && t.shape == Shape::Asteroid
                    && p.builder_mask
                        .is_some_and(|mask| t.asteroid_mask & mask != 0)
            }
        }
        MINE => p.pilot == 0 && t.shape == Shape::Asteroid && t.can_mine,
        _ => false,
    }
}
fn rescue_pair(a: i16, b: i16) -> bool {
    b & 4 != 0 && a & 2 != 0 || b & 2 != 0 && a & 4 != 0
}
/// Server.ShipCommands.cs:1890-1980, native shipIGC.h:1604-1721. Kept
/// separate from the typed simulation table: production C# differs on wrappers,
/// Pickup non-ships, Build targets and missing Capture. H56 owns the handler.
pub fn dispatch_legal(p: Pilot, cid: i16, t: Option<LegalTarget>) -> bool {
    let Some(t) = t else {
        return cid == DO_NOTHING;
    };
    if t.shape == Shape::Ship && (t.id == p.id || t.mission != p.mission) {
        return cid == DO_NOTHING;
    }
    let combat = p.pilot == 2 || p.pilot >= 10;
    match cid {
        NONE => false,
        DEFAULT | GOTO => p.pilot >= 10 || t.kind != Type::Station || t.friendly,
        ATTACK => {
            combat
                && !matches!(t.kind, Type::Warp | Type::Treasure)
                && !t.friendly
                && (t.kind != Type::Ship || t.pilot == 0 || t.in_space)
        }
        DEFEND => combat,
        PICKUP => {
            combat
                && !p.parent
                && if t.kind == Type::Ship {
                    rescue_pair(p.capabilities, t.capabilities)
                } else {
                    t.kind != Type::Treasure
                }
        }
        REPAIR => combat && matches!(t.kind, Type::Ship | Type::Station) && t.friendly,
        JOIN => t.kind == Type::Ship,
        BUILD => {
            p.pilot == 5 && matches!(t.kind, Type::Buoy | Type::Warp)
                || p.pilot == 6
                    && t.kind == Type::Asteroid
                    && p.builder_mask
                        .is_some_and(|mask| t.asteroid_mask & mask != 0)
        }
        MINE => p.pilot == 0 && t.kind == Type::Asteroid && t.can_mine,
        _ => false,
    }
}
/// Server.GetDefaultOrder, shipIGC.h:2071-2160. C# deliberately subsumes
/// native pickup/carrier refinements in the Wingman friendly->Defend rule.
pub fn default_order(p: Pilot, t: Option<LegalTarget>) -> i16 {
    let Some(t) = t else {
        return GOTO;
    };
    match p.pilot {
        0 if t.kind == Type::Asteroid && t.can_mine => MINE,
        6 if t.kind == Type::Asteroid
            && p.builder_mask.is_some_and(|m| t.asteroid_mask & m != 0) =>
        {
            BUILD
        }
        5 if matches!(t.kind, Type::Buoy | Type::Warp) => BUILD,
        2 if t.friendly => DEFEND,
        _ => GOTO,
    }
}

/// Real-player queued orders (P424/P457/P761). Native client ownership in
/// WinTrek.cpp:10583-10727 becomes a server timer and >=15-second test in C#.
/// H56 performs authority/echo checks and projects the returned update.
#[derive(Clone, Copy, Debug, Default)]
pub struct PlayerQueue {
    pub queued_at: f64,
    pub wing: u8,
}
impl PlayerQueue {
    pub fn queue(
        &mut self,
        slots: &mut Slots,
        command: Command,
        wire: (i16, i16),
        now: f64,
        live_peer: bool,
    ) -> bool {
        self.queue_with_site(slots, command, wire, now, live_peer, &mut ())
    }
    pub fn queue_with_site(
        &mut self,
        slots: &mut Slots,
        command: Command,
        wire: (i16, i16),
        now: f64,
        live_peer: bool,
        site: &mut impl Site,
    ) -> bool {
        if slots.npc || !live_peer || command.id == NONE {
            return false;
        }
        slots.commands[QUEUED].id = command.id;
        slots.replace_target(QUEUED, command.target, site);
        slots.queued_wire = command
            .target
            .map_or(wire, |t| (t.kind.object_type(), t.wire_id));
        self.queued_at = now;
        true
    }
    pub fn clear(&mut self, slots: &mut Slots) {
        self.clear_with_site(slots, &mut ());
    }
    pub fn clear_with_site(&mut self, slots: &mut Slots, site: &mut impl Site) {
        slots.commands[QUEUED].id = NONE;
        slots.replace_target(QUEUED, None, site);
        slots.queued_wire = (-1, -1);
        self.queued_at = 0.0;
    }
    /// C# accept does NOT call SetCommand or enable autopilot; it directly
    /// promotes the retained target/wire triple. Join only changes wing.
    pub fn respond(&mut self, slots: &mut Slots, echo: i16, leader_wing: Option<u8>) -> bool {
        self.respond_with_site(slots, echo, leader_wing, &mut ())
    }
    pub fn respond_with_site(
        &mut self,
        slots: &mut Slots,
        echo: i16,
        leader_wing: Option<u8>,
        site: &mut impl Site,
    ) -> bool {
        let q = slots.commands[QUEUED];
        if q.id == NONE {
            return false;
        }
        if echo == NONE {
            self.clear_with_site(slots, site);
            return true;
        }
        if echo != q.id {
            return false;
        }
        if q.id == JOIN
            && q.target.is_some_and(|t| t.kind == Type::Ship)
            && let Some(wing) = leader_wing
        {
            self.wing = wing;
            self.clear_with_site(slots, site);
            return true;
        }
        slots.commands[ACCEPTED].id = q.id;
        slots.replace_target(ACCEPTED, q.target, site);
        slots.accepted_wire = slots.queued_wire;
        self.clear_with_site(slots, site);
        true
    }
    pub fn expire(&mut self, slots: &mut Slots, now: f64) -> bool {
        self.expire_with_site(slots, now, &mut ())
    }
    pub fn expire_with_site(&mut self, slots: &mut Slots, now: f64, site: &mut impl Site) -> bool {
        if !slots.training && slots.commands[QUEUED].id != NONE && now - self.queued_at >= 15.0 {
            self.clear_with_site(slots, site);
            true
        } else {
            false
        }
    }
}
