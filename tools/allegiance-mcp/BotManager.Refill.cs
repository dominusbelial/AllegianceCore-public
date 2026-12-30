using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>CR1 — bots repair and rearm at a friendly carrier, and a ship about to explode saves itself by the quickest way. The rules are
/// in <see cref="RefillPolicy"/>; everything here is known to the bot's own client. <c>ALLEGIANCE_BOT_REFILL=0</c> turns it off.</summary>
internal sealed partial class BotManager
{
    private static readonly bool RefillEnabled = DriverEnvironment.Get("ALLEGIANCE_BOT_REFILL") != "0";
    private static readonly Dictionary<(string Model, float Length), HullLandingBayGeometry?> _carrierBays = new();

    private RefillPolicy.Queue? _carrierQueue;
    private RefillPolicy.Queue CarrierQueue => LazyInitializer.EnsureInitialized(ref _carrierQueue);

    private sealed partial class ActiveBot { public readonly RefillTrip Refill = new(); }

    private sealed class RefillTrip
    {
        public short Ship = -1, Carrier = -1;
        public RefillWay Way;
        public double Since, RestUntil = double.NegativeInfinity, LastHit = double.NegativeInfinity, RipcordAt = double.NegativeInfinity;
        public float LastHull = 1f;
        public DataStationIGC Home;
        public short RipcordSector = -1;

        public void End(double restUntil = double.NegativeInfinity) { Way = RefillWay.None; Carrier = -1; Home = default; RestUntil = restUntil; }
        public void NewShip(short ship) { End(); Ship = ship; LastHull = 1f; LastHit = RipcordAt = double.NegativeInfinity; }
    }

    private static void LogRefill(ActiveBot bot, string text) =>
        Console.WriteLine($"[refill] side {bot.Side} {bot.Name} (ship {bot.ShipId}) {text}");

    private static bool CanLandOnCarrier(short hull) => HullCan(hull, DataHullTypeIGC.HabmLandOnCarrier) && !Catalog.IsLifepodHull(hull);

    /// <summary>The friendly carrier in flight that is quickest to reach and that no other ship is using. The caller holds the gate.</summary>
    private (ShipEntity? Carrier, double Seconds) NearestCarrier(ClientWorld world, ShipEntity me, RefillTrip trip, double now, double clock)
    {
        if (!CanLandOnCarrier(me.HullId)) return (null, double.PositiveInfinity);
        (ShipEntity? Carrier, double Seconds) best = (null, double.PositiveInfinity);
        foreach (var ship in world.Ships.Values)
            if (ship.ShipId != me.ShipId && ship.SideId == me.SideId && ship.StationId < 0 && ship.ParentId < 0 && !ship.IsDead && !ship.IsGone
                && ship.Latest is { HullFraction: > 0f } pose && HullCan(ship.HullId, DataHullTypeIGC.HabmCarrier))
            {
                if (!CarrierQueue.IsFreeFor(me.ShipId, ship.ShipId, now)) continue;
                double seconds = FinaleTravelSeconds(Catalog.RepresentativeCore(), world, me, ship.SectorId, pose.Position, stopShort: 0);
                if (!(trip.Way == RefillWay.Carrier && trip.Carrier == ship.ShipId)
                    && (seconds > RefillPolicy.CarrierReach || !RefillPolicy.MayStart(clock, Partition?.Index ?? 0, Partition?.Count ?? 1)
                        || AnotherLands(world, ship, pose.Position, me))) continue;
                if (seconds < best.Seconds) best = (ship, seconds);
            }
        return best;
    }

    /// <summary>A ship of the other bot programs or a player's is close behind it, or has just come out.</summary>
    private static bool AnotherLands(ClientWorld world, ShipEntity carrier, Vector3 at, ShipEntity me)
    {
        foreach (var ship in world.Ships.Values)
            if (ship.ShipId != me.ShipId && ship.SideId == me.SideId && ship.SectorId == carrier.SectorId && ship.StationId < 0 && ship.ParentId < 0
                && ship.Latest is { HullFraction: > 0f } pose && CanLandOnCarrier(ship.HullId) && (pose.Position - at).Length() < CarrierPolicy.Busy) return true;
        return false;
    }

    private bool RefillAllowed(ActiveBot bot, ConnectionSession cs) => RefillEnabled && bot.Zombie is null && bot.Lease is null && !bot.IsPod
        && !ObeysPlayer(bot) && !KillsGame(cs);

    /// <summary>True while the bot flies to be repaired.</summary>
    private bool TryDriveRefill(ActiveBot bot, ConnectionSession cs, double now)
    {
        var trip = bot.Refill;
        if (trip.Ship != bot.ShipId) trip.NewShip(bot.ShipId);
        if (!RefillAllowed(bot, cs)) { trip.End(); return false; }
        RefillWay before = trip.Way, way;
        float hull;
        bool countdown;
        lock (cs.Gate)
        {
            var world = cs.World;
            if (!world.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } pose) return false;
            if (me.StationId >= 0)
            {
                if (before is RefillWay.Station or RefillWay.Ripcord) { LogRefill(bot, $"docked at station {me.StationId} for repairs"); bot.MissionLaunchPending = true; }
                trip.End();
                return false;
            }
            if (me.ParentId >= 0 || IsObjectiveCargo(cs, me.CarriedFlagSideId) || HullCan(me.HullId, DataHullTypeIGC.HabmCarrier)) { trip.End(); return false; }
            hull = pose.HullFraction;
            if (hull < trip.LastHull - 0.004f) trip.LastHit = now;
            trip.LastHull = hull;
            countdown = world.RipcordActive;
            if (before == RefillWay.None && (now < trip.RestUntil || hull >= RefillPolicy.HurtHull && pose.AmmoFraction >= RefillPolicy.EmptyAmmo)) return false;

            var core = Catalog.RepresentativeCore();
            var type = core.HullTypes[me.HullId];
            bool gun = type.MaxAmmo > 0 && (me.Loadout ?? []).Any(p => core.PartTypes.TryGetValue(p.PartId, out var part)
                && part.Type is DataPartTypeIGC.Weapon { CAmmoPerShot: > 0 });
            var (carrier, carrierSeconds) = NearestCarrier(world, me, trip, now, DateTime.UtcNow.TimeOfDay.TotalSeconds);
            double stationSeconds = double.PositiveInfinity, ripcordSeconds = double.PositiveInfinity;
            if (before == RefillWay.Ripcord && me.SectorId == trip.RipcordSector)
            {
                LogRefill(bot, $"came out of the ripcord in sector {me.SectorId}");
                before = trip.Way = RefillWay.Station;
            }
            (double Seconds, short Sector, DataStationIGC Home) ripcord = (double.PositiveInfinity, -1, default);
            if (hull < RefillPolicy.RipcordHull || before != RefillWay.None)
            {
                var homes = DockableHomes(bot, cs);
                foreach (var station in homes)
                {
                    double seconds = FinaleTravelSeconds(core, world, me, station.ClusterId, Vec3(station.Position), stopShort: 0);
                    if (seconds < stationSeconds) (stationSeconds, trip.Home) = (seconds, station);
                }
                double asked = now - trip.RipcordAt;
                if (before == RefillWay.Ripcord ? countdown || asked < RefillPolicy.AnswerSeconds : asked >= RefillPolicy.RipcordAgainSeconds)
                    ripcord = QuickestRipcord(core, world, me, type, homes);
                ripcordSeconds = ripcord.Seconds;
            }
            // A bomber delivers what it carries; its escorts save themselves only when they must.
            bool bombs = FliesBomber(me.HullId) || bot.FinaleBomberActive || LeadsMission(bot) || OnStrike(bot) && hull >= RefillPolicy.CriticalHull;
            way = RefillPolicy.Decide(new(hull, pose.AmmoFraction, gun, bombs, carrierSeconds, stationSeconds, ripcordSeconds, now - trip.LastHit, before));
            // Helpless in a countdown: the pilot takes the controls back when it is hit, or when an armed enemy comes near.
            bool near = way == RefillWay.Ripcord && world.Ships.Values.Any(s => s.SideId >= 0 && s.SideId != bot.Side && !world.AreAllied(bot.Side, s.SideId)
                && s.SectorId == me.SectorId && s.StationId < 0 && s.ParentId < 0 && FlagVisible(world, s) && !Catalog.IsLifepodHull(s.HullId) && s.Latest is { } its
                && CombatTargetSelector.ClassifyTargetId(s.HullId) != BotTargetClass.MinerDrone && (its.Position - pose.Position).Length() < RefillPolicy.TooNear);
            if (near || way == RefillWay.Ripcord && countdown && now - trip.LastHit < 0.5) way = hull >= RefillPolicy.CriticalHull ? RefillWay.None : double.IsFinite(carrierSeconds) && carrierSeconds < stationSeconds ? RefillWay.Carrier
                : double.IsFinite(stationSeconds) ? RefillWay.Station : RefillWay.None;
            if (way == RefillWay.Carrier) trip.Carrier = carrier!.ShipId;
            if (way == RefillWay.Ripcord)
            {
                trip.Home = ripcord.Home;
                if (before != RefillWay.Ripcord) (trip.RipcordSector, trip.RipcordAt) = (ripcord.Sector, now);
            }
        }

        if (countdown && way != RefillWay.Ripcord && before == RefillWay.Ripcord) cs.SendRipcordRequest(RipcordRequest.NA);
        if (way == RefillWay.None)
        {
            if (before == RefillWay.Carrier && hull >= RefillPolicy.Repaired) LogRefill(bot, $"refilled at carrier {trip.Carrier}, fights on");
            if (before != RefillWay.None) { trip.End(); CarrierQueue.Leaves(bot.ShipId); }
            return false;
        }
        if (before == RefillWay.None) trip.Since = now;
        else if (now - trip.Since > RefillPolicy.GiveUpSeconds)
        {
            LogRefill(bot, FormattableString.Invariant($"gives up the way to repairs, hull {hull:P0}"));
            if (countdown) cs.SendRipcordRequest(RipcordRequest.NA);
            trip.End(now + RefillPolicy.RestSeconds);
            return false;
        }
        if (way != before)
        {
            LogRefill(bot, FormattableString.Invariant($"hull {hull:P0}: ") + way switch
            {
                RefillWay.Carrier => $"to carrier {trip.Carrier}",
                RefillWay.Station => $"home to station {trip.Home.StationId}",
                _ => $"ripcords to sector {trip.RipcordSector}",
            });
            if (way == RefillWay.Ripcord) cs.SendRipcordRequest(trip.RipcordSector);
        }
        trip.Way = way;
        if (way == RefillWay.Carrier) CarrierQueue.Comes(bot.ShipId, trip.Carrier, now); else CarrierQueue.Leaves(bot.ShipId);
        bot.TargetId = null;
        if (way == RefillWay.Carrier) { FlyToCarrier(bot, cs, trip.Carrier, now); return true; }
        FlyHomeToDock(bot, cs, trip.Home, now);     // in a countdown the server lets the ship only drift
        return true;
    }

    /// <summary>Where a ripcord brings the ship closest to a dock. In every sector it is the anchor the server takes there (Server.cs FindRipcordModel):
    /// a teleport station, the newest teleport probe that still stands when the ship arrives, or a ship that receives. The caller holds the gate.</summary>
    private static (double Seconds, short Sector, DataStationIGC Home) QuickestRipcord(StaticCore core, ClientWorld world, ShipEntity me, DataHullTypeIGC type, DataStationIGC[] homes)
    {
        (double Seconds, short Sector, DataStationIGC Home) best = (double.PositiveInfinity, -1, default);
        if (type.HasCapability(DataHullTypeIGC.HabmNoRipcord)) return best;
        var anchors = new Dictionary<short, Vector3>();
        foreach (var station in world.Stations.Values)
            if (station.SideId == me.SideId && station.Position is { Length: 3 } && core.StationTypes.TryGetValue(station.StationTypeId, out var its)
                && its.HasCapability(DataStationTypeIGC.SabmRipcord)) anchors.TryAdd(station.ClusterId, Vec3(station.Position));
        foreach (var probe in world.Probes.Values.OrderByDescending(p => p.Time0ServerSeconds))
            if (probe.SideId == me.SideId && core.ProbeTypes.TryGetValue(probe.ProbetypeId, out var its)
                && RefillPolicy.ProbeReceives(world.SimulationTimeSeconds - probe.Time0ServerSeconds, its.DtRipcord, its.Lifespan, type.RipcordSpeed))
                anchors.TryAdd(probe.ClusterId, probe.Position);
        short receives = type.HasCapability(DataHullTypeIGC.HabmCanLtRipcord) ? (short)(DataHullTypeIGC.HabmIsRipcordTarget | DataHullTypeIGC.HabmIsLtRipcordTarget)
            : DataHullTypeIGC.HabmIsRipcordTarget;
        foreach (var ship in world.Ships.Values)
            if (ship.ShipId != me.ShipId && ship.SideId == me.SideId && ship is { StationId: < 0, ParentId: < 0, SectorId: >= 0, IsDead: false, IsGone: false }
                && ship.Latest is { HullFraction: > 0f } pose && core.HullTypes.TryGetValue(ship.HullId, out var its) && (its.HabmCapabilities & receives) != 0)
                anchors.TryAdd(ship.SectorId, pose.Position);
        foreach (var (sector, at) in anchors)
        {
            if (sector == me.SectorId) continue;
            foreach (var home in homes)
            {
                double seconds = type.RipcordSpeed + TravelSeconds(core, world, me.HullId, sector, at, home.ClusterId, Vec3(home.Position));
                if (seconds < best.Seconds) best = (seconds, sector, home);
            }
        }
        return best;
    }

    /// <summary>Into the bay of a friendly carrier, through alephs if need be.</summary>
    private void FlyToCarrier(ActiveBot bot, ConnectionSession cs, short carrier, double now)
    {
        short sector;
        Vector3 at;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(carrier, out var ship) || ship.Latest is not { } pose) return;
            (sector, at) = (ship.SectorId, pose.Position);
        }
        if (FlagTravel(bot, cs, sector, now)) return;
        if (TryCarrierApproach(cs, bot, carrier, out var controls, out int movement)) cs.CommandControls(controls, movement);
        else CombatFlyTo(bot, at, 0, 1, 0);         // no bays: straight in (Igc/common.cpp:1455-1461)
    }

    /// <summary>The bays of a carrier hull, in its own frame; null when the model has none.</summary>
    private static HullLandingBayGeometry? CarrierBay(DataHullTypeIGC hull)
    {
        lock (_carrierBays)
        {
            if (_carrierBays.TryGetValue((hull.ModelName, hull.Length), out var known)) return known;
            HullLandingBayGeometry? bay = null;
            try
            {
                var path = ExpansionPack.Locate(Catalog.ArtRoot, hull.ModelName + ".cvh");
                if (File.Exists(path)) bay = HullLandingBay.Reconstruct(CvhReader.Parse(File.ReadAllText(path)), hull.Length);
            }
            catch (Exception e) when (e is IOException or FormatException or InvalidDataException) { }
            return _carrierBays[(hull.ModelName, hull.Length)] = bay is { LandSlots.Count: > 0 } ? bay : null;
        }
    }

    /// <summary>Native's approach to a carrier (Waypoint::GetGotoPosition, Igc/common.cpp:1441-1500), flown in the carrier's own frame,
    /// because it moves.</summary>
    private static bool TryCarrierApproach(ConnectionSession cs, ActiveBot bot, short carrierId, out ControlData controls, out int movement)
    {
        (controls, movement) = (ControlData.Neutral, 0);
        var core = Catalog.RepresentativeCore();
        ServerShipUpdate mine, its;
        DataHullTypeIGC hull, deck;
        GlobalAttributeSet attributes;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me) || me.Latest is not { } a || !core.HullTypes.TryGetValue(me.HullId, out hull!)
                || !cs.World.Ships.TryGetValue(carrierId, out var carrier) || carrier.Latest is not { } b || !core.HullTypes.TryGetValue(carrier.HullId, out deck!)) return false;
            (mine, its) = (a, b);
            attributes = cs.World.GlobalAttributesFor(bot.Side);
        }
        if (CarrierBay(deck) is not { } bay || !TryCsPose(cs, bot.ShipId, out var at, out var facing)) return false;
        var bays = new List<DockApproach.DockBay>(bay.LandSlots.Count);
        foreach (var slot in bay.LandSlots)
            bays.Add(new(slot.Planes[0].Position * its.Orientation, slot.Planes[0].Direction.Normalize() * its.Orientation));

        var velocity = mine.Velocity - its.Velocity;
        float speed = velocity.Length();
        float rest = DockApproach.StoppingDistance(speed, hull.Thrust * attributes.Get(GlobalAttributeSet.Thrust), hull.Mass,
            hull.Speed * attributes.Get(GlobalAttributeSet.MaxSpeed), hull.BackMultiplier);
        var rates = mine.TurnRates;
        var step = DockApproach.DockStation(at, velocity, facing, its.Position, bays, bays.Count, rest, speed > .1f ? at + velocity * (rest / speed) : at,
            0.5f * (hull.Length + deck.Length) + 10f, rates[ControlData.AxisYaw], rates[ControlData.AxisPitch], experimental: false);
        controls = DockApproach.Steer(step, at, facing, velocity, rest);
        // The plan is in the carrier's frame, the throttle is not: fly its speed along the nose as well.
        float top = hull.Speed * attributes.Get(GlobalAttributeSet.MaxSpeed);
        if (top > 0) controls = new(controls.Yaw, controls.Pitch, controls.Roll, Math.Clamp(controls.Throttle + 2 * (its.Velocity * facing.GetForward()) / top, -1f, 1f));
        movement = DockApproach.MovementButtons(step, at, facing, velocity,
            DockApproach.TurnState.FromHull(hull, attributes, rates[ControlData.AxisYaw], rates[ControlData.AxisPitch]));
        return true;
    }
}
