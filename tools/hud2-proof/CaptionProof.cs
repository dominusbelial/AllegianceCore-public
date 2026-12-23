using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// MA-016 — voice captions against every HUD scene, by pixels:
//
//   hud2-proof --voice-captions <WxH> <Classic|Modern> [<Size>] [<png dir>]
//
//   1. captions on but silent draw exactly the frame captions off draw;
//   2. two long captions, one urgent, cover no pixel the HUD drew that frame
//      (loose radar contacts and the radar circle, which lie across the whole view,
//      are left out);
//   3. they are at most two, inside the window, apart from each other.
sealed partial class Proof
{
    internal readonly record struct CaptionRun(int Width, int Height, string Style, float Size, string? Directory);
    internal CaptionRun? Captions { get; init; }

    private int RunCaptions(CaptionRun run)
    {
        int errors = 0, drawn = 0, wanted = 0;
        void Fail(string scenario, string what) { errors++; Console.WriteLine($"CAPTION_FAIL {scenario} {run.Width}x{run.Height} {run.Style}: {what}"); }
        var backdrop = Backdrops[0].Color;
        using var target = new RenderTarget2D(GraphicsDevice, run.Width, run.Height);
        Color[] off = new Color[run.Width * run.Height], on = new Color[off.Length];
        // The shipped native font bakes, as the client draws Classic.
        var native = new NativeFonts(Enum.GetValues<NativeFont>().ToDictionary(id => id, id =>
        {
            var spec = NativeFontCatalog.Spec(id);
            return (Content.Load<SpriteFont>(spec.Asset1x), Content.Load<SpriteFont>(spec.Asset2x));
        }));
        bool classic = run.Style == "Classic";
        var hud = classic
            ? new HudRenderer(_batch, _white, _small, _big, _gauges, statusTextures: _status, indicators: _indicators, nativeFonts: native)
            : Modern(run.Style, run.Size);
        var chat = new ChatRenderer(_batch, _white, _small, nativeFonts: native);
        float ring = RadarBracketLayout.RoundRadarRadius(run.Height, 10);
        foreach (string scenario in Scenarios)
        {
            var model = Scenario(scenario, run.Width, run.Height);
            var captions = new VoiceCaptions(new(new Dictionary<string, string>
            {
                ["vo_player_attackbase"] = "Our base in under attack.  Request assistance.",
                ["vo_ma_asseskicked"] = "Hey maybe you haven't been keeping up on current events: we just got our asses kicked pal!",
            }));

            void Frame(bool draw)
            {
                if (hud is ModernHudRenderer modern) ResetModernFrameState(modern);
                hud.SelectionBracket = scenario == "target-full";
                GraphicsDevice.SetRenderTarget(target);
                GraphicsDevice.Clear(backdrop);
                Adapter(hud).Draw(model, new(GraphicsDevice.Viewport, null, scenario == "target-full"));
                if (classic)
                {
                    if (model.FlightVisible) new RadarBracketRenderer(_batch, _white).Draw(model, GraphicsDevice.Viewport);
                    if (model.Visible) chat.Draw(model, GraphicsDevice.Viewport);
                }
                if (draw) hud.DrawCaptions(model, GraphicsDevice.Viewport);
                GraphicsDevice.SetRenderTarget(null);
            }

            hud.Captions = null;
            Frame(draw: true);
            target.GetData(off);
            hud.Captions = captions;
            captions.Enabled = true;
            captions.Update(0);
            Frame(draw: true);
            target.GetData(on);
            // The "!" badges pulse with the wall clock.
            var pulse = AnimationMask(model, hud, new Combo(scenario, run.Width, run.Height, run.Size, "dark", run.Style));
            for (int i = 0; i < off.Length; i++)
                if (off[i] != on[i] && !InMask(pulse, i % run.Width, i / run.Width)) { Fail(scenario, $"a silent caption changed pixel {i % run.Width},{i / run.Width}"); break; }

            captions.LineStarted(1, "vo_player_attackbase", "Commander Peregrine Longflight");
            captions.LineStarted(2, "vo_ma_asseskicked", "Pilot");
            captions.Update(0);
            Frame(draw: true);      // finds the places
            Frame(draw: false);     // the same frame, labels now going around them
            target.GetData(on);
            Frame(draw: true);
            var boxes = hud.CaptionBoxes.ToArray();
            if (run.Directory is { } directory)
            {
                Directory.CreateDirectory(directory);
                using var file = File.Create(Path.Combine(directory, $"{scenario}-{run.Width}x{run.Height}-{run.Style}.png"));
                target.SaveAsPng(file, run.Width, run.Height);
            }
            if (!model.Visible)
            {
                if (boxes.Length > 0) Fail(scenario, "a hidden HUD shows captions");
                continue;
            }
            wanted += 2;
            drawn += boxes.Length;
            Console.WriteLine($"CAPTION {scenario} {string.Join(" ", boxes.Select(b => $"[{b.X},{b.Y} {b.Width}x{b.Height}]"))}");
            if (boxes.Length > 2) Fail(scenario, "more than two captions");
            if (boxes.Length < 2 && run.Width >= 1280) Fail(scenario, $"only {boxes.Length} found room");
            if (boxes is [var a, var b2] && a.Intersects(b2)) Fail(scenario, "captions overlap");
            // MA027: no cabin behind a caption, and none kept away without one.
            var cabin = new CockpitFootprints();
            cabin.Begin(run.Width, run.Height, Matrix.Identity,
                Matrix.CreatePerspectiveFieldOfView(0.9f, (float)run.Width / run.Height, 1f, 10000f));
            hud.ProtectCaptions(cabin);
            if (!cabin.Valid || cabin.Count != boxes.Length) Fail(scenario, $"{cabin.Count} cabin holes for {boxes.Length} captions");
            foreach (var box in boxes)
                for (int y = box.Top; y <= box.Bottom; y += 4)
                for (int x = box.Left; x <= box.Right; x += 4)
                    if (cabin.CoverageAt(x, y) < 1f) { Fail(scenario, $"the cabin shows behind the caption at {x},{y}"); y = box.Bottom; break; }
            // The empty view is the commonest colour (a damage wash tints all of it).
            var empty = on.GroupBy(c => c.PackedValue).MaxBy(g => g.Count())!.Key;
            foreach (var box in boxes)
            {
                if (!new Rectangle(0, 0, run.Width, run.Height).Contains(box)) { Fail(scenario, $"{box} leaves the window"); continue; }
                int covered = 0; Point first = default;
                for (int y = box.Top; y < box.Bottom; y++)
                for (int x = box.Left; x < box.Right; x++)
                {
                    if (on[y * run.Width + x].PackedValue == empty) continue;
                    if (model.Context.Contacts.Any(c => !c.Selected && MathF.Abs(c.Position.X - x) < 40 && MathF.Abs(c.Position.Y - y) < 40)) continue;
                    // Nor is the thin circle of the round radar.
                    if (model.Context.RoundRadar && MathF.Abs(Vector2.Distance(new(x, y), new(run.Width / 2f, run.Height / 2f)) - ring) < 3) continue;
                    if (covered++ == 0) first = new(x, y);
                }
                if (covered > 0) Fail(scenario, $"{box} covers {covered} HUD pixels, first at {first.X},{first.Y}");
            }
        }
        hud.Captions = null;
        Console.WriteLine($"CAPTION_DONE {run.Width}x{run.Height} {run.Style} size={run.Size} placed={drawn}/{wanted} errors={errors}");
        return errors;
    }
}
