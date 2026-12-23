using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Xunit.Abstractions;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>HS1 — native gives the hit test of a station (<c>Igc/stationIGC.cpp:58-62</c>) and of a rock
/// (<c>asteroidigc.cpp:41-45</c>) the attitude it is drawn in, and turns a rock's every tick
/// (<c>modelIGC.cpp:85-99</c>). Every lane below is picked from the drawn mesh alone, where the unturned
/// shape gives the opposite answer, so each case fails on the code before HS1.</summary>
public sealed class HS1TurnedHitShapeTests(ITestOutputHelper output)
{
    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));

    private static string Art(string file) => Path.Combine(TestArtRoot.Value, file);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CvhFile> Files = new();
    private static CvhFile Load(string model) => Files.GetOrAdd(model, m => CvhReader.Parse(File.ReadAllText(Art(m + ".cvh"))));

    private static Orientation Facing(float[] forward, float[] up)
    {
        var o = new Orientation();
        o.Set(new Vector3(forward[0], forward[1], forward[2]), new Vector3(up[0], up[1], up[2]));
        return o;
    }

    // MissionMapGenerator.GenerateStarbase, and an attitude with no axis in common with the world.
    private static readonly (float[] Forward, float[] Up)[] Attitudes = [([0, 0, 1], [1, 0, 0]), ([1, 1, 0], [0, 0, 1]), ([2, -1, 3], [1, 5, 1])];

    /// <summary>The drawn triangles in the world, as the client's renderers draw them (.mdl turned half round).</summary>
    private static Vector3[][] Drawn(string model, float radius, Orientation facing)
    {
        float scale = radius / Load(model).Radius;
        var triangles = new List<Vector3[]>();
        foreach (var mesh in MdlFile.Parse(Art(model + ".mdl")).Meshes)
        {
            Vector3 At(int i) => new Vector3(-mesh.Positions[3 * i], mesh.Positions[3 * i + 1], -mesh.Positions[3 * i + 2]) * scale * facing;
            for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
                triangles.Add([At(mesh.Indices[i]), At(mesh.Indices[i + 1]), At(mesh.Indices[i + 2])]);
        }
        return [.. triangles];
    }

    /// <summary>Does the line along +Z at (x, y) cross the drawing?</summary>
    private static bool Crosses(Vector3[][] drawn, float x, float y)
    {
        foreach (var t in drawn)
        {
            float a = (t[1].X - t[0].X) * (y - t[0].Y) - (t[1].Y - t[0].Y) * (x - t[0].X);
            float b = (t[2].X - t[1].X) * (y - t[1].Y) - (t[2].Y - t[1].Y) * (x - t[1].X);
            float c = (t[0].X - t[2].X) * (y - t[2].Y) - (t[0].Y - t[2].Y) * (x - t[2].X);
            if (MathF.Abs(a + b + c) < 1e-3f) continue;                 // edge-on
            if (a >= 0 && b >= 0 && c >= 0 || a <= 0 && b <= 0 && c <= 0) return true;
        }
        return false;
    }

    /// <summary>A line along +Z, 4 units inside the one drawing and well outside the other.</summary>
    private Vector3 Lane(Vector3[][] solid, Vector3[][] empty, float radius, float margin)
    {
        const int n = 20;
        bool Ring(Vector3[][] drawn, float x, float y, float r, bool hit) => Enumerable.Range(0, 9).All(i =>
            Crosses(drawn, x + (i == 8 ? 0f : r * MathF.Cos(i * MathF.PI / 4)), y + (i == 8 ? 0f : r * MathF.Sin(i * MathF.PI / 4))) == hit);
        var lanes = (from ix in Enumerable.Range(-n, 2 * n + 1) from iy in Enumerable.Range(-n, 2 * n + 1)
                     let x = ix * radius / n let y = iy * radius / n
                     where Ring(solid, x, y, 4f, true) && Ring(empty, x, y, margin, false) select new Vector3(x, y, -1.6f * radius)).ToArray();
        output.WriteLine($"lanes={lanes.Length}");
        Assert.NotEmpty(lanes);
        return lanes[lanes.Length / 2];
    }

    private sealed class Field
    {
        public readonly Mission Mission;
        public readonly Sector Sector;

        public Field(bool nativeQueue = false)
        {
            var core = Core.Value;
            short civ = core.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Art("XXV_simple.igc"))).Clusters[0];
            Mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], new NullIgcSite());
            Mission.Stage = MissionStage.Started;
            Mission.NativeCollisionQueueEnabled = nativeQueue;
            Sector = Mission.Sectors[0];
            Sector.CollisionHulls = new(name => File.Exists(Art(name + ".cvh")) ? Load(name) : null);
        }

        public Station Place(DataStationTypeIGC type, (float[] Forward, float[] Up) facing, short side = 1)
        {
            var station = new Station(new([0, 0, 0], facing.Up, facing.Forward, [0, 0, 1, 0], Sector.Id, side, 1, type.StationTypeId, 1, 1, type.Name), type);
            Mission.PlaceStation(station, Sector);
            return station;
        }

        public Asteroid PlaceRock(string model, float radius, (float[] Forward, float[] Up) facing, float[] rotation)
        {
            var rock = new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
            {
                AsteroidId = 9, ClusterId = Sector.Id, Position = [0, 0, 0], Forward = facing.Forward, Up = facing.Up, Rotation = rotation,
                Radius = (short)radius, HitPoints = 10000, ModelName = model,
            });
            Mission.PlaceAsteroid(rock, Sector);
            return rock;
        }

        public Ship Fly(short id, DataHullTypeIGC hull, Vector3 at, short side, Vector3 velocity = default)
        {
            var ship = new Ship(id, hull, at, velocity, Orientation.Identity) { SideId = side };
            Mission.PlaceShip(ship, Sector);
            return ship;
        }

        public void Step(int ticks) { for (int i = 0; i < ticks; i++) Sector.Update(Sector.LastUpdate + 0.05); }

        /// <summary>One round along +Z from <paramref name="from"/>, through the whole body. True when something stopped it.</summary>
        public bool Shoot(Vector3 from, float reach, float speed = 800f)
        {
            var shooter = Fly(101, Core.Value.HullTypes.Values.First(h => h.ModelName == "fig07"), new(0f, 9000f, 0f), 0);
            var round = Core.Value.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f) with { Lifespan = 30f, Radius = 0.05f, Power = 50f };
            var shot = new Projectile(200, Sector, round, from, new(0f, 0f, speed), new(0f, 0f, 1f), Sector.LastUpdate, shooter);
            Sector.Add(shot);
            Step((int)(reach / speed / 0.05f) + 1);
            return !Sector.Models.Contains(shot);
        }
    }

    public static TheoryData<int, bool, bool> Shots()
    {
        var data = new TheoryData<int, bool, bool>();
        for (int attitude = 0; attitude < 3; attitude++)
            foreach (bool drawnPart in (bool[])[true, false])
                foreach (bool nativeQueue in (bool[])[false, true]) data.Add(attitude, drawnPart, nativeQueue);
        return data;
    }

    /// <summary>The Outpost ss301, the most uneven station: a shot at the drawn part hits it, a shot through
    /// the place where only the unturned shape stands flies on.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [MemberData(nameof(Shots))]
    public void A_shot_hits_a_turned_station_where_it_is_drawn(int attitude, bool drawnPart, bool nativeQueue)
    {
        Require.Artwork();
        var type = Core.Value.StationTypes.Values.First(t => t.ModelName == "ss301");
        var facing = Attitudes[attitude];
        var turned = Drawn("ss301", type.Radius, Facing(facing.Forward, facing.Up));
        var unturned = Drawn("ss301", type.Radius, new());
        var from = drawnPart ? Lane(turned, unturned, type.Radius, 30f) : Lane(unturned, turned, type.Radius, 30f);
        var field = new Field(nativeQueue);
        field.Place(type, facing);
        Assert.Equal(drawnPart, field.Shoot(from, 3.2f * type.Radius));
    }

    /// <summary>A generated kind of rock, spinning, 40 seconds into the match: the shot meets it in the
    /// attitude it has then, not in the one it started with nor in none.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [MemberData(nameof(Shots))]
    public void A_shot_hits_a_spinning_rock_where_it_is_drawn(int attitude, bool drawnPart, bool nativeQueue)
    {
        Require.Artwork();
        const float radius = 300f, rate = 0.2f / 3f;                    // common.cpp:2866-2871
        var facing = Attitudes[attitude];
        var field = new Field(nativeQueue);
        field.PlaceRock("bgrnd03", radius, facing, [.. facing.Forward, rate]);
        field.Step(800);
        // What the client draws: the record's facing, turned about the axis by rate times seconds.
        var facingNow = Facing(facing.Forward, facing.Up);
        facingNow.PostRotate(new(facing.Forward[0], facing.Forward[1], facing.Forward[2]), rate * 40f);
        var turned = Drawn("bgrnd03", radius, facingNow);
        var unturned = Drawn("bgrnd03", radius, new());
        var from = drawnPart ? Lane(turned, unturned, radius, 12f) : Lane(unturned, turned, radius, 12f);
        Assert.Equal(drawnPart, field.Shoot(from, 3.2f * radius, 4000f));   // quick: the rock turns less than 1.5 degrees
    }

    /// <summary>Native turns the hit test in the models loop (<c>clusterIGC.cpp:233-252</c>), before the
    /// contacts (<c>:255-321</c>): a rock that turns a quarter per tick is hit in the NEW attitude.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void The_rock_turns_before_the_contacts_of_the_same_tick(bool newAttitude, bool nativeQueue)
    {
        Require.Artwork();
        const float radius = 300f;
        var (start, end) = (new Orientation(), new Orientation());
        end.PostRotate(new(0f, 0f, 1f), MathF.PI / 2);
        var (before, after) = (Drawn("bgrnd03", radius, start), Drawn("bgrnd03", radius, end));
        var from = newAttitude ? Lane(after, before, radius, 12f) : Lane(before, after, radius, 12f);
        var field = new Field(nativeQueue);
        field.PlaceRock("bgrnd03", radius, ([0, 0, -1], [0, 1, 0]), [0, 0, 1, MathF.PI / 2 / 0.05f]);
        // The whole way in the one tick. The ordinary pass moves the round first and then sweeps it one tick ahead.
        if (!nativeQueue) from -= new Vector3(0f, 0f, 2000f);
        Assert.Equal(newAttitude, field.Shoot(from, 0f, 40000f));
    }

    /// <summary>An enemy ship bounces off the drawn part of a turned station and flies through the rest.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [MemberData(nameof(Shots))]
    public void A_ship_bounces_off_a_turned_station_where_it_is_drawn(int attitude, bool drawnPart, bool nativeQueue)
    {
        Require.Artwork();
        var type = Core.Value.StationTypes.Values.First(t => t.ModelName == "ss301");
        var facing = Attitudes[attitude];
        var turned = Drawn("ss301", type.Radius, Facing(facing.Forward, facing.Up));
        var unturned = Drawn("ss301", type.Radius, new());
        var from = drawnPart ? Lane(turned, unturned, type.Radius, 30f) : Lane(unturned, turned, type.Radius, 30f);
        var field = new Field(nativeQueue);
        field.Place(type, facing);
        var hull = Core.Value.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter)) with { Length = 6f, HitPoints = 1_000_000 };
        var ship = field.Fly(102, hull, from, 0, new(0f, 0f, 200f));
        bool bounced = false;
        for (int i = 0; i < 400 && !bounced && ship.Position.Z < type.Radius * 1.6f; i++)
        {
            ship.Velocity = new(0f, 0f, 200f);                          // no drag: a straight lane
            field.Step(1);
            bounced = ship.Velocity.Z < 0f || MathF.Abs(ship.Velocity.X) > 20f || MathF.Abs(ship.Velocity.Y) > 20f;
        }
        Assert.Equal(drawnPart, bounced);
    }

    /// <summary>The export carries the attitude of the moment (<c>asteroidigc.cpp:91-97</c>) in the same bytes,
    /// and the spin from there gives the attitude the server collides with later.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_export_of_a_rock_has_its_attitude_of_that_moment()
    {
        Require.Artwork();
        var field = new Field();
        var rock = field.PlaceRock("bgrnd03", 100f, Attitudes[2], [.. Attitudes[2].Forward, 0.2f]);
        field.Step(1000);
        byte[] bytes = ExportAsteroid.FromAsteroid(rock).Encode();
        Assert.Equal(ExportAsteroid.FixedSize, bytes.Length);
        var record = ExportAsteroid.Decode(bytes).Asteroid;
        Assert.Equal(rock.Data with { Forward = record.Forward, Up = record.Up }, record with { Position = rock.Data.Position, Rotation = rock.Data.Rotation });
        Assert.True((rock.Orientation.GetForward() - new Vector3(record.Forward[0], record.Forward[1], record.Forward[2])).Length() < 1e-5f);
        field.Step(1000);
        var later = Facing(record.Forward, record.Up);
        later.PostRotate(new(record.Rotation[0], record.Rotation[1], record.Rotation[2]), record.Rotation[3] * 50f);
        Assert.True((rock.Orientation.GetUp() - later.GetUp()).Length() < 1e-3f, $"{rock.Orientation.GetUp()} {later.GetUp()}");
        Assert.Equal(100, field.Sector.RockSeconds, 1e-3);
    }

    /// <summary>Every station type with bays, in three attitudes: the smallest, a middle and the largest ship that may
    /// use it fly in along each bay's axis and go out of each launch bay. Coming in, native docks a ship when it touches
    /// the wall while the door test holds (<c>shipIGC.cpp:841-855</c>); touching it while the test says no is a bounce.
    /// A turned station must do exactly what an unturned one does.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Wall_and_door_agree_at_every_turned_station()
    {
        Require.Artwork();
        var hulls = Core.Value.HullTypes.Values.Where(h => File.Exists(Art(h.ModelName + ".cvh")) && h.Length > 0)
            .GroupBy(h => h.ModelName).Select(g => g.First()).OrderBy(h => h.Length).ToArray();
        var fighters = hulls.Where(h => h.HasCapability(DataHullTypeIGC.HabmFighter)).ToArray();
        var capitals = hulls.Where(h => !h.HasCapability(DataHullTypeIGC.HabmFighter)).ToArray();
        DataHullTypeIGC[] Sizes(DataHullTypeIGC[] all) => [all[0], all[all.Length / 2], all[^1]];
        int types = 0, runs = 0, oldBlocked = 0, nowBlocked = 0, straightBlocked = 0;
        var worse = new List<string>();
        foreach (var type in Core.Value.StationTypes.Values.Where(t => File.Exists(Art(t.ModelName + ".cvh"))).GroupBy(t => (t.ModelName, t.Radius)).Select(g => g.First()))
        {
            var bay = HullLandingBay.ReconstructStation(Load(type.ModelName), type.Radius);
            if (bay.LandSlots.Count + bay.LaunchSlots.Count == 0) continue;
            types++;
            foreach (var hull in Sizes(fighters).Concat(Sizes(capitals)))
            {
                bool fighter = hull.HasCapability(DataHullTypeIGC.HabmFighter);
                if (!type.HasCapability(fighter ? DataStationTypeIGC.SabmLand : DataStationTypeIGC.SabmCapLand)) continue;
                var straight = Trip(new Orientation(), new Orientation());
                foreach (var (forward, up) in Attitudes)
                {
                    var facing = Facing(forward, up);
                    var now = Trip(facing, facing);                     // wall and door turned
                    var old = Trip(facing, new Orientation());          // door turned, wall not
                    for (int i = 0; i < now.Length; i++)
                    {
                        runs++;
                        straightBlocked += straight[i].Wall ? 1 : 0;
                        nowBlocked += now[i].Wall ? 1 : 0;
                        oldBlocked += old[i].Wall ? 1 : 0;
                        if (now[i] != straight[i]) worse.Add($"{type.ModelName} {hull.ModelName} L={hull.Length} run={i} straight={straight[i]} turned={now[i]}");
                    }
                }

                (bool Docks, bool Wall)[] Trip(Orientation door, Orientation wall)
                {
                    var station = new Station(new([0, 0, 0], Components(door.GetUp()), Components(door.GetForward()), [0, 0, 1, 0], 0, 0, 1,
                        type.StationTypeId, 1, 1, type.Name), type);
                    var solid = new Collider(null, Vector3.Zero, Vector3.Zero, wall, Load(type.ModelName), type.Radius, true);
                    var result = new List<(bool, bool)>();
                    for (int slot = 0; slot < (fighter ? bay.LandSlots.Count : bay.CapLandSlots); slot++)
                    {
                        // The planner's way in: from outside along plane 0, nose to the bay (Ship.TryDockApproach).
                        var p0 = bay.LandSlots[slot].Planes[0];
                        var outward = p0.Direction.Normalize();
                        var ship = Pilot(outward * -1f);
                        bool docks = false, blocked = false;
                        for (float along = 2 * type.Radius; along > -2 * type.Radius && !docks && !blocked; along -= MathF.Max(2f, hull.Length / 8))
                        {
                            ship.Position = (p0.Position + outward * along) * door;
                            if (!Touches(ship, Vector3.Zero)) continue;
                            docks = station.InGarage(ship, ship.Position, bay);
                            blocked = !docks;
                        }
                        result.Add((docks, blocked));
                    }
                    for (int slot = 0; slot < bay.LaunchSlots.Count; slot++)
                    {
                        // stationIGC.cpp:365-371 without the jitter, then two seconds of flight.
                        var exit = bay.LaunchSlots[slot];
                        var ship = Pilot(exit.Direction.Normalize());
                        float speed = Core.Value.Constants.FloatConstants[4];
                        ship.Position = (exit.Position + exit.Direction.Normalize() * (hull.Length / 2 + speed * .5f + 5f)) * door;
                        result.Add((true, Touches(ship, exit.Direction.Normalize() * door * speed)));
                    }
                    return [.. result];

                    Ship Pilot(Vector3 nose)
                    {
                        var up = MathF.Abs(nose.Y) < .9f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
                        var o = new Orientation();
                        o.Set(nose, up);
                        o.Set(o.GetForward() * door, o.GetUp() * door);
                        return new Ship(1, hull, Vector3.Zero, Vector3.Zero, o) { SideId = 0, Hull = Load(hull.ModelName) };
                    }

                    bool Touches(Ship ship, Vector3 velocity)
                    {
                        var body = new Collider(null, ship.Position, velocity, ship.Orientation, ship.Hull, hull.Length / 2, false);
                        float time = velocity.LengthSquared() > 0f ? 2f : 1e-3f;
                        body.SetStep(0f, time); solid.SetStep(0f, time);
                        return NarrowPhase.TestPair(body, solid, time).Found;
                    }
                }
            }
        }
        output.WriteLine($"types={types} runs={runs} blocked: unturned station {straightBlocked}, turned station now {nowBlocked}, turned station with the old wall {oldBlocked}\n{string.Join('\n', worse)}");
        Assert.True(types > 20 && runs > 300);
        Assert.True(worse.Count <= runs / 100, $"{worse.Count} of {runs} trips differ from the unturned station");   // a graze may round either way
        Assert.True(nowBlocked < oldBlocked);
        Assert.InRange(nowBlocked, straightBlocked - runs / 100, straightBlocked + runs / 100);
    }

    /// <summary>A constructor leaves its turned base, flies to a spinning rock with its real hull and drills until it
    /// touches it: that contact starts the build (<c>shipIGC.cpp:871-893</c>), so it now meets the turned shape.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("bgrnd03", 0)]
    [InlineData("bgrnd03", 2)]
    [InlineData("bgrnd05", 0)]
    [InlineData("bgrnd05", 2)]
    public void A_constructor_builds_on_a_turned_spinning_rock(string model, int attitude)
    {
        Require.Artwork();
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        using var server = new Srv();
        object? Call(string method, params object[] arguments) => typeof(Srv).GetMethod(method, hidden)!.Invoke(server, arguments);
        void Set(string field, object value) => typeof(Srv).GetField(field, hidden)!.SetValue(server, value);
        var mission = Mission.Assemble(Core.Value, MissionMap.Load(IgcReader.ParseFile(Art("XXV_simple.igc"))),
            [new SideSpec(0, "Alpha", 1), new SideSpec(1, "Bravo", 3)], new RecordingIgcSite());
        mission.Stage = MissionStage.Started;
        foreach (var each in mission.Sectors)
        {
            each.CollisionHulls = new(name => File.Exists(Art(name + ".cvh")) ? Load(name) : null);
            each.StationLandingBays = new(name => File.Exists(Art(name + ".cvh")) ? Load(name) : null);
        }
        Set("_missions", new List<Mission> { mission });
        Set("_config", new global::Allegiance.Server.ServerConfig());
        var side = mission.Sides[0];
        var type = side.Buckets.First(b => b.ItemType == BucketItemType.BitStationType).StationType!.Value;
        Call("CompleteStationType", mission, side, type, 0d);
        var ship = Assert.Single(mission.Sectors.SelectMany(each => each.Models.OfType<Ship>()));
        var sector = ship.Sector!;
        int tick = 0;
        void Tick() { double now = ++tick * .05; Set("_simNow", now); Call("RunNpcAutoLaunch", now); sector.Update(now); }
        while (tick < 200) Tick();
        if (ship.StationId is not null) Call("UndockShipState", ship, sector);
        const short radius = 300;
        var (forward, up) = Attitudes[attitude];
        var at = ship.Position + new Vector3(radius + 500, 0, 0);
        var axis = new Vector3(forward[0], forward[1], forward[2]).Normalize();
        var rock = new Asteroid(new DataAsteroidIGC(1, [at.X, at.Y, at.Z], up, forward, [axis.X, axis.Y, axis.Z, 20f / radius], 0, 0, type.AabmBuild,
            6901, 100, radius, model, "", "", sector.Id, "HS1", 1));
        mission.PlaceAsteroid(rock, sector);
        rock.SideVisibility.RevealToSide(0);
        Assert.True((bool)Call("StartBuildIfLegal", ConnectionId.Me, ship, ship, new OrderChange { ShipID = ship.Id, CommandId = OrderChange.CidBuild,
            Command = OrderChange.CmdAccepted, ObjectType = IgcObjectType.Asteroid, ObjectID = rock.Data.AsteroidId })!);
        while (tick < 8000 && sector.BuildingEffects.Count == 0) Tick();
        output.WriteLine($"build started after {(tick - 200) * .05:F0} s, {(ship.Position - at).Length() / radius:F2} radii from the centre");
        Assert.Single(sector.BuildingEffects);
        for (int i = 0; i < 1200 && sector.BuildingEffects.Count > 0; i++) Tick();
        Assert.Contains(sector.StationRuntimes, s => s.Data.Position.SequenceEqual(rock.Data.Position) && s.SideId == 0);
    }

    private static float[] Components(Vector3 v) => [v.X, v.Y, v.Z];
}
