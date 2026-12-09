//! Drone/constructor chatter SoundIDs and stems — DroneChatterCue.cs (native
//! Igc/sounds.h enum from 1001) plus the shared-voice-catalog SalNoAmmoSound
//! (Ship.cs:8465). The server broadcasts these as team chat carrying the
//! SoundID as the wire VoiceOver; the client resolves the id to a clip.
//! Zero steady-state allocation: a cue is a Copy struct with a static line
//! template and an optional target handle; only the host's broadcaster (or a
//! test) formats the text.
/// droneEnemyOnScopeSound (sounds.h:376).
pub const ENEMY_ON_SCOPE: i16 = 1323;
/// droneTooMuchDamageSound (sounds.h:380).
pub const TOO_MUCH_DAMAGE: i16 = 1327;
/// droneWhereToSound (sounds.h:381).
pub const WHERE_TO: i16 = 1328;
/// droneComingHomeEmptySound (sounds.h:382).
pub const COMING_HOME_EMPTY: i16 = 1329;
/// droneWhereToLayMinefieldSound (sounds.h:384).
pub const WHERE_TO_LAY_MINEFIELD: i16 = 1331;
/// droneWhereToLayTowerSound (sounds.h:385).
pub const WHERE_TO_LAY_TOWER: i16 = 1332;
/// droneInTransitSound (sounds.h:390; Ship.NpcUpdates.cs:15).
pub const IN_TRANSIT: i16 = 1337;
/// droneTooCrowdedSound (sounds.h:395).
pub const TOO_CROWDED: i16 = 1342;
/// constructorRunningSound (sounds.h:396).
pub const CONSTRUCTOR_RUNNING: i16 = 1343;
/// salNoAmmoSound — shared native voice catalog, NOT the drone family
/// (Ship.cs:8465; the resupply plea).
pub const SAL_NO_AMMO: i16 = 1396;
/// The support-job chatter lines. Each maps 1:1 to a C# SendDroneChat call;
/// `{0}` is the target ship id where the native interpolates one.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Line {
    /// Ship.NpcUpdates.cs:181 — priority interruption: "Attacking {id}".
    Attacking,
    /// Ship.NpcUpdates.cs:326 — range-state switch: "Switching target to {id}".
    SwitchingTarget,
    /// Ship.cs:8649 — "Out of ammo, I'm getting resupplies." (no argument).
    OutOfAmmo,
}
impl Line {
    /// The native message template. Allocation-free; the host formats.
    pub fn template(self) -> &'static str {
        match self {
            Self::Attacking => "Attacking {0}",
            Self::SwitchingTarget => "Switching target to {0}",
            Self::OutOfAmmo => "Out of ammo, I'm getting resupplies.",
        }
    }
    /// Format for a broadcaster or test (never on the steady-state path).
    pub fn text(self, target: Option<u64>) -> String {
        match (self, target) {
            (Self::Attacking, Some(id)) => format!("Attacking {id}"),
            (Self::SwitchingTarget, Some(id)) => format!("Switching target to {id}"),
            (Self::OutOfAmmo, _) => "Out of ammo, I'm getting resupplies.".to_string(),
            _ => String::new(),
        }
    }
}
/// One emitted cue: sound id + line + optional target handle.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Chat {
    pub sound: i16,
    pub line: Line,
    pub target: Option<u64>,
}
/// DroneChatterCue.Resolve — the audio stem for a drone-family SoundID, or
/// None when the id is outside this family (other families use the shared
/// native voice catalog; salNoAmmoSound is one of those).
pub fn resolve(sound: i16) -> Option<&'static str> {
    Some(match sound {
        ENEMY_ON_SCOPE => "vo_miner_enemyonscope",
        TOO_MUCH_DAMAGE => "vo_miner_dontgetpaid",
        WHERE_TO => "vo_request_miner",
        COMING_HOME_EMPTY => "vo_sal_minerpartial",
        WHERE_TO_LAY_MINEFIELD => "vo_request_minefield",
        WHERE_TO_LAY_TOWER => "vo_request_tower",
        IN_TRANSIT => "vo_miner_intransit",
        TOO_CROWDED => "vo_request_miner",
        CONSTRUCTOR_RUNNING => "vo_cover_builder",
        _ => return None,
    })
}
