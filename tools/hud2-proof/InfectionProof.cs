using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// P1170 — the infection gauge (P1189: and the cure gauge) against every HUD scene, by pixels:
//
//   hud2-proof --infection <WxH> <Classic|Modern|Compact> [<Size>] [<png dir>]
//
//   1. it shows in every scene with flight instruments and in no other;
//   2. nothing else the HUD draws lies under it (loose radar contacts, which cross the whole view, left out);
//   3. two voice captions and the cockpit interior keep clear of it.
sealed partial class Proof
{
    internal CaptionRun? Infection { get; init; }

    private int RunInfection(CaptionRun run)
    {
        int errors = 0, shown = 0;
        void Fail(string scenario, string what) { errors++; Console.WriteLine($"INFECTION_FAIL {scenario} {run.Width}x{run.Height} {run.Style}: {what}"); }
        using var target = new RenderTarget2D(GraphicsDevice, run.Width, run.Height);
        var pixels = new Color[run.Width * run.Height];
        var native = new NativeFonts(Enum.GetValues<NativeFont>().ToDictionary(id => id, id =>
        {
            var spec = NativeFontCatalog.Spec(id);
            return (Content.Load<SpriteFont>(spec.Asset1x), Content.Load<SpriteFont>(spec.Asset2x));
        }));
        bool classic = run.Style == "Classic";
        var hud = classic
            ? new HudRenderer(_batch, _white, _small, _big, _gauges, statusTextures: _status, indicators: _indicators, nativeFonts: native)
            : new ModernHudRenderer(_batch, _white, _small, _big, new HudSettings { Style = HudStyle.Modern, Size = run.Size },
                _modernOutline, visuals: run.Style == "Compact" ? new VisualOptions() : null);
        var chat = new ChatRenderer(_batch, _white, _small, nativeFonts: native);
        float ring = RadarBracketLayout.RoundRadarRadius(run.Height, 10);
        var captions = new VoiceCaptions(new(new Dictionary<string, string>
        {
            ["vo_player_attackbase"] = "Our base in under attack.  Request assistance.",
            ["vo_ma_asseskicked"] = "Hey maybe you haven't been keeping up on current events: we just got our asses kicked pal!",
        })) { Enabled = true };
        captions.LineStarted(1, "vo_player_attackbase", "Commander Peregrine Longflight");
        captions.LineStarted(2, "vo_ma_asseskicked", "Pilot");
        captions.Update(0);
        foreach (string scenario in Scenarios)
        foreach (var infection in new HudInfection[] { new(20, 50, false), new(62, 50, true), new(88, 50, true), new(88, 50, true, Cure: true) })
        {
            var plain = Scenario(scenario, run.Width, run.Height);
            var model = HudModel.Create(plain.Telemetry is { } f ? f with { Infection = infection } : null, plain.Context);

            void Frame()
            {
                if (hud is ModernHudRenderer modern) ResetModernFrameState(modern);
                hud.SelectionBracket = scenario == "target-full";
                GraphicsDevice.SetRenderTarget(target);
                GraphicsDevice.Clear(Backdrops[0].Color);
                hud.Draw(model, GraphicsDevice.Viewport);
                if (classic)
                {
                    if (model.FlightVisible) new RadarBracketRenderer(_batch, _white).Draw(model, GraphicsDevice.Viewport);
                    if (model.Visible) chat.Draw(model, GraphicsDevice.Viewport);
                }
                hud.DrawCaptions(model, GraphicsDevice.Viewport);
                GraphicsDevice.SetRenderTarget(null);
            }

            hud.Captions = null;
            hud.InfectionPlaceOnly = true;      // its place taken, itself not drawn: what is left there is in its way
            Frame();
            target.GetData(pixels);
            var box = hud.InfectionBox;
            hud.InfectionPlaceOnly = false;
            hud.Captions = captions;
            Frame();
            Frame();
            if (run.Directory is { } directory)
            {
                Directory.CreateDirectory(directory);
                using var file = File.Create(Path.Combine(directory, $"{scenario}-{(infection.Cure ? "cure-" : "")}{infection.Percent}-{run.Width}x{run.Height}-{run.Style}.png"));
                target.SaveAsPng(file, run.Width, run.Height);
            }
            if (box.IsEmpty != !model.InstrumentsVisible || hud.InfectionBox != box)
                Fail(scenario, $"gauge at {box}, then {hud.InfectionBox}, with instruments {(model.InstrumentsVisible ? "on" : "off")}");
            if (box.IsEmpty) continue;
            shown++;
            Console.WriteLine($"INFECTION {scenario} {(infection.Cure ? "cure " : "")}{infection.Percent} [{box.X},{box.Y} {box.Width}x{box.Height}]");
            if (!new Rectangle(0, 0, run.Width, run.Height).Contains(box)) { Fail(scenario, $"{box} leaves the window"); continue; }
            foreach (var caption in hud.CaptionBoxes)
                if (caption.Intersects(box)) Fail(scenario, $"the caption {caption} covers {box}");
            if (!hud.Layout.ClaimedZones.Contains(box)) Fail(scenario, "the cockpit interior does not know it");
            var empty = pixels.GroupBy(c => c.PackedValue).MaxBy(g => g.Count())!.Key;
            int under = 0; Point first = default;
            for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
            {
                if (pixels[y * run.Width + x].PackedValue == empty) continue;
                if (model.Context.Contacts.Any(c => MathF.Abs(c.Position.X - x) < 40 && MathF.Abs(c.Position.Y - y) < 40)) continue;
                if (model.Context.RoundRadar && MathF.Abs(Vector2.Distance(new(x, y), new(run.Width / 2f, run.Height / 2f)) - ring) < 3) continue;
                if (under++ == 0) first = new(x, y);
            }
            if (under > 0) Fail(scenario, $"{box} covers {under} HUD pixels, first at {first.X},{first.Y}");
        }
        Console.WriteLine($"INFECTION_DONE {run.Width}x{run.Height} {run.Style} size={run.Size} shown={shown} errors={errors}");
        return errors;
    }
}
