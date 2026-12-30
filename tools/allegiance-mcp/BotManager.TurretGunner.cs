using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// P814 — the bot-side turret gunner slice of <see cref="BotManager"/> (partial
/// class, shares the private <c>BotManager</c> members). Implements the three
/// gunner behaviours against the PORT's existing native-faithful boarding +
/// turret-gunner machinery (P108/P109/P464/P803 — the same server/client code
/// human gunners use):
/// <list type="number">
/// <item><b>Boarding</b> — a docked, eligible bot prefers to board a teammate's
/// docked turret carrier with a free, equipped seat instead of launching its own
/// ship (item 4a, native <c>BoardShip</c>, FedSrv.CPP:2322-2475; the free-seat
/// count is the native <c>MaxWeapons − MaxFixedWeapons</c> measure the client
/// already uses, teleportpane.cpp:520-531). On <c>BOARD_NACK</c> or timeout it
/// falls back to launching normally (item 2).</item>
/// <item><b>Carrier gather</b> — a bot pilot docked in a turret hull holds its
/// launch for a bounded gather window so docked teammates can board (item 4a),
/// then undocks via <c>FM_C_DOCKED(48)</c> (<c>SendDocked</c>, the real undock
/// announce, Messages.h:402-404 / Server.Docking.cs:2127).</item>
/// <item><b>Gunner AI</b> — while boarded, drive the turret through the native
/// gunner path: aim via the shared Core <see cref="ShipDodgeLaw.SolveForImpact"/>
/// (native <c>solveForLead</c>, shipIGC.cpp:2463-2468), slew the turret at the
/// native <c>ExecuteTurretMove</c> rates (shipIGC.cpp:1640-1641), and emit the
/// <c>ACTIVE/INACTIVE_TURRET_UPDATE(99/100)</c> pair at the control cadence —
/// the exact same wire the human <c>TurretGunner.cs</c> uses. The server sets
/// <c>weaponsMaskIGC</c> on a valid ACTIVE (shipIGC.cpp:3358-3359), so a valid
/// ACTIVE = firing.</item>
/// </list>
/// Behaviour parity is the contract; visual presentation is irrelevant here
/// (no renderer). All decisions funnel through <see cref="GunnerPolicy"/>.
/// </summary>
internal sealed partial class BotManager
{
    /// <summary>Native control cadence (<c>c_dsecUpdateClient</c> = 0.15 s) —
    /// the interval between ACTIVE/INACTIVE turret sends, matching the human
    /// gunner cadence and the bot's own flight control cadence.</summary>
    private const float TurretControlDt = 0.15f;


    private static Showcase.HullRole RoleOf(ActiveBot bot)
        => Enum.TryParse<Showcase.HullRole>(bot.Role, true, out var r) ? r : Showcase.HullRole.Fighter;

    /// <summary>Whether this bot is currently a boarded TURRET gunner (its own
    /// ship is parented to a carrier and crews a real turret slot — not an
    /// observer, <c>BoardTurretObserver</c> = native NA).</summary>
    private static bool IsTurretGunner(ActiveBot bot, ConnectionSession cs, out short carrierId, out short mount)
    {
        carrierId = -1; mount = -1;
        if (cs.World.MyShipId is not { } my || !cs.World.Ships.TryGetValue(my, out var me)) return false;
        if (me.ParentId < 0) return false;
        if (me.BoardTurretId < 0 || me.BoardTurretId == ShipEntity.BoardTurretObserver) return false;
        carrierId = me.ParentId;
        mount = me.BoardTurretId;
        return true;
    }

    /// <summary>
    /// P814 — the gunner flow gate, called from <see cref="DriveCombat"/> before
    /// the normal launch path. Returns true when the gunner subsystem owns this
    /// bot's tick (it is driving a turret, gathering gunners, or waiting on a
    /// board); false lets the normal launch/flight proceed.
    /// </summary>
    private bool TryGunnerFlow(ActiveBot bot, double now)
    {
        if (bot is { Lease: not null, Cs: { } leased } && WaitForTeamMates(bot, leased, now)) return true;   // AP1E
        var tune = GunnerTuneFor(bot);
        if (!tune.Enable && !tune.CrewPlayers) return false;
        var cs = bot.Cs;
        if (cs is null) return false;
        if (cs.World.MyShipId is not { } my) return false;

        bool boarded; short parent, mount, station;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(my, out var me)) return false;
            boarded = me.ParentId >= 0;
            parent = me.ParentId;
            mount = me.BoardTurretId;
            station = me.StationId;
        }

        if (bot.CivCoverageDuty is "turret" or "gunner")
        {
            if (station < 0 && !bot.CivCoverageFlew)
            {
                bot.CivCoverageFlew = true;
                if (!boarded && bot.CivCrewDockLaunchPending && cs.World.Ships.TryGetValue(my, out var flying))
                {
                    CivCoverage.ObserveAccepted(bot.Side, cs.World.ResearchBriefing!.Epoch, my,
                        flying.HullId, flying.Loadout ?? [], true);
                    bot.CivCrewDockLaunchPending = false;
                }
            }
            if (boarded) CivCoverage.ObserveCrewed(cs);
            else if (station >= 0 && bot.CivCoverageFlew && !bot.CarrierHullBought)
            {
                ApplyCivCoverageDuty(bot, null); // every fresh purchase needs a new coverage allocation
                if (!GunnerTuneFor(bot).Enable) return false;
            }
        }

        // 1 — already a boarded turret gunner → drive the turret, nothing else.
        if (boarded)
        {
            if (mount >= 0 && mount != ShipEntity.BoardTurretObserver)
            {
                DriveTurretGunner(bot, cs, now, parent, mount);
                return true;
            }
            return false;   // observer (no turret slot) — normal life resumes
        }
        if (bot.Lease is not null) return station >= 0 && TryBoardForMoment(bot, cs, now);   // AP1B
        if (station >= 0 && tune.CrewPlayers && !bot.CarrierHullBought && TryCrewPlayer(bot, cs, station, now)) return true;
        if (!tune.Enable) return false;

        // 2 — docked: a carrier holds its launch for gunners; an eligible fighter
        // prefers to board a teammate carrier instead of launching. Not before the
        // side has found an enemy station (P745: fighters held docked or riding as
        // gunners stalled exploration, so a side never discovered the enemy base),
        // and never more than a fifth of the side in turret seats.
        // A gather or board attempt already under way always finishes (a carrier that
        // bought its hull must still launch); the gates only stop NEW ones.
        bool inProgress = bot.CarrierHullBought || bot.GunnerCarrierId is not null;
        if (station >= 0 && (inProgress || (SideKnowsEnemyStation(bot, cs) && !SideGunnerCapReached(bot, cs))))
        {
            if (ManageCarrierGather(bot, cs, now)) return true;
            if (TrySeekBoard(bot, cs, now)) return true;
        }
        return false;
    }

    private static bool SideKnowsEnemyStation(ActiveBot bot, ConnectionSession cs)
    {
        lock (cs.Gate)
            foreach (var st in cs.World.Stations.Values)
                if (st.SideId >= 0 && st.SideId != bot.Side) return true;
        return false;
    }

    /// <summary>At most a fifth of the side's ships ride in turret seats (at least one).</summary>
    private static bool SideGunnerCapReached(ActiveBot bot, ConnectionSession cs)
    {
        int sideShips = 0, gunners = 0;
        lock (cs.Gate)
            foreach (var ship in cs.World.Ships.Values)
            {
                if (ship.SideId != bot.Side) continue;
                sideShips++;
                if (ship.ParentId >= 0) gunners++;
            }
        if (!GunnerPolicy.Effective.Enable && bot.CivCoverageDuty is "turret" or "gunner"
            && Allegiance.Core.Strategy.CivExecutionPlan.TryRead(cs.World.ResearchBriefing?.Plan, out double share, out _))
            return gunners >= Math.Max(0, CivCoverage.CrewSlots(bot.CivFleetSize, share) - 1);
        return gunners >= Math.Max(1, sideShips / 5);
    }

    // ── 1. gunner AI: aim + fire through the native turret path ───────────

    private void DriveTurretGunner(ActiveBot bot, ConnectionSession cs, double now,
        short carrierId, short turretMount)
    {
        // The turret-facing integration needs to be continuous with the server's
        // authoritative ExecuteTurretMove, so seed once per gunning episode from
        // this gunner's own last-known pose (same choice as the human client,
        // Game1.TurretGunner.TurretSeedOrientation).
        if (!bot.TurretSeeded)
        {
            lock (cs.Gate)
                if (cs.World.Ships.TryGetValue(bot.ShipId, out var own) && own.Latest is { } up)
                    bot.TurretOrientation = up.Orientation.Copy();
            bot.TurretSeeded = true;
        }
        bot.GunnerCarrierId = carrierId;
        bot.TurretMount = turretMount;
        if (bot.GunnerBoardings == 0)
        {
            bot.GunnerBoardings++;
            if (bot.CivCoverageDuty == "gunner")
                Console.WriteLine($"[civ-mechanism] cookie={cs.World.Mission?.Cookie} side={bot.Side} pilot={bot.ShipId} stage=completed mechanism=gunner");
            Console.WriteLine($"[gunner] board ok: {bot.Name} (ship {bot.ShipId}) -> carrier {carrierId} turret mount {turretMount}");
        }

        var (weaponRange, projSpeed) = ResolveTurretBallistics(bot, cs, carrierId, turretMount);
        if (bot.Lease is not null) { LeaveIdleTurret(bot, cs, carrierId, now); AimAdoptedTurret(bot, cs, carrierId, weaponRange, projSpeed); return; }

        // Pick a target: who attacks the bomber or a friend beside it, else the
        // nearest, then an inbound hostile missile (native projectiles collide
        // with and destroy missiles — turrets legitimately shoot them down).
        if (!TryPickGunnerTarget(cs, carrierId, bot.Side, weaponRange, bot.GunnerTarget, out var targetPos, out var targetVel,
                out short targetId, out float dist) )
        {
            bot.GunnerTarget = -1;
            cs.SendInactiveTurret();    // no target → stop firing, keep tracking neutral
            return;
        }
        bot.GunnerTarget = targetId;

        Vector3 carrierPos, carrierVel;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(carrierId, out var carrier) || carrier.Latest is not { } cpose)
            { cs.SendInactiveTurret(); return; }
            carrierPos = cpose.Position;
            carrierVel = cpose.Velocity;
        }

        // Lead with the shared Core solver; fall back to the direct bearing when
        // no intercept exists (target receding).
        Vector3 aim = targetPos - carrierPos;
        bool lead = GunnerPolicy.TryLead(carrierPos, carrierVel, targetPos, targetVel, projSpeed, out var leadDir, out _);
        if (lead && leadDir.LengthSquared() > 1e-6f) aim = leadDir;
        else aim = aim.LengthSquared() > 1e-6f ? aim.Normalize() : bot.TurretOrientation.GetForward();

        float remaining = GunnerPolicy.SlewToward(bot.TurretOrientation, aim, TurretControlDt, GunnerTuneFor(bot));
        var controls = GunnerPolicy.AimControls(bot.TurretOrientation, aim);

        uint serverMs = GunnerServerTimeMs(cs);
        bool fire = GunnerPolicy.FireGate(remaining, dist, weaponRange, GunnerTuneFor(bot)) && serverMs != 0u;
        if (fire)
        {
            var update = ClientActiveTurretUpdate.FromLocalTime(cs.World.ServerClock,
                cs.World.ServerClock.ClientTimeSeconds(Environment.TickCount64), controls, bot.TurretOrientation);
            cs.SendActiveTurret(update.Time, update);
            bot.GunnerShots++;
            SampleGunnerTargetHealth(bot, cs, targetId);   // hit/kill bookkeeping
            if (bot.GunnerShots % 15 == 0)
                Console.WriteLine($"[gunner] {bot.Name} firing turret {turretMount} at {targetId} dist={dist:F0} remaining={remaining * 57.3f:F1}deg");
        }
        else
        {
            cs.SendInactiveTurret();
        }
    }

    /// <summary>The session clock's (SC1)
    /// estimated server sim-ms to stamp ACTIVE_TURRET_UPDATE (within the
    /// server's ±1.5 s window, shipIGC.cpp:3353-3354).</summary>
    private static uint GunnerServerTimeMs(ConnectionSession cs)
    {
        cs.TakePingEchoes();
        return cs.World.ServerClock.ServerTimeMs(Environment.TickCount64);
    }

    /// <summary>The ballistics of the weapon the gunner crews — the carrier's
    /// mounted turret weapon at this gunner's slot (from the same-side
    /// LOADOUT_CHANGE the port broadcasts), else this bot's own lead weapon's
    /// projectile. Zero speed → direct aim + no range gate.</summary>
    private static (float Range, float Speed) ResolveTurretBallistics(ActiveBot bot,
        ConnectionSession cs, short carrierId, short turretMount)
    {
        var core = Catalog.RepresentativeCore();
        lock (cs.Gate)
        {
            if (cs.World.Ships.TryGetValue(carrierId, out var carrier) && carrier.Loadout is { } ld)
            {
                foreach (var p in ld)
                {
                    if (p.MountId != turretMount || p.Amount <= 0) continue;
                    if (core.PartTypes.TryGetValue(p.PartId, out var part)
                        && part.Type is DataPartTypeIGC.Weapon w
                        && core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var r)
                        && r.Speed > 0 && r.Lifespan > 0)
                        return (r.Speed * r.Lifespan, r.Speed);
                }
            }
        }
        if (bot.WeaponPartId is { } wp && core.PartTypes.TryGetValue(wp, out var own)
            && own.Type is DataPartTypeIGC.Weapon w2
            && core.ProjectileTypes.TryGetValue(w2.ProjectileTypeId, out var r2) && r2.Speed > 0)
            return (r2.Speed * r2.Lifespan, r2.Speed);
        return (0f, 0f);
    }

    /// <summary>Pick the gunner's target among the visible enemies in the carrier's
    /// sector (<see cref="GunnerPolicy.PickTarget"/>: who attacks the bomber, who attacks
    /// a friend, the nearest); without one an inbound hostile missile. (Native turret projectiles hit and destroy
    /// missiles, so engaging them is legitimate.)</summary>
    private static bool TryPickGunnerTarget(ConnectionSession cs, short carrierId, short mySide, float range, short current,
        out Vector3 targetPos, out Vector3 targetVel, out short targetId, out float dist)
    {
        targetPos = default; targetVel = default; targetId = -1; dist = float.MaxValue;
        short sector;
        Vector3 carrierPos;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(carrierId, out var carrier) || carrier.Latest is not { } cp) return false;
            sector = carrier.SectorId;
            carrierPos = cp.Position;

            float bestD = float.MaxValue;
            var world = cs.World;
            var enemies = new List<GunnerPolicy.GunnerTarget>();
            foreach (var ship in world.Ships.Values)
            {
                if (ship.IsNotVisible || ship.IsDead || ship.IsGone || ship.SideId == mySide || world.AreAllied(mySide, ship.SideId)) continue;
                if (ship.SectorId != sector || ship.ParentId >= 0) continue;
                if (ship.Latest is not { } lu) continue;
                if (CombatTargetSelector.ClassifyTargetId(ship.HullId) == BotTargetClass.MinerDrone) continue;
                float d = (lu.Position - carrierPos).Length();
                bool afterCarrier = false, afterFriend = false;
                if (d <= range)
                {
                    var nose = lu.Orientation.GetForward();
                    afterCarrier = d <= GunnerPolicy.BomberGuardRing || GunnerPolicy.GoesFor(lu.Position, nose, carrierPos);
                    if (!afterCarrier)
                        foreach (var friend in world.Ships.Values)
                            if ((friend.SideId == mySide || world.AreAllied(mySide, friend.SideId)) && friend.SectorId == sector && friend.StationId < 0 && friend.ParentId < 0
                                && !friend.IsDead && !friend.IsGone && friend.Latest is { } fp && GunnerPolicy.GoesFor(lu.Position, nose, fp.Position))
                            { afterFriend = true; break; }
                }
                enemies.Add(new(ship.ShipId, d, lu.HullFraction, afterCarrier, afterFriend));
            }
            if (GunnerPolicy.PickTarget(enemies, range, current) is >= 0 and var picked && world.Ships[enemies[picked].Id].Latest is { } pl)
            {
                targetPos = pl.Position; targetVel = pl.Velocity;
                targetId = enemies[picked].Id; dist = enemies[picked].Distance;
                return true;
            }

            // No eligible enemy ship: engage an inbound hostile missile near the carrier.
            foreach (var m in cs.World.Missiles.Values)
            {
                if (m.ClusterId != sector) continue;
                float d = (m.Position - carrierPos).Length();
                if (d < bestD) { bestD = d; targetPos = m.Position; targetVel = Vector3.Zero; targetId = m.MissileId; }
            }
            if (targetId >= 0) { dist = bestD; return true; }
        }
        return false;
    }

    /// <summary>Best-effort hit/kill bookkeeping: while the gunner is firing at
    /// <paramref name="targetId"/>, a hull-fraction drop marks a hit and a dead
    /// target a kill. Approximate (the carrier owns the credited shooter), kept
    /// bounded — the authoritative per-shooter hit stream stays in the carrier's
    /// own SampleCombatStats.</summary>
    private static void SampleGunnerTargetHealth(ActiveBot bot, ConnectionSession cs, short targetId)
    {
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(targetId, out var t)) return;
            if (t.IsNotVisible)
            {
                if (bot.GunnerKills == 0 || bot.LastGunnerKill != targetId) { bot.GunnerKills++; bot.LastGunnerKill = targetId; }
                return;
            }
            if (t.Latest is { } lu && lu.HullFraction < bot.GunnerLastHull - 0.002f)
            {
                bot.GunnerHits++;
                bot.GunnerLastHull = lu.HullFraction;
            }
            else if (t.Latest is { } lu2)
            {
                bot.GunnerLastHull = lu2.HullFraction;
            }
        }
    }

    // ── 2. carrier gather: hold the launch so gunners can board ───────────

    /// <summary>Item 4a — while a bot pilot is docked in a turret-capable carrier
    /// hull, hold the launch for the bounded gather window (cut short when the
    /// seats fill or the pilot is needed urgently), then undock. Returns true
    /// while the carrier's launch is being managed here.</summary>
    private bool ManageCarrierGather(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (!GunnerPolicy.CanHost(RoleOf(bot))) return false;
        // A finale bomber never waits for gunners: the finale's massing is the
        // single-player payoff (P745: docked holds left the strike one bomber short at
        // the staging timeout). An already-bought gather still launches below.
        if (!bot.CarrierHullBought && (bot.FinaleBomberReserved || bot.FinaleBomberActive)) return false;
        var core = Catalog.RepresentativeCore();
        // The hull this bot is ABOUT TO LAUNCH in (bot.HullId, what the docked pre-buy
        // below seats it in) — not its live hull: a bot docked after dying is still a
        // lifepod, which has no turret seats, so no carrier ever qualified (Claude live
        // test: 0 boardings in a 15-minute showcase).
        if (!core.HullTypes.TryGetValue(bot.HullId, out var hull)) return false;
        int capacity = GunnerPolicy.TurretCapacity(hull);
        if (capacity <= 0) return false;             // not a turret carrier

        if (!bot.CarrierHullBought)
        {
            // Seat docked in the turret hull WITHOUT launching so gunners can
            // board it while both are docked (native BoardShip precondition,
            // FedSrv.CPP:2342-2345). Scope 1 ensured the turret mounts are armed.
            cs.SendBuyLoadout(bot.HullId, fLaunch: false, bot.Parts ?? []);
            bot.CarrierHullBought = true;
            bot.CarrierGatherUntil = now + GunnerTuneFor(bot).GatherSeconds;
            short stat;
            lock (cs.Gate) stat = cs.World.Ships.TryGetValue(bot.ShipId, out var sm) ? sm.StationId : (short)-1;
            Console.WriteLine($"[gunner] carrier {bot.Name} (ship {bot.ShipId}) docked in turret hull at station {stat}, holding launch up to {GunnerTuneFor(bot).GatherSeconds:F0}s for gunners");
            return true;
        }

        int gunners = CountCarrierGunners(cs, bot.ShipId);
        bool urgent = CarrierUrgentLaunch(bot, cs, now);
        int recruit = GunnerPolicy.RecruitLimit(capacity, GunnerTuneFor(bot));
        if (urgent || now >= (bot.CarrierGatherUntil ?? double.PositiveInfinity) || gunners >= recruit)
        {
            if (bot.CivCoverageDuty == "turret") bot.CivCrewDockLaunchPending = true;
            cs.SendDocked();                             // FM_C_DOCKED(48) undock announce
            bot.CarrierHullBought = false;
            bot.CarrierGatherUntil = null;
            bot.GunnerCarrierId = null;
            bot.MissionLaunchPending = false;            // this carrier life is launched
            bot.Launched = true;
            bot.GunnerKillsAtLaunch = gunners;
            Console.WriteLine($"[gunner] carrier {bot.Name} launching with {gunners}/{recruit} gunner(s){(urgent ? " (urgent)" : "")}");
            return true;
        }
        return true;                                     // still gathering — owned
    }

    /// <summary>Item 2 — count this carrier's current turret gunners: its live
    /// children in the TURRET state (the same free-seat definition the client
    /// already uses, ClientWorld.Apply(BoardNack)).</summary>
    private static int CountCarrierGunners(ConnectionSession cs, short carrierId)
    {
        int n = 0;
        lock (cs.Gate)
            foreach (var s in cs.World.Ships.Values)
                if (s.ParentId == carrierId && s.State == ShipStatusMessage.StateTurret) n++;
        return n;
    }

    /// <summary>Cut the gather short when the pilot is needed urgently: a finale
    /// go time (P801 release) or a friendly station under attack in the carrier's
    /// sector.</summary>
    private static bool CarrierUrgentLaunch(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.FinaleBomberActive && bot.FinaleReleaseAt is { } go && now >= go) return true;
        lock (cs.Gate)
        {
            foreach (var kv in bot.RecentStationAttackers)
                if (now - kv.Value < ThreatWindowSeconds) return true;
        }
        return false;
    }

    // ── 3. prefer-to-board: a docked fighter boards a teammate carrier ────

    /// <summary>Item 4a — a docked bot that may serve as a gunner prefers to
    /// board a same-side, docked turret carrier with a free seat at its own
    /// station instead of launching its own ship, unless the side is down to its
    /// minimum free pilots. Falls back to launching normally on BOARD_NACK or
    /// timeout (item 2). Returns true while the bot's launch is being deferred to
    /// await/confirm a board.</summary>
    private bool TrySeekBoard(ActiveBot bot, ConnectionSession cs, double now)
    {
        var role = RoleOf(bot);
        if (!GunnerPolicy.CanServeAsGunner(role)) return false;
        if (!GunnerPolicy.ShouldSeekBoard(role, FreePilotsOnSide(bot.Side), GunnerTuneFor(bot))) return false;

        short myStation;
        lock (cs.Gate) myStation = cs.World.Ships.TryGetValue(bot.ShipId, out var me) ? me.StationId : (short)-1;
        if (myStation < 0) return false;

        var core = Catalog.RepresentativeCore();
        short? candidate = FindBoardCandidate(cs, core, myStation, bot.Side, bot.GunnerCarrierId);

        // A board attempt is pending against this carrier.
        if (bot.GunnerCarrierId is { } pending && candidate == pending)
        {
            // A BOARD_NACK for our attempt → fall back to launching our own ship.
            if (cs.World.BoardFailureRevision > bot.GunnerBoardRev)
            {
                bot.GunnerBoardNacks++;
                bot.GunnerCarrierId = null;
                bot.GunnerParkUntil = null;
                Console.WriteLine($"[gunner] board nack: {bot.Name} refused by carrier {pending} — falling back to launching (FedSrv.CPP:6412-6416)");
                return false;
            }
            // Give the board a bounded window to reflect (SHIP_STATUS refresh).
            if (now - bot.GunnerSeekSince < GunnerTuneFor(bot).BoardConfirmSeconds) return true;
            bot.GunnerCarrierId = null;   // timed out → fall back to launching normally
            Console.WriteLine($"[gunner] {bot.Name} board of {pending} not confirmed in {GunnerTuneFor(bot).BoardConfirmSeconds:F0}s — launching own ship");
            return false;
        }
        if (candidate is null)
        {
            bot.GunnerCarrierId = null;
            // P814b scope 3 — a turret carrier may be docked at this station and
            // GATHERING but not yet boardable this instant (its hull refresh is a
            // tick behind, or its seats just freed). Park (defer OUR launch) so the
            // carrier's gather window overlaps us instead of us insta-launching
            // straight past it. Bounded by BoardParkSeconds; then launch normally.
            if (GunnerTuneFor(bot).Enable && HasDockedTurretCarrierAtStation(cs, core, myStation, bot.Side))
            {
                if (bot.GunnerParkUntil is null)
                {
                    bot.GunnerParkUntil = now + GunnerTuneFor(bot).BoardParkSeconds;
                    Console.WriteLine($"[gunner] {bot.Name} parked at station {myStation} awaiting a docked turret carrier's gather (up to {GunnerTuneFor(bot).BoardParkSeconds:F0}s)");
                }
                if (now < bot.GunnerParkUntil) return true;
                bot.GunnerParkUntil = null;
            }
            return false;   // no docked carrier with a free seat → launch normally
        }

        // Initiate the board.
        bot.GunnerParkUntil = null;
        cs.SendBoardShip(candidate.Value);
        bot.GunnerCarrierId = candidate;
        bot.GunnerSeekSince = now;
        bot.GunnerBoardRev = cs.World.BoardFailureRevision;
        Console.WriteLine($"[gunner] {bot.Name} boarding teammate carrier {candidate.Value} at station {myStation} (free turret seat) instead of launching own ship");
        return true;
    }

    /// <summary>
    /// Port addition (Domingo 2026-12-25) — a docked fighter mans a free, armed turret of a person's ship at its own station
    /// before it launches. The person buys the ship, waits a moment in the hangar and launches with a crew. It needs neither a
    /// known enemy base nor the side's share of gunners: a few pilots for one person never hold a side back. A strike's own
    /// bombers do not come. True while the server's answer is awaited.
    /// </summary>
    private bool TryCrewPlayer(ActiveBot bot, ConnectionSession cs, short station, double now)
    {
        var tune = GunnerTuneFor(bot);
        if (bot.PlayerBoardAsked is { } asked)
        {
            if (cs.World.BoardFailureRevision == bot.GunnerBoardRev && now - bot.GunnerSeekSince < tune.BoardConfirmSeconds) return true;
            Console.WriteLine($"[gunner] {bot.Name} got no turret of ship {asked}, launching its own");
            bot.PlayerBoardAsked = null;
            bot.NextPlayerBoard = now + 10;   // others were faster: fly, and do not ask again at once
            return false;
        }
        if (now < bot.NextPlayerBoard || bot.FinaleBomberReserved || bot.FinaleBomberActive || !GunnerPolicy.CanServeAsGunner(RoleOf(bot))
            || FreePilotsOnSide(bot.Side) <= tune.MinFreePilots) return false;
        short? host;
        lock (cs.Gate) host = PlayerWithOpenTurret(cs.World, station, bot.Side, MissionLeader(bot.Side));
        bool strike = host is null && bot.Finale is { Rotated: false, Settings.CrewSeconds: > 0 } && !SideGunnerCapReached(bot, cs);
        if (strike) lock (cs.Gate) host = StrikeBomberWithOpenTurret([.. cs.World.Ships.Values], station, bot.Side, bot.ShipId);
        if (host is not { } ship) return false;
        bot.PlayerBoardAsked = ship;
        bot.GunnerSeekSince = now;
        bot.GunnerBoardRev = cs.World.BoardFailureRevision;
        cs.SendBoardShip(ship);
        Console.WriteLine($"[gunner] {bot.Name} asks for a turret of {(strike ? "strike bomber" : "player ship")} {ship} at station {station}");
        return true;
    }

    /// <summary>A person of this side, docked here, in a ship with an armed turret that nobody mans. The caller holds the gate.</summary>
    /// <param name="leader">BM1 — the leader of the side's bomb mission comes first, also when it is a bot.</param>
    internal static short? PlayerWithOpenTurret(ClientWorld world, short station, short side, short leader = -1)
    {
        var core = Catalog.RepresentativeCore();
        foreach (var ship in world.Ships.Values.OrderBy(s => s.ShipId == leader ? 0 : 1))
        {
            if (ship.SideId != side || ship.StationId != station || ship.IsDead || ship.ParentId >= 0
                || (ship.Player is not { IsHuman: true } || KnownBot(world, ship)) && ship.ShipId != leader
                || !core.HullTypes.TryGetValue(ship.HullId, out var hull) || GunnerPolicy.TurretCapacity(hull) == 0) continue;
            var manned = world.Ships.Values.Where(s => s.ParentId == ship.ShipId).Select(s => s.BoardTurretId).ToHashSet();
            if (GunnerPolicy.OpenArmedSeats(core, hull, ship.Loadout, manned) > 0) return ship.ShipId;
        }
        return null;
    }

    /// <summary>Port addition (Domingo 2026-12-26) — a bot's bomber of this side, docked here, with an armed turret that nobody mans. Pilots who
    /// ask at the same moment spread over the waiting bombers by their ship id. The caller holds the gate.</summary>
    internal static short? StrikeBomberWithOpenTurret(IReadOnlyCollection<ShipEntity> ships, short station, short side, short me)
    {
        var core = Catalog.RepresentativeCore();
        var open = new List<short>();
        foreach (var ship in ships)
        {
            if (ship.SideId != side || ship.StationId != station || ship.IsDead || ship.ParentId >= 0 || ship.ShipId == me
                || !core.HullTypes.TryGetValue(ship.HullId, out var hull) || GunnerPolicy.TurretCapacity(hull) == 0
                || Showcase.ClassifyHull(hull) != Showcase.HullRole.Bomber) continue;
            var manned = ships.Where(s => s.ParentId == ship.ShipId).Select(s => s.BoardTurretId).ToHashSet();
            if (GunnerPolicy.OpenArmedSeats(core, hull, ship.Loadout, manned) > 0) open.Add(ship.ShipId);
        }
        if (open.Count == 0) return null;
        open.Sort();
        return open[(ushort)me % open.Count];
    }

    /// <summary>Whether this purchase is a strike bomber with armed turrets that waits in the base for gunners
    /// (<c>finale_crew_seconds</c>). A cloaked lone wolf has no turrets and goes at once.</summary>
    private static bool WaitsForStrikeCrew(ActiveBot bot, short hullId, IReadOnlyList<ExpandedPartData> parts)
    {
        if (!bot.FinaleBomberReserved && !bot.FinaleBomberActive || bot.MissionLaunchPending
            || bot.Finale is not { Rotated: false, GameOverAt: null, Settings.CrewSeconds: > 0 }) return false;
        var core = Catalog.RepresentativeCore();
        return core.HullTypes.TryGetValue(hullId, out var hull) && Showcase.ClassifyHull(hull) == Showcase.HullRole.Bomber
            && GunnerPolicy.OpenArmedSeats(core, hull, parts, new HashSet<short>()) > 0;
    }

    /// <summary>True while a bought strike bomber waits for gunners. It leaves with FM_C_DOCKED, as a carrier does, when its
    /// armed turrets are manned, the time is up or its base is under attack; also without any gunner.</summary>
    private static bool HoldForStrikeCrew(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (!bot.StrikeCrewHold) return false;
        if (!bot.RelaunchAckHandled)
        {
            if (now - bot.RelaunchAt < 5) return true;
            bot.StrikeCrewHold = false;   // no answer: the ordinary retry, which launches
            return false;
        }
        double seconds = bot.Finale?.Settings.CrewSeconds ?? 0;
        bot.StrikeCrewUntil ??= now + seconds;
        var core = Catalog.RepresentativeCore();
        int seats = core.HullTypes.TryGetValue(bot.HullId, out var hull)
            ? GunnerPolicy.OpenArmedSeats(core, hull, bot.Granted.Parts, new HashSet<short>()) : 0;
        int gunners = CountCarrierGunners(cs, bot.ShipId);
        if (gunners < seats && now < bot.StrikeCrewUntil && !CarrierUrgentLaunch(bot, cs, now)) return true;
        bot.StrikeCrewHold = false;
        bot.RelaunchAt = now;   // the time the launch has before the ordinary retry
        cs.SendDocked();
        Console.WriteLine($"[gunner] strike bomber {bot.Name} (ship {bot.ShipId}) side={bot.Side} leaves with {gunners}/{seats} gunner(s)");
        return true;
    }

    /// <summary>P814b scope 3 — is a same-side turret-capable carrier docked at
    /// this station right now? A gunner parks on this so it doesn't insta-launch
    /// past a carrier whose gather/refresh is a tick behind.</summary>
    private static bool HasDockedTurretCarrierAtStation(ConnectionSession cs, StaticCore core,
        short station, short side)
    {
        lock (cs.Gate)
            foreach (var s in cs.World.Ships.Values)
                if (s.SideId == side && s.StationId == station && !s.IsDead
                    && core.HullTypes.TryGetValue(s.HullId, out var hull)
                    && GunnerPolicy.TurretCapacity(hull) > 0)
                    return true;
        return false;
    }

    /// <summary>A same-side, docked turret carrier at <paramref name="station"/>
    /// with a free, equipped turret seat (native free-seat definition,
    /// teleportpane.cpp:520-531 — a gunner occupies a seat in the TURRET state;
    /// a seat is only boardable when equipped, FedSrv.CPP:2377-2392, which the
    /// scope-1 loadout guarantees). Prefers the already-chosen carrier.</summary>
    private static short? FindBoardCandidate(ConnectionSession cs, StaticCore core,
        short station, short mySide, short? prefer)
    {
        lock (cs.Gate)
        {
            // First pass: the already-chosen carrier, if still a valid candidate.
            if (prefer is { } prev && cs.World.Ships.TryGetValue(prev, out var prevShip)
                && IsBoardCandidate(cs, core, prevShip, station, mySide))
                return prev;
            foreach (var s in cs.World.Ships.Values)
                if (IsBoardCandidate(cs, core, s, station, mySide))
                    return s.ShipId;
        }
        return null;
    }

    private static bool IsBoardCandidate(ConnectionSession cs, StaticCore core,
        ShipEntity s, short station, short mySide)
    {
        // A docked ship is IsGone from the sector view (native caches departed
        // ships in the null cluster, clintlib/appmsg.cpp:475-488), so only IsDead
        // excludes a carrier here — a same-station docked turret hull is a live
        // host even though it is not in-sector-visible (P814b live finding).
        if (s.SideId != mySide || s.StationId != station || s.IsDead) return false;
        if (!core.HullTypes.TryGetValue(s.HullId, out var hull)) return false;
        int capacity = GunnerPolicy.TurretCapacity(hull);
        if (capacity <= 0) return false;
        // A free seat = fewer live TURRET-state children than turret mounts.
        int manned = 0;
        foreach (var other in cs.World.Ships.Values)
            if (other.ParentId == s.ShipId && other.State == ShipStatusMessage.StateTurret) manned++;
        return GunnerPolicy.FreeSeats(capacity, manned) > 0;
    }

    /// <summary>The side's current free pilots: participating, not-boarded bots
    /// (a proxy for "enough pilots" — never starve the economy roles, item 4).</summary>
    private int FreePilotsOnSide(short side)
    {
        int n = 0;
        lock (_gate)
            foreach (var o in _bots)
                if (IsParticipating(o) && o.Side == side && !(o.Cs?.World.Ships.TryGetValue(o.ShipId, out var me) == true && me.ParentId >= 0))
                    n++;
        return n;
    }
}
