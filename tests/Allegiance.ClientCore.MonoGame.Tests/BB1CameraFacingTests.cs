using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BB1 — whatever reads the camera's axes from a view matrix gets the camera's own, at every heading, pitch and
/// roll: the sound listener, camera-facing quads, native dust, the chase-view smoke fade and the view-cut check.</summary>
public sealed class BB1CameraFacingTests
{
    private static readonly Matrix Projection =
        Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 0.1f, 10000f);

    /// <summary>The camera's true axes, turned with it, and the view the client would build from them.</summary>
    private static (Vector3 Right, Vector3 Up, Vector3 Forward, Matrix View) Camera(float yaw, float pitch = 0, float roll = 0)
    {
        var turn = Matrix.CreateFromYawPitchRoll(MathHelper.ToRadians(yaw), MathHelper.ToRadians(pitch), MathHelper.ToRadians(roll));
        Vector3 forward = Vector3.TransformNormal(Vector3.Forward, turn), up = Vector3.TransformNormal(Vector3.Up, turn);
        return (Vector3.TransformNormal(Vector3.Right, turn), up, forward, Matrix.CreateLookAt(Vector3.Zero, forward, up));
    }

    public static TheoryData<float, float, float> Poses()
    {
        var poses = new TheoryData<float, float, float>();
        for (int yaw = 0; yaw <= 360; yaw += 15) poses.Add(yaw, 0, 0);
        poses.Add(45, 30, 0); poses.Add(45, 0, 40); poses.Add(135, -50, 25); poses.Add(225, 70, -60); poses.Add(300, -20, 110);
        return poses;
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");

    [Theory]
    [MemberData(nameof(Poses))]
    public void Axes_are_the_cameras_own(float yaw, float pitch, float roll)
    {
        var (right, up, forward, view) = Camera(yaw, pitch, roll);
        var axes = CameraAxes.From(view);
        Near(right, axes.Right); Near(up, axes.Up); Near(forward, axes.Forward); Near(-forward, axes.Backward);
    }

    // Native gives DirectSound the camera's forward and up (WinTrek.cpp:665-697, ds3dengine.cpp:190-200).
    [Theory]
    [MemberData(nameof(Poses))]
    public void A_sound_on_the_cameras_right_plays_in_the_right_ear(float yaw, float pitch, float roll)
    {
        var (right, up, forward, view) = Camera(yaw, pitch, roll);
        using var content = new ContentManager(new GameServiceContainer(), "missing-audio-content");
        using var sound = new SoundManager(content, new AudioDevice(() => throw new NoAudioHardwareException("none"), _ => { }));
        var eye = new Vector3(500, -200, 900);
        sound.SetListenerCamera(eye, view);
        float Pan(Vector3 towards) => Sound3DMix.Solve(
            new Voice3DState(1f, 0f, new World3DEmitter(eye + towards * 300f, Vector3.Zero), Native3DRole.ShipHit), sound.Listener, true).Pan;
        Assert.Equal(1f, Pan(right), 3);
        Assert.Equal(-1f, Pan(-right), 3);
        Assert.Equal(0f, Pan(forward), 3);
        Assert.Equal(0f, Pan(-forward), 3);
        Assert.Equal(0f, Pan(up), 3);
        Assert.Equal(0.7071f, Pan(Vector3.Normalize(right + forward)), 3);
    }

    [Theory]
    [MemberData(nameof(Poses))]
    public void Billboards_keep_their_size_on_screen(float yaw, float pitch, float roll)
    {
        static (float Width, float Height) Size(float yaw, float pitch, float roll)
        {
            var (_, _, forward, view) = Camera(yaw, pitch, roll);
            ParticleBillboardBatcher.BuildBillboardArrays([new ParticleBillboard(forward * 40f, 3f, Color.White, 0f)], view, out var quad, out _);
            var ndc = quad.Select(v => { var c = Vector4.Transform(new Vector4(v.Position, 1), view * Projection); return new Vector2(c.X, c.Y) / c.W; }).ToArray();
            return (ndc.Max(p => p.X) - ndc.Min(p => p.X), ndc.Max(p => p.Y) - ndc.Min(p => p.Y));
        }
        var (width, height) = Size(0, 0, 0);
        var turned = Size(yaw, pitch, roll);
        Assert.InRange(turned.Width / width, .99f, 1.01f);
        Assert.InRange(turned.Height / height, .99f, 1.01f);
    }

    // debrisgeo.cpp:137-147 — a grain appears ahead of the camera, within its field of view, wherever it faces.
    [Theory]
    [MemberData(nameof(Poses))]
    public void Native_dust_appears_ahead_of_the_camera(float yaw, float pitch, float roll)
    {
        var (_, _, forward, view) = Camera(yaw, pitch, roll);
        var options = new VisualOptions();
        options.SetToggle(VisualFlags.SubtleDustKey, false);
        var debris = new DebrisGeo(1, new RandomTrailSource(1));
        var output = new List<AmbientDustView>();
        NativeScene.GatherDust(options, new SubtleDust(), debris, default, Vector3.Zero, view, Projection, 0, output);
        var eye = forward * 50f;
        NativeScene.GatherDust(options, new SubtleDust(), debris, default, eye, view, Projection, 1, output);
        Assert.True(debris.Points.Count > 20);
        foreach (var grain in debris.Points)
        {
            var seen = Vector3.TransformNormal(new Vector3(grain.Position.X, grain.Position.Y, grain.Position.Z) - eye, view);
            Assert.True(seen.Z <= 0, $"grain behind the camera at {seen}");
            Assert.True(new Vector2(seen.X, seen.Y).Length() <= -seen.Z / Projection.M22 * 1.001f + .01f, $"grain out of view at {seen}");
        }
    }

    [Theory]
    [MemberData(nameof(Poses))]
    public void Smoke_in_front_of_the_own_ship_fades_at_every_heading(float yaw, float pitch, float roll)
    {
        var (right, _, forward, view) = Camera(yaw, pitch, roll);
        var eye = new Vector3(100, 200, 300);
        var level = ChaseOccluder.Create(eye + Camera(0).Forward * 40f, 5f, eye, Camera(0).View, Projection);
        var occluder = ChaseOccluder.Create(eye + forward * 40f, 5f, eye, view, Projection);
        Assert.True(occluder.Active);
        Assert.Equal(level.ShipHalfWNdc, occluder.ShipHalfWNdc, 3);
        Assert.Equal(level.ShipHalfHNdc, occluder.ShipHalfHNdc, 3);
        Assert.Equal(0f, ChaseOccluder.AlphaFactor(occluder, forward * 20f, Projection), 3);
        Assert.Equal(1f, ChaseOccluder.AlphaFactor(occluder, forward * 60f, Projection), 3);
        Assert.Equal(1f, ChaseOccluder.AlphaFactor(occluder, forward * 20f + right * 15f, Projection), 3);
    }

    [Fact]
    public void A_sudden_roll_cuts_the_view_history_when_the_camera_is_pitched_too()
    {
        var motion = new SpaceVisualMotion();
        motion.Step(new VisualOptions(), Camera(0, 45, 0).View, Vector3.Zero, 0, 1);
        Assert.False(motion.Step(new VisualOptions(), Camera(0, 45, 40).View, Vector3.Zero, .02, 1).Cut);
        Assert.True(motion.Step(new VisualOptions(), Camera(0, 45, 90).View, Vector3.Zero, .04, 1).Cut);
    }

    // new Vector3(view.M11, view.M12, view.M13), any row, sign, line breaks or vector type; or view.Right and friends.
    private static readonly Regex RowRead = new(
        @"\(\s*-?\s*[\w.]*[vV]iew\w*\.M(?<row>[123])1\s*,\s*-?\s*[\w.]*[vV]iew\w*\.M\k<row>2\s*,\s*-?\s*[\w.]*[vV]iew\w*\.M\k<row>3\s*\)" +
        @"|\b(?:\w*V|_?v)iew\.(?:Right|Left|Up|Down|Forward|Backward)\b", RegexOptions.CultureInvariant);

    [Theory]
    [InlineData("new Vector3(view.M11, view.M12, view.M13)", true)]
    [InlineData("new SimVec(-view.M31,\n    -view.M32, -view.M33)", true)]
    [InlineData("new(camera.View.M21, camera.View.M22, camera.View.M23)", true)]
    [InlineData("Vector3.Dot(view.Forward, _view.Forward)", true)]
    [InlineData("new Vector3(view.M11, view.M21, view.M31)", false)]
    [InlineData("Matrix.Invert(view).Forward", false)]
    public void The_guard_tells_rows_from_columns(string code, bool row) => Assert.Equal(row, RowRead.IsMatch(code));

    [Fact]
    public void No_source_reads_camera_axes_from_view_rows()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AllegianceCore.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        char sep = Path.DirectorySeparatorChar;
        var files = new[] { "src", "tools" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root.FullName, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}")).ToArray();
        Assert.True(files.Length > 500);
        // Every match holds "iew" and one of these; only the files that do go through the slow expression.
        string[] parts = [".M", "iew.Right", "iew.Left", "iew.Up", "iew.Down", "iew.Forward", "iew.Backward"];
        var hits = files.AsParallel().AsOrdered().SelectMany(f => { var text = File.ReadAllText(f);
            return (text.Contains("iew", StringComparison.Ordinal) && parts.Any(p => text.Contains(p, StringComparison.Ordinal)) ? RowRead.Matches(text) : Enumerable.Empty<Match>())
            .Select(m => $"{Path.GetRelativePath(root.FullName, f)}:{text.AsSpan(0, m.Index).Count('\n') + 1}: {m.Value}"); }).ToArray();
        Assert.True(hits.Length == 0, "Use CameraAxes.From(view); the rows are not the camera's axes:\n" + string.Join('\n', hits));
    }
}
