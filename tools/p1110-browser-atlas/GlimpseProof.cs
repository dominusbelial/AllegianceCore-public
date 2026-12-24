// Scratch proof publishes only. No shipped diagnostics or capture callbacks.
using Allegiance.Core;
using Allegiance.Core.Imaging;
using Allegiance.Core.Rendering;
using Allegiance.ClientCore.Browser.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private MoonRenderer? _reviewMoons;
    public object ReviewMoonSwitch(string phase)
    {
        var current = _session.World.Clusters.Values.Single(c => c.Name == "Ceto");
        var destination = _session.World.Clusters.Values.Single(c => c.Name == "Ixion");
        _reviewMoons ??= new(GraphicsDevice, _assets);
        if (phase == "dispose") { _reviewMoons.Dispose(); _reviewMoons = null; return new { disposed = true }; }
        if (phase == "bound")
            for (short id = 1; id <= 20; id++) _reviewMoons.SetCluster(current with { ClusterId = id });
        else _reviewMoons.SetCluster(phase == "destination" ? destination :
            phase == "light" ? current with { LightDirection = [1, 0, 0] } : current);
        var cache = typeof(MoonRenderer).GetField("_cache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.GetValue(_reviewMoons) as System.Collections.IDictionary;
        return new { phase, cachedSets = cache?.Count, current = current.ClusterId,
            currentMoons = SpaceObjectMath.MoonCount(current.ClusterId), destination = destination.ClusterId,
            destinationMoons = SpaceObjectMath.MoonCount(destination.ClusterId) };
    }

    public byte[] ReviewGlimpseSkyCapture()
    {
        var current = _session.World.Clusters.Values.Single(c => c.Name == "Ixion");
        var destination = _session.World.Clusters.Values.Single(c => c.Name == "Ceto");
        var warp = _session.World.Warps.Values.Where(w => w.ClusterId == current.ClusterId &&
            WarpDestinationResolver.DestinationSector(_session.World.Warps, w.WarpId) == destination.ClusterId).OrderBy(w => w.WarpId).First();
        // Proof warm-up happens AFTER timing stops. It drives exactly the shipped
        // pump steps, without changing production interest or adding a frame hook.
        typeof(SectorTexturePool).GetMethod("RetainPlanets")?.Invoke(_sectorTextures,
            [new[] { current.PlanetName, destination.PlanetName }]);
        using var sky = new BlackSkyRenderer(GraphicsDevice, _assets);
        bool ready = false;
        for (int i = 0; i < 10000; i++)
        {
            if (sky.WarmPlanet(current.PlanetName) >= 0 && sky.WarmPlanet(destination.PlanetName) >= 0) { ready = true; break; }
            _sectorTextures?.Pump(GraphicsDevice);
        }
        if (!ready) throw new InvalidDataException("Fixed-sector planets did not become resident");
        sky.SetCluster(current);
        for (int i = 0; i < 6; i++) sky.PromoteResidentLayers(true, BattlePackReady?.Invoke("scene-giants") == true);
        using var glimpse = new AlephGlimpseRenderer(GraphicsDevice, () => sky) { Visuals = _visuals };
        using var funnel = new WarpRenderer(GraphicsDevice, _assets) { Visuals = _visuals };
        var planet = NativeSkyMath.PlanetDirection(current.PlanetSinLatitude, current.PlanetLongitude);
        var direction = new Vector3(planet.X, planet.Y, planet.Z);
        var up = Math.Abs(Vector3.Dot(direction, Vector3.Up)) > .99f ? Vector3.Forward : Vector3.Up;
        var right = Vector3.Normalize(Vector3.Cross(up, direction));
        const float offset = 15f * MathF.PI / 180;
        var toWarp = direction * MathF.Cos(offset) + right * MathF.Sin(offset);
        var eye = V(warp.Position) - toWarp * 1200;
        var view = Matrix.CreateLookAt(Vector3.Zero, direction, up);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(65), 1280f / 670, .1f, 20000f);
        List<GlimpseTarget> targets = [new(warp, destination.ClusterId, destination, 1200 * 1200)];
        glimpse.Draw(targets, eye, view, projection, current, _ => 0, (_, _, _, _) => false, prepareOnly: true);
        if (!glimpse.IsRendered(destination.ClusterId)) throw new InvalidDataException("Fixed-sector glimpse is not visible");
        var saved = GraphicsDevice.GetRenderTargets();
        using var target = new RenderTarget2D(GraphicsDevice, 1280, 670, false, SurfaceFormat.Color, DepthFormat.Depth24);
        try
        {
            GraphicsDevice.SetRenderTarget(target); GraphicsDevice.Clear(Color.Black);
            sky.Draw(view, projection, eye, new SpaceVisualFrame(_visuals, 0, true, AdvanceHistory: false));
            var facing = new Allegiance.Core.Sim.Orientation(); facing.Set(Vec(warp.Forward));
            var matrix = PoseConverter.ToXnaRotation(facing) * Matrix.CreateScale(warp.Radius * WarpRenderer.VisualScaleMultiplier)
                * Matrix.CreateTranslation(V(warp.Position) - eye);
            funnel.Draw(matrix, view, projection, 0, warp.Radius * WarpRenderer.VisualScaleMultiplier,
                warp.TextureName, warp.WarpId, advanceClock: false);
            glimpse.Draw(targets, eye, view, projection, current, _ => 0, (_, _, _, _) => false, allowPreparation: false);
            var pixels = new Color[1280 * 670]; target.GetData(pixels);
            var rgba = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
            { rgba[4*i] = pixels[i].R; rgba[4*i+1] = pixels[i].G; rgba[4*i+2] = pixels[i].B; rgba[4*i+3] = pixels[i].A; }
            return RgbPng.Encode(1280, 670, rgba);
        }
        finally { GraphicsDevice.SetRenderTargets(saved); }
    }
}
