//! The career-results wire contract (P808b and its P841/P844/P855/P864/P872
//! follow-ups): the exact camelCase JSON bytes `LobbyHeartbeat.ReportResultsAsync`
//! POSTs to `/api/career/results`, plus the constructor that reads the frozen
//! RS-H52A game-over record.
//!
//! C#-port design: the native origins are `FedSrv/FedSrv.CPP:1045-1140`
//! (SetCharStats persist upload — verified accounts only),
//! `FedSrv/fsmission.cpp:2757-2836` (RecordGameResults),
//! `:2845-2915` (RecordTeamResults), `:2969-2986` (CQPlayerResults columns,
//! P844/SIM-0526), `FedSrv.CPP:1198-1300` (RecordSquadGame, P855/SIM-0765)
//! and `fsmission.cpp:2766` (szGameID, P872/SIM-0751). The HTTP transport and
//! the enrollment proof (serverId/serverSecret) are the port's replacement.

use crate::rules::matchplay::Match;
use crate::service::directory::json;

/// C#'s `GameOver.NA` side sentinel (`PlayerInfo.cs:230`), also the report's
/// `winnerSideId` on a draw.
pub const NA: i16 = -1;

/// The goal switches of the finished mission (`Server.Lobby.cs:1540-1546`
/// reads the mission's six `IsXEnabled` flags; the RS-H52A `Goals` row carries
/// the configured values, not the switches).
#[derive(Clone, Copy, Debug, Default)]
pub struct GoalSwitches {
    pub conquest: bool,
    pub countdown: bool,
    pub team_kills: bool,
    pub prosperity: bool,
    pub artifacts: bool,
    pub flags: bool,
}

/// Verified-account facts for one reported player. The caller applies the
/// anti-abuse gate (`Server.Lobby.cs:1490-1512`): only peers with a verified
/// lobby account and `TimePlayed > 0` (P841/SIM-0764, native
/// `FedSrv.CPP:1051-1054`) become rows — the report never sees anonymous or
/// never-played peers, and never their callsigns.
#[derive(Clone, Copy, Debug)]
pub struct PlayerFact<'a> {
    /// The verified account id (never a guest, never a callsign).
    pub account_id: &'a str,
    /// The side the peer played (`Server.Lobby.cs:1502`).
    pub side: i16,
    /// The player's civilization id (`0` when the side has none).
    pub civ: i16,
    /// The frozen post-finalize score (RS-H52A).
    pub score: &'a crate::rules::matchplay::Score,
    /// `PlayerScore.CombatRating` (`Server.Lobby.cs:1519`).
    pub combat_rating: f32,
}

/// One finished match's results for one server — the `LobbyMatchReport`
/// record (`LobbyHeartbeat.cs:544-567`), in declaration order.
/// `server_id`/`server_secret` are the enrollment proof injected by
/// [`crate::service::results::effects::Effects`] (P808b: verified servers
/// only); `None` keeps them out of the body
/// (`JsonIgnoreCondition.WhenWritingNull`).
#[derive(Clone, Debug)]
pub struct MatchReport {
    pub match_id: String,
    pub players: Vec<ResultEntry>,
    pub server_id: Option<String>,
    pub server_secret: Option<String>,
    pub squad_game: Option<SquadGame>,
    pub game: Option<GameRow>,
    pub teams: Option<Vec<TeamRow>>,
}

/// One player's row (`LobbyMatchResultEntry`, `LobbyHeartbeat.cs:519-542`).
#[derive(Clone, Debug)]
pub struct ResultEntry {
    pub account_id: String,
    pub civ: i16,
    pub score: f32,
    pub combat_rating: f32,
    pub kills: i32,
    pub deaths: i32,
    pub base_kills: f32,
    pub base_captures: f32,
    pub minutes: i32,
    pub win: bool,
    pub loss: bool,
    pub commander_win: bool,
    pub commander_loss: bool,
    pub scores_count: bool,
    // P844/SIM-0526 — the remaining native CQPlayerResults columns.
    pub ejections: i32,
    pub rescues: i32,
    pub flags: i32,
    pub artifacts: i32,
    pub techs_recovered: i32,
    pub warps_spotted: i32,
    pub asteroids_spotted: i32,
    pub time_played_seconds: f32,
}

/// The game-level row (`LobbyGameResult`, P844/SIM-0524 + P872/SIM-0751).
#[derive(Clone, Debug)]
pub struct GameRow {
    pub game_name: Option<String>,
    pub winner_side_id: i16,
    pub winner_name: Option<String>,
    pub duration_seconds: f32,
    pub goal_conquest: bool,
    pub goal_countdown: bool,
    pub goal_team_kills: bool,
    pub goal_prosperity: bool,
    pub goal_artifacts: bool,
    pub goal_flags: bool,
    pub goal_conquest_percentage: i16,
    pub goal_countdown_length: f32,
    pub goal_team_kills_count: i16,
    pub goal_prosperity_money: f32,
    pub goal_artifacts_count: i16,
    pub goal_flags_count: i16,
    pub game_id: Option<String>,
}

/// One side's row (`LobbyTeamResult`, P844/SIM-0525).
#[derive(Clone, Debug)]
pub struct TeamRow {
    pub team_number: i16,
    pub name: String,
    pub faction: Option<String>,
    pub kills: i16,
    pub base_kills: i16,
    pub base_captures: i16,
    pub deaths: i16,
    pub ejections: i16,
    pub flags: i16,
    pub artifacts: i16,
    pub conquest_percent: u8,
    pub territory_count: u8,
}

/// The squad-game standings (`LobbySquadGameResult`, P855/SIM-0765).
#[derive(Clone, Debug)]
pub struct SquadGame {
    pub winner_squad_id: Option<String>,
    pub loser_squad_ids: Vec<String>,
}

/// The frozen game-over facts the report is built from: an RS-H52A `Match`
/// after its single game-over declaration (stage `Over`, scores finalized),
/// plus the caller-owned facts the frozen match row does not carry (squad
/// ids, civilization names, the goal switches, the persisted game id, the
/// verified player rows).
pub struct GameOverRecord<'a> {
    /// The minted match id, `m{seq:D6}-{simNow}` (`Server.Lobby.cs:1486`).
    pub match_id: &'a str,
    /// The frozen match (RS-H52A): `winner`, `sides` and `goals` are read.
    pub record: &'a Match,
    /// `mission.SquadGame` (P855 gate part 1).
    pub squad_game: bool,
    /// Per-side squad ids in `record.sides` order (`None` = no squad).
    pub squad_ids: Vec<Option<String>>,
    /// Per-side civilization names in `record.sides` order (`None` = no civ).
    pub civ_names: Vec<Option<String>>,
    /// The goal switches of the finished mission.
    pub goals: GoalSwitches,
    /// The configured game name for this mission (`_config.Games[i].Name`).
    pub game_name: Option<String>,
    /// The persisted game id — the mission's IGC context name (P872).
    pub game_id: Option<String>,
    /// Duration in seconds; a mission that never started reports 0
    /// (`Server.Lobby.cs:1530-1533`).
    pub duration_seconds: f32,
    /// Verified player rows (the anti-abuse gate already applied).
    pub players: Vec<PlayerFact<'a>>,
}

impl MatchReport {
    /// Build the report from the frozen game-over record, or `None` when
    /// there is nothing to report (`Server.Lobby.cs:1592`: no verified rows
    /// and no squad game → no request at all). The rules mirror
    /// `Server.Lobby.cs:1461-1596`:
    ///
    /// - one row per verified player fact; `Minutes = (int)(TimePlayed / 60)`
    ///   (C# truncation toward zero);
    /// - `Loss` only with a winner and a different side (`Server.Lobby.cs:1516`);
    /// - the squad-game gate verbatim (P855, `fsmission.cpp:3421-3427`): a
    ///   squad game, a decisive winner (no draws), exactly two sides, and the
    ///   two sides in different squads; the loser walk keeps side order
    ///   (`FedSrv.CPP:1206-1290`).
    pub fn from_game_over(record: &GameOverRecord<'_>) -> Option<MatchReport> {
        let match_ = record.record;
        let winner = match_.winner.unwrap_or(NA);
        let players: Vec<ResultEntry> = record
            .players
            .iter()
            .map(|fact| {
                let score = fact.score;
                ResultEntry {
                    account_id: fact.account_id.to_owned(),
                    civ: fact.civ,
                    score: score.value,
                    combat_rating: fact.combat_rating,
                    kills: score.kills,
                    deaths: score.deaths,
                    base_kills: score.base_kills,
                    base_captures: score.base_captures,
                    minutes: (score.time_played / 60.0) as i32,
                    win: score.win,
                    loss: winner != NA && fact.side != winner,
                    commander_win: score.command_win,
                    commander_loss: score.command_lose,
                    scores_count: true,
                    ejections: score.ejections,
                    rescues: score.rescues,
                    flags: score.flags,
                    artifacts: score.artifacts,
                    techs_recovered: score.techs,
                    warps_spotted: score.warps,
                    asteroids_spotted: score.asteroids,
                    time_played_seconds: score.time_played,
                }
            })
            .collect();

        // P855 — the native squad-game gate, verbatim
        // (fsmission.cpp:3421-3427).
        let mut squad_game = None;
        if record.squad_game
            && winner != NA
            && match_.sides.len() == 2
            && record.squad_ids.first() != record.squad_ids.get(1)
        {
            let winner_squad = match_
                .sides
                .iter()
                .position(|side| side.id == winner)
                .and_then(|index| record.squad_ids.get(index).cloned().flatten());
            let losers = match_
                .sides
                .iter()
                .enumerate()
                .filter(|(index, _)| {
                    record
                        .squad_ids
                        .get(*index)
                        .and_then(Option::as_ref)
                        .is_some_and(|squad| Some(squad) != winner_squad.as_ref())
                })
                .filter_map(|(index, _)| record.squad_ids.get(index).cloned().flatten())
                .collect();
            squad_game = Some(SquadGame {
                winner_squad_id: winner_squad,
                loser_squad_ids: losers,
            });
        }

        if players.is_empty() && squad_game.is_none() {
            return None;
        }

        let winner_side = match_.sides.iter().find(|side| side.id == winner);
        let game = Some(GameRow {
            game_name: record.game_name.clone(),
            winner_side_id: winner,
            winner_name: winner_side.map(|side| side.name.clone()),
            duration_seconds: record.duration_seconds,
            goal_conquest: record.goals.conquest,
            goal_countdown: record.goals.countdown,
            goal_team_kills: record.goals.team_kills,
            goal_prosperity: record.goals.prosperity,
            goal_artifacts: record.goals.artifacts,
            goal_flags: record.goals.flags,
            goal_conquest_percentage: match_.goals.conquest,
            goal_countdown_length: match_.goals.duration,
            goal_team_kills_count: match_.goals.kills,
            goal_prosperity_money: match_.goals.money,
            goal_artifacts_count: match_.goals.artifacts,
            goal_flags_count: match_.goals.flags,
            game_id: record.game_id.clone(),
        });
        let teams = Some(
            match_
                .sides
                .iter()
                .enumerate()
                .map(|(index, side)| TeamRow {
                    team_number: side.id,
                    // `Server.Lobby.cs:1560`: `s.Name ?? $"side{s.Id}"`.
                    name: if side.name.is_empty() {
                        format!("side{}", side.id)
                    } else {
                        side.name.clone()
                    },
                    faction: record.civ_names.get(index).cloned().flatten(),
                    kills: side.kills,
                    base_kills: side.base_kills,
                    base_captures: side.base_captures,
                    deaths: side.deaths,
                    ejections: side.ejections,
                    flags: side.flags,
                    artifacts: side.artifacts,
                    conquest_percent: side.conquest,
                    territory_count: side.territory,
                })
                .collect(),
        );

        Some(MatchReport {
            match_id: record.match_id.to_owned(),
            players,
            server_id: None,
            server_secret: None,
            squad_game,
            game,
            teams,
        })
    }

    /// The `/api/career/results` body, byte-identical to the C#
    /// `ServerJsonContext.Default.LobbyMatchReport` serialization: camelCase,
    /// record declaration order, `null`-omitted optionals.
    pub fn write_body(&self, out: &mut Vec<u8>) {
        out.push(b'{');
        json::write_key(out, "matchId");
        json::write_string(out, &self.match_id);
        out.push(b',');
        json::write_key(out, "players");
        out.push(b'[');
        for (index, player) in self.players.iter().enumerate() {
            if index > 0 {
                out.push(b',');
            }
            player.write(out);
        }
        out.push(b']');
        // The optionals that follow are comma-separated members.
        let mut first = false;
        if let Some(server_id) = &self.server_id {
            comma(out, &mut first);
            json::write_key(out, "serverId");
            json::write_string(out, server_id);
        }
        if let Some(server_secret) = &self.server_secret {
            comma(out, &mut first);
            json::write_key(out, "serverSecret");
            json::write_string(out, server_secret);
        }
        if let Some(squad) = &self.squad_game {
            comma(out, &mut first);
            json::write_key(out, "squadGame");
            squad.write(out);
        }
        if let Some(game) = &self.game {
            comma(out, &mut first);
            json::write_key(out, "game");
            game.write(out);
        }
        if let Some(teams) = &self.teams {
            comma(out, &mut first);
            json::write_key(out, "teams");
            out.push(b'[');
            for (index, team) in teams.iter().enumerate() {
                if index > 0 {
                    out.push(b',');
                }
                team.write(out);
            }
            out.push(b']');
        }
        out.push(b'}');
    }
}

fn comma(out: &mut Vec<u8>, first: &mut bool) {
    if *first {
        *first = false;
    } else {
        out.push(b',');
    }
}

impl ResultEntry {
    fn write(&self, out: &mut Vec<u8>) {
        out.push(b'{');
        json::write_key(out, "accountId");
        json::write_string(out, &self.account_id);
        out.push(b',');
        json::write_key(out, "civ");
        json::write_i64(out, self.civ as i64);
        out.push(b',');
        json::write_key(out, "score");
        write_f32(out, self.score);
        out.push(b',');
        json::write_key(out, "combatRating");
        write_f32(out, self.combat_rating);
        out.push(b',');
        json::write_key(out, "kills");
        json::write_i64(out, self.kills as i64);
        out.push(b',');
        json::write_key(out, "deaths");
        json::write_i64(out, self.deaths as i64);
        out.push(b',');
        json::write_key(out, "baseKills");
        write_f32(out, self.base_kills);
        out.push(b',');
        json::write_key(out, "baseCaptures");
        write_f32(out, self.base_captures);
        out.push(b',');
        json::write_key(out, "minutes");
        json::write_i64(out, self.minutes as i64);
        out.push(b',');
        json::write_key(out, "win");
        json::write_bool(out, self.win);
        out.push(b',');
        json::write_key(out, "loss");
        json::write_bool(out, self.loss);
        out.push(b',');
        json::write_key(out, "commanderWin");
        json::write_bool(out, self.commander_win);
        out.push(b',');
        json::write_key(out, "commanderLoss");
        json::write_bool(out, self.commander_loss);
        out.push(b',');
        json::write_key(out, "scoresCount");
        json::write_bool(out, self.scores_count);
        out.push(b',');
        json::write_key(out, "ejections");
        json::write_i64(out, self.ejections as i64);
        out.push(b',');
        json::write_key(out, "rescues");
        json::write_i64(out, self.rescues as i64);
        out.push(b',');
        json::write_key(out, "flags");
        json::write_i64(out, self.flags as i64);
        out.push(b',');
        json::write_key(out, "artifacts");
        json::write_i64(out, self.artifacts as i64);
        out.push(b',');
        json::write_key(out, "techsRecovered");
        json::write_i64(out, self.techs_recovered as i64);
        out.push(b',');
        json::write_key(out, "warpsSpotted");
        json::write_i64(out, self.warps_spotted as i64);
        out.push(b',');
        json::write_key(out, "asteroidsSpotted");
        json::write_i64(out, self.asteroids_spotted as i64);
        out.push(b',');
        json::write_key(out, "timePlayedSeconds");
        write_f32(out, self.time_played_seconds);
        out.push(b'}');
    }
}

impl SquadGame {
    fn write(&self, out: &mut Vec<u8>) {
        out.push(b'{');
        json::write_key(out, "winnerSquadId");
        write_opt_string(out, self.winner_squad_id.as_deref());
        out.push(b',');
        json::write_key(out, "loserSquadIds");
        out.push(b'[');
        for (index, squad) in self.loser_squad_ids.iter().enumerate() {
            if index > 0 {
                out.push(b',');
            }
            json::write_string(out, squad);
        }
        out.push(b']');
        out.push(b'}');
    }
}

impl GameRow {
    fn write(&self, out: &mut Vec<u8>) {
        out.push(b'{');
        json::write_key(out, "gameName");
        write_opt_string(out, self.game_name.as_deref());
        out.push(b',');
        json::write_key(out, "winnerSideId");
        json::write_i64(out, self.winner_side_id as i64);
        out.push(b',');
        json::write_key(out, "winnerName");
        write_opt_string(out, self.winner_name.as_deref());
        out.push(b',');
        json::write_key(out, "durationSeconds");
        write_f32(out, self.duration_seconds);
        out.push(b',');
        json::write_key(out, "goalConquest");
        json::write_bool(out, self.goal_conquest);
        out.push(b',');
        json::write_key(out, "goalCountdown");
        json::write_bool(out, self.goal_countdown);
        out.push(b',');
        json::write_key(out, "goalTeamKills");
        json::write_bool(out, self.goal_team_kills);
        out.push(b',');
        json::write_key(out, "goalProsperity");
        json::write_bool(out, self.goal_prosperity);
        out.push(b',');
        json::write_key(out, "goalArtifacts");
        json::write_bool(out, self.goal_artifacts);
        out.push(b',');
        json::write_key(out, "goalFlags");
        json::write_bool(out, self.goal_flags);
        out.push(b',');
        json::write_key(out, "goalConquestPercentage");
        json::write_i64(out, self.goal_conquest_percentage as i64);
        out.push(b',');
        json::write_key(out, "goalCountdownLength");
        write_f32(out, self.goal_countdown_length);
        out.push(b',');
        json::write_key(out, "goalTeamKillsCount");
        json::write_i64(out, self.goal_team_kills_count as i64);
        out.push(b',');
        json::write_key(out, "goalProsperityMoney");
        write_f32(out, self.goal_prosperity_money);
        out.push(b',');
        json::write_key(out, "goalArtifactsCount");
        json::write_i64(out, self.goal_artifacts_count as i64);
        out.push(b',');
        json::write_key(out, "goalFlagsCount");
        json::write_i64(out, self.goal_flags_count as i64);
        if let Some(game_id) = &self.game_id {
            out.push(b',');
            json::write_key(out, "gameId");
            json::write_string(out, game_id);
        }
        out.push(b'}');
    }
}

impl TeamRow {
    fn write(&self, out: &mut Vec<u8>) {
        out.push(b'{');
        json::write_key(out, "teamNumber");
        json::write_i64(out, self.team_number as i64);
        out.push(b',');
        json::write_key(out, "name");
        json::write_string(out, &self.name);
        out.push(b',');
        json::write_key(out, "faction");
        write_opt_string(out, self.faction.as_deref());
        out.push(b',');
        json::write_key(out, "kills");
        json::write_i64(out, self.kills as i64);
        out.push(b',');
        json::write_key(out, "baseKills");
        json::write_i64(out, self.base_kills as i64);
        out.push(b',');
        json::write_key(out, "baseCaptures");
        json::write_i64(out, self.base_captures as i64);
        out.push(b',');
        json::write_key(out, "deaths");
        json::write_i64(out, self.deaths as i64);
        out.push(b',');
        json::write_key(out, "ejections");
        json::write_i64(out, self.ejections as i64);
        out.push(b',');
        json::write_key(out, "flags");
        json::write_i64(out, self.flags as i64);
        out.push(b',');
        json::write_key(out, "artifacts");
        json::write_i64(out, self.artifacts as i64);
        out.push(b',');
        json::write_key(out, "conquestPercent");
        json::write_i64(out, self.conquest_percent as i64);
        out.push(b',');
        json::write_key(out, "territoryCount");
        json::write_i64(out, self.territory_count as i64);
        out.push(b'}');
    }
}

/// C#'s `float` serialization (System.Text.Json, shortest round-trip):
/// plain decimal while the decimal exponent is in `[-4, 15)`, otherwise
/// `E`-notation with a signed two-digit exponent (`1E-05`, `1E+15`);
/// integral values lose the fraction (`2`, not `2.0`); `-0` keeps its sign.
/// NaN/Infinity throw in STJ and are refused here too.
pub fn write_f32(out: &mut Vec<u8>, value: f32) {
    if !value.is_finite() {
        panic!("System.Text.Json refuses {value}");
    }
    if value == 0.0 {
        if value.is_sign_negative() {
            out.push(b'-');
        }
        out.push(b'0');
        return;
    }
    let scientific = format!("{value:e}");
    let (mantissa, exponent_text) = scientific.split_once('e').expect("LowerExp emits 'e'");
    let exponent: i32 = exponent_text
        .parse()
        .expect("LowerExp exponent is an integer");
    if (-4..15).contains(&exponent) {
        // Rust's Display is the shortest round-trip plain form and (like STJ)
        // drops the fraction of integral values.
        let text = format!("{value}");
        out.extend_from_slice(text.as_bytes());
    } else {
        let mantissa = mantissa.trim_end_matches('0').trim_end_matches('.');
        out.extend_from_slice(mantissa.as_bytes());
        out.push(b'E');
        out.push(if exponent < 0 { b'-' } else { b'+' });
        let magnitude = exponent.unsigned_abs();
        if magnitude < 10 {
            out.push(b'0');
            out.push(b'0' + magnitude as u8);
        } else {
            out.extend_from_slice(format!("{magnitude}").as_bytes());
        }
    }
}

/// C#'s `double` serialization — the same shortest round-trip rules as
/// [`write_f32`] (System.Text.Json, `PlaySessionEntry.Seconds`).
pub fn write_f64(out: &mut Vec<u8>, value: f64) {
    if !value.is_finite() {
        panic!("System.Text.Json refuses {value}");
    }
    if value == 0.0 {
        if value.is_sign_negative() {
            out.push(b'-');
        }
        out.push(b'0');
        return;
    }
    let scientific = format!("{value:e}");
    let (mantissa, exponent_text) = scientific.split_once('e').expect("LowerExp emits 'e'");
    let exponent: i32 = exponent_text
        .parse()
        .expect("LowerExp exponent is an integer");
    if (-4..15).contains(&exponent) {
        let text = format!("{value}");
        out.extend_from_slice(text.as_bytes());
    } else {
        let mantissa = mantissa.trim_end_matches('0').trim_end_matches('.');
        out.extend_from_slice(mantissa.as_bytes());
        out.push(b'E');
        out.push(if exponent < 0 { b'-' } else { b'+' });
        let magnitude = exponent.unsigned_abs();
        if magnitude < 10 {
            out.push(b'0');
            out.push(b'0' + magnitude as u8);
        } else {
            out.extend_from_slice(format!("{magnitude}").as_bytes());
        }
    }
}

/// A JSON string, or `null` for `None` — for the nullable record members
/// that are always present (`winnerSquadId`, `winnerName`, `faction`).
pub fn write_opt_string(out: &mut Vec<u8>, value: Option<&str>) {
    match value {
        Some(value) => json::write_string(out, value),
        None => json::write_null(out),
    }
}

/// Re-exported for the play log's callers.
pub fn write_string(out: &mut Vec<u8>, value: &str) {
    json::write_string(out, value);
}

/// Re-exported for the play log's callers.
pub fn write_i64(out: &mut Vec<u8>, value: i64) {
    json::write_i64(out, value);
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn float_formatting_matches_system_text_json() {
        let mut out = Vec::new();
        write_f32(&mut out, 2.0);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "2");
        out.clear();
        write_f32(&mut out, 0.1);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "0.1");
        out.clear();
        write_f32(&mut out, 123.456);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "123.456");
        out.clear();
        write_f32(&mut out, 0.0001);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "0.0001");
        out.clear();
        write_f32(&mut out, 0.00001);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "1E-05");
        out.clear();
        write_f32(&mut out, 1e15);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "1E+15");
        out.clear();
        write_f32(&mut out, 1e14);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "100000000000000");
        out.clear();
        write_f32(&mut out, -0.0);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "-0");
        out.clear();
        write_f32(&mut out, 1.5e-7);
        assert_eq!(std::str::from_utf8(&out).unwrap(), "1.5E-07");
    }
}
