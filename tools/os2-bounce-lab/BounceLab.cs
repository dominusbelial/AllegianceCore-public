using Allegiance.ClientCore.Flight;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using MA041MovementProof;
using CollisionEvent = Allegiance.Core.Wire.CollisionEvent;

namespace OS2BounceLab;

/// <summary>One pilot of the lab and what happened to it.</summary>
public sealed class BouncePilot
{
    public required LabPilot Seat;
    public Func<BouncePilot, double, ControlData> Steer = (_, _) => new(0, 0, 0, 1f);
    public object? Target;
    public Vector3 Approach;
    /// <summary>Wrong client clock, seconds.</summary>
    public double ClockError;
    internal double NextSend;
    internal Sector? LastSector;
#if !BEFORE_OS2
    public OwnShipContacts? Contacts;
#endif
    public OwnShipSimulator Sim => Seat.Sim;
    public Ship Ship => Seat.Ship;

    // What the pilot sees.
    public double FirstTouch = double.NaN, TurnedBack = double.NaN;
    public float Deepest, LargestCorrection, LargestDrift;
    public int Corrections, Predicted, ServerBounces, Sounds;
    public double DockedAt = double.NaN;
    internal Vector3 TouchPosition;
    internal float FastestIn;
    internal readonly Queue<(double At, Vector3 Position)> Events = new();
    public BounceFeedbackCount Feedback = new();
}

/// <summary>Counts what the player hears.</summary>
public sealed class BounceFeedbackCount
{
#if !BEFORE_OS2
    private readonly BounceFeedback _rule = new();
    public bool Predicted(Vector3 at, double now) => _rule.Predicted(at, now);
    public bool FromServer(Vector3 at, double now) => _rule.FromServer(at, now);
#else
    public bool Predicted(Vector3 at, double now) => false;
    public bool FromServer(Vector3 at, double now) => true;
#endif
}

/// <summary>OS2 — the real server and its real packet path (<see cref="MovementLab"/>), with clients that draw 60 frames
/// a second between the server's 20 ticks, in simulated time.</summary>
public sealed class BounceLab : IDisposable
{
    public const int FramesPerTick = 3;
    public readonly MovementLab Lab;
    public readonly List<BouncePilot> Pilots = [];
    public bool Predict = true;
    /// <summary>Told about every bounce, for looking at one run closely.</summary>
    public Action<string>? Note;
    private readonly List<(object Body, Vector3 At)> _bodies = [];
    private readonly Dictionary<short, BouncePilot> _byShip = [];
    private short _nextRock = 9000;

    public BounceLab(bool queue = false, int seed = 0x5EED)
    {
        Lab = new MovementLab(report: false, seed);
        Lab.Mission.NativeCollisionQueueEnabled = queue;
        // A bounce is told to the peers in its own ordinary packet.
        Lab.Published = (peer, bytes, key, _) =>
        {
            if (key != 0 || bytes.Length < 4 || BitConverter.ToUInt16(bytes, 2) != CollisionEvent.Fmid) return;
            foreach (var message in FedPacket.Unpack(bytes))
            {
                var hit = CollisionEvent.Decode(message);
                if (!_byShip.TryGetValue(hit.Party1Id, out var pilot) || pilot.Seat.Peer.Value != peer || hit.Party2Id >= 0) continue;
                lock (pilot.Events) pilot.Events.Enqueue((pilot.Seat.Down.Arrival(Lab.Server.SimNow), hit.Position));
            }
        };
    }

    public CvhFile? Shape(string model) => Lab.Sector.CollisionHulls!.Resolve(model);
    public double Now => Lab.Server.SimNow;

    /// <summary>A station of side 0 (or <paramref name="side"/>).</summary>
    public Station AddStation(DataStationTypeIGC type, Vector3 at, short side = 0)
    {
        type = type with { ShieldRegeneration = 0, ArmorRegeneration = 0, MaxArmorHitPoints = 1_000_000 };
        var station = new Station(new([at.X, at.Y, at.Z], [0, 0, 1], [1, 0, 0], [0, 0, 1, 0], Lab.Sector.Id, side,
            (short)(7000 + _bodies.Count), type.StationTypeId, 1, 1, type.Name), type);
        Lab.Mission.PlaceStation(station, Lab.Sector);
        _bodies.Add((station, at));
        return station;
    }

    public Asteroid AddRock(string model, Vector3 at, short radius, float spin = 0f)
    {
        var rock = new Asteroid(new(0, [at.X, at.Y, at.Z], [0, 1, 0], [0, 0, 1], [0.3f, 1f, 0.2f, spin], 0, 0, 0, _nextRock++,
            1e8f, radius, model, "", "", Lab.Sector.Id, "rock", 255));
        Lab.Mission.PlaceAsteroid(rock, Lab.Sector);
        _bodies.Add((rock, at));
        return rock;
    }

    public BouncePilot Add(string name, Vector3 at, Vector3 facing, float speed, DataHullTypeIGC hull, short side = 0, LabLink? up = null, LabLink? down = null)
    {
        var seat = Lab.Add(name, at, facing, side, speed: speed, hull: hull);
        (seat.Up, seat.Down) = (up ?? new(0), down ?? new(0));
        var pilot = new BouncePilot { Seat = seat, Approach = facing.Normalize(), FastestIn = speed };
        Pilots.Add(pilot);
        _byShip[seat.Ship.Id] = pilot;
        return pilot;
    }

    /// <summary>The i-th free place: clear of the alephs and of each other by <paramref name="apart"/>.</summary>
    public Vector3 Place(int i, float apart)
    {
        for (int z = 0; ; z++)
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                {
                    var at = new Vector3(x, y, z % 2 == 0 ? z / 2 : -(z + 1) / 2) * apart;
                    if (Lab.Sector.Warps.Any(w => (new Vector3(w.Position.X, w.Position.Y, w.Position.Z) - at).Length() < apart * .8f)) continue;
                    if (i-- == 0) return at;
                }
    }

    /// <summary>Seat everybody and tell each client what is there. Call once.</summary>
    public void Seat()
    {
        Lab.Seat();
#if !BEFORE_OS2
        if (!Predict) return;
        foreach (var pilot in Pilots)
        {
            pilot.Contacts = new();
            pilot.Contacts.SetShip(pilot.Ship.HullType, Shape(pilot.Ship.HullType.ModelName));
            foreach (var (body, _) in _bodies)
                if (body is Station s)
                    pilot.Contacts.AddStation(s.Data, s.Type, Shape(s.Type.ModelName), s.SideId == pilot.Ship.SideId, shieldsUp: true);
                else if (body is Asteroid r)
                    pilot.Contacts.AddRock(ExportAsteroid.FromAsteroid(r).Asteroid, Shape(r.Data.ModelName), Now);
            pilot.Contacts.Commit(Now);
            pilot.Sim.Contacts = pilot.Contacts;
        }
#endif
    }

    public void Run(double seconds, Action<double>? eachFrame = null)
    {
        for (int tick = (int)Math.Round(seconds / MovementLab.Tick); tick > 0; tick--)
        {
            Lab.Server.FlushBroadcastSnapshots();        // published on a worker
            double from = Now;
            for (int f = 1; f <= FramesPerTick; f++)
            {
                double at = from + f * MovementLab.Tick / FramesPerTick;
                foreach (var pilot in Pilots) Frame(pilot, at);
                eachFrame?.Invoke(at);
            }
            // The server reads its mail at the start of a tick.
            foreach (var pilot in Pilots)
                while (pilot.Seat.ToServer.TryPeek(out var packet) && packet.At <= from + MovementLab.Tick * 0.999)
                {
                    pilot.Seat.ToServer.Dequeue();
                    ((ITransportSite)Lab.Server.TestHost).OnReceive(pilot.Seat.Peer, packet.Bytes);
                }
            Lab.ServerTick();
            foreach (var pilot in Pilots)
            {
                if (Note is not null && pilot.LastSector != pilot.Ship.Sector) Note($"{Now:0.000} {pilot.Seat.Name} sector {pilot.LastSector?.Id} -> {pilot.Ship.Sector?.Id} at {pilot.Ship.Position} {Reports(pilot)}");
                pilot.LastSector = pilot.Ship.Sector;
                if (double.IsNaN(pilot.DockedAt) && pilot.Ship.StationId is not null) pilot.DockedAt = Now;
                // Both at the same instant: how far apart the two pictures are.
                if (pilot.Ship.StationId is null) {
                    float drift = (pilot.Ship.Position - pilot.Sim.Position).Length();
                    if (drift > pilot.LargestDrift + 5) Note?.Invoke($"{Now:0.000} {pilot.Seat.Name} apart {drift:0.0} m, client {pilot.Sim.Position} server {pilot.Ship.Position} {Reports(pilot)}");
                    pilot.LargestDrift = Math.Max(pilot.LargestDrift, drift);
                }
            }
        }
    }

    private void Frame(BouncePilot pilot, double now)
    {
        var seat = pilot.Seat;
        if (pilot.Ship.StationId is not null || pilot.Ship.Sector is null) return;
        lock (pilot.Events)
            while (pilot.Events.TryPeek(out var hit) && hit.At <= now)
            {
                pilot.Events.Dequeue();
                pilot.ServerBounces++;
                bool heard = pilot.Feedback.FromServer(hit.Position, now);
                if (heard) pilot.Sounds++;
                Note?.Invoke($"{now:0.000} {pilot.Seat.Name} server bounce {hit.Position}{(heard ? " heard" : "")}");
            }
        while (seat.ToClient.TryPeek(out var next) && next.At <= now)
        {
            seat.ToClient.Dequeue();
            seat.Cookie = next.Cookie;
            pilot.LargestCorrection = Math.Max(pilot.LargestCorrection, (next.Pose.Position - pilot.Sim.Position).Length());
            pilot.Corrections++;
            pilot.Sim.Seed(next.Pose.Position, next.Pose.Velocity, next.Pose.Orientation, next.Pose.TurnRates);
        }
        const float dt = (float)(MovementLab.Tick / FramesPerTick);
        var from = pilot.Sim.Position;
        pilot.Sim.Step(dt, pilot.Steer(pilot, now), 0);
        Watch(pilot, from, now);
#if !BEFORE_OS2
        while (pilot.Contacts is { } contacts && contacts.TryTakeBounce(out var bounce))
        {
            pilot.Predicted++;
            bool heard = pilot.Feedback.Predicted(bounce.Position, now);
            if (heard) pilot.Sounds++;
            Note?.Invoke($"{now:0.000} {pilot.Seat.Name} own bounce    {bounce.Position}{(heard ? " heard" : "")}");
        }
#endif
        if (now < pilot.NextSend) return;
        pilot.NextSend = now + ShipUpdateCadence.CadenceSeconds - 1e-6;
        // Since SC1 the client's clock is the server's, half the round trip included.
        uint time = (uint)Math.Max(1, Math.Round((now + pilot.ClockError) * 1000));
        var update = new ShipUpdate
        {
            Time = time, Cookie = seat.Cookie,
            Payload = ClientShipUpdate.FromPose(time, pilot.Sim.Position, pilot.Sim.Velocity, pilot.Sim.Orientation, 0,
                pilot.Sim.Controls, pilot.Sim.TurnRates, 0f),
        };
        seat.ToServer.Enqueue((seat.Up.Arrival(now), FedPacket.Pack([update.Encode()])));
    }

    // When the drawn ship meets the target, how far it goes in, and when it comes back.
    private void Watch(BouncePilot pilot, Vector3 from, double now)
    {
        if (pilot.Target is null) return;
        if (double.IsNaN(pilot.FirstTouch))
        {
            var (at, orientation, model, radius) = pilot.Target is Station s ? (s.Center, s.Orientation, s.Type.ModelName, s.Radius)
                : pilot.Target is Asteroid r ? (new Vector3(r.Data.Position[0], r.Data.Position[1], r.Data.Position[2]), r.Orientation, r.Data.ModelName, r.Radius) : default;
            const float dt = (float)(MovementLab.Tick / FramesPerTick);
            var ship = new Collider(null, from, pilot.Approach * Math.Max(1f, pilot.FastestIn), pilot.Sim.Orientation,
                Shape(pilot.Ship.HullType.ModelName), pilot.Ship.HullType.Length * .5f, false);
            var hit = NarrowPhase.TestPair(ship, new(null, at, Vector3.Zero, orientation, Shape(model), radius, true), dt);
            if (!hit.Found || hit.TCollision > dt) return;
            pilot.FirstTouch = now;
            pilot.TouchPosition = from + ship.Velocity * hit.TCollision;
        }
        if (!double.IsNaN(pilot.TurnedBack)) return;
        pilot.Deepest = Math.Max(pilot.Deepest, (pilot.Sim.Position - pilot.TouchPosition) * pilot.Approach);
        if (pilot.Sim.Velocity * pilot.Approach < 0.9f * (pilot.FastestIn * 0.75f) - 1f || pilot.Corrections > 0) pilot.TurnedBack = now;
    }

    /// <summary>The server's own count of what it did with this pilot's reports.</summary>
    public string Reports(BouncePilot pilot)
    {
        const System.Reflection.BindingFlags any = (System.Reflection.BindingFlags)52;      // instance, public or not
        var all = (System.Collections.IDictionary)typeof(Allegiance.Server.Server).GetField("_peerShipUpdate", any)!.GetValue(Lab.Server)!;
        if (all[pilot.Seat.Peer] is not { } pu) return "no report heard";
        return string.Join(' ', pu.GetType().GetFields(any).Where(f => f.FieldType == typeof(long) && (long)f.GetValue(pu)! != 0).Select(f => $"{f.Name}={f.GetValue(pu)}"));
    }

    public void Dispose() => Lab.Dispose();
}
