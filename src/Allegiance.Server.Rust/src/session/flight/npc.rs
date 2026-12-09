//! Remaining ORDER_CHANGE branches, FedSrv.CPP:7288-7332. Job execution
//! stays with H45/H46; dispatch owns stay/launch/return selection and replies.
use super::*;
use orders::slots;
#[derive(Clone, Copy, Debug, Default)]
pub struct NpcCommands {
    pub stay_docked: bool,
    pub accepted: orders::Command,
    pub queued: orders::Command,
}
impl FlightSession {
    pub(super) fn pickup(
        &mut self,
        i: usize,
        j: usize,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let sender = self.actors[i].ship;
        let target = self.actors[j].ship;
        let s = w.ship(sender).unwrap();
        let t = w.ship(target).unwrap();
        if !s.has(dock::LIFE_POD)
            || !t.has(dock::RESCUE)
            || t.side != s.side
            || t.station.is_some()
            || t.dead()
        {
            return Outcome::Refused;
        }
        site.pickup_target(w, target, sender);
        if !self.actors[j].orders.npc
            && let Some(peer) = self.actors[j].peer
        {
            self.queued_update(
                peer,
                orders::Command {
                    id: slots::PICKUP,
                    target: Some(slots::Reference {
                        handle: sender,
                        kind: slots::Type::Ship,
                        wire_id: self.actors[i].wire_id,
                    }),
                },
                (0, self.actors[i].wire_id),
                -1,
                site,
            );
        }
        Outcome::Accepted
    }
    pub(super) fn npc_order(
        &mut self,
        i: usize,
        j: usize,
        u: b::OrderChange,
        w: &mut dock::World,
        site: &mut impl Site,
    ) -> Outcome {
        let sender = self.actors[i].ship;
        let target = self.actors[j].ship;
        if u.command_id as i16 == slots::BUILD {
            return if site.build_order(w, sender, target, u) {
                Outcome::Accepted
            } else {
                Outcome::Refused
            };
        }
        if w.ship(target).unwrap().station.is_some() {
            let stay = u.command_id as i16 == slots::DO_NOTHING;
            self.actors[j].npc.stay_docked = stay;
            site.npc_state_changed(w, target, self.actors[j].npc);
            self.affirmative(
                i,
                j,
                if stay {
                    "Affirmative."
                } else {
                    "Affirmative. Preparing to launch."
                },
                site,
            );
            if !stay {
                if w.ship(target).unwrap().sector.is_some() {
                    site.launch_npc(w, target, self.now);
                } else {
                    let now = w.mission_time;
                    w.ship_mut(target).unwrap().set_station(None, now);
                }
            }
            return Outcome::Accepted;
        }
        self.actors[j].npc.stay_docked = true;
        self.actors[j].npc.queued = orders::Command::default();
        self.actors[j].orders.commands[slots::QUEUED].id = slots::NONE;
        site.npc_state_changed(w, target, self.actors[j].npc);
        // Carriers prefer CapLand; other drones request Repair. H45's route
        // owner resolves the mission/side/path facts in original sector order.
        let carrier = w.ship(target).unwrap().pilot_type == 9;
        let station = if carrier {
            site.nearest_npc_station(w, target, 0x1000)
                .or_else(|| site.nearest_npc_station(w, target, 0x40))
        } else {
            site.nearest_npc_station(w, target, 0x40)
        };
        if let Some(station) = station {
            self.affirmative(i, j, "Affirmative.", site);
            let s = w.ship(target).unwrap();
            let mission = s.mission;
            let side = s.side;
            let msg = chat(
                self.actors[j].wire_id,
                5,
                side.unwrap_or(-1),
                -1,
                "Heading back to base. I'll sit tight.",
            );
            for a in &self.actors {
                if let Some(peer) = a.peer
                    && w.ship(a.ship)
                        .is_some_and(|s| s.mission == mission && s.side == side)
                {
                    self.send(peer, msg.as_slice(), site);
                }
            }
            let command = orders::Command {
                target: Some(station),
                id: u.command_id as i16,
            };
            if self.actors[j].orders.training {
                self.actors[j].orders.set(
                    u.command as usize,
                    command,
                    &mut CommandSite { site, ship: target },
                );
            } else if u.command as usize == slots::ACCEPTED {
                self.actors[j].npc.accepted = command;
            } else if u.command as usize == slots::QUEUED {
                self.actors[j].npc.queued = command;
                self.actors[j].orders.commands[slots::QUEUED].id = command.id;
            }
            site.npc_state_changed(w, target, self.actors[j].npc);
        }
        Outcome::Accepted
    }
    fn affirmative(&self, i: usize, j: usize, text: &'static str, site: &mut impl Site) {
        let msg = chat(
            self.actors[j].wire_id,
            6,
            self.actors[i].wire_id,
            1178,
            text,
        );
        site.voice_event(self.actors[j].ship);
        self.send(self.actors[i].peer.unwrap(), msg.as_slice(), site);
    }
}
/// Fixed ASCII server chatter in caller-owned storage; no text conversion or
/// heap buffer is needed on an ordinary order dispatch.
struct ChatBytes {
    bytes: [u8; 128],
    len: usize,
}
impl ChatBytes {
    fn as_slice(&self) -> &[u8] {
        &self.bytes[..self.len]
    }
}
fn chat(sender: i16, target: i32, recipient: i16, voice: i16, text: &'static str) -> ChatBytes {
    let u = a::ChatMessage {
        sid_sender: sender,
        chat_target: target,
        oid_recipient: recipient,
        voice_over: voice,
        command_id: -1,
        b_object_model: false,
        oid_target: if target == 5 { 0 } else { -1 },
        ot_target: if target == 5 { 0 } else { -1 },
        message: Some(std::borrow::Cow::Borrowed(text.as_bytes())),
    };
    let mut out = ChatBytes {
        bytes: [0; 128],
        len: 0,
    };
    out.len = u.encode(&mut out.bytes).unwrap();
    out
}
struct CommandSite<'a, S: Site> {
    site: &'a mut S,
    ship: u64,
}
impl<S: Site> slots::Site for CommandSite<'_, S> {
    fn changed(&mut self, _: &mut orders::Slots, slot: usize, command: orders::Command) {
        self.site.command_changed(self.ship, slot, command);
    }
    fn consumer(&mut self, _: &mut orders::Slots, target: slots::Reference, add: bool) {
        self.site.buoy_consumer(target, add);
    }
}
