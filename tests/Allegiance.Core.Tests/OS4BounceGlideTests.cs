using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using OS2BounceLab;

namespace Allegiance.Core.Tests;

/// <summary>OS4 — the push off a rock is drawn as a glide, and only drawn.</summary>
public sealed class OS4BounceGlideTests
{
    private static readonly Vector3 Push = new(30, 0, 0);

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void The_glide_starts_at_the_push_and_is_gone_in_a_fifth_of_a_second(int fps)
    {
        var glide = new BounceGlide();
        glide.Advance(1f / fps, Push);
        Assert.Equal(Push, glide.Offset);                    // the picture is still at the wall
        float last = 30;
        for (int i = 1; i <= fps; i++)
        {
            glide.Advance(1f / fps, Vector3.Zero);
            Assert.InRange(glide.Offset.X, 0, last);         // never back, never past the ship
            if (MathF.Abs(i / (float)fps - .1f) < .001f) Assert.Equal(7.5f, glide.Offset.X, 2);
            if (i / (float)fps >= BounceGlide.Seconds + 1e-4f) Assert.False(glide.Active);
            last = glide.Offset.X;
        }
        Assert.Equal(Vector3.Zero, glide.Offset);
    }

    [Fact]
    public void A_push_nobody_sees_is_left_alone()
    {
        var glide = new BounceGlide();
        glide.Advance(1 / 60f, new(.9f, 0, 0));
        Assert.False(glide.Active);
        glide.Advance(1 / 60f, new(float.NaN, 0, 0));
        Assert.False(glide.Active);
    }

    [Fact]
    public void Pushes_in_a_row_do_not_add_up()
    {
        var glide = new BounceGlide();
        for (int i = 0; i < 600; i++)
        {
            glide.Advance(1 / 60f, i % 3 == 0 ? new(5, 0, 0) : Vector3.Zero);
            Assert.InRange(glide.Offset.Length(), 0, 5.001f);
        }
        // Between two walls the pushes cancel and the picture stands still.
        glide.Clear();
        glide.Advance(1 / 60f, new(5, 0, 0));
        glide.Advance(1 / 60f, new(-5, 0, 0));
        Assert.InRange(glide.Offset.Length(), 0, 1f);
    }

    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));
    private static CvhFile Load(string model) => CvhReader.Parse(File.ReadAllText(Path.Combine(TestArtRoot.Value, model + ".cvh")));

    private static GlideFlight Flight(float speed)
    {
        var hull = Core.Value.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name.Contains("Scout")) with { Speed = speed };
        return new(hull, Load(hull.ModelName));
    }

    /// <summary>Just before the wall of a rock of 500 m, from a side with a push of more than 25 m.</summary>
    private static GlideFlight AtRock(float speed, float gap, bool cockpit = false)
    {
        var flight = Flight(speed);
        flight.Cockpit = cockpit;
        flight.Rock(Load("bgrnd03"), Vector3.Zero, 500);
        var side = new Vector3(.8f, .6f, 0);
        flight.Start(flight.JustBefore(side * 900, side * -1f, gap), side * -speed, side * -1f);
        return flight;
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(30f, false)]
    [InlineData(120f, false)]
    [InlineData(250f, false)]
    [InlineData(30f, true)]
    [InlineData(120f, true)]
    [InlineData(250f, true)]
    public void Off_a_big_rock_the_picture_glides_and_the_ship_does_not_change(float speed, bool cockpit)
    {
        Require.Artwork();
        var flight = AtRock(speed, speed * .3f, cockpit);
        flight.Fly(1.5f);
        Assert.True(flight.Bounces >= 1);
        Assert.True(flight.LargestPush > 25, $"push {flight.LargestPush}");
        Assert.True(flight.SameBits);
        Assert.True(flight.DrawnStep < speed / 60 + .2f * flight.LargestPush, $"{flight.RealStep} -> {flight.DrawnStep}");
        Assert.Equal(0, flight.WentIn);
        Assert.Equal(0, flight.Swims);
        Assert.Equal(Vector3.Zero, flight.Offset);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_picture_turns_round_at_once()
    {
        Require.Artwork();
        var flight = AtRock(120, 20);
        var inward = flight.Sim.Velocity.Normalize();
        while (flight.Bounces == 0) flight.Fly(GlideFlight.Dt * 1.01f);
        // The very next pictures move away from the wall, faster than the ship itself does.
        for (int i = 0; i < 3; i++)
        {
            var was = flight.Drawn;
            flight.Fly(GlideFlight.Dt * 1.01f);
            Assert.True((flight.Drawn - was) * inward < 0);
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Along_a_wall_and_in_a_corner_nothing_builds_up()
    {
        Require.Artwork();
        const string round = "bgrnd05";
        var wall = Flight(120);
        wall.Rock(Load(round), Vector3.Zero, 1000);
        wall.Start(wall.JustBefore(new(1200, 0, 0), new(-1, 0, 0), 6), Vector3.Zero, new Vector3(-.5f, .85f, 0).Normalize());
        wall.Fly(12, () =>
        {
            var up = wall.Sim.Position.Normalize();
            var along = Vector3.CrossProduct(new(0, 0, 1), up).Normalize();
            return AutopilotSteering.Pursue(wall.Sim.Position, wall.Sim.Orientation, wall.Sim.Position + along * 200 - up * 200);
        });
        var corner = Flight(120);
        corner.Rock(Load(round), new(0, 330, 0), 400);
        corner.Rock(Load(round), new(0, -330, 0), 400);
        corner.Start(new(500, 3, 0), new(-120, 0, 0), new(-1, 0, 0));
        corner.Fly(8);
        foreach (var flight in new[] { wall, corner })
        {
            Assert.True(flight.Bounces >= 2);
            Assert.True(flight.SameBits);
            Assert.True(flight.LargestOffset <= flight.LargestPush + 2.5f, $"offset {flight.LargestOffset}, push {flight.LargestPush}");
            Assert.True(flight.DrawnStep <= flight.RealStep);
            Assert.Equal(0, flight.Swims);
            Assert.Equal(0, flight.WentIn);
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(false)]         // a warp, a ripcord, a server reset: a new pose from the server
    [InlineData(true)]          // docked, dead, between sectors: nothing around the ship any more
    public void A_real_jump_ends_the_glide(bool docked)
    {
        Require.Artwork();
        var flight = AtRock(120, 20);
        while (flight.Bounces == 0) flight.Fly(GlideFlight.Dt * 1.01f);
        Assert.True(flight.Offset.Length() > 10);
        var there = new Vector3(5000, 0, 0);
        if (docked) flight.Contacts.Clear();
        else flight.Sim.Seed(there, Vector3.Zero, Orientation.Identity, new float[3]);
        Assert.Equal(Vector3.Zero, flight.Contacts.DrawnBehind(there, Orientation.Identity, Vector3.Zero, 1 / 60f));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_jump_in_the_same_frame_as_the_bounce_leaves_no_glide()
    {
        Require.Artwork();
        var flight = AtRock(120, 20);
        while (!flight.Contacts.TryTakeBounce(out _)) flight.Sim.Step(1 / 60f, new(0, 0, 0, 1f), 0);
        flight.Sim.Seed(new(5000, 0, 0), Vector3.Zero, Orientation.Identity, new float[3]);
        Assert.Equal(Vector3.Zero, flight.Contacts.DrawnBehind(flight.Sim.Position, Orientation.Identity, Vector3.Zero, 1 / 60f));
    }
}

/// <summary>OS4 — drawing allocates nothing, gliding or not.</summary>
[Collection(AllocationMeasurementCollection.Name)]
[Trait("Requires", "Artwork")]
public sealed class OS4BounceGlideAllocationTests
{
    [SkippableFact]
    public void A_picture_allocates_nothing()
    {
        Require.Artwork();
        CvhFile Load(string m) => CvhReader.Parse(File.ReadAllText(Path.Combine(TestArtRoot.Value, m + ".cvh")));
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc")));
        var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name.Contains("Scout"));
        var contacts = new OwnShipContacts();
        contacts.SetShip(hull, Load(hull.ModelName));
        contacts.AddRock(new DataAsteroidIGC(0, [0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 1, 0, .1f], 0, 0, 0, 9, 100, 500, "bgrnd03", "", "", 1, "rock", 255), Load("bgrnd03"), 0);
        contacts.Commit(0);
        var sim = new OwnShipSimulator { Contacts = contacts };
        sim.SetHull(ShipDeadReckoner.HullStats.FromHull(hull, 1, 1, 1, 1), 0f);
        var way = new Vector3(-.8f, -.6f, 0);
        var facing = new Orientation(); facing.Set(way, new(0, 0, 1));
        var still = new float[3];
        int gliding = 0;
        void Fly()
        {
            for (int i = 0; i < 2000; i++)
            {
                if (i % 500 == 0) sim.Seed(way * -600, way * 60, facing, still);
                sim.Step(1 / 60f, new(0, 0, 0, 1f), 0);
                while (contacts.TryTakeBounce(out _)) { }
                if (contacts.DrawnBehind(sim.Position, facing, way * 14f, 1 / 60f) != Vector3.Zero) gliding++;
            }
        }
        for (int i = 0; i < 50; i++) Fly();                              // compiled for good
        gliding = 0;
        long bytes;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Fly();
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.True(gliding >= 10);
        Assert.Equal(0, bytes);
    }
}
