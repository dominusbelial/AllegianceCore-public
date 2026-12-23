using System.Collections;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Microsoft.Xna.Framework;

/// <summary>One still frame per size and skin, with contacts and the game's own settings. This file, Harness.cs
/// and Program.cs use nothing that MA028 added, so with the Checks.cs of the commit before it they also build there; the raw
/// pixels of the two are then compared.</summary>
sealed partial class CockpitProof
{
    private IEnumerator Stills()
    {
        // Off as shipped, unless asked; a flag the older commit does not know is no error there.
        int flags = Array.IndexOf(args, "--flags");
        var asked = VisualOptions.Parse(flags >= 0 ? args[flags + 1] : "", out _);
        Set("_instantCameraTransitions", true);
        Set("_cameraMode", CameraMode.Cockpit);
        yield return 40;
        WorldStopped = true;
        // The server scatters the rocks anew each time; without them the scene is the same in every run.
        lock (Session.Gate) ((System.Collections.IDictionary)Session.World.Asteroids).Clear();
        _berth = new Allegiance.Core.Collision.Vector3(900, 900, 500);
        foreach (var size in sizes)
        {
            Resize(size);
            yield return 6;
            foreach (string skin in new[] { HudSkinIds.Classic, HudSkinIds.Modern })
            {
                Skin(skin);
                AddShips(6);
                yield return 6;
                Set("_headLookYaw", 0f);
                Capture();
                var places = new Vector3[6];
                for (int i = 0; i < places.Length; i++)
                    places[i] = new Vector3((i - 2.5f) * 60f, (i % 3 - 1) * 60f, 300f);
                Place(places);
                Capture();
                // Smoke and trails are random and began at the random launch spot.
                var effects = Get<FlightEffectPools>("_flightEffects");
                effects.BeginView(effects.Generation, effects.SectorId, reset: true);
                // So are the dust's place in its own sequence and the ship's speed.
                Set("_subtleDust", new SubtleDust());
                object hud = Get<object>("_frameHud");
                var telemetry = hud.GetType().GetProperty("Telemetry")!;
                object own = telemetry.GetValue(hud)!;
                own.GetType().GetProperty("Speed")!.SetValue(own, 90f);
                telemetry.SetValue(hud, own);
                Set("_frameHud", hud);
                if (flags >= 0)
                {
                    foreach (string key in new[] { "cockpit-interior", "cockpit-displays" })
                        if (VisualFlags.Find(key) is not null) Get<VisualOptions>("_visuals").SetToggle(key, asked.IsOn(key));
                    // Two frames for the text layout and the display, and a cabin at full strength.
                    Redraw(); Redraw();
                    if (Get<CockpitInteriorRenderer?>("_cockpitInterior") is { } cabin)
                    {
                        cabin.Reset();
                        typeof(CockpitInteriorRenderer).GetField("_presence", Hidden)!.SetValue(cabin, 1f);
                    }
                }
                var pixels = DrawFrame();
                var bytes = new byte[pixels.Length * 4];
                for (int i = 0; i < pixels.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), pixels[i].PackedValue);
                File.WriteAllBytes(Path.Combine(output, $"still-{size.X}-{skin}.raw"), bytes);
                Save($"still-{size.X}-{skin}", pixels);
            }
        }
    }
}
