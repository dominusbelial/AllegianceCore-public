using System.Globalization;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using MA041MovementProof;

namespace MA038DelayComparison;

public enum Transport { Tcp, Udp }

/// <summary>How a remote ship's drawn position is found.</summary>
public enum Method
{
    /// <summary>Flag off, today's default: the last update flown forward from the moment the server took it, by the
    /// client's own estimate of the server's clock (SC1).</summary>
    Off,
    /// <summary>Flag on: <c>visuals.remoteTimeline</c>.</summary>
    On,
    /// <summary>Not in the game. The default with an exact clock, so the best case.</summary>
    NativeClock,
    /// <summary>The default before SC1: flown forward from the moment the update arrived.</summary>
    Arrival,
}

/// <param name="Delay">Seconds one way, server to player.</param>
/// <param name="Jitter">Up to this many seconds more, a new draw for each packet.</param>
/// <param name="Up">Seconds one way, player to server. Left out: the same as <paramref name="Delay"/>.</param>
public sealed record Setting(double Delay, double Loss, double Jitter, Transport Transport, double? Up = null)
{
    public double UpDelay => Up ?? Delay;
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Transport} {Delay * 1000:0} ms{(Up is { } up ? $" down, {up * 1000:0} up," : "")} {Loss * 100:0.#} %");
}

/// <summary>One packet the server published to the watching player.</summary>
public readonly record struct TapePacket(double Sent, byte[] Bytes, int Key, bool Guaranteed);

/// <summary>A pilot of the flight started to turn: the moment, and where the nose pointed.</summary>
public readonly record struct Turn(int Ship, double At, Vector3 Nose);

/// <summary>One flight on the real server, as sent to one real client that joined it, and where every ship really was.
/// Recorded once and then played through every setting and both methods.</summary>
public sealed class FlightTape
{
    /// <summary>Seconds before measuring starts: links and the timeline's clock settle.</summary>
    public const double WarmUp = 6;
    /// <summary>The world itself reaches the player this long before <see cref="Start"/>, all at once.</summary>
    public const double Lead = 1;
    public required int Seed;
    public required double Start, End;
    /// <summary>Everything from the join on. Packets sent before <see cref="Start"/> are the world itself.</summary>
    public required List<TapePacket> Packets;
    /// <summary>The ships, the watcher's target first.</summary>
    public required short[] Ids;
    /// <summary>Server positions and noses: [ship][tick], tick 0 at <see cref="Start"/>.</summary>
    public required Vector3[][] Position, Nose;
    public required List<Turn> Turns;
    public required StaticCore Core;
    public required short Observer;

    /// <summary>Milliseconds between the updates of each ship as the server sent them.</summary>
    public double[][] UpdateGaps()
    {
        var sent = Ids.ToDictionary(id => id, _ => new List<double>());
        foreach (var packet in Packets)
            if (packet.Sent >= Start)
                foreach (var message in FedPacket.Unpack(packet.Bytes))
                {
                    ushort kind = BitConverter.ToUInt16(message, 2);
                    if (kind == HeavyShipsUpdate.Fmid) foreach (var entry in HeavyShipsUpdate.Decode(message).HeavyShipEntries) Note(entry.ShipId);
                    else if (kind == SingleShipUpdate.Fmid) Note(SingleShipUpdate.Decode(message).OidTarget);
                    void Note(short id) { if (sent.TryGetValue(id, out var times) && (times.Count == 0 || times[^1] != packet.Sent)) times.Add(packet.Sent); }
                }
        return [.. Ids.Select(id => sent[id].Zip(sent[id].Skip(1), (a, b) => (b - a) * 1000).ToArray())];
    }

    public Vector3 PositionAt(int ship, double time) => At(Position[ship], time);
    public Vector3 NoseAt(int ship, double time) => At(Nose[ship], time);

    private Vector3 At(Vector3[] track, double time)
    {
        double slot = Math.Clamp((time - Start) / MovementLab.Tick, 0, track.Length - 1);
        int i = Math.Min((int)slot, track.Length - 2);
        return track[i] + (track[i + 1] - track[i]) * (float)(slot - i);
    }

    private static readonly Lock OneAtATime = new();

    /// <param name="seconds">Length of the flight after the warm-up.</param>
    /// <param name="ships">Every one has a player, so every one is also a receiver the server has to serve.</param>
    /// <param name="ahead">For the clips: all ships stay in front of the watcher, close enough to see them well.</param>
    public static FlightTape Record(int seed, double seconds, int ships = 6, bool ahead = false)
    {
        // The lab writes the server's console output away, and the console belongs to the whole process.
        lock (OneAtATime)
        {
            using var lab = new MovementLab(report: false, seed: seed);
            var random = new Random(seed);
            var eye = new Vector3(0, 0, 3000);
            var fighter = lab.Mission.Core.HullTypes.Values.Where(h => h.Name == "Adv Fighter").MinBy(h => h.HullId)
                with { HitPoints = 1_000_000 };       // 120 m/s, 60 degrees a second; nobody ejects
            // Half on the player's side and half against. Each has its own space, so collisions are rare.
            var pilots = new Flyer[ships];
            for (int i = 0; i < ships; i++)
            {
                double angle = 2 * Math.PI * i / Math.Max(ships, 6);
                var centre = eye + new Vector3((float)Math.Cos(angle), (float)Math.Sin(angle), (i % 2 - 0.5f) * 0.7f) * (i % 4 < 2 ? 550f : 850f);
                if (ahead) centre = eye + (i == 0 ? new Vector3(300, 0, 0) : new Vector3(400, (i % 2 * 2 - 1) * (70 + 45 * (i / 2)), (i % 3 - 1) * 60));
                var pilot = lab.Add($"Flyer {i}", centre, new(1, 0, 0), side: (short)((i + 1) % 2), hull: fighter);
                pilots[i] = new Flyer(pilot, centre, new Random(seed * 100 + i), i, ahead ? 90 : 330);
                pilot.Controls = pilots[i].Fly;
            }
            lab.Seat();
            foreach (var pilot in lab.Pilots) (pilot.Up, pilot.Down) = (new(0.03), new(0.03));

            // The watcher is a real client on a real connection. It floats in the middle and never steers.
            lab.Server.ShipSpawner = (_, mission, id) =>
            {
                var nose = Orientation.Identity;
                nose.Set(new(1, 0, 0), new(0, 0, 1));
                var ship = new Ship(id, fighter, eye, Vector3.Zero, nose) { SideId = 0 };
                // Every player in a fight has a target, and the server sends the target every tick
                // (Server.RankedPose.cs, native FedSrv/FedSrv.CPP:4141-4146).
                ship.CommandTarget = pilots[0].Pilot.Ship;
                mission.PlaceShip(ship, lab.Sector);
                return (ship, lab.Sector);
            };
            var packets = new List<TapePacket>();
            var fresh = new List<TapePacket>();
            uint watcher = 0;
            lab.Published = (peer, bytes, key, guaranteed) =>
            {
                if (lab.Pilots.Any(p => p.Peer.Value == peer)) return;
                watcher = peer;
                fresh.Add(new(0, bytes, key, guaranteed));
            };
            void Step()
            {
                lab.Step();
                lab.Server.FlushBroadcastSnapshots();      // publishing happens on a worker
                foreach (var packet in fresh) packets.Add(packet with { Sent = lab.Server.SimNow });
                fresh.Clear();
            }
            using var session = new ConnectionSession();
            session.Connect(lab.Server.BoundPort, "Watcher");
            session.SendLogonRequest(new LogonRequest
            {
                CharacterName = "Watcher", ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "",
                FedsrvVer = LogonRequest.MsgVer, Time = 1, DwCookie = uint.MaxValue, CrcFileList = -1,
                SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = 38, DrmHash = "ma038",
            });
            // The join runs on the wall clock. The flight starts at a fixed tick, so it does not depend on it.
            const int startTick = 1600;
            int tick = 0;
            bool asked = false;
            for (var wall = System.Diagnostics.Stopwatch.StartNew(); session.World.MyShipId is null; tick++)
            {
                if (wall.Elapsed.TotalSeconds > 20 || tick >= startTick - 100) throw new TimeoutException("the watcher did not get a ship");
                if (!asked && session.Ack is { FValidated: true }) { session.SendPositionReq(0); asked = true; }
                Step();
                Thread.Sleep(2);
            }
            while (tick++ < startTick) Step();
            double start = lab.Server.SimNow;
            foreach (var flyer in pilots) flyer.Begin(start);
            int ticks = (int)Math.Round((WarmUp + seconds) / MovementLab.Tick);
            var position = pilots.Select(_ => new Vector3[ticks + 1]).ToArray();
            var nose = pilots.Select(_ => new Vector3[ticks + 1]).ToArray();
            for (int t = 0; ; t++)
            {
                for (int i = 0; i < ships; i++)
                {
                    position[i][t] = pilots[i].Pilot.Ship.Position;
                    nose[i][t] = pilots[i].Pilot.Ship.Orientation.GetForward();
                }
                if (t == ticks) break;
                Step();
            }
            if (watcher == 0) throw new InvalidOperationException("the server sent the watcher nothing");
            return new()
            {
                Seed = seed, Start = start, End = lab.Server.SimNow, Packets = packets, Position = position, Nose = nose,
                Ids = [.. pilots.Select(p => p.Pilot.Ship.Id)], Core = lab.Mission.Core, Observer = session.World.MyShipId!.Value,
                Turns = [.. pilots.SelectMany((p, i) => p.Turns.Select(at => new Turn(i, at.At, at.Nose))).OrderBy(t => t.At)],
            };
        }
    }

    /// <summary>A pilot who flies one straight line after another at full throttle, with the game's own steering: new
    /// course every three to six seconds, always one that leads back into the own space.</summary>
    private sealed class Flyer(LabPilot pilot, Vector3 centre, Random random, int slot, float room)
    {
        private readonly double _leg = room < 200 ? 2.2 : 3.4 + slot % 3;
        private double _start = double.NaN, _until;
        private Vector3 _course;
        public LabPilot Pilot => pilot;
        public readonly List<(double At, Vector3 Nose)> Turns = [];
        public void Begin(double now) => _start = _until = now;

        public ControlData Fly(double now)
        {
            if (double.IsNaN(_start)) return new(0, 0, 0, -1);      // 0 would be half speed
            var sim = pilot.Sim;
            if (now >= _until)
            {
                var forward = sim.Orientation.GetForward();
                // Somewhere in the own space, and a real change of direction if one of eight tries offers it.
                float turn = float.MaxValue;
                for (int tries = 0; tries < 8 && turn > 0.5f; tries++)
                {
                    var to = centre + new Vector3(Part(), Part(), Part() * 0.6f) * room;
                    var way = to - sim.Position;
                    float ahead = way.Length() < room * 0.45f ? 1 : forward * (way / way.Length());
                    if (ahead < turn) (turn, _course) = (ahead, way);
                }
                _until = now + _leg * (0.8 + 0.4 * random.NextDouble());
                if (turn < 0.8f) Turns.Add((now, forward));
            }
            return AutopilotSteering.Pursue(default, sim.Orientation, _course);
        }

        private float Part() => (float)(random.NextDouble() * 2 - 1);
    }
}

/// <summary>When each packet of a tape reaches the player.</summary>
public static class Link
{
    /// <summary>The session's keep-alive: one ping when it joins, then one every six seconds
    /// (<c>ConnectionSession.KeepAliveIntervalMs</c>).</summary>
    public const double PingEvery = 6;

    /// <summary>The tape and the server's answers to the player's pings. The server answers while it reads its input, so
    /// before the poses of that tick and with the clock of the tick before (<c>Server.Dispatch.cs</c>).</summary>
    private static List<TapePacket> WithEchoes(FlightTape tape, Setting setting, int seed)
    {
        var up = new LabLink(setting.UpDelay, setting.Jitter, setting.Loss, seed + 77);
        var packets = new List<TapePacket>(tape.Packets.Count + 16);
        // Not on a tick, or every flight would wait equally long for the server's answer.
        double send = tape.Start + new Random(seed + 78).NextDouble() * MovementLab.Tick, atServer = up.Arrival(send);
        double tick = double.NaN;
        foreach (var packet in tape.Packets)
        {
            if (packet.Sent >= tape.Start && packet.Sent != tick)
            {
                tick = packet.Sent;
                for (; atServer <= tick; send += PingEvery, atServer = up.Arrival(send))
                    packets.Add(new(tick, FedPacket.Pack([new Ping
                    {
                        TimeClient = (uint)Math.Floor(send * 1000 + 1e-6), TimeServer = (uint)((tick - MovementLab.Tick) * 1000.0),
                    }.Encode()]), 0, true));
            }
            packets.Add(packet);
        }
        return packets;
    }

    /// <summary>TCP is MA041's <see cref="LabLink"/>: nothing is lost, but a lost packet is sent again and everything
    /// behind it waits. UDP follows <c>UdpTransport</c>: a lost pose packet is gone, and one overtaken by a newer packet
    /// of its key is dropped (<c>UdpTransport.ReceiveData</c>). What a tick sends shares one datagram.</summary>
    public static List<(double At, TapePacket Packet)> Deliver(FlightTape tape, Setting setting, int seed)
    {
        var arrivals = new List<(double At, TapePacket Packet)>(tape.Packets.Count);
        var reliable = new LabLink(setting.Delay, setting.Jitter, setting.Loss, seed);
        var random = new Random(seed);
        double tick = double.NaN, at = 0, ordered = 0;
        bool lost = false;
        foreach (var packet in WithEchoes(tape, setting, seed))
        {
            if (packet.Sent < tape.Start) { arrivals.Add((tape.Start - FlightTape.Lead, packet)); continue; }
            if (packet.Sent != tick)
            {
                tick = packet.Sent;
                ordered = reliable.Arrival(tick);
                at = tick + setting.Delay + setting.Jitter * random.NextDouble();
                lost = random.NextDouble() < setting.Loss;
            }
            if (setting.Transport == Transport.Tcp || packet.Key == 0 || packet.Guaranteed) arrivals.Add((ordered, packet));
            else if (!lost) arrivals.Add((at, packet));
        }
        if (setting.Transport == Transport.Tcp) return arrivals;
        var newest = new Dictionary<int, double>();
        var kept = new List<(double At, TapePacket Packet)>(arrivals.Count);
        foreach (var arrival in arrivals.OrderBy(a => a.At))      // stable: packets of one moment keep their order
        {
            int key = arrival.Packet.Key;
            if (key != 0)
            {
                if (arrival.Packet.Sent < newest.GetValueOrDefault(key, double.MinValue)) continue;
                newest[key] = arrival.Packet.Sent;
            }
            kept.Add(arrival);
        }
        return kept;
    }
}

/// <summary>What the player saw of all ships in one run, in numbers. Lengths in metres, times in milliseconds.</summary>
public sealed record Result
{
    /// <summary>Distance between the drawn ship and where the server has it at that moment.</summary>
    public double ErrorMedian, ErrorP95;
    /// <summary>Longest way a ship moved from one frame to the next.</summary>
    public double LargestStep;
    /// <summary>Frames, for each ship and minute, in which the ship moved more than 1 m differently from how the server
    /// moved it.</summary>
    public double JumpsPerMinute;
    /// <summary>How much later than on the server the nose has swung by 10 degrees.</summary>
    public double TurnLateMedian, TurnLateP95;
    public int TurnsSeen, TurnsMissed;
    /// <summary>The delay that explains each ship's drawn path best (mean of the ships), and what is left of the error without it.</summary>
    public double BehindMs, OffPathMedian, OffPathP95;
    /// <summary>Flag on only: frames drawn by the timeline and not by its fallback, and the delay it adds.</summary>
    public double TimelinePercent, TimelineDelayMs;
    /// <summary>Frames in which a ship was out of scanner range. They count for nothing.</summary>
    public double HiddenPercent;
    /// <summary>Shots that hit with the lead indicator of this method, and when aiming at the drawn ship.</summary>
    public double HitPercent, HitDrawnPercent;
}

/// <summary>One drawn frame of one ship. The time is the client's, on the server's scale.</summary>
/// <param name="Seen">False while the ship is out of scanner range: the game does not draw it then.</param>
/// <param name="Velocity">Of the drawn ship.</param>
/// <param name="Last">The last update as it came, which the lead indicator used before SC1.</param>
public readonly record struct Drawn(double Time, Vector3 Position, Vector3 Nose, bool Timeline, bool Seen,
    Vector3 Velocity = default, Vector3 Last = default, Vector3 LastVelocity = default);

public static class Comparison
{
    public const double TurnAngle = 10;
    private static readonly double TurnCosine = Math.Cos(TurnAngle * Math.PI / 180), SettledCosine = Math.Cos(4 * Math.PI / 180);

    /// <summary>The production client world, fed by the link and asked for every ship 60 times a second the way
    /// <c>Game1.RemoteShipDrawPose</c> asks.</summary>
    /// <param name="at">Draw at these moments, seconds from <see cref="FlightTape.Start"/>, and not 60 times a second.</param>
    public static (Drawn[][] Frames, double DelayMs) Draw(FlightTape tape, Setting setting, Method method, int seed, double[]? at = null)
    {
        var arrivals = Link.Deliver(tape, setting, seed);
        using var session = new ConnectionSession();
        var world = session.World;
        world.RemoteTimelineRemotes = method == Method.On;
        // Game1.ResolveRemoteHullStats
        world.RemoteShipHullResolver = (side, hull) =>
        {
            if (!tape.Core.HullTypes.TryGetValue(hull, out var type)) return null;
            var factors = world.GlobalAttributesFor(side);
            return (ShipDeadReckoner.HullStats.FromHull(type, factors.Get(GlobalAttributeSet.Thrust), factors.Get(GlobalAttributeSet.MaxSpeed),
                factors.Get(GlobalAttributeSet.TurnRate), factors.Get(GlobalAttributeSet.TurnTorque)), 0f);
        };
        double phase = new Random(seed).NextDouble() / 60, first = tape.Start + FlightTape.WarmUp / 2, delay = 0;
        int count = at?.Length ?? (int)((tape.End - first) * 60) - 1, next = 0, asked = 0;
        var frames = tape.Ids.Select(_ => new Drawn[count]).ToArray();
        // The two methods that are not in the game fly the same updates with the same model from another moment.
        var others = method is Method.NativeClock or Method.Arrival ? tape.Ids.ToDictionary(id => id, _ => new ShipDeadReckoner()) : null;
        var newest = new Dictionary<short, ServerShipUpdate>();
        for (int f = 0; f < count; f++)
        {
            double now = at is null ? first + phase + f / 60d : tape.Start + at[f];
            for (; next < arrivals.Count && arrivals[next].At <= now; next++)
            {
                var (arrived, packet) = arrivals[next];
                session.ReplayPacket(packet.Bytes, Milliseconds(arrived));
                if (others is not null)
                    foreach (short id in tape.Ids)
                        if (world.Ships.TryGetValue(id, out var ship) && ship.Latest is { } update && (!newest.TryGetValue(id, out var last) || last != update))
                        {
                            newest[id] = update;
                            if (world.RemoteShipHullResolver(ship.SideId, ship.HullId) is { } hull)
                                others[id].Seed(update, hull.Stats, hull.AfterburnerMaxThrust, method == Method.Arrival ? ship.LatestArrivalTime : packet.Sent);
                        }
            }
            long ms = Milliseconds(now);                       // Environment.TickCount64 in the game
            world.NowSeconds = () => ms / 1000.0;
            for (int i = 0; i < tape.Ids.Length; i++)
            {
                short id = tape.Ids[i];
                if (!world.Ships.TryGetValue(id, out var ship) || ship.Latest is not { } latest)
                    throw new InvalidOperationException($"ship {id} was never sent");
                bool seen = ship.CanDrawInSector(world.Ships[tape.Observer].SectorId);   // the gate of Game1.GatherRenderPoses
                double ask = ms / 1000.0;
                bool timeline = false;
                var velocity = latest.Velocity;
                Vector3 position;
                Orientation nose;
                if (others is not null && others[id].Seeded)
                {
                    others[id].PoseAt(ask, out position, out nose);
                    velocity = others[id].Velocity;
                }
                else if (!(timeline = world.TryGetTimelineRenderPose(id, ask, out position, out nose)))
                {
                    if (world.TryGetRenderPose(id, ask, out position, out nose)) world.TryGetRenderVelocity(id, out velocity);
                    else (position, nose) = (latest.Position, latest.Orientation);
                }
                frames[i][f] = new(now, position, nose.GetForward(), timeline, seen, velocity, latest.Position, latest.Velocity);
            }
            if (method == Method.On && now >= tape.Start + FlightTape.WarmUp) { delay += world.TakeTimelineStats().MeanDelay * 1000; asked++; }
        }
        return (frames, asked > 0 ? delay / asked : 0);
    }

    private static long Milliseconds(double seconds) => (long)Math.Floor(seconds * 1000 + 1e-6);

    /// <param name="ships">Only these ships; null for all.</param>
    public static Result Measure(FlightTape tape, Drawn[][] all, int[]? ships = null)
    {
        double from = tape.Start + FlightTape.WarmUp;
        var frames = all.Select((ship, i) => ships is null || ships.Contains(i) ? ship.Where(f => f.Time >= from && f.Seen).ToArray() : []).ToArray();
        var lag = frames.Select((ship, i) => ship.Length == 0 ? double.NaN
            : Enumerable.Range(0, 121).Select(n => n * 0.01).MinBy(d => Errors(tape, frames, i, d, 7).Average())).ToArray();
        List<double> Everyone(Func<int, double> behind) => [.. Enumerable.Range(0, frames.Length).SelectMany(i => Errors(tape, frames, i, behind(i), 1))];
        var errors = Everyone(_ => 0);
        var path = Everyone(i => lag[i]);
        double largest = 0;
        int jumps = 0, timeline = 0, total = 0;
        for (int i = 0; i < frames.Length; i++)
            for (int f = 0; f < frames[i].Length; f++)
            {
                var now = frames[i][f];
                total++;
                if (now.Timeline) timeline++;
                if (f == 0 || now.Time - frames[i][f - 1].Time > 1.5 / 60) continue;      // it was out of sight in between
                var before = frames[i][f - 1];
                var step = now.Position - before.Position;
                largest = Math.Max(largest, step.Length());
                if ((step - (tape.PositionAt(i, now.Time - lag[i]) - tape.PositionAt(i, before.Time - lag[i]))).Length() > 1f) jumps++;
            }
        var late = new List<double>();
        int missed = 0;
        foreach (var turn in tape.Turns)
        {
            if (frames[turn.Ship].Length == 0 || turn.At < from + 1 || turn.At > tape.End - 3) continue;
            // Only turns out of a straight line, so there is one old direction to compare with.
            if (Dot(tape.NoseAt(turn.Ship, turn.At - 0.7), turn.Nose) < SettledCosine) continue;
            double until = tape.Turns.Where(t => t.Ship == turn.Ship && t.At > turn.At).Select(t => t.At).DefaultIfEmpty(tape.End).Min() + 1;
            if (Swung(tape, turn, until) is not { } real) continue;
            // The drawn nose counts once it has settled on the old direction: it may still be busy with the turn before.
            bool settled = false;
            double? seen = null;
            foreach (var frame in frames[turn.Ship])
            {
                if (frame.Time < turn.At) { settled = Dot(frame.Nose, turn.Nose) > SettledCosine; continue; }
                if (frame.Time > until) break;
                double cosine = Dot(frame.Nose, turn.Nose);
                if (!settled) { settled = cosine > SettledCosine; continue; }
                if (cosine < TurnCosine) { seen = frame.Time; break; }
            }
            if (seen is { } s) late.Add((s - real) * 1000); else missed++;
        }
        return new()
        {
            ErrorMedian = Share(errors, 0.5), ErrorP95 = Share(errors, 0.95), LargestStep = largest,
            JumpsPerMinute = jumps * 3600d / total, BehindMs = lag.Where(double.IsFinite).Average() * 1000,
            OffPathMedian = Share(path, 0.5), OffPathP95 = Share(path, 0.95),
            TurnLateMedian = Share(late, 0.5), TurnLateP95 = Share(late, 0.95), TurnsSeen = late.Count, TurnsMissed = missed,
            TimelinePercent = 100d * timeline / total,
            HiddenPercent = 100 - 100d * total / all.Where((_, i) => ships is null || ships.Contains(i)).Sum(ship => ship.Count(f => f.Time >= from)),
        };
    }

    /// <summary>Of a hundred shots at the ships, how many hit. The player stands still and shoots exactly where the lead
    /// indicator points, once every 0.2 s at each ship in range. The shot leaves the gun when the server hears of the
    /// trigger: after the way up, the 0.15 s rhythm of the ship reports (<c>c_dsecUpdateClient</c>) and the next tick.
    /// Hits are counted on the server's own path, without any help for lag.</summary>
    /// <param name="lastUpdate">Aim at the last update as it came, as the indicator did before SC1.</param>
    public static double HitPercent(FlightTape tape, Setting setting, Drawn[][] all, bool lastUpdate, double boltSpeed = 600, double boltLife = 1.5)
    {
        var eye = new Vector3(0, 0, 3000);
        double from = tape.Start + FlightTape.WarmUp;
        float radius = tape.Core.HullTypes.Values.Where(h => h.Name == "Adv Fighter").MinBy(h => h.HullId).Length / 2;
        int shots = 0, hits = 0;
        for (int i = 0; i < all.Length; i++)
            for (int f = 0; f < all[i].Length; f += 12)
            {
                var frame = all[i][f];
                if (frame.Time < from || !frame.Seen || frame.Time > tape.End - 3) continue;
                var way = (lastUpdate ? frame.Last : frame.Position) - eye;
                var velocity = lastUpdate ? frame.LastVelocity : frame.Velocity;
                double a = velocity * velocity - boltSpeed * boltSpeed, b = 2 * (way * velocity), c = way * way;
                double root = b * b - 4 * a * c;
                if (root < 0) continue;
                double flight = (-b - Math.Sqrt(root)) / (2 * a);
                if (!(flight > 0 && flight < boltLife)) continue;
                var aim = way + velocity * (float)flight;
                aim *= 1 / aim.Length();
                double heard = Math.Ceiling(frame.Time / 0.15) * 0.15 + setting.UpDelay;
                double fired = tape.Start + Math.Ceiling((heard - tape.Start) / MovementLab.Tick) * MovementLab.Tick;
                double nearest = double.MaxValue;
                for (double t = 0; t < boltLife; t += 0.005)
                    nearest = Math.Min(nearest, (tape.PositionAt(i, fired + t) - (eye + aim * (float)(boltSpeed * t))).Length());
                shots++;
                if (nearest <= radius) hits++;
            }
        return shots == 0 ? double.NaN : 100d * hits / shots;
    }

    /// <summary>When the server's own ship had swung its nose by the angle.</summary>
    private static double? Swung(FlightTape tape, Turn turn, double until)
    {
        for (double t = turn.At; t <= until; t += 0.005)
            if (Dot(tape.NoseAt(turn.Ship, t), turn.Nose) < TurnCosine) return t;
        return null;
    }

    private static double Dot(Vector3 a, Vector3 b) => (a * b) / Math.Max(1e-6, a.Length() * (double)b.Length());

    private static List<double> Errors(FlightTape tape, Drawn[][] frames, int ship, double behind, int every)
    {
        var errors = new List<double>(frames[ship].Length / every + 1);
        for (int f = 0; f < frames[ship].Length; f += every)
            errors.Add((frames[ship][f].Position - tape.PositionAt(ship, frames[ship][f].Time - behind)).Length());
        return errors;
    }

    public static double Share(List<double> values, double share)
    {
        if (values.Count == 0) return double.NaN;
        values.Sort();
        return values[Math.Min(values.Count - 1, (int)(values.Count * share))];
    }
}
