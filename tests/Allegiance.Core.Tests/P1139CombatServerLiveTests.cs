using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;
using PlayerScore = Allegiance.Server.PlayerScore;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1139 — server-level combat parity, driven through a real in-process
/// <see cref="Srv"/> over loopback (no bots: two raw wire peers):
/// <list type="bullet">
/// <item><b>B-08 + X</b> — a ship killed by a real round ejects at the VICTIM's
/// point (native's <c>ReceiveDamage(position2, position1)</c> argument frame,
/// <c>projectileIGC.cpp:181-182</c> → <c>KillShipEvent(p1 = victim)</c> →
/// <c>position = p1</c>, <c>FedSrv.CPP:12000</c>), and every missile hunting that
/// ship is released with <c>SetTarget(NULL)</c> on ejection
/// (<c>FedSrv.CPP:11925-11932</c>).</item>
/// <item><b>B-13</b> — the kill credit is re-derived inside the kill handler from
/// the victim's damage-track leader (<c>FedSrv.CPP:11644-11654</c>), so a death
/// that arrives with a NULL launcher (the out-of-bounds hull drain,
/// <c>shipIGC.cpp:368-408</c>) still credits the top damage dealer instead of
/// awarding no killer at all.</item>
/// </list>
/// </summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
[Trait("Requires", "Artwork")]
public sealed class P1139CombatServerLiveTests
{
    private sealed class WireClient : ITransportSite, IDisposable
    {
        private readonly TcpTransport _t;
        private readonly object _gate = new();
        private LogonAck? _ack;
        private SetCluster? _set;
        private readonly List<KillShip> _kills = new();
        private readonly List<Eject> _ejects = new();

        public LogonAck? Ack { get { lock (_gate) return _ack; } }
        public SetCluster? ShipAssignment { get { lock (_gate) return _set; } }
        public IReadOnlyList<KillShip> Kills { get { lock (_gate) return _kills.ToArray(); } }
        public IReadOnlyList<Eject> Ejects { get { lock (_gate) return _ejects.ToArray(); } }

        public WireClient() => _t = new TcpTransport(this);

        public void Connect(ushort port, string name) => _t.Join("127.0.0.1", port, name);
        public void Logon(LogonRequest req) => _t.Send(ConnectionId.Server, FedPacket.Pack(new[] { req.Encode() }), guaranteed: true);

        void ITransportSite.OnPeerJoined(ConnectionId id, string name) { }
        void ITransportSite.OnPeerLeft(ConnectionId id) { }
        void ITransportSite.OnSessionLost() { }

        void ITransportSite.OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
        {
            byte[][] msgs;
            try { msgs = FedPacket.Unpack(data.ToArray()); }
            catch (FedCrcException) { return; }
            lock (_gate)
            {
                foreach (var m in msgs)
                {
                    ushort fmid;
                    try { fmid = FedMessageHeader.Read(m).Fmid; } catch { continue; }
                    switch (fmid)
                    {
                        case LogonAck.Fmid:
                            _ack = LogonAck.Decode(m);
                            if (_ack.FValidated)
                                _t.Send(ConnectionId.Server, FedPacket.Pack(new PositionReq { SideId = -1 }.Encode()), guaranteed: true);
                            break;
                        case SetCluster.Fmid: _set = SetCluster.Decode(m); break;
                        case KillShip.Fmid: _kills.Add(KillShip.Decode(m)); break;
                        case Eject.Fmid: _ejects.Add(Eject.Decode(m)); break;
                    }
                }
            }
        }

        public void Dispose() => _t.Shutdown();
    }

    private sealed class Harness : IDisposable
    {
        public readonly Srv Server = new();
        public readonly List<WireClient> Clients = new();
        private readonly List<Ship> _ships = new();
        private readonly List<PlayerScore> _scores = new();
        public Mission Mission { get; }
        public Sector Sector { get; }
        public Ship Victim => _ships[0];
        public Ship Killer => _ships[1];
        public PlayerScore Score(int i) => _scores[i];

        public Harness()
        {
            Server.SpawnInitialMinersAtBoot = false;
            Server.ShipSpawner = (core, mission, id) =>
            {
                var hull = core.HullTypes.Values.OrderBy(h => h.HullId)
                    .First(h => !h.HasCapability(DataHullTypeIGC.HabmLifepod));
                var ship = new Ship(id, hull, new Vector3(0f, 800f, (id % 8) * 300f), Vector3.Zero, Orientation.Identity) { SideId = 0 };
                var sector = mission.Sectors.First(s => s.Stations.Count == 0);
                mission.PlaceShip(ship, sector);
                return (ship, sector);
            };
            Server.Boot(new Allegiance.Server.ServerConfig
            {
                ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0,
                SideSelectAutoSeatSeconds = 30,   // raw peers never send POSITIONREQ twice
                Games = [new() { Name = "P1139", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
            });
            Mission = Server.Missions[0];
            foreach (var m in Server.Missions) m.Stage = MissionStage.Started;
            Sector = Mission.Sectors.First(s => s.Stations.Count == 0);

            for (int i = 0; i < 2; i++)
            {
                var client = new WireClient(); Clients.Add(client);
                client.Connect(Server.BoundPort, $"P1139-{i}");
                client.Logon(new LogonRequest
                {
                    CharacterName = $"P1139-{i}", ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL",
                    MissionPassword = "pw", FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1,
                    SteamAuthTicket = new byte[16], DrmHash = "P1139",
                });
                Wait(() => client.ShipAssignment is not null);
                var live = Server.Ships.Single(s => s.Ship.Id == client.ShipAssignment!.Ship.ShipId);
                _ships.Add(live.Ship); _scores.Add(live.PlayerScore);
            }
            // Both peers fly in the same station-less sector, on opposite sides.
            for (int i = 0; i < 2; i++)
            {
                var ship = _ships[i];
                ship.Sector!.Remove(ship);
                Mission.PlaceShip(ship, Sector);
                ship.SideId = (short)i;
                ship.Velocity = Vector3.Zero;
            }
            Victim.Position = new Vector3(0f, 0f, 0f);
            Killer.Position = new Vector3(0f, 800f, 0f);
        }

        public void Wait(Func<bool> done)
        {
            for (int n = 0; n < 6000 && !done(); n++) { Server.TickSim(); Thread.Sleep(1); }
            Assert.True(done(), "loopback receipt timed out");
        }

        public void Dispose()
        {
            foreach (var c in Clients) c.Dispose();
            Server.Dispose();
        }
    }

    private static readonly Lazy<DataProjectileTypeIGC> RoundType = new(() =>
    {
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc")));
        var hull = core.HullTypes.Values.Where(h => h.HitPoints >= 200f).OrderBy(h => h.HitPoints).First();
        foreach (var p in core.ProjectileTypes.Values)
        {
            int row = p.DamageType & 0x1f;
            if (row >= DataConstantsIGC.DmgidMax) continue;
            if (core.Constants.DamageConstants[row][hull.DefenseType] > 0.01f) return p;
        }
        throw new InvalidOperationException("no damaging projectile type in PCore001");
    });

    [SkippableFact]
    public void Kill_by_a_real_round_ejects_at_the_victim_and_clears_hunting_missiles()
    {
        Require.Artwork(); using var h = new Harness();
        var victim = h.Victim; var killer = h.Killer;
        double now = h.Mission.LastUpdate;

        // A missile hunting the victim, motionless (InitialSpeed 0, no acceleration):
        // it only exists to prove the eject-time SetTarget(NULL) clearing.
        var lurkerType = h.Mission.Core.MissileTypes.Values.First(x => x.Lifespan > 4f)
            with { Acceleration = 0f, InitialSpeed = 0f, ReadyTime = 0f };
        var lurker = killer.FireMissile(lurkerType, now, target: victim);
        Assert.Same(victim, lurker.Target);

        // A real round flown into the victim, killing it this tick. The victim is
        // held still first so the collision-tick point is the recorded position.
        victim.SetFraction(1e-4f);
        victim.Velocity = Vector3.Zero;
        victim.Controls = ControlData.Neutral;
        var victimPoint = victim.Position;
        float r = 0.5f * victim.HullType.Length;
        var type = RoundType.Value with { Power = 10000f, BlastPower = 0f, Lifespan = 1f };
        var round = new Projectile(h.Mission.NextObjectId(), h.Sector, type,
            victimPoint + new Vector3(0f, 0f, -(r + 1f)), new Vector3(0f, 0f, 100f),
            new Vector3(0f, 0f, 1f), now, killer);
        h.Sector.Add(round);

        h.Wait(() => h.Clients[0].Ejects.Count == 1);

        var eject = Assert.Single(h.Clients[0].Ejects);
        Assert.Equal(victim.Id, eject.ShipId);
        float off = (eject.Position - victimPoint).Length();
        Assert.True(off < 1.5f, $"the pod must spawn at the victim's point, not the round's impact point (off by {off:F2} m)");
        Assert.Null(lurker.Target);   // FedSrv.CPP:11925-11932 cleared every missile hunting the ejecting ship
        Console.WriteLine($"P1139-B08/X: pod at {eject.Position} vs victim {victimPoint} (Δ {off:F2} m); hunting missile released");
    }

    [SkippableFact]
    public void Null_launcher_death_still_credits_the_top_damage_dealer()
    {
        Require.Artwork(); using var h = new Harness();
        var victim = h.Victim; var killer = h.Killer;
        double now = h.Mission.LastUpdate;

        Assert.NotEqual(victim.SideId, killer.SideId);
        // A non-lethal hit by the killer puts it at the top of the victim's track.
        byte type = (byte)(RoundType.Value.DamageType & 0x1f);
        victim.ReceiveDamage(type, victim.HitPoints * 0.1f, now, victim.Position, Vector3.Zero, killer);
        Assert.NotNull(victim.DamageTrack);
        Assert.Same(killer, victim.DamageTrack!.TopDealer);

        // The out-of-bounds death seam: KillShipEvent with a NULL launcher
        // (shipIGC.cpp:368-408 does exactly this).
        h.Mission.Site.KillShipEvent(now, victim, null, 1.0f, victim.Position, Vector3.Zero);

        h.Wait(() => h.Clients[0].Kills.Count + h.Clients[1].Kills.Count >= 2);
        var kill = Assert.Single(h.Clients[1].Kills);
        Assert.True(kill.BKillCredit, "the kill must be credited despite the NULL launcher");
        Assert.Equal(killer.Id, kill.IdCredit);
        Assert.Equal(killer.SideId, kill.SideIdKiller);
        Assert.Equal(1, h.Score(1).Kills);
        Console.WriteLine($"P1139-B13: NULL-launcher death credited ship {kill.IdCredit} (top damage dealer), score kills {h.Score(1).Kills}");
    }
}
