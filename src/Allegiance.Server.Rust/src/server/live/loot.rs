//! H47 remainder: the dead-ship loot drop at the host death callback and the
//! own-side flag secure at the dock callback. C# `Server.Combat.cs:2228-2351`
//! (`DropKillShipLoot`, native `FedSrv.CPP:11686-11762`) and
//! `Server.Combat.cs:3087-3121` (`OnShipDocked` flag leg, native
//! `FedSrv.CPP:13111-13159`). Every roll/geometry rule stays in H47's
//! `sim::treasure`; this adapter only lends the canonical ships, the mission
//! object allocator and the one process RNG.
use super::*;
use crate::{data::core_parts::PartTail, sim::treasure as t};

impl State {
    /// Server.Combat.cs:2228-2243: only a ROOT ship rolls an independent loot
    /// drop (native's `pshipParent == NULL` guard, FedSrv.CPP:11644). The
    /// dying ship's parts/ammo/fuel are still intact here because the kill
    /// callback is raised before any death path clears them.
    pub(super) fn kill_drops(&mut self, victim: u64, now: f64) {
        // Snapshot the dying ship's loot-relevant state first: the drop
        // callbacks mutate the world and its RNG while the walk continues.
        let Some((parent, sector, parts, ammo, fuel, position, velocity, hull_length)) =
            self.ships.ship(victim).map(|ship| {
                (
                    ship.parent,
                    ship.sector,
                    ship.equipment
                        .parts
                        .iter()
                        .map(|p| (p.part_id, p.amount))
                        .collect::<Vec<_>>(),
                    ship.equipment.ammo,
                    ship.equipment.fuel,
                    ship.position,
                    ship.equipment.kinematics.velocity,
                    ship.equipment.hull.length.value(),
                )
            })
        else {
            return;
        };
        if parent.is_some() {
            return;
        }
        let Some(sector) = sector else {
            return;
        };
        let Some(si) = self.ships.sectors.iter().position(|s| s.0 == sector) else {
            return;
        };
        // Server.Combat.cs:2252: wire creation epoch in simulation milliseconds.
        let time0 = (now * 1000.0) as u32;
        // (1) PARTS — one 1-in-5 roll per still-mounted part in mount order
        // (FedSrv.CPP:11686-11696); the roll's treasure carries the part's own
        // mounted amount (Server.Combat.cs:2274 passes `part.Amount` to the
        // type+quantity overload, not the consumable-only overload).
        for (part_id, amount) in parts {
            if self.random.next_range(0, 5).expect("in-range loot roll") == 0 {
                self.drop_loot(victim, part_id, amount, si, sector, now, time0, 60.0);
            }
        }
        // (2) AMMO — 1-in-5 while any remains, then the pool is zeroed either
        // way (FedSrv.CPP:11699-11713). The dropped part type is the mission's
        // ammo pack (c_packAmmo); the drop is 30 s.
        let ammo_pack = if ammo > 0 { self.pack_part(0) } else { None };
        if let Some(part) = ammo_pack
            && self.random.next_range(0, 5).expect("in-range loot roll") == 0
        {
            self.drop_loot(victim, part, ammo, si, sector, now, time0, 30.0);
        }
        if ammo > 0
            && let Some(ship) = self.ships.ship_mut(victim)
        {
            ship.equipment.set_ammo(0);
        }
        // (3) FUEL — mirrors ammo with c_packFuel and a short cast
        // (FedSrv.CPP:11714-11728); the pool is zeroed either way.
        let fuel_pack = if fuel > 0.0 { self.pack_part(1) } else { None };
        if let Some(part) = fuel_pack
            && self.random.next_range(0, 5).expect("in-range loot roll") == 0
        {
            self.drop_loot(victim, part, fuel as i16, si, sector, now, time0, 30.0);
        }
        if let Some(ship) = self.ships.ship_mut(victim) {
            ship.equipment.set_fuel(0.0);
        }
        // (4) FLAG — a carried flag is jettisoned where the ship died unless
        // the position is outside the universe radius (FedSrv.CPP:11730-11762).
        let Some(actor) = self.actors.iter_mut().find(|a| a.identity == victim) else {
            return;
        };
        let Some(sid) = actor.treasure.flag.take() else {
            return;
        };
        if self.outside_universe(position) {
            // The respawn-at-home-base leg belongs to the host's flag pedestal
            // path (Server.Combat.cs:2387-2430) and is not composed here.
            return;
        }
        let created = t::create_flag_treasure(
            sid,
            position,
            velocity,
            hull_length,
            si,
            sector,
            now,
            time0,
            0,
            &mut self.random,
        );
        self.place_treasure(si, created);
    }

    /// One shared drop geometry: `p0 = position + (0.5·Length + 10)·direction`,
    /// `v0 = direction·dv + velocity` (Ship.cs:4659-4700; FedSrv.CPP:4329-4335).
    #[allow(clippy::too_many_arguments)]
    fn drop_loot(
        &mut self,
        victim: u64,
        sid: i16,
        amount: i16,
        sector_index: usize,
        sector: i16,
        now: f64,
        time0: u32,
        lifespan: f32,
    ) {
        let Some(ship) = self.ships.ship(victim) else {
            return;
        };
        let (position, velocity, hull_length) = (
            ship.position,
            ship.equipment.kinematics.velocity,
            ship.equipment.hull.length.value(),
        );
        let created = t::drop_treasure(
            sid,
            t::CODE_PART,
            amount,
            position,
            velocity,
            hull_length,
            100.0,
            lifespan,
            sector_index,
            sector,
            now,
            time0,
            0,
            &mut self.random,
        );
        self.place_treasure(sector_index, created);
    }

    /// The mission's ammo (0) or fuel (1) pack part type: C# walks
    /// `PartTypes.Values` and takes the first matching `Pack` row
    /// (Server.Combat.cs:2287-2291,2307-2311).
    fn pack_part(&self, pack_type: u8) -> Option<i16> {
        self.core
            .base
            .parts
            .rows()
            .iter()
            .find(|p| matches!(&p.type_, PartTail::Pack(k) if k.pack_type == pack_type))
            .map(|p| p.part_id)
    }

    /// Server.Combat.cs:2362-2371: `p.x² + p.y² + p.z²/lm² > (1.5·radius)²`
    /// with float constants 0 (`LensMultiplier`) and 1 (`RadiusUniverse`);
    /// missing or non-positive constants answer "inside".
    pub(super) fn outside_universe(&self, p: Vector) -> bool {
        let fc = &self.core.base.constants.float_constants;
        if fc.len() <= 1 {
            return false;
        }
        let (lm, radius) = (fc[0].value(), fc[1].value());
        if lm <= 0.0 || radius <= 0.0 {
            return false;
        }
        let r = 1.5 * radius;
        p.0[0] * p.0[0] + p.0[1] * p.0[1] + p.0[2] * p.0[2] / (lm * lm) > r * r
    }
}
