using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using ModelContextProtocol.Protocol;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// P426 — the MCP tool surface: exact <see cref="Tool"/> definitions (with
/// hand-written input schemas) and the dispatcher that turns a
/// <c>tools/call</c> into a real action against the <see cref="BotManager"/>.
/// Four tools: <c>spawn_bot</c> (primary), and read-only <c>list_hulls</c>,
/// <c>list_parts</c>, <c>list_active_bots</c>. Errors are real, specific
/// <c>isError</c> results — never silent no-ops.
/// </summary>
internal static partial class McpTools
{
    public static IReadOnlyList<Tool> Definitions(bool supervisor = false)
    {
        Tool[] definitions =
        [
            new Tool
            {
                Name = "spawn_bot",
                Description = "Spawn-and-forget: connect a real bot to the live Allegiance server on the requested side, seat it, buy the loadout and launch it. Returns a short real confirmation (ship id, hull, side). The bot persists and runs its behavior in the background for the life of this MCP server process.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        hull = new { type = "string", description = "Hull name or unique substring (see list_hulls). Exact name or a unique case-insensitive substring resolves; ambiguous/none is an error." },
                        side = new { type = "integer", @enum = new[] { 0, 1 }, description = "Side id to seat on (see list_active_bots / server config). Omit to auto-pick the first available side." },
                        parts = new { type = "array", items = new { type = "string" }, description = "Optional part names/substrings for the loadout (see list_parts). Omit for the hull's real native preferred loadout at `tech_level`." },
                        tech_level = new { type = "integer", @default = 0, minimum = 0, description = "Optional tech level for a combat bot's omitted-parts loadout (P539b/P556): 0 = the scenario hull's native preferred loadout; N advances the scenario hull floor(N/2) steps along its SuccessorHullID chain (tech 2+ flies the successor hull) and advances each of the resulting hull's native preferred parts N steps along its SuccessorPartID chain (keeping only parts that CanMountPart, including the shield chain), stopping at chain ends. Higher tech flies a tougher hull with a stronger gun and shield — for deterministic showcase fights." },
                        behavior = new { type = "string", @enum = new[] { "idle", "weave", "combat", "miner", "docker", "deathmatch", "chatter" }, @default = "idle", description = "Opt-in routines: miner waits for commander dispatch and hauls ore; docker faces rocks and performs communal docking; deathmatch uses native piglet targeting; chatter sends a scripted string at most once per worker per 30s. Behavior preset: 'idle' seats but sends no movement; 'weave' runs the real loiter/weave flight loop (moving ship); 'combat' engages real cross-side gunfire — without target_sector it attacks any different-side ship co-located in its own cluster, with target_sector it first navigates real warps to that sector then attacks there." },
                        target_sector = new { type = "string", description = "Optional (combat only): a real sector NAME or numeric id to fly real warps to before engaging (pass the SAME value to bots on both sides to make them converge and fight in one place). Resolved exact-name-over-substring like hulls/parts; a numeric id matches directly. Ambiguous/no-match is an error." },
                        launcher = new { type = "string", description = "Optional real launcher/dispenser for the loadout (P433/P435): a name/substring resolves a real one of ANY expendable kind — missile (e.g. LRM Killer 1), mine, chaff, or probe dispenser; default picks the default fighter-mounted missile launcher; none/absent = gun-only. Checked against the hull real capability mask; one that does not mount falls back to gun-only (reported)." },
                    },
                    required = new[] { "hull" },
                }),
            },
            new Tool
            {
                Name = "bot_behavior",
                Description = "Push a typed C# behavior onto a world-owning bot, suspending the previous routine; omit push to pop and resume it. The base behavior cannot be popped. No scripting host.",
                InputSchema = Schema(new { type = "object", properties = new {
                    name = new { type = "string" },
                    push = new { type = "string", @enum = new[] { "idle", "weave", "combat", "miner", "docker", "deathmatch", "chatter" } },
                }, required = new[] { "name" } }),
            },
            new Tool
            {
                Name = "list_hulls",
                Description = "Read-only: every hull in the real static core (PCore001.igc) with its id and name, so a caller can pick a valid hull for spawn_bot instead of guessing.",
                InputSchema = Schema(new { type = "object" }),
            },
            new Tool
            {
                Name = "list_parts",
                Description = "Read-only: every part in the real static core with its id, name and equipment category, so a caller can pick valid parts for spawn_bot instead of guessing.",
                InputSchema = Schema(new { type = "object" }),
            },
            new Tool
            {
                Name = "list_active_bots",
                Description = "Read-only: every bot this MCP server process has spawned and is still connected to, with its real live ship id, hull, side, sector, position, (for combat bots) current target ship id, and — when a bot is under a real accepted teammate order — the specific `orderedTarget` ship id it is obeying (distinct from its spawn-time behavior and its current live target). Includes removal history. Supervisor mode also offers stop_bots, clear_bots and despawn_bot.",
                InputSchema = Schema(new { type = "object" }),
            },
            new Tool { Name = "stop_bots", Description = "Disconnect all spawned bots; keep the MCP server and probes running.", InputSchema = Schema(new { type = "object" }) },
            new Tool { Name = "clear_bots", Description = "Disconnect all spawned bots and clear their removal history.", InputSchema = Schema(new { type = "object" }) },
            new Tool { Name = "despawn_bot", Description = "Disconnect the named bot (exact name).", InputSchema = Schema(new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } }) },
            new Tool
            {
                Name = "spawn_scenario",
                Description = "Spawn a fight with size bots per side, explicit fleet arrays, or preset:\"showcase\" (15 per side times size_scale). Hull names seed capability-based roles. Each bot buys the best legal affordable loadout from its own side techs and dock station, then re-picks on death or the next match. Locked roles temporarily fly a legal fighter/scout. Legacy tech_a, tech_b and fleet tech fields are accepted but ignored. Grants report actual purchases. Supports march staging, routes, wingman settings, native layer-drone minefields, and a mature-battle bomber finale (showcase default 30 minutes; finale_after_minutes:0 disables it). History: P795 removed the `arena` battle-start mode (and the legacy `arena: true` flag); `march` is the only mode and an arena request returns a clear removal error.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        refill = new { type = "boolean", @default = true, description = "Retry each failed or disconnected slot once at the end of spawning. Summary counts only bots still connected at completion; failures lists every failed attempt." },
                        sides = new { type = "array", minItems = 2, maxItems = 6, items = new { type = "object", required = new[] { "count" }, properties = new { count = new { type = "integer", minimum = 1, maximum = 200 }, fleet = new { type = "array", items = new { type = "object" } }, tech = new { type = "integer", minimum = 0 } } }, description = "Opt-in per-side fleets in mission roster order; length must equal actual team count. count is required; optional fleet counts must sum to count. Legacy tech is validated but ignored." },
                        size = new { type = "integer", description = "Homogeneous mode: bots PER SIDE to spawn (total = 2×size). Used when no `fleet`/`fleet_a`/`fleet_b`/`preset` is given. 5 / 10 / 15 are the intended presets." },
                        hull = new { type = "string", description = "Homogeneous mode: hull name/substring used for every bot. Defaults to the same real fighter spawn_bot / vizfight use." },
                        fleet = new { type = "array", items = new { type = "object" }, description = "P557 mixed fleet used for BOTH sides: array of { hull (name/substring), count (int ≥1), tech (optional int ≥0) }. Each entry requests `count` bots of the hull's capability-based role; actual purchases use side techs and the dock. Legacy tech is ignored." },
                        fleet_a = new { type = "array", items = new { type = "object" }, description = "P557 mixed fleet for SIDE A specifically: array of { hull, count, tech? }. Overrides `fleet` for side A." },
                        fleet_b = new { type = "array", items = new { type = "object" }, description = "P557 mixed fleet for SIDE B specifically: array of { hull, count, tech? }. Overrides `fleet` for side B." },
                        preset = new { type = "string", @enum = new[] { "showcase", "flags", "artifacts", "conquest", "kills" }, description = "P832f: kills requires a server teamKills goal and uses shared hunt/recovery duties. P832e: conquest requires a server conquest goal and uses shared station attack/hold duties. P832d: artifacts requires a server artifacts goal, searches neutral sectors under fog, and shares flag quotas. P832c: flags requires a server flags goal and uses the showcase fleet with flag duties and no bomber finale. P557: 'showcase' composes a readable per-side mixed fleet from the real core's player-buyable hulls (~15 per side × size_scale), selects legal equipment per role and enables native wingman UseMines/UseMissiles/Strafe." },
                        count_a = new { type = "integer", minimum = 1, maximum = 200, description = "Exact showcase side A bot count; overrides size_scale." },
                        count_b = new { type = "integer", minimum = 1, maximum = 200, description = "Exact showcase side B bot count; defaults to count_a." },
                        size_scale = new { type = "integer", @default = 1, minimum = 1, description = "P557: scales the showcase fleet size (15 × size_scale ships per side)." },
                        target_sector = new { type = "string", description = "Optional sector name or id. Showcase uses a neutral minimax-hop rendezvous when absent or missing from the current map; re-resolved every match." },
                        tech_a = new { type = "integer", @default = 0, minimum = 0, description = "Legacy compatibility field; ignored. Purchases use the real side techs at the dock." },
                        tech_b = new { type = "integer", @default = 0, minimum = 0, description = "Legacy compatibility field; ignored. Purchases use the real side techs at the dock." },
                        mode = new { type = "string", @enum = new[] { "march" }, @default = "march", description = "Battle start mode. `march` (DEFAULT and now the ONLY mode, the 200v200 baseline): each side launches at home, flies its wings through the alephs (P635 routes), stages, and converges on `target_sector` — wings advance independently. History: the `arena` mode (both fleets spawned directly in `target_sector`, formerly also reachable as the legacy `arena: true` flag) was removed in P795 because it collapsed into a home-sector death loop; an arena request returns a removal error instead of silently marching." },
                        pace_home = new { type = "boolean", @default = false, description = "Pace departures from a crowded home sector for sides above 48 pilots." },
                        staging = new { type = "boolean", @default = true, description = "P539d — travel-with-staging mode (DEFAULT when `target_sector` is set): each side gathers until its whole living complement is assembled before advancing." },
                        finale_after_minutes = new { type = "number", minimum = 0, description = "Finale minimum battle age in minutes (showcase default 30; other scenarios default 0; 0 disables). Also requires both sides' pod relaunch share and sustained kills." },
                        finale_side = new { description = "all (N-side default), both (two-side alias/default), leader (ahead on kills; ties lowest id), or integer 0..N-1", anyOf = new object[] { new { type = "string", @enum = new[] { "leader", "both", "all" } }, new { type = "integer", minimum = 0, maximum = 5 } } },
                        finale_min_relaunch_share = new { type = "number", @default = .5, minimum = 0, maximum = 1 },
                        finale_min_kills_last_5_minutes = new { type = "integer", @default = 5, minimum = 1 },
                        finale_bombers = new { type = "integer", @default = 12, minimum = 1, maximum = 200 },
                        finale_escort_share = new { type = "number", @default = .1, minimum = 0, maximum = 1 },
                        finale_escort_cap = new { type = "integer", @default = 12, minimum = 0, maximum = 200 },
                        finale_escort_radius = new { type = "number", @default = 1500, exclusiveMinimum = 0 },
                        finale_escort_leash = new { type = "number", @default = 2500, exclusiveMinimum = 0 },
                        finale_survival_margin = new { type = "number", @default = 1, minimum = 0, maximum = 2, description = "P896/P959 — survival margin for the massed wave: 0 keeps the P801 bare kill + one spare; the default 1 carries ceil(margin × max(last-wave bomber losses, defenders visible in the target sector)) extra bombers, bounded by finale_max_wing. Showcase/skirmish only." },
                        finale_weapon_envelope = new { type = "boolean", @default = false, description = "Stage finale bombers within their granted weapon range. Once the mass qualifies and the first pilot is ready, wait up to eight seconds for the others. Release only pilots ready on the station." },
                        finale_reachable_strike = new { type = "boolean", @default = false, description = "P961 experimental showcase policy: count threats near the wing's path, cap at reachable armed reserved hulls, retarget impossible kills, and commit useful assembly plateaus. Rig A/B decides the default." },
                        finale_plateau_seconds = new { type = "number", @default = 45, minimum = 0, maximum = 600, description = "P961 — time without a new assembly high-water mark before a planner-useful short mass commits; 0 disables plateaus. Requires finale_reachable_strike." },
                        finale_engagement_range = new { type = "number", @default = 2500, exclusiveMinimum = 0, maximum = 10000, description = "P961 — threat envelope around each wing member's staging/release path, in game units. Recent actual wing attackers also count. Requires finale_reachable_strike." },
                        base_truce_minutes = new { @default = 0, description = "Showcase preset: for this many minutes after the spawn, bombers fight at the battle sector and leave enemy bases alone. The final attack is not held back. 0 = off. A list gives each side its own length by side number (the last also counts for later sides), so that one side attacks first.", anyOf = new object[] { new { type = "number", minimum = 0, maximum = 240 }, new { type = "array", minItems = 1, maxItems = 6, items = new { type = "number", minimum = 0, maximum = 240 } } } },
                        hero_teams = new { type = "integer", @default = 0, minimum = 0, maximum = 20, description = "Showcase preset: so many bombers of each side get a team of their own, first the bomber a person flies, then the bots' turret bombers. 0 = none." },
                        hero_escorts = new { type = "integer", @default = 6, minimum = 0, maximum = 20, description = "With hero_teams: fighters in each team. They fly around the bomber and shoot what comes near." },
                        hero_nanites = new { type = "integer", @default = 3, minimum = 0, maximum = 20, description = "With hero_teams: nanite pilots for every bomber on a run, one more for a person's. They repair nothing but the bomber." },
                        hero_wing = new { type = "integer", @default = 0, minimum = 0, maximum = 40, description = "With hero_teams: so many bombers, the person's included, fly together. The bots' bombers wait outside the base of a person's docked bomber, fly around it and attack the enemy base it leads them to, also during a base truce." },
                        bomb_missions = new { type = "boolean", @default = false, description = "Showcase preset: the bot commander of a side orders one pilot after another to lead a bomb run on one enemy base, after the base truce and with a pause between two runs. The leader gets gunners, escorts, nanite pilots and a wing. While a person commands the side, that person orders the runs." },
                        bot_prizes = new { type = "boolean", @default = false, description = "Pilots pick up prizes on their way, fetch ammunition and fuel packs when they are short, and go home when their guns are empty and no pack is nearer. ALLEGIANCE_BOT_PRIZES=off or on overrides it." },
                        mission_escorts = new { type = "integer", @default = 4, minimum = 0, maximum = 20, description = "With bomb_missions: escorts of the leader when hero_teams gives none." },
                        mission_nanites = new { type = "integer", @default = 2, minimum = 0, maximum = 20, description = "With bomb_missions: nanite pilots for every bomber on the run, one more for a person's, when hero_teams gives none." },
                        teleports = new { type = "boolean", @default = false, description = "Showcase preset: each side builds a Teleport base in its home sector when no research plan does, and scouts drop teleport probes there until it stands. Damaged bots ripcord to them." },
                        support_share = new { type = "number", minimum = 0, maximum = 1, description = "The share of each side that repairs with nanite guns. Without it ALLEGIANCE_BOT_SUPPORT_SHARE, or else 0.1." },
                        mission_wing = new { type = "integer", @default = 3, minimum = 0, maximum = 40, description = "With bomb_missions: so many bombers, the leader's included, fly together." },
                        bot_voice_lines = new { type = "number", @default = 0, minimum = 0, maximum = 60, description = "Showcase preset: bots speak to their own team with the voice lines of the quick chat (a kill, a lost ship, heavy damage, the start of an attack), at most this many a minute on each side. 0 = silent." },
                        early_strikes = new { type = "boolean", @default = false, description = "MA-034 — each side strikes an observed enemy station before the final phase, as soon as enough pilots carry station-damaging weapons and have a route. Also keeps every wing demand within what the side can field. Set finale_deadline_seconds to the server's own finale timeout." },
                        sustainable_raid = new { type = "boolean", @default = false, description = "Research commander: send one ordinary wing per side when its observed target, route, home reserve and mounted grants support a station kill. Does not start the finale." },
                        finale_gather_seconds = new { type = "number", @default = 0, minimum = 0, maximum = 900, description = "The strike wing and its escorts assemble in front of the aleph that leads out of their home sector and leave together every this many seconds (60 to 900), then attack at once on arrival. All bot programs on one computer share the departures. 0 (default): the wing assembles in the enemy sector." },
                        bombers_per_side = new { type = "integer", @default = 0, minimum = 0, maximum = 200, description = "Most bots of one side that fly bombers, counted over all worker processes, before and during the final attack. The seats above it go to fighters, nobody else is drafted into the attack wing, and the bombers of the attack are turret bombers. 0 = no limit." },
                        finale_crew_seconds = new { type = "number", @default = 0, minimum = 0, maximum = 60, description = "A strike bomber with armed turrets waits in its base up to this many seconds while docked fighter pilots of its side man them. It leaves at once when all are manned or the base is under attack, and without gunners when the time is up. 0 (default): it goes at once." },
                        finale_resonator_every = new { type = "integer", @default = 0, minimum = 0, maximum = 400, description = "With finale_gather_seconds: every Nth bomber of the wing carries an Aleph Resonator and fires it at the aleph just before the wing leaves. 0 = none." },
                        finale_nova_bomb_every = new { type = "integer", @default = 0, minimum = 0, maximum = 400, description = "Before the final phase: every Nth scout carries one Nova Bomb, once in a match, and drops it among at least six enemies in the battle sector. 0 = none." },
                        finale_prearm_minutes = new { type = "number", @default = 0, minimum = 0, description = "P959 — how many minutes before finale_after_minutes the reserved wing is docked and legally refitted, so refit trips inside the strike window drop (0 disables)." },
                        finale_early_pressure_minutes = new { type = "number", @default = 0, minimum = 0, description = "P959 — arm ONE real strike wave (same corrected requirement and massing) at this match age before the finale, for pre-finale pressure. 0 (default) disables: the old timeline is unchanged." },
                        finale_max_wing = new { type = "integer", @default = 18, minimum = 1, maximum = 18, description = "P959 — the wing cap the corrected requirement may grow to from spare fighters (legal purchased strike loadouts only)." },
                        finale_deadline_seconds = new { type = "number", @default = 900, minimum = 0, maximum = 7200, description = "P959 — the server's research finale timeout the bots mirror for the deadline math: a short wave only commits when waiting longer would lose the window (rig: 900)." },
                        launcher = new { type = "string", description = "Optional real launcher/dispenser for the loadout (P433/P435): a name/substring resolves a real one of ANY expendable kind. Homogeneous-mode convenience; mixed-fleet/showcase equip their own mines/missiles natively." },
                        loadout_mode = new { type = "string", @enum = new[] { "best", "varied" }, description = "P796 — purchase policy within the existing legality: 'best' = today's per-role argmax; 'varied' = deterministic seeded least-recently-used rotation that spreads purchases across every legal, affordable hull/part of the side's real techs (role rules keep bombers on anti-base strike and support on nanite). Default: 'varied' for preset:\"showcase\" (the point of P796 — every legal weapon gets used), 'best' everywhere else." },
                        start_seed = new { type = "integer", minimum = 0, description = "MA-037 — the bots' own start numbers (name endings, weave) follow from this seed and each bot's number. Absent: random." },
                        loadout_seed = new { type = "integer", @default = 796, description = "P796 — the varied policy's deterministic seed. Same seed + same usage state = same choices." },
                        recover = new { type = "boolean", description = "Replay remaining desired slots after corroborated server loss. Default true for multiplayer showcase, false for other presets. Always disabled in game-owned skirmish. Deadline is the driver's --recovery-deadline-seconds (default 900)." },
                        minefields = new { type = "object", description = "P557 — lay minefields via native LAYER drones before the fleets meet: { side: 'a'|'b'|'both', count: int (fields per side, default 1), at: 'rendezvous' (default; in front of the enemy's arrival aleph) | 'aleph:<sector>' | { sector, x, y, z } }. Invests the side's layer-drone bucket (the 221 testUnlock money covers it), waits for the drone, and orders it to build at the location." },
                        wingman = new { type = "object", description = "P557 — scenario-default native wingman behaviour mask: { strafe?: bool, use_missiles?: bool, use_mines?: bool }. Default = UseMissiles|UseMines (native WingmanBehaviourBitMask, igc.h:785-794)." },
                    },
                    required = Array.Empty<string>(),
                }),
            },
            new Tool
            {
                Name = "get_perf_stats",
                Description = "Read-only: aggregate REAL per-bot update cadence across every active bot (or restrict to one bot via the optional `bot` filter). For update INTERVAL (seconds between successive real position updates) and JUMP DISTANCE (meters moved per update) each: pooled mean, nearest-rank p95, and the single worst offender (bot name + its worst single-sample value). A growing interval / jump distance as bot count rises is the real, measured 'teleporting' symptom — not a guess. Aggregate is over the last 200 real samples per bot.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        bot = new { type = "string", description = "Optional bot-name substring to restrict the aggregate to a single bot (pinpoints a specific offender)." },
                    },
                }),
            },
            new Tool
            {
                Name = "get_weapon_coverage",
                Description = "P796 — read-only weapon-coverage telemetry for this run, built only from events the bots already receive: per real part id (equipped / fire events / hits / damage dealt), per missile/mine/probe/chaff TYPE (fired / hits / damage) and per hull (bought / launched / killed), plus every equipped item that never fired with the reason when known. Gun triggers are the bot fire law's rising AllWeapons edge; hits are shooter-attributed PROJECTILE_HULL_HIT broadcasts deduped across observers; damage is the victims' own VICTIM_DAMAGED unicast; kills are KILL_SHIP deaths. `preset:\"showcase\"` runs the varied loadout rotation (loadout_mode), so the table shows the variety across legal hulls/parts.",
                InputSchema = Schema(new { type = "object" }),
            },
            new Tool
            {
                Name = "get_side_intel",
                Description = "P798 — read-only per-side intel: everything that side's own bots have actually seen (P797 per-side map discovery), never another side's data or server truth. Per side and mission: known/reachable sectors, alephs with their partner sector, He3/gold/tech rocks with the ore seen, enemy stations (id/type/sector — the type implies the tech path), enemy hull sightings over time with any observed loadout, enemy miner locations, the opening timeline (first aleph, first enemy station, first miner raid, first support call) and the computed main-clash sector with every scoring term. Supervisor mode merges the sides' rows from all workers (own-side knowledge only).",
                InputSchema = Schema(new { type = "object" }),
            },
            new Tool
            {
                Name = "run_hull_matrix",
                Description = "Systematically run a real combat scenario for every (hull × weapon × size) combination in the cartesian product of the requested lists, capture real per-combination balance/performance data, and return one row per combination. For each combination it spawns `size` real 'combat' bots PER SIDE with that exact hull+weapon loadout, lets them fight for a real observation window, captures real KILL_SHIP-based combat outcomes (kill count per side, time-to-first-kill, survivors per side) and the real per-bot update cadence, then clears exactly that combination's own bots (each ends its own real connection) before the next combination — so measurements never bleed across loadouts. A weapon that does not mount on a hull's real capability mask is a real, specific per-combination error row, never a silent skip or a crash of the whole matrix.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        hulls = new { type = "array", items = new { type = "string" }, description = "REQUIRED: real hull names/substrings to test (see list_hulls). Each resolves exact-over-substring like spawn_bot; a weapon that doesn't mount on a hull is a real, specific per-combination error row." },
                        weapons = new { type = "array", items = new { type = "string" }, description = "Optional real weapon part names/substrings (see list_parts). Defaults to the real default weapon spawn_bot/spawn_scenario use when omitted." },
                        sizes = new { type = "array", items = new { type = "integer" }, description = "Optional per-side bot counts. Defaults to [5, 10, 15] (the P430 presets)." },
                        target_sector = new { type = "string", description = "Optional real sector NAME or numeric id to fly real warps to before engaging — passed identically to every bot on both sides so they converge and fight in one place. Omit to fight in place (this Test Mission homes both teams in the same starting sector, so combat begins immediately)." },
                        observe_seconds = new { type = "number", description = "Optional real observation window per combination (real seconds of live combat). Default 45 — long enough for the rendezvous/engagement to produce real combat." },
                        launcher = new { type = "string", description = "Optional real launcher/dispenser for the loadout (P433/P435): a name/substring resolves a real one of ANY expendable kind — missile (e.g. LRM Killer 1), mine, chaff, or probe dispenser; default picks the default fighter-mounted missile launcher; none/absent = gun-only. Checked against the hull real capability mask; one that does not mount falls back to gun-only (reported)." },
                    },
                    required = new[] { "hulls" },
                }),
            },
            new Tool
            {
                Name = "run_scenario",
                Description = "P474/P490 — run ONE live-verification parity scenario against the live server and return its structured observed-outcome report (the real wire events the bots saw, with timestamps, not a narrative). Presets: 'bomber_run' (side A spawns an escorted bomber group whose bomber carries a real anti-base weapon resolved from the core, flies to side B's garrison and attacks the station; side B gets a defender contingent; reports station shield/hull over time, the P451 base-under-attack alert(s) side B received, whether the station died, and — when it was side B's last restart station — the P455 SIDE_INACTIVE/'is no more.'/GAME_OVER events), 'capture_attempt' (a side-A boarding-capable c_habmBoard hull tries to dock with side B's station twice — first at full shields where the report shows the P450 refusal, then after an escort knocks the shields below the downed-shield constant where it shows the capture + side change as the bots observed it), and 'elimination_run' (P490/P474b — like bomber_run but scaled to DESTROY side B's last restart station and reports the full P455/P455b win sequence — station death, SIDE_INACTIVE, '<side> is no more.', GAME_OVER 'won by outlasting all other sides.' — then the P480 rotation back to a fresh NotStarted mission with the connected defender peers kept seated). All three take optional size/sector args with defaults, clean up their bots when done (or on the timeout), and list_active_bots reflects them while running.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        preset = new { type = "string", @enum = new[] { "bomber_run", "capture_attempt", "elimination_run" }, description = "REQUIRED: which parity scenario to run live." },
                        size = new { type = "integer", description = "Optional group size scaling (default 1). bomber_run/elimination_run: bombers (and equal escorts) on side A; capture_attempt: the attacker/defender cohort size." },
                        target_sector = new { type = "string", description = "Optional real sector NAME or numeric id for the side-B garrison to attack. Default = the side-B garrison's own sector, discovered live from a side-B observer's world." },
                        timeout_seconds = new { type = "number", description = "Optional observation window in real seconds (default 90). The scenario stops early the moment it observes its terminal outcome (station destroyed / captured / side eliminated / game over); on timeout it cleans up and reports what was observed." },
                    },
                    required = new[] { "preset" },
                }),
            },
            new Tool
            {
                Name = "invest",
                Description = "P486 — fund a REAL investment on the chosen side through the commander's real player wallet, then report the observed BUCKET_STATUS progress (or completion + the drone that appeared on the wire). `bucket` is a development, drone-type or station-type bucket name or id (resolved with the same ids the server bakes into its list — see list_drones context); developments complete through normal research. Donates `amount` (default: the remaining price), so completing a bucket also requires the build time (TimeToBuild seconds) to elapse, which the tool waits out up to `observe_seconds`. Works entirely as an ordinary same-side player — the native drone AI then flies the spawned drone.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        side = new { type = "integer", description = "REQUIRED: side id to invest on (the commander seats on it)." },
                        bucket = new { type = "string", description = "REQUIRED: development / drone-type / station-type bucket NAME or id to invest in (e.g. '.Miner', 'Wingman', or a numeric id). Resolved exact-over-unique-substring." },
                        amount = new { type = "integer", description = "Optional money to donate. Default = the remaining price (to completion). Capped at the outstanding balance and the commander wallet." },
                        observe_seconds = new { type = "number", description = "Optional observation window in real seconds (default 20). The tool waits up to this for the bucket to complete (money full AND build time elapsed) and for the spawned drone to appear on the wire; otherwise returns current progress." },
                    },
                    required = new[] { "side", "bucket" },
                }),
            },
            new Tool
            {
                Name = "list_drones",
                Description = "P486 — every drone (same-side NPC) the harness commander observes on the wire for the chosen side: ship id, drone type (from its real hull), hull id, sector, position, state and character name where observable. Deliberately flags what a player's view CANNOT see: cargo/ore and the drone's internal order are not on the peer ship wire, so they are not claimed. `type` optionally filters by drone-type name or hull id substring.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        side = new { type = "integer", description = "REQUIRED: side id to list drones for." },
                        type = new { type = "string", description = "Optional drone-type name or hull-id substring filter (e.g. 'miner', 'wingman')." },
                    },
                    required = new[] { "side" },
                }),
            },
            new Tool
            {
                Name = "order_drone",
                Description = "P486 — issue a REAL order to a drone through the P469/P457 path: an Individual quick-chat (FM_CS_CHATMESSAGE 23) from the harness commander naming the drone as recipient, with the native command id and a resolved target — exactly what the server's CommandToDrone consumes. `command` is one of: default, goto, attack, defend, mine, build, donothing, repair, pickup, join. `target` is a descriptor: 'asteroid:<id>', 'ship:<id>', 'station:<id>', 'warp:<id>', a bare ship id, or none/omitted. Returns the drone's observed reaction: the server's 'Affirmative.' reply and any sector/state change.",
                InputSchema = Schema(new
                {
                    type = "object",
                    properties = new
                    {
                        droneId = new { type = "integer", description = "REQUIRED: the drone's ship id (see list_drones)." },
                        command = new { type = "string", description = "REQUIRED: native command name (default, goto, attack, defend, mine, build, donothing, repair, pickup, join)." },
                        target = new { type = "string", description = "Optional target descriptor: 'asteroid:<id>' / 'ship:<id>' / 'station:<id>' / 'warp:<id>' / a bare ship id, or none/omitted for a targetless (e.g. donothing) order." },
                    },
                    required = new[] { "droneId", "command" },
                }),
            },
        ];
        return supervisor ? definitions : definitions.Where(t => t.Name is not ("stop_bots" or "clear_bots" or "despawn_bot")).ToArray();
    }

    private static JsonElement Schema(object schema) =>
        JsonSerializer.SerializeToElement(schema);   // default naming: emit exact JSON-Schema keys (enum/default)

    // ── Dispatch ───────────────────────────────────────────────────────────

    public static CallToolResult Handle(string name, IDictionary<string, JsonElement>? args, BotManager mgr)
    {
        args ??= new Dictionary<string, JsonElement>();
        try
        {
            var result = name switch
            {
                "stop_bots" => Ok(JsonSerializer.Serialize(new { stopped = mgr.StopBots(null, false) })),
                "clear_bots" => Ok(JsonSerializer.Serialize(new { cleared = mgr.StopBots(null, true) })),
                "despawn_bot" => OptStr(args, "name") is { Length: > 0 } botName
                    ? Ok(JsonSerializer.Serialize(new { stopped = mgr.StopBots(botName, false) })) : Err("despawn_bot: required name is missing"),
                "spawn_bot" => SpawnBot(args, mgr),
                "bot_behavior" => ChangeBehavior(args, mgr),
                "spawn_scenario" => SpawnScenario(args, mgr),
                "get_perf_stats" => GetPerfStats(args, mgr),
                "run_hull_matrix" => RunHullMatrix(args, mgr),
                "run_scenario" => RunScenario(args, mgr),
                "get_weapon_coverage" => Ok(JsonSerializer.Serialize(mgr.Coverage.Json())),
                "get_side_intel" => Ok(JsonSerializer.Serialize(mgr.SideIntelReport())),
                "invest" => Invest(args, mgr),
                "list_drones" => ListDrones(args, mgr),
                "order_drone" => OrderDrone(args, mgr),
                "list_hulls" => Ok(JsonSerializer.Serialize(Catalog.RepresentativeCore().HullTypes.Values
                    .OrderBy(h => h.HullId).Select(h => new { id = h.HullId, name = h.Name }))),
                "list_parts" => Ok(JsonSerializer.Serialize(Catalog.AllParts()
                    .Select(p => new { id = p.Id, name = p.Name, category = p.Category }))),
                "list_active_bots" => Ok(JsonSerializer.Serialize(mgr.ActiveBots()
                    .Select(b => new {
                        name = b.Name, transport = b.Transport, shipId = b.ShipId, side = b.Side, hull = b.Hull,
                        role = b.Role, sector = b.Sector, behavior = b.Behavior,
                        state = b.State, defenseSector = b.DefenseSector,
                        target = b.Target, orderedTarget = b.OrderedTarget, engagers = b.Engagers,
                        pos = b.Position,
                        // P637 — role → target → route → staging + live motion.
                        targetSector = b.TargetSector, routeIndex = b.RouteIndex, route = b.RouteName,
                        stagingSector = b.StagingSector, stagePhase = b.StagePhase,
                        velocity = b.Velocity, speed = b.Speed, idle = b.Idle,
                        status = "active",
                    }).Cast<object>().Concat(mgr.RemovedBots().Select(b => (object)new {
                        name = b.Name, shipId = b.ShipId, status = "removed", reason = b.Reason,
                    })))),
                _ => Err($"unknown tool '{name}'"),
            };
            return name == "spawn_bot" && result.IsError == true ? SpawnBotError(args, mgr, result) : result;
        }
        catch (ArgumentException ex)
        {
            return name == "spawn_bot" ? SpawnBotError(args, mgr, Err(ex.Message)) : Err(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return name == "spawn_bot" ? SpawnBotError(args, mgr, Err(ex.Message)) : Err(ex.Message);
        }
        catch (Exception ex)
        {
            var error = Err($"spawn failed unexpectedly: {ex.Message}");
            return name == "spawn_bot" ? SpawnBotError(args, mgr, error) : error;
        }
    }

    private static CallToolResult ChangeBehavior(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        if (OptStr(args, "name") is not { Length: > 0 } name) return Err("bot_behavior: name is required");
        string? behavior = OptStr(args, "push");
        if (behavior is not null && !BotRoutine.Valid(behavior)) return Err("bot_behavior: unknown behavior");
        return Ok(JsonSerializer.Serialize(new { count = mgr.ChangeBehavior(name, behavior) }));
    }

    internal static CallToolResult SpawnBotError(IDictionary<string, JsonElement> args, BotManager mgr, CallToolResult error)
    {
        int? side = OptInt(args, "side") ?? (mgr.ProbeSide >= 0 ? mgr.ProbeSide : null);
        string reason = string.Join(" ", error.Content.OfType<TextContentBlock>().Select(c => c.Text));
        SpawnLaunch.LogFailure(side, OptStr(args, "hull") ?? "(unspecified)", reason);
        return Err(JsonSerializer.Serialize(new
        {
            ok = false, requested = 1, spawned = 0, failed = 1,
            sides = new[] { new { side, requested = 1, spawned = 0, failed = 1 } },
            failures = new[] { new { side, error = reason } },
        }));
    }

    private static CallToolResult SpawnBot(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        string? hullArg = OptStr(args, "hull");
        if (string.IsNullOrWhiteSpace(hullArg))
            return Err("spawn_bot: required argument `hull` (name or substring) is missing");

        string behavior = OptStr(args, "behavior") is { } bb && bb.Length > 0 ? bb : "idle";
        if (!BotRoutine.Valid(behavior))
            return Err($"spawn_bot: unknown behavior (use idle, weave, combat, miner, docker, deathmatch or chatter), got '{behavior}'");

        // target_sector is combat-only. Resolve it against the probe's live
        // sector map (same exact-over-substring rules as hulls/parts) BEFORE
        // anything touches the wire, so a bad name fails cheaply.
        short? targetSector = null;
        if (OptStr(args, "target_sector") is { } ts && ts.Length > 0)
        {
            if (behavior != "combat")
                return Err("spawn_bot: `target_sector` only applies to behavior 'combat'");
            targetSector = Catalog.ResolveSector(ts, mgr.ProbeClusters()).Id;
        }
        else if (args.ContainsKey("target_sector"))
        {
            return Err("spawn_bot: `target_sector` must be a non-empty sector id or name (and only applies to behavior 'combat')");
        }

        // All name/side validation happens BEFORE anything touches the wire.
        var hull = Catalog.ResolveHull(hullArg!);
        // P539b — optional per-bot tech LEVEL (0 = the hull's native preferred
        // loadout; N = each preferred part advanced N steps along its native
        // successor chain, stopping at the last successor that still mounts).
        int techLevel = 0;
        if (args.TryGetValue("tech_level", out var tlJe) && TryInt(tlJe) is { } tl && tl >= 0)
            techLevel = tl;
        // P556 — a combat bot with no explicit `parts` flies the RESOLVED tech
        // loadout: the effective hull (the scenario hull advanced floor(N/2)
        // steps along SuccessorHullId) with its native preferred parts advanced
        // N steps. The effective hull is what the spawn must REQUEST, so the
        // server mounts the successor hull, not the base.
        Catalog.TechLoadout? techLoadout = null;
        IReadOnlyList<ExpandedPartData> parts;
        if (args.TryGetValue("parts", out var partsJe) && AsStrings(partsJe) is { Count: > 0 } names)
            parts = Catalog.ResolveParts(names);
        else
            // P539b/P556 — a COMBAT bot's omitted-parts default is the hull's
            // NATIVE PREFERRED loadout at the requested tech level (level 0 ==
            // the scenario hull's own PreferredPartsTypes — now including its
            // real `Sm Shield 1` after P555 — gated by CanMount exactly like
            // native's UpgradeShip), NOT P539's "highest-power/lowest-PartId"
            // picks — the native preferred shield is what a real player can
            // kill. A caller who wants P539's dogfight gun names it explicitly
            // via `parts`. idle/weave keeps the standing parity loadout.
            parts = behavior is "combat" or "miner" or "docker" or "deathmatch" or "chatter"
                ? (techLoadout = Catalog.NativePreferredLoadout(hull.Id, hull.Name, techLevel)).Value.Parts
                : Catalog.DefaultParts();
        var flyHullId = techLoadout?.HullId ?? hull.Id;
        var flyHullName = techLoadout?.HullName ?? hull.Name;

        int? side = args.TryGetValue("side", out var sJe) ? TryInt(sJe) : null;

        // P433/P435 — optional real launcher/dispenser: `launcher` names one
        // explicitly ("default" = the default fighter-mounted missile launcher; a
        // name/substring resolves a real one of ANY kind — missile/mine/chaff/probe;
        // "none"/absent = gun-only, the standing default). The resolved launcher is
        // appended to the loadout and gated against the hull's real capability mask
        // by the spawner (gun-only if it does not fit).
        short? launcherId = null;
        string? launcherRequest = null;
        if (OptStr(args, "launcher") is { Length: > 0 } la && !la.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            launcherRequest = la;
            launcherId = la.Equals("default", StringComparison.OrdinalIgnoreCase)
                ? Catalog.DefaultLauncherPart().Id
                : Catalog.ResolveLauncher(la).Id;
        }

        var result = mgr.SpawnBot(flyHullId, flyHullName, side is { } sv ? (short)sv : null, parts, behavior, targetSector, launcherId, launcherRequest, reportFailure: false);
        if (!mgr.IsSpawnActive(result))
            throw new InvalidOperationException($"spawn_bot: bot '{result.Name}' disconnected or was disposed before reporting");
        return Ok(JsonSerializer.Serialize(new
        {
            ok = true,
            requested = 1, spawned = 1, failed = 0,
            sides = new[] { new { side = result.Side, requested = 1, spawned = 1, failed = 0 } },
            failures = Array.Empty<object>(),
            name = result.Name,
            shipId = result.ShipId,
            hull = result.Hull,
            side = result.Side,
            // P539b — the RESOLVED tech-level loadout by PART NAME (what the
            // operator actually asked this side to fly) and the level requested.
            techLevel,
            // P556 — the effective hull (successor hull the bot actually flies)
            // plus its HP, mounted shield (name + strength/regen) and gun.
            techProfile = techLoadout is { } tlx ? new
            {
                level = techLevel,
                hull = new { id = tlx.HullId, name = tlx.HullName, hitPoints = tlx.HitPoints },
                shield = Catalog.ShieldStats(tlx.Parts) is { } sh ? new { partId = sh.PartId, name = sh.Name, strength = sh.Strength, regen = sh.Regen } : null,
                gun = Catalog.FirstWeaponPartId(tlx.Parts) is { } gw ? Catalog.PartName(gw) : null,
            } : null,
            loadout = parts.Select(p => Catalog.PartName(p.PartId) ?? p.PartId.ToString()).ToArray(),
            // P473 — the REAL loadout the server granted (from the BUY_LOADOUT_ACK),
            // plus any partial-grant warning. Never a silent success.
            granted = new
            {
                hull = result.Granted.HullId,
                parts = result.Granted.Parts.Select(p => p.PartId).ToArray(),
                partCount = result.Granted.Parts.Count,
            },
            warning = result.Warning,
            launcher = launcherId is null ? null : Catalog.LauncherReadyTime(launcherId.Value) > 0 ? Catalog.ResolveLauncherName(launcherId.Value) : null,
            active = result.ActiveCount,
            note = "Bot is running in the background for the life of this MCP server process. list_active_bots shows it live.",
        }));
    }

    /// <summary>P430 — stage a whole fight in one call: <c>size</c> real combat
    /// bots per side (2×size total), split across the server's first two real
    /// sides, each spawned through the exact same <see cref="SpawnBot"/> path a
    /// caller would use manually. Returns a real per-side summary and names any
    /// genuine per-bot failure individually — a partial failure is reported, not
    /// swallowed. A completely-failed scenario is an error result; otherwise the
    /// (possibly partial) summary comes back as a normal result.</summary>
    /// <summary>P557 — dispatch <c>spawn_scenario</c>: the homogeneous P430
    /// path (size+hull) when no fleet/showcase/minefield args are present,
    /// otherwise the P557 mixed-fleet/showcase/minefield path.</summary>
    private static CallToolResult SpawnScenario(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        // P795 — arena was removed. Reject it explicitly instead of silently
        // treating it as march (the old alias would otherwise hide the removal).
        if (ArenaRequested(args)) return Err(ArenaRemovedError);
        if (args.ContainsKey("finale_side"))
            ValidateFinaleSides(ReadFinaleSettings(args, OptStr(args, "preset") == "showcase"), mgr.ValidSides());
        // P837 — the SKIRMISH's small-fleet meeting engagement: the single-player
        // host asks for it when the whole battle is a handful of bots (see
        // BotManager.ConfigureMeetingEngagement). Every other scenario keeps the
        // P539d staging/transit discipline untouched.
        mgr.SustainableRaidEnabled = OptBool(args, "sustainable_raid", def: false);
        mgr.ConfigureMeetingEngagement(OptBool(args, "meeting_engagement", def: false));
        bool mixed = args.ContainsKey("sides") || args.ContainsKey("fleet") || args.ContainsKey("fleet_a") || args.ContainsKey("fleet_b")
                     || (OptStr(args, "preset") is { Length: > 0 })
                     || args.ContainsKey("minefields") || args.ContainsKey("wingman");
        return mixed
            ? SpawnScenarioModern(args, mgr)
            : SpawnScenarioHomogeneous(args, mgr);
    }

    /// <summary>P900 — a recovery replay keeps a named target only if the new map has
    /// it; otherwise the side computes its clash as it does with no override.</summary>
    private static short? ScenarioTarget(IDictionary<string, JsonElement> args, string query, BotManager mgr)
    {
        try { return Catalog.ResolveSector(query, mgr.ProbeClusters()).Id; }
        catch (ArgumentException) when (args.ContainsKey("__target_optional"))
        {
            Console.Error.WriteLine($"[fleet] target_sector '{query}' is not on this map; using computed objectives");
            return null;
        }
    }

    private static CallToolResult SpawnScenarioHomogeneous(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        var finaleSettings = ReadFinaleSettings(args, false);
        var finaleNames = new List<string>();
        if (!args.TryGetValue("size", out var sizeJe) || TryInt(sizeJe) is not { } size || size < 1)
            return Err("spawn_scenario: required integer argument `size` (bots per side) must be ≥ 1");

        // Resolve the hull before anything touches the wire (default = the real
        // fighter spawn_bot / vizfight use), consistent with spawn_bot's stance.
        string? hullArg = OptStr(args, "hull");
        var hull = string.IsNullOrWhiteSpace(hullArg) ? Catalog.DefaultFighterHull() : Catalog.ResolveHull(hullArg!);

        short? targetSector = null;
        if (OptStr(args, "target_sector") is { } ts && ts.Length > 0)
            targetSector = ScenarioTarget(args, ts, mgr);
        else if (args.ContainsKey("target_sector"))
            return Err("spawn_scenario: `target_sector` must be a non-empty sector id or name");
        // P798 — the explicit showcase target is the optional override; without
        // it the bots compute the clash sector from their own intel.
        mgr.ConfigureScenarioTarget(targetSector);

        // P433 - optional real missile launcher for every bot in the scenario
        // (same resolution semantics as the spawn_bot `launcher` argument).
        var (launcherId, launcherRequest) = ResolveLauncherArg(args);

        // Accepted for old callers; scenarios now select against live techs.
        int techA = OptInt(args, "tech_a") ?? 0;
        int techB = OptInt(args, "tech_b") ?? 0;

        // Need two real sides to stage a fight.
        var sides = mgr.ValidSides();
        if (sides.Count < 2)
            return Err($"spawn_scenario: staging a fight needs at least two sides; this server has: {string.Join(", ", sides)}");
        short sideA = sides[0], sideB = sides[1];

        var spawnSlots = new List<SpawnBatch.Slot>();
        bool refill = OptBool(args, "refill", def: true);
        var flyHullIdA = hull.Id; var flyHullNameA = hull.Name;
        var flyHullIdB = hull.Id; var flyHullNameB = hull.Name;
        IReadOnlyList<ExpandedPartData> partsA = [], partsB = [];
        // P539d — `staging` (default for a travel scenario with a target sector)
        // makes each side gather at a staging point until its whole complement is
        // assembled before advancing together. P795 removed the arena alternative;
        // march is the only battle start.
        bool staging = OptBool(args, "staging", def: targetSector is not null);

        // P635 — multi-route wings (same rule as the mixed-fleet path): split each
        // side across all its distinct entry alephs into the rendezvous. `routes`
        // = "auto" (default) | "single"; `maxPerRoute` caps bots per route with the
        // excess to the least-loaded route. Only for a travelling, staging scenario.
        string routesArg = (OptStr(args, "routes") ?? "auto").ToLowerInvariant();
        int maxPerRoute = OptInt(args, "maxPerRoute") ?? 100;
        bool wantMultiRoute = routesArg == "auto" && staging;
        bool multiRoute = wantMultiRoute && targetSector is not null && mgr.RoutesReliable;
        short rz2 = wantMultiRoute && targetSector is { } rzv ? rzv : (short)0;
        var routePlans = new Dictionary<short, List<List<short>>>();
        var routeCounts = new Dictionary<short, int[]>();
        string routesNote = mgr.RoutesReliable ? "single (routes not split)"
            : "deferred until the scouts reveal the aleph graph (per-bot shortest path + sweep-on-stall)";
        if (multiRoute)
        {
            foreach (var side in new[] { sideA, sideB })
            {
                var routes = mgr.FindRoutes(rz2, mgr.FindSideHomeSector(side), 3);
                if (routes.Count >= 2)
                {
                    routePlans[side] = routes;
                    routeCounts[side] = new int[routes.Count];
                }
            }
            if (routePlans.Count > 0)
                routesNote = string.Join("; ", routePlans.Select(kv =>
                    $"{kv.Key}: {string.Join(" | ", kv.Value.Select(r => string.Join("→", r)))}"));
        }

        bool paceHome = OptBool(args, "pace_home", def: false);
        var homeRoster = new HomeRoster();
        string role = Showcase.ClassifyHull(Catalog.RepresentativeCore().HullTypes[hull.Id]).ToString();
        for (int i = 0; i < size; i++)
        {
            // P635 — least-loaded wing per side.
            IReadOnlyList<short>? raPath = null; int raIdx = -1;
            IReadOnlyList<short>? rbPath = null; int rbIdx = -1;
            if (routePlans.TryGetValue(sideA, out var rsA))
            { raIdx = BotManager.PickLeastLoadedRoute(routeCounts[sideA]); routeCounts[sideA][raIdx]++; raPath = rsA[raIdx]; }
            if (routePlans.TryGetValue(sideB, out var rsB))
            { rbIdx = BotManager.PickLeastLoadedRoute(routeCounts[sideB]); routeCounts[sideB][rbIdx]++; rbPath = rsB[rbIdx]; }
            var homeA = homeRoster.Assign(paceHome, size, sideA, i, role);
            var homeB = homeRoster.Assign(paceHome, size, sideB, i, role);
            spawnSlots.Add(new(i, sideA, flyHullNameA, () => mgr.SpawnBot(
                flyHullIdA, flyHullNameA, sideA, partsA, "combat", targetSector, launcherId, launcherRequest,
                useStaging: staging,
                routePath: raPath, routeIndex: raIdx, role: role, reportFailure: false,
                departure: homeA is not null ? mgr.CreateDeparture(homeA) : null), Priority: homeA?.Priority == true));
            spawnSlots.Add(new(i, sideB, flyHullNameB, () => mgr.SpawnBot(
                flyHullIdB, flyHullNameB, sideB, partsB, "combat", targetSector, launcherId, launcherRequest,
                useStaging: staging,
                routePath: rbPath, routeIndex: rbIdx, role: role, reportFailure: false,
                departure: homeB is not null ? mgr.CreateDeparture(homeB) : null), Priority: homeB?.Priority == true));
        }
        // Native lobby rank balance applies during a started showcase. Take
        // turns between fleets so a side's whole batch does not fill first.
        // Keep slot indices (and their routes) intact.
        var balancedSlots = spawnSlots.GroupBy(slot => slot.Side)
            .SelectMany(group => group.Select((slot, turn) => (slot, turn)))
            .OrderBy(item => item.turn).ThenBy(item => item.slot.Side == mgr.ProbeSide ? 1 : 0)
            .Select(item => item.slot).ToList();
        var batch = mgr.CreateScenarioBatch(mgr.Partition?.Select(balancedSlots) ?? balancedSlots, args, sideA, sideB);
        if (mgr.PlanOnly) return Ok(JsonSerializer.Serialize(new { sideA = batch.Counts(sideA), sideB = batch.Counts(sideB), slots = mgr.ScenarioSlots(), totals = new[] { new { side = sideA, requested = size }, new { side = sideB, requested = size } } }));
        batch.Run(refill, mgr.IsSpawnActive);
        var grants = GrantReports(batch, mgr.Partition is not null);
        int warnings = batch.Results.Count(r => r.Warning is not null);

        finaleNames.AddRange(batch.Results.Select(r => r.Name));   // P656 finale roster from the P657 spawn batch
        var finale = mgr.ConfigureFinale(finaleSettings, finaleNames);
        var summary = new
        {
            finale,
            size,
            hull = hull.Name,
            targetSector,
            launcher = launcherId is null ? null : Catalog.ResolveLauncherName(launcherId.Value),
            // P539d — the fair-contact mode this scenario ran in (P795: march is
            // the only battle start; arena was removed).
            mode = staging ? "march" : "travel",   // "march" = launch home → wings through the alephs → stage → converge
            staging,
            routes = routesNote,
            maxPerRoute,
            loadoutPolicy = "current side techs and dock station; legacy synthetic levels ignored",
            ignoredLegacyTech = new { sideA = techA, sideB = techB },
            refill,
            sideA = batch.Counts(sideA),
            sideB = batch.Counts(sideB),
            // P473 — the REAL granted loadout per bot and the partial-grant
            // warning count; a refusal surfaces as a per-bot failure above.
            grants,
            warnings,
            failures = batch.Failures,
            note = "Scenario bots run in the background for the life of this process; get_perf_stats reports their live update cadence.",
        };
        if (batch.Results.Count == 0 && (batch.Counts(sideA).requested + batch.Counts(sideB).requested > 0 || mgr.Partition is null))
            return Err(JsonSerializer.Serialize(summary));   // complete failure: an error result
        return Ok(JsonSerializer.Serialize(summary));
    }

    /// <summary>P557 — the mixed-fleet / showcase / minefield spawn path. See
    /// the tool description; the staging and wingman/mine/missile machinery
    /// operates over the resolved mixed fleet.</summary>
    private static CallToolResult SpawnScenarioModern(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        var core = Catalog.RepresentativeCore();
        string? preset = OptStr(args, "preset");
        if (preset == "flags" && mgr.Probe.World.Mission?.Goals.IsFlagsGame != true)
            return Err("spawn_scenario preset flags requires games[].goals.flags > 0 on the server");
        if (preset == "artifacts" && mgr.Probe.World.Mission?.Goals.IsArtifactsGame != true)
            return Err("spawn_scenario preset artifacts requires games[].goals.artifacts > 0 on the server");
        if (preset == "conquest" && mgr.Probe.World.Mission?.Goals.IsConquestGame != true)
            return Err("spawn_scenario preset conquest requires games[].goals.conquestPercentage > 0 on the server");
        if (preset == "kills" && mgr.Probe.World.Mission?.Goals.IsDeathMatchGame != true)
            return Err("spawn_scenario preset kills requires games[].goals.teamKills > 0 on the server");
        // P1133 — economy-free deathmatch (kill goal only + a map made without
        // mineable He3). One fighter per pilot, no support/economy seats, no
        // staging hold. A deathmatch WITH an economy keeps today's composition.
        bool economyFree = mgr.TryProbeEconomyFree(6000, out var economyObservation, out string economyWhy);
        if (economyFree)
            Console.WriteLine($"[deathmatch] spawn composition: fighters only ({economyObservation.KnownAsteroids} known asteroids, "
                + $"{economyObservation.MineableAsteroids} mineable) — {economyWhy}");
        double[] baseTruce = BotManager.ReadBaseTruceMinutes(args);
        double voiceLines = 0;
        if (args.TryGetValue("bot_voice_lines", out var voices)
            && (voices.ValueKind != JsonValueKind.Number || !voices.TryGetDouble(out voiceLines) || voiceLines is not (>= 0 and <= 60)))
            throw new ArgumentException("spawn_scenario: bot_voice_lines must be a number from 0 to 60");
        var heroTeams = BotManager.ReadHeroTeams(args);
        var bombMissions = BotManager.ReadBombMissions(args);
        bool teleports = BotManager.ReadTeleports(args);
        bool prizes = BotManager.ReadPrizes(args);
        var finaleSettings = preset is "flags" or "artifacts" or "conquest" or "kills" ? new ShowcaseFinale.Settings(AfterMinutes: 0)
            : ReadFinaleSettings(args, preset == "showcase");
        var finaleNames = new List<string>();
        var sideSpecs = ScenarioSideSpec.Read(args, mgr.ValidSides().Count);
        if (sideSpecs is not null) ValidateFinaleSides(finaleSettings, mgr.ValidSides());

        // P796 — loadout variety is the showcase default (every legal weapon gets
        // used); every other mode keeps the best selector unless the caller opts
        // in explicitly.
        string? loadoutMode = OptStr(args, "loadout_mode")?.ToLowerInvariant();
        if (loadoutMode is not (null or "best" or "varied"))
            return Err($"spawn_scenario: `loadout_mode` must be 'best' or 'varied', got '{loadoutMode}'");
        bool variety = loadoutMode is not null ? loadoutMode == "varied" : preset == "showcase";
        // P1133 — a fighter-only deathmatch buys the best legal fighter: the variety
        // rotation (spread across every hull/part) is the showcase's and is off here.
        if (economyFree) variety = false;
        long loadoutSeed = OptInt(args, "loadout_seed") ?? LoadoutVariety.DefaultSeed;
        if (args.ContainsKey("loadout_seed") && TryInt(args["loadout_seed"]) is { } sd && sd <= 0)
            return Err("spawn_scenario: `loadout_seed` must be a positive integer");
        mgr.ConfigureLoadoutVariety(variety, loadoutSeed);
        mgr.StartSeed = OptInt(args, "start_seed");
        Console.WriteLine($"[p796] loadout_mode={(variety ? "varied" : "best")} seed={loadoutSeed}");

        // Scenario-default native wingman behaviour mask (igc.h:785-794).
        short wingman = Showcase.DefaultScenarioWingman;
        if (args.TryGetValue("wingman", out var wj) && wj.ValueKind == JsonValueKind.Object)
        {
            bool any = false;
            short m = 0;
            if (BoolProp(wj, "strafe") is { } sf) { any = true; if (sf) m |= Showcase.WbbmStrafe; }
            if (BoolProp(wj, "use_missiles") is { } um) { any = true; if (um) m |= Showcase.WbbmUseMissiles; }
            if (BoolProp(wj, "use_mines") is { } umi) { any = true; if (umi) m |= Showcase.WbbmUseMines; }
            if (any) wingman = m;
        }

        // Fleet composition per side.
        bool showcase = preset is "showcase" or "flags" or "artifacts" or "conquest" or "kills";
        List<Showcase.FleetEntry> fleetA, fleetB;
        if (sideSpecs is not null)
        {
            fleetA = ResolveSideFleet(sideSpecs[0], args, core, showcase, "0");
            fleetB = ResolveSideFleet(sideSpecs[1], args, core, showcase, "1");
        }
        else if (showcase)
        {
            int sizeScale = OptInt(args, "size_scale") ?? 1;
            int countA = OptInt(args, "count_a") ?? 15 * Math.Max(1, sizeScale);
            int countB = OptInt(args, "count_b") ?? countA;
            if ((args.ContainsKey("count_a") && countA is < 1 or > 200)
                || (args.ContainsKey("count_b") && countB is < 1 or > 200))
                return Err("showcase count_a/count_b must be between 1 and 200");
            fleetA = economyFree ? Showcase.ComposeFighterFleet(core, countA).ToList() : Showcase.ComposeShowcaseFleetCount(core, countA).ToList();
            fleetB = economyFree ? Showcase.ComposeFighterFleet(core, countB).ToList() : Showcase.ComposeShowcaseFleetCount(core, countB).ToList();
        }
        else
        {
            var fa = ResolveFleetArg(args, "fleet_a", "a", core);
            var fb = ResolveFleetArg(args, "fleet_b", "b", core);
            var both = ResolveFleetArg(args, "fleet", "shared", core);
            if (fa is null && fb is null && both is null)
            {
                fleetA = HomogeneousFleet(args, core, "a");
                fleetB = HomogeneousFleet(args, core, "b");
            }
            else
            {
                fleetA = fa ?? both ?? HomogeneousFleet(args, core, "a");
                fleetB = fb ?? both ?? fa ?? HomogeneousFleet(args, core, "b");
            }
        }

        string? targetQuery = OptStr(args, "target_sector");
        if (args.ContainsKey("target_sector") && string.IsNullOrEmpty(targetQuery))
            return Err("spawn_scenario: `target_sector` must be a non-empty sector id or name");
        short? targetSector = showcase ? mgr.ConfigureShowcaseTarget(targetQuery)
            : targetQuery is not null ? ScenarioTarget(args, targetQuery, mgr) : null;
        if (!showcase) mgr.ConfigureScenarioTarget(targetSector);

        var sides = mgr.ValidSides();
        if (sides.Count < 2)
            return Err($"spawn_scenario: staging a fight needs at least two sides; this server has: {string.Join(", ", sides)}");
        short sideA = sides[0], sideB = sides[1];
        var participatingSides = sideSpecs is null ? new[] { sideA, sideB } : sides.ToArray();
        var fleets = new Dictionary<short, List<Showcase.FleetEntry>> { [sideA] = fleetA, [sideB] = fleetB };
        for (int i = 2; i < participatingSides.Length; i++)
            fleets[sides[i]] = ResolveSideFleet(sideSpecs![i], args, core, showcase, i.ToString());

        if (showcase && !economyFree)
            foreach (short side in participatingSides)
                fleets[side] = mgr.CivFleet(side, fleets[side].Sum(e => e.Count), fleets[side]).ToList();
        mgr.LimitsBombers = finaleSettings.BombersPerSide > 0;
        if (mgr.LimitsBombers)
            foreach (short side in participatingSides) fleets[side] = Showcase.LimitBombers(core, fleets[side], finaleSettings.BombersPerSide);
        fleetA = fleets[sideA]; fleetB = fleets[sideB];
        var (launcherId, launcherRequest) = ResolveLauncherArg(args);

        // P795 — march (home launch → alephs → staging → converge) is the only
        // battle start; the arena alternative was removed.
        bool staging = OptBool(args, "staging", def: targetSector is not null);
        // P1133 — an economy-free deathmatch keeps the caller's staging choice; the
        // per-bot drive skips the staging hold only on a warp-less map (Brawl), where
        // there is no aleph to stage behind. Multi-sector maps keep the ordinary
        // wing-crossing discipline so the fleets actually meet.
        int totalA = fleetA.Sum(e => e.Count);
        int totalB = fleetB.Sum(e => e.Count);

        // Per-bot spawn slots (mixed-fleet loadout resolution + mine/missile slicing).
        var slots = new List<ShowcaseSpawnSlot>();
        AddSideFleet(slots, fleetA, sideA, wingman, core);
        AddSideFleet(slots, fleetB, sideB, wingman, core);
        foreach (short side in participatingSides.Skip(2)) AddSideFleet(slots, fleets[side], side, wingman, core);

        // Lay minefields (native layer drones) BEFORE the fleets meet.
        var minefieldReports = new List<object>();
        if (!mgr.PlanOnly && !economyFree && (mgr.Partition is null || mgr.Partition.Index == 0) && args.TryGetValue("minefields", out var mfj) && mfj.ValueKind == JsonValueKind.Object)
            minefieldReports = LayMinefields(mfj, mgr, targetSector, sideA, sideB, core, participatingSides);

        var spawnSlots = new List<SpawnBatch.Slot>();
        bool refill = OptBool(args, "refill", def: true);

        // P635 — multi-route wings: split each side across ALL its distinct
        // entry alephs into the rendezvous (instead of funnelling the whole fleet
        // through one shortest-path mouth), giving each route its own staging
        // sector, staging/entry/exit instance and release gate. `routes` =
        // "auto" (default; split when ≥2 distinct routes exist) | "single"
        // (today's behaviour). `maxPerRoute` caps bots per route; the excess goes
        // to the least-loaded route (PickLeastLoadedRoute). Only meaningful for a
        // travelling, staging showcase to a rendezvous.
        string routesArg = (OptStr(args, "routes") ?? "auto").ToLowerInvariant();
        int maxPerRoute = OptInt(args, "maxPerRoute") ?? 100;
        bool wantMultiRoute = routesArg == "auto" && staging;
        bool multiRoute = wantMultiRoute && targetSector is not null && mgr.RoutesReliable;
        short rz2 = wantMultiRoute && targetSector is { } rzv ? rzv : (short)0;
        var routePlans = new Dictionary<short, List<List<short>>>();
        var routeCounts = new Dictionary<short, int[]>();
        string routesNote = mgr.RoutesReliable ? "single (routes not split)"
            : "deferred until the scouts reveal the aleph graph (per-bot shortest path + sweep-on-stall)";
        if (multiRoute)
        {
            foreach (var side in participatingSides)
            {
                var routes = mgr.FindRoutes(rz2, mgr.FindSideHomeSector(side), 3);
                if (routes.Count >= 2)
                {
                    routePlans[side] = routes;
                    routeCounts[side] = new int[routes.Count];
                }
            }
            if (routePlans.Count > 0)
                routesNote = string.Join("; ", routePlans.Select(kv =>
                    $"{kv.Key}: {string.Join(" | ", kv.Value.Select(r => string.Join("→", r)))}"));
        }

        // P637 — non-rendezvous roles (bombers) target the ENEMY HOME sector
        // (their own objective — the enemy's garrison), not the fighter
        // rendezvous, and get their OWN route/staging toward that target so
        // they never wait on a fighter wing's release. Resolved once per side
        // at spawn (same discovery as the fighter wings). Empty when the
        // enemy home can't be resolved (the bot then just goes to the
        // rendezvous like everyone else).
        var bomberPlans = new Dictionary<short, List<List<short>>>();
        var bomberCounts = new Dictionary<short, int[]>();
        foreach (var side in participatingSides)
        {
            short enemyHome = mgr.ScenarioEnemyHome(side, sideA, sideB) ?? -1;
            if (enemyHome < 0) continue;
            var bRoutes = mgr.FindRoutes(enemyHome, mgr.FindSideHomeSector(side), 3);
            if (bRoutes.Count > 0) { bomberPlans[side] = bRoutes; bomberCounts[side] = new int[bRoutes.Count]; }
        }

        bool paceHome = OptBool(args, "pace_home", def: false);
        var homeRoster = new HomeRoster();
        var supportOrdinals = new Dictionary<short, int>();
        var supportConfig = BotManager.SupportSettings.Read(DriverEnvironment.Get, args);
        for (int si = 0; si < slots.Count; si++)
        {
            var slot = slots[si];
            int ordinal = supportOrdinals.GetValueOrDefault(slot.Side);
            supportOrdinals[slot.Side] = ordinal + 1;
            string pilotRole = economyFree
                ? nameof(Showcase.HullRole.Fighter)
                : (mgr.CivSupportSlot(slot.Side, ordinal, slots.Count(s => s.Side == slot.Side), slot.Role)
                    ?? BotManager.SupportSlot(ordinal, slots.Count(s => s.Side == slot.Side), supportConfig.Share))
                    ? "support" : slot.Role.ToString();
            if (!economyFree && ordinal == 1 && mgr.Probe.World.Mission?.Goals.IsConquestGame == true) pilotRole = "boarder";
            // P637 — per-role target: a BOMBER's own objective is the ENEMY
            // HOME sector (its garrison), not the fighter rendezvous; every
            // other role converges on the rendezvous.
            short? botTarget = BotManager.ResolveScenarioTarget(
                mgr.Probe.World.Mission?.Goals is { IsDeathMatchGame: true, IsConquestGame: false }
                    || BotManager.BaseTruceOf(baseTruce, slot.Side, 0) > 0 ? Showcase.HullRole.Fighter : slot.Role, targetSector,   // a bomber under a truce fights at the battle sector
                mgr.ScenarioEnemyHome(slot.Side, sideA, sideB) ?? -1);

            // P635/P637 — assign this bot to the least-loaded wing of its
            // side. A bomber goes on its OWN (home → enemy-home) route wing,
            // never a fighter wing (whose rendezvous staging it would wait on).
            IReadOnlyList<short>? routePath = null;
            int routeIndex = -1;
            if (slot.Role == Showcase.HullRole.Bomber && botTarget >= 0
                && bomberPlans.TryGetValue(slot.Side, out var bs))
            {
                var bc = bomberCounts[slot.Side];
                routeIndex = BotManager.PickLeastLoadedRoute(bc);
                bc[routeIndex]++;
                routePath = bs[routeIndex];
            }
            else if (routePlans.TryGetValue(slot.Side, out var rs))
            {
                var counts = routeCounts[slot.Side];
                routeIndex = BotManager.PickLeastLoadedRoute(counts);
                counts[routeIndex]++;
                routePath = rs[routeIndex];
            }
            int sideCount = slots.Count(s => s.Side == slot.Side);
            var homeSlot = homeRoster.Assign(paceHome, sideCount, slot.Side, ordinal, pilotRole);
            spawnSlots.Add(new(si, slot.Side, slot.SourceHull, () =>
            {
                var spawned = mgr.SpawnBot(slot.FlyHullId, slot.FlyHullName, slot.Side, slot.Parts, "combat", botTarget,
                    slot.LauncherId, slot.LauncherName, useStaging: staging,
                    wingmanBehaviour: slot.Wingman, routePath: routePath, routeIndex: routeIndex,
                    role: pilotRole, reportFailure: false, loadoutVariety: variety,
                    departure: homeSlot is not null ? mgr.CreateDeparture(homeSlot) : null,
                    economyFree: economyFree);
                mgr.RegisterCivSlot(spawned.Name, ordinal, sideCount);
                return spawned;
            }, Priority: homeSlot?.Priority == true));
        }
        // Native lobby rank balance applies during a started showcase. Take
        // turns between fleets so a side's whole batch does not fill first.
        // Keep slot indices (and their routes) intact.
        var balancedSlots = spawnSlots.GroupBy(slot => slot.Side)
            .SelectMany(group => group.Select((slot, turn) => (slot, turn)))
            .OrderBy(item => item.turn).ThenBy(item => item.slot.Side == mgr.ProbeSide ? 1 : 0)
            .Select(item => item.slot).ToList();
        var batch = mgr.CreateScenarioBatch(mgr.Partition?.Select(balancedSlots) ?? balancedSlots, args, sideA, sideB);
        if (!mgr.PlanOnly) mgr.BeginBaseTruce(baseTruce);
        if (mgr.PlanOnly)
        {
            string plan = JsonSerializer.Serialize(new { sideA = batch.Counts(sideA), sideB = batch.Counts(sideB), slots = mgr.ScenarioSlots(), totals = participatingSides.Select(side => new { side, requested = fleets[side].Sum(e => e.Count) }) });
            if (sideSpecs is not null)
            {
                var report = System.Text.Json.Nodes.JsonNode.Parse(plan)!.AsObject();
                report["sides"] = JsonSerializer.SerializeToNode(participatingSides.Select(batch.Counts));
                if (participatingSides.Length > 2) { report.Remove("sideA"); report.Remove("sideB"); }
                plan = report.ToJsonString();
            }
            return Ok(plan);
        }
        batch.Run(refill, mgr.IsSpawnActive);
        var grants = GrantReports(batch, mgr.Partition is not null);
        int warnings = batch.Results.Count(r => r.Warning is not null);

        finaleNames.AddRange(batch.Results.Select(r => r.Name));   // P656 finale roster from the P657 spawn batch
        mgr.StartBaseTruceClock(baseTruce);
        mgr.SetVoiceLines(voiceLines);
        mgr.SetHeroTeams(heroTeams);
        mgr.SetBombMissions(bombMissions.On, bombMissions.Team);
        mgr.SetTeleports(teleports);
        mgr.SetPrizes(prizes);
        var finale = mgr.ConfigureFinale(finaleSettings, finaleNames);
        var (faRep, fbRep) = BuildFleetReport(core, slots, batch);
        var summary = new
        {
            finale,
            battleMode = staging ? "march" : "travel",
            mode = showcase ? "showcase" : (fleetA.Count > 1 || fleetB.Count > 1 ? "mixed-fleet" : "mixed-fleet"),
            preset,
            targetSector,
            staging,
            wingman,
            routes = routesNote,
            maxPerRoute,
            bombersTarget = "enemy home sector (P637 — non-rendezvous roles get their own route/staging toward their own objective, never wait on a fighter wing's release)",
            refill,
            sideA = new { side = sideA, requested = batch.Counts(sideA).requested, spawned = batch.Counts(sideA).spawned, failed = batch.Counts(sideA).failed, refilled = batch.Counts(sideA).refilled, fleet = faRep },
            sideB = new { side = sideB, requested = batch.Counts(sideB).requested, spawned = batch.Counts(sideB).spawned, failed = batch.Counts(sideB).failed, refilled = batch.Counts(sideB).refilled, fleet = fbRep },
            minefields = minefieldReports,
            grants,
            warnings,
            failures = batch.Failures,
            note = "Scenario bots run in the background for the life of this process; get_perf_stats reports their live update cadence. fleet and grants list actual accepted purchases selected from side techs and dock stations. Requested roles persist through later upgrades; legacy synthetic tech fields are ignored. Wingman flags are in `wingman`.",
        };
        string serialized = JsonSerializer.Serialize(summary);
        if (sideSpecs is not null)
        {
            var report = System.Text.Json.Nodes.JsonNode.Parse(serialized)!.AsObject();
            report["sides"] = JsonSerializer.SerializeToNode(participatingSides.Select(side => batch.Counts(side)));
            if (participatingSides.Length > 2) { report.Remove("sideA"); report.Remove("sideB"); }
            serialized = report.ToJsonString();
        }
        if (batch.Results.Count == 0 && (participatingSides.Sum(side => batch.Counts(side).requested) > 0 || mgr.Partition is null))
            return Err(serialized);
        return Ok(serialized);
    }

    private static object[] GrantReports(SpawnBatch batch, bool worker) => batch.Results.Select(r => worker ? (object)new
    {
        side = r.Side, name = r.Name, grantedHull = r.Granted.HullId,
        grantedParts = r.Granted.Parts.Select(p => p.PartId).ToArray(), warning = r.Warning, refilled = batch.WasRefilled(r.Name),
    } : new
    {
        side = r.Side, name = r.Name, grantedHull = r.Granted.HullId,
        grantedParts = r.Granted.Parts.Select(p => p.PartId).ToArray(), warning = r.Warning,
    }).ToArray();

    /// <summary>P557 — one spawn_scenario combat bot slot (fully resolved).</summary>
    private sealed record ShowcaseSpawnSlot(
        short FlyHullId, string FlyHullName, short Side, IReadOnlyList<ExpandedPartData> Parts,
        short? LauncherId, string? LauncherName, short Wingman,
        string SourceHull, int Tech, bool CarriesMines, Showcase.HullRole Role);

    /// <summary>Fleet entries seed roles; the seated client's real shop selects hardware.</summary>
    private static void AddSideFleet(List<ShowcaseSpawnSlot> slots, IReadOnlyList<Showcase.FleetEntry> fleet,
        short side, short wingman, StaticCore core)
    {
        foreach (var e in fleet)
            for (int i = 0; i < e.Count; i++)
                slots.Add(new(e.HullId, e.HullName, side, [], null, null, wingman,
                    e.HullName, e.Tech, false, Showcase.ClassifyHull(core.HullTypes[e.HullId])));
    }

    private static (List<object> A, List<object> B) BuildFleetReport(StaticCore core,
        List<ShowcaseSpawnSlot> slots, SpawnBatch batch)
    {
        if (slots.Count == 0) return ([], []);
        short first = slots[0].Side;
        List<object> ReportFor(short side) => batch.Results.Where(r => r.Side == side)
            .GroupBy(r => r.Granted.HullId).Select(g =>
            {
                var parts = g.First().Granted.Parts;
                return (object)new
                {
                    hull = core.HullTypes[g.Key].Name, hullId = g.Key, count = g.Count(),
                    loadoutSource = "current side techs at dock",
                    loadout = parts.Select(p => Catalog.PartName(p.PartId) ?? p.PartId.ToString()).ToArray(),
                    carriesMines = parts.Any(p => TechLoadoutSelector.Part(core, p.PartId).Type is DataPartTypeIGC.MineLauncher),
                    carriesMissiles = parts.Any(p => TechLoadoutSelector.Part(core, p.PartId).Type is DataPartTypeIGC.MissileLauncher),
                };
            }).ToList();
        return (ReportFor(first), ReportFor(slots.Select(s => s.Side).FirstOrDefault(s => s != first, first)));
    }

    /// <summary>P557 — lay minefields with native LAYER drones. For each side,
    /// `count` times: invest the side's layer-drone bucket to completion, wait
    /// for the drone, resolve the placement (default: in front of the enemy's
    /// arrival aleph in the rendezvous sector), and order the drone to BUILD
    /// there. Returns a report row per field.</summary>
    private static List<object> LayMinefields(JsonElement mfj, BotManager mgr, short? rendezvous,
        short sideA, short sideB, StaticCore core, IReadOnlyList<short>? participants = null)
    {
        var rows = new List<object>();
        string sideToken = Str(GetProp(mfj, "side"));
        if (sideToken.Length == 0) sideToken = "both";
        int count = OptIntProp(mfj, "count") ?? 1;
        if (count < 1) count = 1;
        string? atRaw = Str(GetProp(mfj, "at"));
        var sides = new List<short>();
        if (sideToken == "a") sides.Add(sideA);
        else if (sideToken == "b") sides.Add(sideB);
        else if (participants is { Count: > 2 })
        {
            if (short.TryParse(sideToken, out short selected) && participants.Contains(selected)) sides.Add(selected);
            else if (sideToken is "all" or "both") sides.AddRange(participants);
            else throw new ArgumentException("spawn_scenario: minefields.side must be all or an actual side id");
        }
        else { sides.Add(sideA); sides.Add(sideB); }

        foreach (var side in sides)
        {
            var layerBucket = mgr.FindLayerBucket(side);
            if (layerBucket is null)
            {
                rows.Add(new { side, bucket = "(none)", completed = false, error = "no native layer-drone bucket on this side (PilotType Layer not available on this civ/map) — no minefield laid" });
                continue;
            }
            // P560 — the layer drone must be fully BUILT before it can be
            // ordered to lay, so the invest observe window must span the
            // bucket's REAL build time (+ margin) — the old fixed 40 s was far
            // shorter than the 221 map's 90 s layer-bucket build, so the drone
            // never appeared and every field was reported "did not complete".
            string layerId = layerBucket.Value.Id;
            double observe = Math.Max(40.0, layerBucket.Value.TimeToBuildSec + 15.0);
            for (int i = 0; i < count; i++)
            {
                object? field = null;
                string? err = null;
                try
                {
                    short enemySide = participants is { Count: > 2 } ? mgr.SelectScenarioEnemy(side)
                        ?? throw new InvalidOperationException("no reachable living enemy observed for minefield placement")
                        : (side == sideA) ? sideB : sideA;
                    // Recovery re-runs layer orders on the fresh map. If scouts
                    // have not resolved a clash yet, defend the freshly observed
                    // home rather than carrying old coordinates/warp ids.
                    short? freshTarget = GetProp(mfj, "__fresh_map") is { ValueKind: JsonValueKind.True }
                        ? rendezvous ?? mgr.FindSideHomeSector(side) : rendezvous;
                    var placement = ResolveMinefieldPlacement(atRaw, mgr, freshTarget, side, enemySide, core, out var note);
                    var invest = mgr.Invest(side, layerId, null, observe);
                    if (invest.Completed && invest.Drone is { } drone && placement is { } pl)
                    {
                        var order = mgr.OrderDrone(drone.ShipId, "build", pl.TargetDesc);
                        field = new
                        {
                            side,
                            bucket = invest.BucketName,
                            droneShip = drone.ShipId,
                            droneType = drone.Type,
                            placementNote = note,
                            placementTarget = pl.TargetDesc,
                            orderSent = order.Sent,
                            orderAffirmative = order.AffirmativeObserved,
                            orderState = order.StateAfter,
                        };
                    }
                    else
                        err = invest.Completed
                            ? "layer-drone invest completed but no drone/placement resolved — no minefield laid"
                            : "layer-drone invest did not complete in window — no minefield laid";
                }
                catch (Exception ex)
                {
                    // P560 — a minefield failure (ambiguous/unknown bucket, wallet
                    // short, invest error, order refused) must NEVER abort the
                    // fleet spawn: report the error row and continue so the
                    // showcase still stages and launches both sides.
                    err = $"minefield error: {ex.Message}";
                }
                rows.Add(field ?? new { side, bucket = layerBucket, completed = false, error = err });
            }
        }
        return rows;
    }

    /// <summary>P557/P591d — resolve a minefield placement to an order_drone
    /// `build` target (native layer drones take a build order naming a
    /// location/a warp). Default: in front of the ENEMY's arrival aleph in the
    /// rendezvous sector — the aleph the enemy fleet transits to ENTER the
    /// rendezvous — so the arriving enemy flies into the field. P591d fixes the
    /// pre-P591d default (a single arbitrary outbound aleph, same for both
    /// sides, which landed on the wrong aleph) to be per-side: the enemy's home
    /// sector is resolved and its arrival aleph computed from the real map
    /// graph.</summary>
    private static (string TargetDesc, string Note)? ResolveMinefieldPlacement(string atRaw, BotManager mgr,
        short? rendezvous, short layingSide, short enemySide, StaticCore core, out string note)
    {
        note = "";
        if (atRaw is { Length: > 0 } && atRaw.StartsWith("aleph:", StringComparison.OrdinalIgnoreCase))
        {
            var from = Catalog.ResolveSector(atRaw["aleph:".Length..].Trim(), mgr.ProbeClusters());
            var warp = mgr.FindWarpToSector(rendezvous ?? from.Id, from.Id);
            if (warp is not { } w)
            {
                note = $"could not resolve an aleph in {rendezvous} connecting to {from.Name}";
                return null;
            }
            note = $"in front of aleph to {from.Name} ({w.WarpId})";
            return ($"warp:{w.WarpId}", note);
        }
        if (rendezvous is { } rz)
        {
            // P591d — the enemy's actual arrival aleph: find the enemy side's
            // home sector, then the warp the enemy fleet transits through to
            // enter the rendezvous. Each side lays across ITS enemy's arrival
            // aleph (so the two fields sit at the two contested alephs, not
            // both on one arbitrary aleph — the pre-P591d bug).
            short? enemyHome = mgr.FindSideHomeSector(enemySide);
            if (enemyHome is { } eh && mgr.FindEnemyArrivalWarp(rz, enemySide, eh) is { } ew)
            {
                note = $"in front of enemy ({enemySide}) arrival aleph {ew.WarpId} (from {eh}) in sector {rz}";
                return ($"warp:{ew.WarpId}", note);
            }
            // Fallback: any outbound aleph in the rendezvous (pre-P591d
            // behaviour) — only when the enemy's route/home cannot be resolved.
            var warp = mgr.FindArrivalWarp(rz);
            if (warp is { } wa)
            {
                note = $"in front of an arrival aleph {wa.WarpId} in sector {rz} (enemy home unresolved — fallback)";
                return ($"warp:{wa.WarpId}", note);
            }
            note = $"could not resolve an arrival aleph in sector {rz}";
            return null;
        }
        note = "no target_sector and no explicit 'at' — minefield placement unresolved";
        return null;
    }

    private static JsonElement? GetProp(JsonElement obj, string key)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        if (obj.TryGetProperty(key, out var v)) return v;
        return null;
    }
    private static int? OptIntProp(JsonElement? obj, string key)
    {
        if (obj is not { ValueKind: JsonValueKind.Object } o) return null;
        if (o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        return null;
    }
    private static string Str(JsonElement? je) => je is { ValueKind: JsonValueKind.String } s ? s.GetString() ?? "" : "";


    /// <summary>Parse a fleet JSON array of {hull,count,tech} into validated
    /// real <see cref="Showcase.FleetEntry"/>s; null when the key is absent.</summary>
    private static List<Showcase.FleetEntry>? ResolveFleetArg(IDictionary<string, JsonElement> args, string key, string label, StaticCore core)
    {
        if (!args.TryGetValue(key, out var je) || je.ValueKind != JsonValueKind.Array) return null;
        var specs = new List<(string Hull, int Count, int Tech)>();
        foreach (var el in je.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) throw new ArgumentException($"spawn_scenario: {key} entry must be an object {{ hull, count, tech? }}");
            if (!el.TryGetProperty("hull", out var hJ) || hJ.ValueKind != JsonValueKind.String)
                throw new ArgumentException($"spawn_scenario: {key} entry is missing a string `hull`");
            int cnt;
            if (!el.TryGetProperty("count", out var cJ) || cJ.ValueKind != JsonValueKind.Number || !cJ.TryGetInt32(out cnt))
                throw new ArgumentException($"spawn_scenario: {key} entry '{hJ.GetString()}' needs an integer `count`");
            int tech = el.TryGetProperty("tech", out var tJ) && tJ.ValueKind == JsonValueKind.Number && tJ.TryGetInt32(out var ti) ? ti : 0;
            specs.Add((hJ.GetString()!, cnt, tech));
        }
        return Showcase.ResolveFleet(core, specs, label).ToList();
    }

    /// <summary>The homogeneous single-slot fleet: `size` bots of the resolved
    /// `hull` at the side's per-side tech level.</summary>
    private static List<Showcase.FleetEntry> HomogeneousFleet(IDictionary<string, JsonElement> args, StaticCore core, string sideLabel)
    {
        if (!args.TryGetValue("size", out var sizeJe) || TryInt(sizeJe) is not { } size || size < 1)
            throw new ArgumentException("spawn_scenario: required integer argument `size` (bots per side) must be ≥ 1 (or give `fleet`/`fleet_a`/`fleet_b`/`preset`)");
        string? hullArg = OptStr(args, "hull");
        var hull = string.IsNullOrWhiteSpace(hullArg) ? Catalog.DefaultFighterHull() : Catalog.ResolveHull(hullArg!);
        int tech = sideLabel == "a" ? OptInt(args, "tech_a") ?? 0 : OptInt(args, "tech_b") ?? 0;
        Showcase.ResolveFleet(core, new[] { (hull.Name, size, tech) }, sideLabel);
        return new List<Showcase.FleetEntry> { new(hull.Id, hull.Name, size, tech) };
    }

    private static bool? BoolProp(JsonElement obj, string key)
    {
        if (obj.TryGetProperty(key, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
            return v.GetBoolean();
        return null;
    }

    /// <summary>P430 — aggregate the real per-bot update-cadence statistics (an
    /// optional <c>bot</c> name substring restricts the aggregate to one bot).
    /// See <see cref="BotManager.GetPerfStats"/> for what the numbers mean.</summary>
    private static CallToolResult GetPerfStats(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        string? filter = OptStr(args, "bot");
        var ps = mgr.GetPerfStats(filter is { Length: > 0 } ? filter : null);
        // P539 — the real per-bot / per-side combat stats from the bots' own
        // wire/world events, so hit rate and kills are measurable from MCP.
        var cs = mgr.GetCombatSummary();
        return Ok(JsonSerializer.Serialize(new
        {
            perBotCpu = mgr.BenchmarkBotCpu(),
            transports = mgr.TransportStatus(),
            botCount = ps.Cadence.BotCount,
            interval = Stat(ps.Cadence.Interval),
            jump = Stat(ps.Cadence.Jump),
            units = "interval = seconds between successive real position updates; jump = meters moved per update; each mean/p95/worst over the last 200 samples per contributing bot.",
            // P633 — the bot decision loop's own health (item 1): decision-pass
            // time distribution, the effective per-bot decision rate and the
            // fleet rate, plus sampled process CPU/RSS/GC and decode throughput.
            decisionPassMs = new
            {
                mean = ps.DecisionPass.MeanMs,
                p50 = ps.DecisionPass.P50Ms,
                p95 = ps.DecisionPass.P95Ms,
                max = ps.DecisionPass.MaxMs,
            },
            decisionRateHz = ps.DecisionRateHz,
            idleWithTarget = new
            {
                currentCount = ps.IdleWithTarget.CurrentCount,
                botsLastMinute = ps.IdleWithTarget.BotsLastMinute,
                sampleAgeSeconds = ps.IdleWithTarget.SampleAgeSeconds,
                units = "Distinct active undocked bots idle with a target, sampled each second; botsLastMinute counts each bot once over 60 seconds. Idle means speed < 1 m/s and no movement for > 5 seconds.",
            },
            finale = mgr.FinaleStatus(),
            research = mgr.ResearchStatus(),
            commanderOrders = mgr.CommanderOrders(),
            decisionOverruns = mgr.DecisionOverruns,
            stall = StallWatchdog.JsonSnapshot(ps.Stall),
            removedBots = mgr.RemovedBots(),
            fleetDecisionRateHz = ps.FleetDecisionRateHz,
            resources = new
            {
                cpuFraction = ps.Resources.CpuFraction,
                rssMb = ps.Resources.RssMb,
                gcGen0 = ps.Resources.Gen0,
                gcGen1 = ps.Resources.Gen1,
                gcGen2 = ps.Resources.Gen2,
            },
            maxGateHoldMs = ps.MaxGateHoldMs,
            decodeMbPerSec = ps.DecodeMbPerSec,
            // P636d — the snapshot-PUBLISH cost on the receive threads (publishes/s
            // and receive-side rebuild ms/s aggregated across every world) and the
            // decode lag (age of the newest applied update vs wall, mean/p95/max).
            // When ALLEGIANCE_BOT_DECISION_SNAPSHOT=off both publish rates are 0 —
            // the fix this task makes to the P636c switch (which only stopped the
            // read, not the write).
            snapshotPublishPerSec = ps.SnapshotStats.PublishPerSec,
            snapshotPublishMsPerSec = ps.SnapshotStats.PublishMsPerSec,
            decodeLagMs = new
            {
                mean = ps.SnapshotStats.DecodeLagMean,
                p95 = ps.SnapshotStats.DecodeLagP95,
                max = ps.SnapshotStats.DecodeLagMax,
            },
            // P539b — per-bot combat stats (real wire/world events, all
            // attributed to the shooter: shots = real fired rounds, hits = the
            // ones THIS bot caused, split by target side + shield/hull).
            combat = new
            {
                shotsFired = cs.ShotsFired,
                shipHits = cs.ShipHits,          // damaging hits on ENEMY ships
                kills = cs.Kills,
                hitRate = cs.OverallHitRate,
                friendlyHits = cs.FriendlyHits,          // friendly fire by our bots
                enemyShieldHits = cs.EnemyShieldHits,    // enemy hits absorbed by shield
                enemyHullHits = cs.EnemyHullHits,        // enemy hull-or-worse hits
                podsCreated = cs.PodsCreated,
                podsDocked = cs.PodsDocked,
                podsRestarted = cs.PodsRestarted,
                podsLingering = cs.PodsLingering,
                // P556 — mean time-to-kill per side (first DAMAGING enemy hit on a
                // victim → its death, from the MCP's real wire events), the
                // survivability metric that shows the tech effect even when kills
                // are few. null = no kill with a recorded first hit this run.
                timeToKill = new
                {
                    sideA = TtkReport(0),
                    sideB = TtkReport(1),
                },
                perBot = cs.Bots.Select(b => new
                {
                    name = b.Name, side = b.Side,
                    shotsFired = b.ShotsFired, shipHits = b.ShipHits, kills = b.Kills,
                    hitRate = b.HitRate,
                    enemyShieldHits = b.EnemyShieldHits, enemyHullHits = b.EnemyHullHits,
                    friendlyHits = b.FriendlyHits, noneHits = b.NoneHits,
                    isPod = b.IsPod, podDocked = b.PodDocked,
                    podRestarts = b.PodRestarts,
                }),
            },
            // P635 — per-route (wing) arrival counts, so the multi-route split is
            // verifiable per entry aleph (each wing's assigned vs arrived).
            routes = mgr.RouteArrivals()
                .Select(r => new { side = r.Side, routeIndex = r.RouteIndex, route = r.RouteName, assigned = r.Assigned, arrived = r.Arrived })
                .ToList(),
            decisionFailures = new
            {
                consecutiveWorkerPasses = ps.ConsecutiveWorkerPasses,
                bots = ps.FailedBots.Select(b => new { name = b.Name, consecutiveBotPasses = b.Passes }),
            },
        }));
    }

    private static object Stat(MetricStat s) => new
    {
        mean = s.Mean,
        p95 = s.P95,
        worstBot = s.WorstBot,
        worstValue = s.WorstValue,
    };

    /// <summary>P556 — the per-side time-to-kill report fragment (mean seconds
    /// + sample count), or null when no kill had a recorded first hit.</summary>
    private static object? TtkReport(short side)
    {
        if (BotManager.MeanTimeToKill(side) is not { } mean) return null;
        return new { meanSeconds = mean, samples = BotManager.TimeToKillCount(side) };
    }

    /// <summary>
    /// P432 — the hull/weapon test matrix: plan the cartesian product of real
    /// (hull × weapon × size) combinations up front (pure), then execute each
    /// runnable combination against the live server for a real observation
    /// window, capturing a real per-combination row. Executes combinations
    /// sequentially and clears each one's own bots before the next, so
    /// measurements never bleed. Returns one row per combination; a real,
    /// specific per-combination compatibility error row for a weapon that does
    /// not mount on a hull (never a silent skip, never a whole-matrix crash).
    /// A matrix in which no combination ran at all is an error result; a partial
    /// matrix is a normal result with the per-row outcomes.
    /// </summary>
    private static CallToolResult RunHullMatrix(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        if (!args.TryGetValue("hulls", out var hullsJe) || AsStrings(hullsJe) is not { Count: > 0 } hulls)
            return Err("run_hull_matrix: required argument `hulls` (array of real hull names/substrings) is missing or empty");

        // Weapons default to the real default weapon; sizes to the P430 presets.
        List<string>? weapons = args.TryGetValue("weapons", out var wJe) ? AsStrings(wJe) : null;
        if (weapons is { Count: 0 }) weapons = null;   // empty array == default
        List<int> sizes = args.TryGetValue("sizes", out var sJe) && AsInts(sJe) is { Count: > 0 } sArr
            ? sArr : new List<int> { 5, 10, 15 };

        short? targetSector = null;
        if (OptStr(args, "target_sector") is { } ts && ts.Length > 0)
            targetSector = Catalog.ResolveSector(ts, mgr.ProbeClusters()).Id;

        double observeSeconds = 45;
        if (args.TryGetValue("observe_seconds", out var oJe) && oJe.ValueKind == JsonValueKind.Number
            && oJe.TryGetDouble(out var od) && od > 0)
            observeSeconds = od;

        // P433 - optional real missile launcher (same resolution semantics).
        var (launcherId, launcherRequest) = ResolveLauncherArg(args);

        // Plan first (pure; any whole-matrix resolution error aborts before wire).
        List<MatrixPlanner.MatrixCombo> plan;
        try { plan = MatrixPlanner.Plan(hulls, weapons ?? [], sizes); }
        catch (ArgumentException ex) { return Err($"run_hull_matrix: {ex.Message}"); }

        var rows = new List<object>();
        int okCount = 0, errCount = 0;
        foreach (var combo in plan)
        {
            if (combo.Error is not null)
            {
                errCount++;
                rows.Add(new { hull = combo.HullName, weapon = combo.WeaponName, size = combo.Size, status = "error", error = combo.Error });
                continue;
            }
            try
            {
                var r = mgr.RunCombination(combo.HullId, combo.HullName, combo.WeaponPartId, combo.WeaponName,
                    combo.Size, targetSector, observeSeconds, launcherId, launcherRequest);
                okCount++;
                rows.Add(new
                {
                    hull = r.HullName, weapon = r.WeaponName, size = r.Size, status = "ok",
                    sideA = new { spawned = r.SpawnedA, killed = r.KilledA, survived = r.SurvivedA },
                    sideB = new { spawned = r.SpawnedB, killed = r.KilledB, survived = r.SurvivedB },
                    timeToFirstKill = r.TimeToFirstKill,
                    // P473 — the REAL hull each spawned bot was granted (all equal
                    // when the harness grant let every bot buy the combo's hull)
                    // and how many bots got a partial-grant warning.
                    grantedHulls = r.GrantedHullIds,
                    partialGrants = r.PartialGrants,
                    cadence = new
                    {
                        botCount = r.Perf.BotCount,
                        interval = Stat(r.Perf.Interval),
                        jump = Stat(r.Perf.Jump),
                    },
                });
            }
            catch (Exception ex)
            {
                errCount++;
                rows.Add(new { hull = combo.HullName, weapon = combo.WeaponName, size = combo.Size, status = "error", error = ex.Message });
            }
        }

        var summary = new
        {
            combos = rows,
            total = rows.Count,
            ok = okCount,
            errors = errCount,
            observeSeconds,
            targetSector,
            note = "One row per (hull, weapon, size) combination. kills = real KILL_SHIP events whose victim was that combination's own ship; on this server a player-owned ship EJECTS to a lifepod before a true death, so a real kill follows the pod being destroyed (the P107 mechanic). Each combination's bots were cleared (each ended its own real connection) before the next ran.",
        };
        if (okCount == 0)
            return Err(JsonSerializer.Serialize(summary));   // nothing actually ran: an error result
        return Ok(JsonSerializer.Serialize(summary));
    }

    /// <summary>
    /// P474/P490 — run ONE live-verification parity scenario (bomber_run /
    /// capture_attempt / elimination_run) against the live server and return its
    /// structured observed-outcome report as JSON. Delegates the whole choreography +
    /// observation to <see cref="BotManager.RunScenario"/>; this layer only
    /// parses the tool args and resolves the optional sector against the probe's
    /// live map (before anything touches the wire, the same cheap-fail stance as
    /// the other tools). A genuine preflight failure (bad preset, no target
    /// station, unresolvable plan) is a specific error result.
    /// </summary>
    private static CallToolResult RunScenario(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        string preset = OptStr(args, "preset") is { Length: > 0 } p ? p : "";
        if (!BotManager.IsSupportedScenarioPreset(preset))
            return Err($"run_scenario: required argument `preset` must be 'bomber_run', 'capture_attempt' or 'elimination_run', got '{preset}'");

        int size = 1;
        if (args.TryGetValue("size", out var sizeJe) && TryInt(sizeJe) is { } sz && sz >= 1)
            size = sz;

        short? targetSector = null;
        if (OptStr(args, "target_sector") is { } ts && ts.Length > 0)
            targetSector = Catalog.ResolveSector(ts, mgr.ProbeClusters()).Id;

        double timeoutSeconds = 90;
        if (args.TryGetValue("timeout_seconds", out var toJe) && toJe.ValueKind == JsonValueKind.Number
            && toJe.TryGetDouble(out var tod) && tod > 0)
            timeoutSeconds = tod;

        string report = mgr.RunScenario(preset, size, targetSector, timeoutSeconds);
        return Ok(report);
    }

    /// <summary>P486 — <c>invest</c>: parse the side/bucket/amount/observe args
    /// and delegate to the commander tool in <see cref="BotManager.Invest"/>.
    /// Resolution errors (unknown/ambiguous bucket, unknown side, wallet short)
    /// throw and surface as specific error results.</summary>
    private static CallToolResult Invest(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        if (!args.TryGetValue("side", out var sideJe) || TryInt(sideJe) is not { } s)
            return Err("invest: required integer argument `side` (side id to invest on) is missing");
        string bucketArg = OptStr(args, "bucket") ?? "";
        if (string.IsNullOrWhiteSpace(bucketArg))
            return Err("invest: required argument `bucket` (drone-type / station-type name or id) is missing");
        int? amount = args.TryGetValue("amount", out var amtJe) ? TryInt(amtJe) : null;
        double observe = 20;
        if (args.TryGetValue("observe_seconds", out var oJe) && oJe.ValueKind == JsonValueKind.Number
            && oJe.TryGetDouble(out var od) && od > 0)
            observe = od;
        var r = mgr.Invest((short)s, bucketArg, amount, observe);
        return Ok(JsonSerializer.Serialize(r));
    }

    /// <summary>P486 — <c>list_drones</c>: parse side (and optional type filter)
    /// and delegate to <see cref="BotManager.ListDrones"/>.</summary>
    private static CallToolResult ListDrones(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        if (!args.TryGetValue("side", out var sideJe) || TryInt(sideJe) is not { } s)
            return Err("list_drones: required integer argument `side` (side id to list) is missing");
        string? type = OptStr(args, "type");
        var r = mgr.ListDrones((short)s, string.IsNullOrWhiteSpace(type) ? null : type);
        return Ok(JsonSerializer.Serialize(r));
    }

    /// <summary>P486 — <c>order_drone</c>: parse droneId/command/target and
    /// delegate to <see cref="BotManager.OrderDrone"/>. Unknown command / bad
    /// target / unobservable drone surface as specific errors.</summary>
    private static CallToolResult OrderDrone(IDictionary<string, JsonElement> args, BotManager mgr)
    {
        if (!args.TryGetValue("droneId", out var dj) || TryInt(dj) is not { } droneId)
            return Err("order_drone: required integer argument `droneId` is missing");
        string? command = OptStr(args, "command");
        if (string.IsNullOrWhiteSpace(command))
            return Err("order_drone: required argument `command` is missing");
        string? target = OptStr(args, "target");
        var r = mgr.OrderDrone((short)droneId, command, string.IsNullOrWhiteSpace(target) ? null : target);
        return Ok(JsonSerializer.Serialize(r));
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static (short? Id, string? Request) ResolveLauncherArg(IDictionary<string, JsonElement> args)
    {
        if (OptStr(args, "launcher") is { Length: > 0 } la && !la.Equals("none", StringComparison.OrdinalIgnoreCase))
            return la.Equals("default", StringComparison.OrdinalIgnoreCase)
                ? (Catalog.DefaultLauncherPart().Id, la)
                : (Catalog.ResolveLauncher(la).Id, la);
        return (null, null);
    }

    private static List<int>? AsInts(JsonElement je)
    {
        if (je.ValueKind != JsonValueKind.Array) return null;
        var list = new List<int>();
        foreach (var e in je.EnumerateArray())
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var i)) list.Add(i);
        return list.Count > 0 ? list : null;
    }

    private static CallToolResult Ok(string text) => Text(text, isError: false);
    private static CallToolResult Err(string text) => Text(text, isError: true);
    private static CallToolResult Text(string text, bool isError) => new()
    {
        Content = [new TextContentBlock { Text = text }],
        IsError = isError,
    };

    private static string? OptStr(IDictionary<string, JsonElement> a, string key) =>
        a.TryGetValue(key, out var je) ? Str(je) : null;

    internal static ShowcaseFinale.Settings ReadFinaleSettings(IDictionary<string, JsonElement> args, bool showcase)
    {
        double Number(string key, double fallback)
        {
            if (!args.TryGetValue(key, out var value)) return fallback;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && double.IsFinite(n)) return n;
            throw new ArgumentException($"spawn_scenario: {key} must be a finite number");
        }
        int Integer(string key, int fallback)
        {
            double value = Number(key, fallback);
            if (value != Math.Truncate(value) || value < int.MinValue || value > int.MaxValue)
                throw new ArgumentException($"spawn_scenario: {key} must be an integer");
            return (int)value;
        }
        // P819: give both showcase sides the same finale opportunity instead
        // of reinforcing the current kill lead (and side 0 on a tie).
        string side = showcase ? (args.TryGetValue("sides", out var sideArray) && sideArray.ValueKind == JsonValueKind.Array && sideArray.GetArrayLength() > 2 ? "all" : "both") : "leader";
        if (args.TryGetValue("finale_side", out var selection))
            side = selection.ValueKind == JsonValueKind.String ? selection.GetString()!
                : selection.ValueKind == JsonValueKind.Number && selection.TryGetInt32(out int id) ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "invalid";
        var result = new ShowcaseFinale.Settings(Number("finale_after_minutes", showcase ? 30 : 0), side,
            Number("finale_min_relaunch_share", .5), Integer("finale_min_kills_last_5_minutes", 5),
            Integer("finale_bombers", 12), Number("finale_escort_share", .1), Integer("finale_escort_cap", 12),
            (float)Number("finale_escort_radius", 1500), (float)Number("finale_escort_leash", 2500),
            // P896 — 0 keeps the P801 wave the AIX baseline was measured on; the P959
            // default 1 carries one extra hull per observed defender/loss.
            Number("finale_survival_margin", 1),
            // P959 — wing refit lead, the one early pressure wave, the wing cap and
            // the server finale deadline the commit rule races.
            Number("finale_prearm_minutes", 0), Number("finale_early_pressure_minutes", 0),
            Integer("finale_max_wing", 18), Number("finale_deadline_seconds", 900),
            args.TryGetValue("finale_reachable_strike", out var reachable) && reachable.ValueKind == JsonValueKind.True,
            Number("finale_plateau_seconds", 45), (float)Number("finale_engagement_range", 2500),
            args.TryGetValue("finale_weapon_envelope", out var envelope) && envelope.ValueKind == JsonValueKind.True,
            EarlyStrikes: args.TryGetValue("early_strikes", out var early) && early.ValueKind == JsonValueKind.True,
            GatherSeconds: Number("finale_gather_seconds", 0),
            ResonatorEvery: (int)Number("finale_resonator_every", 0),
            NovaBombEvery: (int)Number("finale_nova_bomb_every", 0),
            CrewSeconds: Number("finale_crew_seconds", 0),
            BombersPerSide: Integer("bombers_per_side", 0));
        result.Validate();
        return result;
    }

    private static int? OptInt(IDictionary<string, JsonElement> a, string key) =>
        a.TryGetValue(key, out var je) ? TryInt(je) : null;

    /// <summary>P795 — the arena battle-start mode was removed (Domingo,
    /// 2026-10-22: 200v200 arenas collapsed into a home-sector death loop).</summary>
    private const string ArenaRemovedError =
        "spawn_scenario: arena mode was removed in P795; use mode:\"march\" (the only battle start). "
        + "Both fleets now launch at home and march through the alephs to `target_sector`.";

    /// <summary>P795 — detect the retired arena request (`mode: "arena"` or the
    /// legacy `arena: true` flag). Kept only to return the clear removal error.</summary>
    private static bool ArenaRequested(IDictionary<string, JsonElement> args)
        => string.Equals(OptStr(args, "mode"), "arena", StringComparison.OrdinalIgnoreCase) || OptBool(args, "arena");

    private static bool OptBool(IDictionary<string, JsonElement> a, string key, bool def = false) =>
        a.TryGetValue(key, out var je)
            ? (je.ValueKind == JsonValueKind.True || je.ValueKind == JsonValueKind.False ? je.GetBoolean() : def)
            : def;

    private static string Str(JsonElement je) =>
        je.ValueKind == JsonValueKind.String ? je.GetString() ?? "" : "";

    private static int? TryInt(JsonElement je) =>
        je.ValueKind == JsonValueKind.Number && je.TryGetInt32(out var i) ? i : null;

    private static List<string>? AsStrings(JsonElement je)
    {
        if (je.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var e in je.EnumerateArray())
            if (e.ValueKind == JsonValueKind.String) list.Add(e.GetString()!);
        return list;
    }
}
