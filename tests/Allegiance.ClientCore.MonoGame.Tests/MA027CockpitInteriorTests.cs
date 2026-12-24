using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA027 — the cockpit interior gives way to everything the player must see, and is only there in the
/// pilot's own cockpit view. The last test compares pixels in the real game.</summary>
[Collection(AllocationMeasurementCollection.Name)]
public sealed class MA027CockpitInteriorTests
{
    private static readonly Matrix Wide = Matrix.CreatePerspectiveFieldOfView(0.9f, 1920f / 1080f, 1f, 10000f);

    private static CockpitFootprints Frame(int width = 1920, int height = 1080, Matrix? view = null, float fov = 0.9f)
    {
        var footprints = new CockpitFootprints();
        footprints.Begin(width, height, view ?? Matrix.Identity,
            Matrix.CreatePerspectiveFieldOfView(fov, (float)width / height, 1f, 10000f));
        return footprints;
    }

    private static Vector2 Pixel(Vector3 at, Matrix view, float fov, int width, int height)
    {
        var clip = Vector4.Transform(new Vector4(at, 1f), view * Matrix.CreatePerspectiveFieldOfView(fov, (float)width / height, 1f, 10000f));
        return clip.W <= 0f ? new Vector2(float.NaN) : new((clip.X / clip.W + 1f) * width / 2f, (1f - clip.Y / clip.W) * height / 2f);
    }

    private static CockpitInteriorInputs Flight => new(FlagOn: true, Camera: CameraMode.Cockpit, Flying: true, Turret: false,
        Observer: false, Vr: false, Training: false, Modal: false, HudVisible: true, KnownSkin: true, CameraMoving: false,
        SameScene: true, Touch: false, TargetKept: true, HudLayoutKnown: true);

    [Fact]
    public void The_flag_is_a_toggle_that_starts_off()
    {
        var row = Assert.Single(VisualFlags.Definitions, d => d.Key == VisualFlags.CockpitInteriorKey);
        Assert.Equal("cockpit-interior", row.Key);
        Assert.Equal(VisualFlagKind.Toggle, row.Kind);
        Assert.False(row.DefaultOn);
        Assert.True(VisualOptions.Parse("cockpit-interior=on", out var warnings).IsOn(VisualFlags.CockpitInteriorKey));
        Assert.Empty(warnings);
    }

    [Fact]
    public void Only_the_pilots_own_cockpit_view_has_an_interior()
    {
        Assert.Equal(CockpitInteriorState.Drawn, CockpitInteriorGate.Evaluate(Flight));
        foreach (var camera in Enum.GetValues<CameraMode>())
            Assert.Equal(camera == CameraMode.Cockpit ? CockpitInteriorState.Drawn : CockpitInteriorState.OtherCamera,
                CockpitInteriorGate.Evaluate(Flight with { Camera = camera }));
        foreach (var (inputs, state) in new[]
        {
            (Flight with { FlagOn = false }, CockpitInteriorState.FlagOff),
            (Flight with { Flying = false }, CockpitInteriorState.NoFlight),
            (Flight with { Turret = true }, CockpitInteriorState.Turret),
            (Flight with { Observer = true }, CockpitInteriorState.Observer),
            (Flight with { Vr = true }, CockpitInteriorState.Vr),
            (Flight with { Training = true }, CockpitInteriorState.Training),
            (Flight with { Modal = true }, CockpitInteriorState.ModalScreen),
            (Flight with { HudVisible = false }, CockpitInteriorState.HudHidden),
            (Flight with { KnownSkin = false }, CockpitInteriorState.OtherSkin),
            (Flight with { CameraMoving = true }, CockpitInteriorState.CameraMoving),
            (Flight with { SameScene = false }, CockpitInteriorState.SceneChanged),
            (Flight with { Touch = true }, CockpitInteriorState.TouchControls),
            (Flight with { TargetKept = false }, CockpitInteriorState.TargetNotKept),
            (Flight with { HudLayoutKnown = false }, CockpitInteriorState.NoHudLayout),
        })
            Assert.Equal(state, CockpitInteriorGate.Evaluate(inputs));
        Assert.Equal(CockpitInteriorState.FlagOff, CockpitInteriorGate.Evaluate(default));
    }

    /// <summary>Points all over a sphere's surface, near and far, in every direction, at both window sizes, zoomed
    /// and not: each one that reaches the view is in a core.</summary>
    [Theory]
    [InlineData(1920, 1080, 0.9f)]
    [InlineData(800, 480, 0.9f)]
    [InlineData(800, 480, 0.2f)]
    [InlineData(1920, 1080, 1.6f)]
    public void Every_visible_point_of_an_object_is_fully_protected(int width, int height, float fov)
    {
        var random = new Random(27);
        float Any(float from, float to) => from + random.NextSingle() * (to - from);
        Vector3 Direction()
        {
            Vector3 v;
            do v = new Vector3(Any(-1, 1), Any(-1, 1), Any(-1, 1)); while (v.LengthSquared() is > 1f or < 0.01f);
            return Vector3.Normalize(v);
        }
        int seen = 0;
        for (int i = 0; i < 4000; i++)
        {
            // Head-look and roll: any rotation.
            var view = Matrix.CreateFromAxisAngle(Direction(), Any(0, MathF.PI));
            float radius = MathF.Pow(10f, Any(0f, 2.5f));
            var centre = Direction() * (radius * Any(1.05f, 40f) + 1f);
            var footprints = Frame(width, height, view, fov);
            footprints.AddSphere(centre, radius);
            Assert.True(footprints.Valid);
            for (int k = 0; k < 12; k++)
            {
                var point = centre + Direction() * radius;
                if (-Vector3.Transform(point, view).Z is < 1f or > 10000f) continue;   // clipped: not drawn
                var pixel = Pixel(point, view, fov, width, height);
                if (!(pixel.X >= 0f && pixel.Y >= 0f && pixel.X < width && pixel.Y < height)) continue;
                seen++;
                Assert.True(footprints.CoverageAt(pixel.X, pixel.Y) >= 1f,
                    $"case {i}: {centre} r {radius} at {pixel}: {footprints.CoverageAt(pixel.X, pixel.Y)}");
            }
        }
        Assert.True(seen > 100, $"{seen} points in view");
    }

    [Fact]
    public void Sprites_and_beams_are_fully_protected_and_small_far_things_get_a_soft_hole()
    {
        var footprints = Frame();
        var at = new Vector3(120f, -60f, -900f);
        footprints.AddSprite(at, 20f);
        foreach (var corner in new[] { new Vector3(-20, -20, 0), new Vector3(20, -20, 0), new Vector3(20, 20, 0), new Vector3(-28.28f, 0, 0) })
        {
            var p = Pixel(at + corner, Matrix.Identity, 0.9f, 1920, 1080);
            Assert.Equal(1f, footprints.CoverageAt(p.X, p.Y));
        }

        footprints = Frame();
        Vector3 from = new(-300f, 40f, -800f), to = new(200f, 90f, 50f);   // passes the eye
        footprints.AddBeam(from, to, 0.5f);
        for (float t = 0f; t < 0.93f; t += 0.01f)
        {
            var p = Pixel(Vector3.Lerp(from, to, t), Matrix.Identity, 0.9f, 1920, 1080);
            if (p.X >= 0f && p.X < 1920f && p.Y >= 0f && p.Y < 1080f) Assert.Equal(1f, footprints.CoverageAt(p.X, p.Y));
        }

        // A ship of a pixel, nine kilometres away.
        footprints = Frame();
        footprints.AddSphere(new Vector3(0f, 0f, -9000f), 4f);
        Assert.Equal(1f, footprints.CoverageAt(960f + 10f, 540f));
        Assert.InRange(footprints.CoverageAt(960f + 16.5f, 540f), 0.2f, 0.8f);
        Assert.Equal(0f, footprints.CoverageAt(960f + 24f, 540f));
    }

    /// <summary>A hole may not tell the player about something the scene does not show.</summary>
    [Fact]
    public void Nothing_unseen_makes_a_hole()
    {
        var footprints = Frame();
        footprints.AddSphere(new Vector3(0f, 0f, 500f), 20f);          // behind the eye
        footprints.AddSphere(new Vector3(0f, 0f, -10500f), 20f);       // past the far plane
        footprints.AddSphere(new Vector3(0f, 0f, -9000f), 0.0001f);    // smaller than anything drawn
        footprints.AddSphere(new Vector3(9000f, 0f, -900f), 20f);      // outside the view
        footprints.AddSprite(new Vector3(0f, 0f, 30f), 5f);
        Assert.Equal(0, footprints.Count);

        footprints.AddSphere(new Vector3(0f, 0f, -1000f), 200f, solid: true);
        footprints.AddSphere(new Vector3(20f, 10f, -3000f), 20f);      // wholly behind the rock
        Assert.Equal(1, footprints.Count);
        footprints.AddSphere(new Vector3(20f, 10f, -700f), 20f);       // before it
        footprints.AddSphere(new Vector3(650f, 0f, -3000f), 60f);      // half out from behind it
        Assert.Equal(3, footprints.Count);
        Assert.True(footprints.Valid);
    }

    [Fact]
    public void A_frame_that_cannot_be_protected_says_so()
    {
        void Fails(Action<CockpitFootprints> add)
        {
            var footprints = Frame();
            add(footprints);
            Assert.False(footprints.Valid);
        }
        var nan = new Vector3(float.NaN, 0f, -10f);
        Fails(f => f.AddSphere(nan, 1f));
        Fails(f => f.AddSphere(new Vector3(0f, 0f, -10f), float.PositiveInfinity));
        Fails(f => f.AddSprite(nan, 1f));
        Fails(f => f.AddBeam(nan, Vector3.Forward, 1f));
        Fails(f => f.AddCircle(new Vector2(float.NaN, 0f), 5f));
        Fails(f => f.AddBox(new Vector2(0f, float.NaN), Vector2.One));
        Fails(f => { for (int i = 0; i <= CockpitFootprints.Capacity; i++) f.AddCircle(new Vector2(i % 1900, i % 1000), 3f); });
        Fails(f => f.Invalidate());

        var bad = new CockpitFootprints();
        bad.Begin(0, 0, Matrix.Identity, Wide);
        Assert.False(bad.Valid);
        bad.Begin(1920, 1080, Matrix.Identity, Matrix.CreateOrthographic(100f, 100f, 1f, 100f));
        Assert.False(bad.Valid);
        // The next good frame is good again.
        bad.Begin(1920, 1080, Matrix.Identity, Wide);
        Assert.True(bad.Valid);

        var inside = Frame();
        inside.AddSphere(new Vector3(0f, 5f, -10f), 40f);
        Assert.True(inside.Valid && inside.CoversAll);
        Assert.Equal(1f, inside.CoverageAt(3f, 3f));
    }

    /// <summary>What both skins always have on the glass is protected with nothing drawn there yet.</summary>
    [Theory]
    [InlineData(800, 480)]
    [InlineData(1920, 1080)]
    [InlineData(3440, 1440)]
    public void The_huds_fixed_places_are_always_free(int width, int height)
    {
        var footprints = Frame(width, height);
        CockpitHudZones.Protect(footprints, width, height);
        Assert.True(footprints.Valid);
        void Free(float x, float y) => Assert.True(footprints.CoverageAt(x, y) >= 1f, $"{x},{y}");
        Free(width / 2f, height / 2f);
        Free(ChatPaneLayout.Left(width), 5f);
        Free(ChatPaneLayout.Left(width) + ChatPaneLayout.Width, ChatPaneLayout.BottomFromTop);
        Free(1f, height - 2f);
        Free(width - 2f, 60f);
        var target = TargetPaneLayout.ReserveRect(width, height, null);
        Free(target.X, target.Y);
        Free(target.Right, target.Bottom);
        var (x, y, w, h) = MinimapGeometry.CornerPanel(width, height);
        Free(x, y);
        Free(x + w, y + h);
    }

    [Fact]
    public void Filling_a_frame_makes_no_garbage()
    {
        var footprints = new CockpitFootprints();
        void Fill()
        {
            footprints.Begin(1920, 1080, Matrix.Identity, Wide);
            for (int i = 0; i < 100; i++)
            {
                footprints.AddSphere(new Vector3(i * 9f - 450f, i % 7 * 20f, -900f), 12f, solid: i % 9 == 0);
                footprints.AddSprite(new Vector3(i * 9f - 450f, -50f, -900f), 3f);
                footprints.AddBeam(new Vector3(i, 0f, -900f), new Vector3(i, 40f, -100f), 1f);
                footprints.AddBox(new Rectangle(i, i, 50, 12));
            }
            CockpitHudZones.Protect(footprints, 1920, 1080);
        }
        for (int i = 0; i < 50; i++) Fill();
        // One warmed pass, measured without a collection: another thread's
        // collection can charge this one with the rest of its allocation block
        // (P1060). The guard reserves the space instead of retrying.
        long least;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Fill();
            least = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, least);
        Assert.True(footprints.Valid && footprints.Count > 200);
    }

    /// <summary>The texture the renderer draws holes with is full wherever the footprint promises a core.</summary>
    [Fact]
    public void The_drawn_hole_is_full_over_its_whole_core()
    {
        var pixels = CockpitInteriorRenderer.ProfilePixels();
        int cell = pixels.Length / 2;
        cell = (int)MathF.Sqrt(cell);
        for (int k = 0; k < 2; k++)
        {
            float core = (k == 0 ? CockpitFootprints.SmallCore : CockpitFootprints.WideCore) * cell / 2f;
            for (int y = 0; y < cell; y++)
                for (int x = 0; x < cell; x++)
                {
                    float r = new Vector2(x + 0.5f - cell / 2f, y + 0.5f - cell / 2f).Length();
                    var pixel = pixels[y * 2 * cell + k * cell + x];
                    if (r <= core + 1f) Assert.Equal(255, pixel.A);
                    if (r >= cell / 2f) Assert.Equal(0, pixel.A);
                }
        }
    }

    [Fact]
    public void The_cabin_is_small_closed_to_bad_numbers_and_inside_its_own_clip_planes()
    {
        var mesh = CockpitInteriorMesh.Build();
        Assert.Equal(0, mesh.Length % 3);
        Assert.InRange(mesh.Length / 3, 100, CockpitInteriorMesh.MaxTriangles);
        foreach (var vertex in mesh)
        {
            Assert.InRange(vertex.Normal.Length(), 0.999f, 1.001f);
            Assert.InRange(vertex.Position.Length(), 0.2f, CockpitInteriorMesh.Far);
        }
    }

    /// <summary>The cabin has its own near and far plane and nothing else of its own: same eye, field and zoom.</summary>
    [Fact]
    public void The_cabins_projection_puts_a_point_on_the_scenes_pixel()
    {
        var own = CockpitInteriorRenderer.WithRange(Wide, CockpitInteriorMesh.Near, CockpitInteriorMesh.Far);
        foreach (var point in new[] { new Vector3(0.4f, -0.3f, -1.2f), new Vector3(-2f, 1f, -3f) })
        {
            var a = Vector4.Transform(new Vector4(point, 1f), Wide);
            var b = Vector4.Transform(new Vector4(point, 1f), own);
            Assert.Equal(a.X / a.W, b.X / b.W, 5);
            Assert.Equal(a.Y / a.W, b.Y / b.W, 5);
            Assert.InRange(b.Z / b.W, 0f, 1f);
        }
    }

    [Fact]
    public void The_text_layout_remembers_what_was_claimed_until_the_next_frame()
    {
        var layout = new HudTextLayout();
        layout.Reset(800, 480);
        layout.Reserve(new Rectangle(10, 10, 50, 20));
        layout.ReserveInstrument(new Rectangle(300, 200, 100, 60));
        var panel = layout.PlacePanel(new Rectangle(300, 200, 120, 40), []);
        var text = layout.Place("label", new Vector2(40, 12), new Vector2(12, 12));
        Assert.Equal((800, 480), layout.Size);
        Assert.Equal([new Rectangle(10, 10, 50, 20), new Rectangle(300, 200, 100, 60), panel], layout.ClaimedZones);
        Assert.Equal(text, Assert.Single(layout.PlacedText).Bounds);
        layout.Reset(1920, 1080);
        Assert.Empty(layout.ClaimedZones);
        Assert.Empty(layout.PlacedText);
    }

    /// <summary>The real game against a loopback server. With the world stopped, one frame is drawn with and
    /// without the interior: every pixel of a contact and of the HUD must be the same. Contacts behind every
    /// part of the cabin and in the corners, near, far and moving, four head directions, projectiles, mines and
    /// probes, a busy HUD, panes sliding; then every state that has no interior.</summary>
    [SkippableTheory, Trait("Requires", "Gpu"), Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    [InlineData("800x480", "classic")]
    [InlineData("800x480", "modern")]
    [InlineData("1920x1080", "classic")]
    [InlineData("1920x1080", "modern")]
    public Task No_pixel_of_a_contact_or_the_hud_changes(string size, string skin) => RunProof(size, skin);

    internal static async Task RunProof(string size, string skin, params string[] more)
    {
        Require.Artwork();
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo != null && !File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx"))) repo = repo.Parent;
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var output = Directory.CreateTempSubdirectory("ma027-");
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                WorkingDirectory = repo!.FullName, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { Path.Combine(repo.FullName, "tools", "ma027-cockpit-proof", "bin", configuration, "net10.0",
                    "ma027-cockpit-proof.dll"), output.FullName, "--sizes", size, "--skin", skin }
            };
            foreach (string option in more) start.ArgumentList.Add(option);
            start.Environment["SDL_VIDEODRIVER"] = "offscreen";
            start.Environment["ALSOFT_DRIVERS"] = "null";
            start.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
            using var child = Process.Start(start)!;
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { child.Kill(true); Assert.Fail("cockpit proof timed out"); }
            string log = await stdout + await stderr;
            Require.GraphicsDevice(log);
            Assert.True(child.ExitCode == 0, log);
            Assert.Contains("MA027_PASS", log);
        }
        finally { output.Delete(true); }
    }
}
