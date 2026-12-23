using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Xna = Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>HS1 — the server collides with a rock in the attitude it has at that moment. The client draws it from the
/// export and its own clock, so the two must agree whenever the client joined, whatever it was looking at, and
/// however the server's clock ran. The whole path is real: sector, wire bytes, client world, spin, matrix.</summary>
public sealed class HS1RockAttitudeTests
{
    private const float Rate = 0.2f;                                    // the fastest generated rock, common.cpp:2866-2871

    /// <summary>One sector with one rock, and a client whose clock is the test's.</summary>
    private sealed class Match
    {
        private readonly Mission _mission;
        public readonly Asteroid Rock;
        public readonly ClientWorld World;
        public double Wall = 5000, Server = 700;

        public Match(MissionStage stage)
        {
            string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
            var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
            short civ = core.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, "XXV_simple.igc"))).Clusters[0];
            _mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []), [new SideSpec(0, "Alpha", civ)], new NullIgcSite(), Server);
            _mission.Stage = stage;
            var forward = new Vector3(2, -1, 3).Normalize();
            var up = Vector3.CrossProduct(forward, new Vector3(1, 0, 0)).Normalize();
            Rock = new(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
            {
                AsteroidId = 9, ClusterId = _mission.Sectors[0].Id, Position = [0, 0, 0], Radius = 100, HitPoints = 100, ModelName = "bgrnd03",
                Forward = [forward.X, forward.Y, forward.Z], Up = [up.X, up.Y, up.Z], Rotation = [forward.X, forward.Y, forward.Z, Rate],
            });
            _mission.PlaceAsteroid(Rock, _mission.Sectors[0]);
            World = new() { NowSeconds = () => Wall };
        }

        public void Stage(MissionStage stage) { _mission.Stage = stage; Tell(stage); }
        public void Tell(MissionStage stage) => World.Apply(new MissionStageMessage { Stage = (int)stage });
        public void Export() => World.Apply(ExportAsteroid.Decode(ExportAsteroid.FromAsteroid(Rock).Encode()));
        public void Ping() => World.ObserveServerTime((uint)(Server * 1000), (long)(Wall * 1000));

        /// <summary>The server at 20 ticks per second and <paramref name="scale"/> speed; the client's clock beside it.</summary>
        public void Run(double wallSeconds, double scale = 1)
        {
            for (int i = 0; i < (int)Math.Round(wallSeconds * 20); i++)
            {
                Wall += .05;
                Server += .05 * scale;
                if (scale > 0) _mission.Update(Server);
            }
        }

        /// <summary>Degrees between the drawn rock and the one the server collides with.</summary>
        public double Apart()
        {
            var record = World.Asteroids[9];
            var spin = AsteroidSpin.FromWire(record.Rotation);
            spin.SetElapsed(World.AsteroidSpinSeconds(9));
            var facing = new Orientation();
            facing.Set(new(record.Forward[0], record.Forward[1], record.Forward[2]), new(record.Up[0], record.Up[1], record.Up[2]));
            var drawn = PoseConverter.ToXnaRotation(facing) * Xna.Matrix.CreateFromAxisAngle(new(spin.Axis.X, spin.Axis.Y, spin.Axis.Z), spin.Angle);
            var difference = Xna.Matrix.Transpose(PoseConverter.ToXnaRotation(Rock.Orientation)) * drawn;
            double cosine = (difference.M11 + difference.M22 + difference.M33 - 1) / 2;
            return Math.Acos(Math.Clamp(cosine, -1, 1)) * 180 / Math.PI;
        }
    }

    // A tick of the fastest rock is 0.6 degrees.
    private const double Close = 0.6;

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(31)]        // half a turn: before HS1 the client drew this rock upside down
    [InlineData(3600)]
    public void A_client_that_joins_late_draws_the_rock_as_the_server_has_it(int secondsBeforeJoining)
    {
        Require.Artwork();
        var match = new Match(MissionStage.Started);
        match.Run(secondsBeforeJoining);
        match.Tell(MissionStage.Started);
        match.Export();
        match.Run(2);
        match.Ping();                                                   // the first PING may come after the exports
        Assert.InRange(match.Apart(), 0, Close);
        match.Run(500);                                                 // nobody asks for the rock: another sector is on screen
        match.Ping();
        Assert.InRange(match.Apart(), 0, Close);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Slow_motion_a_pause_and_a_slipping_server_do_not_part_them()
    {
        Require.Artwork();
        var match = new Match(MissionStage.Started);
        match.Run(10);
        match.Ping();
        match.Export();
        match.World.TimeScale = .25; match.Run(40, .25);
        Assert.InRange(match.Apart(), 0, Close);
        match.World.TimeScale = 0; match.Run(60, 0);
        Assert.InRange(match.Apart(), 0, Close);
        match.World.TimeScale = 1; match.Run(5);
        Assert.InRange(match.Apart(), 0, Close);
        match.Run(60, .9);                                              // an overloaded server that announces nothing
        match.Ping();                                                   // the 6 s keep-alive brings the client back
        Assert.InRange(match.Apart(), 0, Close);
    }

    /// <summary>Sectors do not tick in the lobby; the first tick of the match covers the wait. A client that
    /// came into the lobby late must land on the same attitude when the match starts.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_wait_in_the_lobby_ends_with_both_in_the_same_attitude()
    {
        Require.Artwork();
        var match = new Match(MissionStage.NotStarted);
        match.Run(23);
        match.Tell(MissionStage.NotStarted);
        match.Export();
        match.Ping();
        match.Run(47);
        match.Stage(MissionStage.Starting);
        match.Run(5);
        Assert.InRange(match.Apart(), 0, Close);
        match.Stage(MissionStage.Started);
        match.Run(30);
        Assert.InRange(match.Apart(), 0, Close);
    }

    /// <summary>The local spectator has no server clock: it is told how long the rocks have turned, and is
    /// carried between two samples at the pace of the last two.</summary>
    [Fact]
    public void The_local_spectator_follows_the_sampled_rock_clock()
    {
        double wall = 100;
        var world = new ClientWorld { NowSeconds = () => wall };
        world.ObserveRockSeconds(40); wall += .1;
        world.ObserveRockSeconds(40.4); wall += .05;                    // four times normal speed
        Assert.Equal(40.6, world.AsteroidSpinSeconds(1), 6);
        wall += .05; world.ObserveRockSeconds(40.8); wall += .1; world.ObserveRockSeconds(40.8); wall += .1;   // paused
        Assert.Equal(40.8, world.AsteroidSpinSeconds(1), 6);
        world.Reset();
        Assert.Equal(0, world.AsteroidSpinSeconds(1));
    }
}
