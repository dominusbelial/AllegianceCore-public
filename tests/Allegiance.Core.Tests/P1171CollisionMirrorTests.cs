using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Xunit.Abstractions;

namespace Allegiance.Core.Tests;

/// <summary>P1171 — native negates x of every convex hull centre and vertex as it loads a <c>.cvh</c>
/// (<c>_Utility/HitTest.cpp:715,735-737</c>), so an uneven body is hit where it is drawn.</summary>
public sealed class P1171CollisionMirrorTests(ITestOutputHelper output)
{
    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));

    private static string CvhPath(string model) => Path.Combine(TestArtRoot.Value, model + ".cvh");
    private static CvhFile Load(string model) => CvhReader.Parse(File.ReadAllText(CvhPath(model)));

    /// <summary>The same file with x negated by hand: through the collider it gives the shape as it was before P1171.</summary>
    private static CvhFile Mirrored(CvhFile f) => new()
    {
        Radius = f.Radius, EllipseEquation = f.EllipseEquation, EllipseRadiusMultiplier = f.EllipseRadiusMultiplier, Frames = f.Frames,
        Hulls = [.. f.Hulls.Select(h => new CvhHull
        {
            Center = Flip(h.Center), VertexCount = h.VertexCount, AdjacencyCount = h.AdjacencyCount,
            Vertices = [.. h.Vertices.Select(v => new CvhVertex(Flip(v.Position), v.AdjacentIndices))],
        })],
    };

    private static Vector3 Flip(Vector3 v) => new(-v.X, v.Y, v.Z);

    private static Collider Body(CvhFile hull, float radius = 0f, Vector3 at = default, Vector3 velocity = default, Orientation? facing = null)
        => new(null, at, velocity, facing ?? Orientation.Identity, hull, radius == 0f ? hull.Radius : radius, false);

    private static Vector3[] RandomDirections(int seed, int count)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, count).Select(_ => new Vector3((float)random.NextDouble() * 2 - 1,
            (float)random.NextDouble() * 2 - 1, (float)random.NextDouble() * 2 - 1).Normalize())];
    }

    // ── values ───────────────────────────────────────────────────────────────

    /// <summary>Native's loader read straight from the text, sharing no code with the port's reader:
    /// hulls stored in file order (HitTest.cpp:718), x of centre and vertex negated (:715, :737).</summary>
    private static List<(Vector3 Center, Vector3[] Vertices)> NativeLoad(string path)
    {
        string[] lines = File.ReadAllLines(path);
        float[] Numbers(string line) => [.. line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(t => float.Parse(t, CultureInfo.InvariantCulture))];
        int at = 1, hulls = (int)Numbers(lines[at++])[0];
        var result = new List<(Vector3, Vector3[])>();
        while (hulls-- > 0)
        {
            var head = Numbers(lines[at++]);
            var vertices = new Vector3[(int)head[0]];
            for (int v = 0; v < vertices.Length; v++)
            {
                var row = Numbers(lines[at++]);
                vertices[v] = new(-row[0], row[1], row[2]);
                for (int seen = 0; seen < (int)row[3];) seen += Numbers(lines[at++]).Length;
            }
            result.Add((new(-head[2], head[3], head[4]), vertices));
        }
        return result;
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("bom400")]
    [InlineData("utl91")]
    [InlineData("cap405")]
    [InlineData("ss27")]
    [InlineData("ss24a")]
    [InlineData("bgrnd03")]
    [InlineData("drgrock")]
    public void Centres_and_extremes_are_the_values_native_loads(string model)
    {
        Require.Artwork();
        var native = NativeLoad(CvhPath(model));
        var file = Load(model);
        var body = Body(file);
        Assert.Equal(native.Count, body.TrueShape);
        for (int hull = 0; hull < native.Count; hull++)
        {
            Assert.Equal(native[hull].Center, body.GetCenter(hull));
            foreach (var direction in RandomDirections(1171, 200))
            {
                var extreme = body.GetHullExtreme(hull, direction);
                int at = Array.IndexOf(native[hull].Vertices, extreme);
                Assert.True(at >= 0, $"{extreme} is not a vertex native loads");
                // The walk stops where no neighbour reaches further (HitTest.cpp:517-548). That is the
                // furthest corner too, except on the few files with a flawed neighbour list, like cap405.
                Assert.All(file.Hulls[hull].Vertices[at].AdjacentIndices, n => Assert.True(native[hull].Vertices[n] * direction <= extreme * direction));
                if (model != "cap405")
                    Assert.Equal(native[hull].Vertices.Max(v => v * direction), extreme * direction, 1e-3f * body.OriginalRadius);
            }
        }
    }

    /// <summary>The flip is a pure reflection: mirroring the file, the direction and the answer gives the
    /// same bits, on every file. So hull order, vertex order, the adjacency walk and its ties are untouched.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_walk_visits_the_same_vertices_for_every_file()
    {
        Require.Artwork();
        var directions = RandomDirections(7, 24);
        int hulls = 0;
        foreach (string path in Directory.EnumerateFiles(TestArtRoot.Value, "*.cvh"))
        {
            var file = CvhReader.Parse(File.ReadAllText(path));
            Collider now = Body(file), before = Body(Mirrored(file));
            for (int hull = 0; hull < file.Hulls.Count; hull++, hulls++)
            {
                Assert.Equal(before.GetCenter(hull), Flip(now.GetCenter(hull)));
                foreach (var d in directions)
                    Assert.Equal(before.GetHullExtreme(hull, Flip(d)), Flip(now.GetHullExtreme(hull, d)));
            }
        }
        output.WriteLine($"hulls={hulls}");
        Assert.True(hulls > 1000);
    }

    /// <summary>The parsed file stays raw for the tools and the frozen Rust fixtures.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_reader_keeps_the_values_of_the_file()
    {
        Require.Artwork();
        var native = NativeLoad(CvhPath("bom400"));
        var file = Load("bom400");
        for (int hull = 0; hull < native.Count; hull++)
        {
            Assert.Equal(native[hull].Center, Flip(file.Hulls[hull].Center));
            Assert.Equal(native[hull].Vertices, file.Hulls[hull].Vertices.Select(v => Flip(v.Position)));
        }
    }

    // ── what a player sees ───────────────────────────────────────────────────

    /// <summary>The drawn triangles in the body's frame: the mesh turned half round, as every native
    /// renderer of the client draws it (NativeShipRenderer / NativeStationResolver.NoseFlip).</summary>
    private static Vector3[][] Drawn(string model, float scale)
    {
        var triangles = new List<Vector3[]>();
        foreach (var mesh in MdlFile.Parse(Path.Combine(TestArtRoot.Value, model + ".mdl")).Meshes)
        {
            Vector3 At(int i) => new Vector3(-mesh.Positions[3 * i], mesh.Positions[3 * i + 1], -mesh.Positions[3 * i + 2]) * scale;
            for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
                triangles.Add([At(mesh.Indices[i]), At(mesh.Indices[i + 1]), At(mesh.Indices[i + 2])]);
        }
        return [.. triangles];
    }

    private static bool Crosses(Vector3[][] drawn, Vector3 from, Vector3 direction) => drawn.Any(t =>
    {
        Vector3 e1 = t[1] - t[0], e2 = t[2] - t[0], p = Vector3.CrossProduct(direction, e2);
        float det = e1 * p;
        if (MathF.Abs(det) < 1e-9f) return false;
        Vector3 s = from - t[0], q = Vector3.CrossProduct(s, e1);
        float u = s * p / det, v = direction * q / det;
        return u >= 0f && v >= 0f && u + v <= 1f && e2 * q / det > 0f;
    });

    private sealed class Field
    {
        public readonly List<HitLocation> Hits = [];
        public readonly Mission Mission;
        public readonly Sector Sector;

        public Field()
        {
            var core = Core.Value;
            short civ = core.Civilizations.Keys.Min();
            var cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc"))).Clusters[0];
            Mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], new NullIgcSite());
            Mission.Stage = MissionStage.Started;
            Mission.HitLocations = new(Hits.Add);
            Sector = Mission.Sectors[0];
            Sector.CollisionHulls = new(name => File.Exists(CvhPath(name)) ? Load(name) : null);
        }

        public Ship Place(short id, DataHullTypeIGC hull, Vector3 at, short side, Vector3 velocity = default)
        {
            var ship = new Ship(id, hull, at, velocity, Orientation.Identity) { SideId = side };
            Mission.PlaceShip(ship, Sector);
            return ship;
        }

        public void Step(int ticks) { for (int i = 0; i < ticks; i++) Sector.Update(Sector.LastUpdate + 0.05); }
    }

    /// <summary>The Bomber's side pod, part 2, is on the right (+X) as drawn.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_gun_round_hits_the_drawn_Bomber_side_pod_and_misses_the_empty_side(bool drawnSide)
    {
        Require.Artwork();
        var field = new Field();
        var type = Core.Value.HullTypes.Values.First(h => h.ModelName == "bom400");
        var file = Load("bom400");
        float scale = 0.5f * type.Length / file.Radius;
        // The pod's outer half, clear of the body, on the side native puts it.
        var pod = file.Hulls[2].Vertices.Select(v => Flip(v.Position) * scale).ToArray();
        float side = MathF.Sign(pod.Average(v => v.X));
        float outer = pod.Max(v => v.X * side), body = file.Hulls.Take(2).SelectMany(h => h.Vertices).Max(v => -v.Position.X * scale * side);
        var tip = pod.Where(v => v.X * side > body).ToArray();
        output.WriteLine($"pod side={side} body={body} outer={outer}");
        Assert.True(side > 0f && outer > body);
        var aim = new Vector3(side * (body + outer) / 2, tip.Average(v => v.Y), 0f);
        if (!drawnSide) aim = Flip(aim);

        var from = aim with { Z = -40f };
        Assert.Equal(drawnSide, Crosses(Drawn("bom400", scale), from, new(0f, 0f, 1f)));     // what the player sees

        var attacker = field.Place(101, type, new(0f, 3000f, 0f), 0);
        var target = field.Place(102, type, Vector3.Zero, 1);
        var round = Core.Value.ProjectileTypes.Values.First(p => p.BlastPower == 0f && p.Power > 0f) with { Lifespan = 5f, Radius = 0.05f };
        field.Sector.Add(new Projectile(200, field.Sector, round, from, new(0f, 0f, 400f), new(0f, 0f, 1f), field.Sector.LastUpdate, attacker));
        field.Step(8);
        if (!drawnSide) { Assert.Empty(field.Hits); return; }
        var hit = Assert.Single(field.Hits);
        Assert.Equal((HitPlace.Part, 2), (hit.Place, hit.Part));
        Assert.True(hit.Point!.Value.X > 0f);
        Assert.Same(target, hit.Victim);
    }

    // ── even hulls ───────────────────────────────────────────────────────────

    /// <summary>A hull that is even left to right gives the same contact as before, up to rounding.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void An_even_hull_collides_as_before()
    {
        Require.Artwork();
        var even = Load("fig07");
        float Reach(CvhFile f) => RandomDirections(3, 400).Max(d => Enumerable.Range(0, f.Hulls.Count)
            .Max(h => MathF.Abs(Body(f).GetHullExtreme(h, d) * d - Body(Mirrored(f)).GetHullExtreme(h, d) * d))) / f.Radius;
        output.WriteLine($"unevenness fig07={Reach(even)} bom400={Reach(Load("bom400"))}");
        Assert.True(Reach(even) < 1e-3f);
        var random = new Random(1171);
        int found = 0;
        for (int i = 0; i < 400; i++)
        {
            float Next(float range) => (float)(random.NextDouble() * 2 - 1) * range;
            var facing = new Orientation();
            facing.Set(new Vector3(Next(1), Next(1), Next(1)));
            var at = new Vector3(Next(15), Next(15), 40f);
            var velocity = new Vector3(Next(10), Next(10), -900f);
            CollisionTestResult(even, out var now); CollisionTestResult(Mirrored(even), out var before);
            Assert.Equal(before.Found, now.Found);
            if (!now.Found) continue;
            found++;
            Assert.Equal(before.TCollision, now.TCollision, 2e-3f);

            void CollisionTestResult(CvhFile hull, out CollisionTest result)
            {
                Collider a = Body(hull, 10f, at, velocity, facing), b = Body(hull, 10f);
                a.SetStep(0f, 0.05f); b.SetStep(0f, 0.05f);
                result = NarrowPhase.TestPair(a, b, 0.05f);
            }
        }
        output.WriteLine($"contacts={found}");
        Assert.True(found > 50);
    }

    // ── stations ─────────────────────────────────────────────────────────────

    private static Station Unturned(DataStationTypeIGC type, short side = 0) => new(new([0, 0, 0], [0, 1, 0], [0, 0, -1], [0, 0, 1, 0],
        0, side, 1, type.StationTypeId, 100, 100, type.Name), type);

    /// <summary>The first station type of every class that has bays.</summary>
    private static IEnumerable<DataStationTypeIGC> Families() => Core.Value.StationTypes.Values
        .Where(t => t.HasCapability(DataStationTypeIGC.SabmLand) && File.Exists(CvhPath(t.ModelName)))
        .GroupBy(t => t.ClassId).OrderBy(g => g.Key).Select(g => g.First());

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_fighter_docks_and_launches_at_one_station_of_every_family()
    {
        Require.Artwork();
        var field = new Field();
        var fighter = Core.Value.HullTypes.Values.First(h => h.ModelName == "fig31");       // an uneven fighter (mirror.txt)
        short id = 300;
        int families = 0, slots = 0;
        var blocked = new List<string>();
        foreach (var type in Families())
        {
            families++;
            var station = Unturned(type);
            var bay = HullLandingBay.ReconstructStation(Load(type.ModelName), type.Radius);
            var ship = field.Place(id++, fighter, new(0f, 5000f, 0f), 0);
            for (int slot = 0; slot < bay.LandSlots.Count; slot++)
            {
                // Deep enough behind every plane of the slot for the whole hull.
                var point = bay.LandSlots[slot].Planes[0].Position;
                for (int n = 0; n < 64; n++)
                    foreach (var plane in bay.LandSlots[slot].Planes)
                    {
                        var normal = plane.Direction.Normalize();
                        float missing = fighter.Length / 2 + 2 - (point - plane.Position) * normal;
                        if (missing > 0f) point += normal * missing;
                    }
                Assert.True(station.InGarage(ship, point, bay), $"{type.Name} ({type.ModelName}) slot {slot} refuses the fighter");
                var door = bay.LandSlots[slot].Planes[0];
                Assert.False(station.InGarage(ship, door.Position - door.Direction.Normalize() * fighter.Length, bay));
            }
            var model = Load(type.ModelName);
            for (int slot = 0; slot < bay.LaunchSlots.Count; slot++)
            {
                slots++;
                station.Launch(ship, bay, slot, new Random(slot));
                bool now = Touches(model), before = Touches(Mirrored(model));
                if (now || before) blocked.Add($"{type.ClassId}:{type.ModelName} launch{slot + 1} now={now} before={before}");

                bool Touches(CvhFile hull)
                {
                    var flying = Body(Load(fighter.ModelName), fighter.Length / 2, ship.Position, ship.Velocity, ship.Orientation);
                    var wall = new Collider(null, Vector3.Zero, Vector3.Zero, station.Orientation, hull, type.Radius, true);
                    flying.SetStep(0f, 2f); wall.SetStep(0f, 2f);
                    return NarrowPhase.TestPair(flying, wall, 2f).Found;
                }
            }
        }
        output.WriteLine($"families={families} launches={slots}\n{string.Join('\n', blocked)}");
        Assert.True(families > 3 && slots > 0);
        Assert.DoesNotContain(blocked, b => b.Contains("now=True", StringComparison.Ordinal));
    }

    /// <summary>The Outpost ss301 is the most uneven station: a ship bounces off the drawn part and flies
    /// through the empty space opposite it. The station stands unturned; turned ones are in
    /// <see cref="HS1TurnedHitShapeTests"/>.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_ship_bounces_off_the_drawn_side_of_an_uneven_station_only(bool drawnSide)
    {
        Require.Artwork();
        var type = Core.Value.StationTypes.Values.First(t => t.ModelName == "ss301");
        var drawn = Drawn("ss301", type.Radius / Load("ss301").Radius);
        var ahead = new Vector3(0f, 0f, 1f);
        float start = -2f * type.Radius, step = type.Radius / 12;
        bool All(float x, float y, float r, bool hit) => Enumerable.Range(0, 9).All(i => Crosses(drawn, new(
            x + (i == 8 ? 0f : r * MathF.Cos(i * MathF.PI / 4)), y + (i == 8 ? 0f : r * MathF.Sin(i * MathF.PI / 4)), start), ahead) == hit);
        // From the mesh alone: solid at +/-x, with room to spare at the mirrored place.
        var lane = (from ix in Enumerable.Range(-12, 25) from iy in Enumerable.Range(-12, 25)
                    let x = ix * step let y = iy * step
                    where All(x, y, 4f, true) && All(-x, y, 40f, false) select new Vector3(x, y, start)).ToArray();
        Assert.NotEmpty(lane);
        var from = lane[lane.Length / 2];
        if (!drawnSide) from = Flip(from);
        output.WriteLine($"lanes={lane.Length} from={from} radius={type.Radius}");

        var field = new Field();
        field.Mission.PlaceStation(new Station(Unturned(type, side: 1).Data with { ClusterId = field.Sector.Id }, type), field.Sector);
        field.Sector.CollisionHulls = new(name => name == "ss301" ? Load(name) : null);
        var hull = Core.Value.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter)) with { Length = 6f, HitPoints = 1_000_000 };
        var ship = field.Place(101, hull, from, 0, new(0f, 0f, 200f));
        bool bounced = false;
        for (int i = 0; i < 20 * 8 && ship.Position.Z < type.Radius * 2; i++)
        {
            ship.Velocity = new(0f, 0f, 200f);                     // no drag: a straight lane
            field.Step(1);
            if (ship.Velocity.Z < 0f || MathF.Abs(ship.Velocity.X) > 20f || MathF.Abs(ship.Velocity.Y) > 20f) { bounced = true; break; }
        }
        Assert.Equal(drawnSide, bounced);
        if (!drawnSide) Assert.True(ship.Position.Z > type.Radius, $"the ship stopped at {ship.Position}");
    }
}
