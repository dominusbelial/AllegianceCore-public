using System;
using System.IO;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// SK1: which sky tier exists, and what the procedural one needs from the client. With the procedural tier on, the
/// three older tiers and the old star shells are not even created, so none of their pictures can load. Choosing an
/// older tier creates all three exactly as before SK1.
/// </summary>
public sealed partial class Game1
{
    private bool ProceduralSkyOn => string.Equals(_skyTier, "procedural", StringComparison.OrdinalIgnoreCase);

    private void CreateSkyTier()
    {
        if (ProceduralSkyOn)
        {
            _proceduralSky ??= new Rendering.Sky.ProceduralSkyRenderer(GraphicsDevice, small: _skyLowRes || IsMobilePlatform);
            return;
        }
        if (_blackSky is not null) return;
        // Nearer layers are brighter and sparser (fast, sharp parallax); farther ones dimmer and denser.
        _starNear = new Starfield(GraphicsDevice, center: Vector3.Zero, innerRadius: 1200f, outerRadius: 2200f,
            count: 500, seed: 111, minBrightness: 220, maxBrightness: 255);
        _starMid = new Starfield(GraphicsDevice, center: Vector3.Zero, innerRadius: 2200f, outerRadius: 3800f,
            count: 1200, seed: 222, minBrightness: 160, maxBrightness: 220);
        _starFar = new Starfield(GraphicsDevice, center: Vector3.Zero, innerRadius: 3800f, outerRadius: 6000f,
            count: 2500, seed: 333, minBrightness: 90, maxBrightness: 160);
        // P576 — the native per-sector sky (seeded stars + environment dome + planet poster) and P588 — the BLACK sky
        // (point stars + native planet, no dome), the DEFAULT. The three parallax starfields above are the fallback
        // drawn before any cluster's sky is known.
        _blackSky = new BlackSkyRenderer(GraphicsDevice, _assets,
            moonsOn: _moonsOn, distantObjectsOn: _distantObjectsOn, galaxiesOn: _galaxiesOn,
            giantObjectsOn: _giantObjectsOn);
        _nativeSky = new NativeSkyRenderer(GraphicsDevice, _assets);
        // P577 — the HD sky tier (real telescope data). lowRes selects the Android asset set. SkyIntensity is the
        // global readability multiplier.
        _hdSky = new HdSkyRenderer(GraphicsDevice, _assets, lowRes: _skyLowRes) { SkyIntensity = _skyIntensity };
        PrepareOldPlanets();
    }

    /// <summary>Between the procedural tier and the others nothing stays loaded: about 100 MB of skies on one side, planets,
    /// domes and star shells on the other. Among the three old tiers nothing changes.</summary>
    private void ReleaseOtherSkies()
    {
        if (ProceduralSkyOn)
        {
            _blackSky?.Dispose(); _nativeSky?.Dispose(); _hdSky?.Dispose();
            _starNear?.Dispose(); _starMid?.Dispose(); _starFar?.Dispose();
            (_blackSky, _nativeSky, _hdSky) = (null!, null!, null!);
            (_starNear, _starMid, _starFar) = (null!, null!, null!);
            _skySectorBlack = _skySectorNative = _skySectorHd = null;
        }
        else
        {
            _proceduralSky?.Dispose();
            _proceduralSky = null;
            _skySectorProcedural = null;
            _skiesKnownFor = default;
        }
    }

    /// <summary>P862 — the old tiers share the sector warm-up's texture decoder.</summary>
    private void PrepareOldPlanets()
    {
        if (_blackSky is null || _sectorTextures is null) return;
        _hdSky.Planet.Preparation = _nativeSky.Planet.Preparation = _blackSky.Planet.Preparation = _sectorTextures;
    }

    /// <summary>The float scene target and the grain at the output belong to the procedural sky and to SU1's sun; without
    /// them the other tiers keep the output they had.</summary>
    private void SyncSkyOutput()
    {
        if ((ProceduralSkyOn || SunOn) && _post is null)
        {
            _post = new VfxPostProcessor(GraphicsDevice, _shaders!);
            _post.SetHdr(_visuals.HdrPipeline);
        }
        _post?.SetSmooth(ProceduralSkyOn || SunOn);
        _postWidth = 0;   // the next frame sizes the targets again
        SyncHdrState();
        if (ProceduralSkyOn || SunOn)
            Console.WriteLine((ProceduralSkyOn ? "[sky] procedural: " : "[sun] ") + ((FloatScene, _post!.Grainy) switch
            {
                (true, true) => "float scene target with grain at the output",
                (true, false) => "float scene target, but no grain (shader unavailable): dark gradients may show steps",
                _ => "8-bit scene target, no grain (float target or shader unavailable): dark gradients may show steps",
            }));
    }

    /// <summary>The graphics setting: next tier, at once and saved.</summary>
    private void CycleSkyTier()
    {
        SaveSkyTier(LaunchOptions.NextSkyTier(_skyTier, HasSkyPack));
    }

    /// <summary>SK5 — the telescope pictures are there. They belong to the old sky pack, a separate download.</summary>
    private bool HasSkyPack => _assets.Exists("hdsky/stars/stars_equirect_2048x1024.png");

    private void SaveSkyTier(string tier)
    {
        _upscaling.Sky = tier;
        try { _upscaling.Save(UpscalingSettings.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Console.WriteLine($"[sky] cannot save graphics preferences: {e.Message}"); }
        SelectSkyTier(_upscaling.Sky);
    }

    private void SelectSkyTier(string tier)
    {
        tier = LaunchOptions.AvailableSkyTier(tier, HasSkyPack);
        if (SkyWaits(ref tier)) return;   // BR1
        if (tier != _skyTier) ShowSkyTier(tier);
    }

    private void ShowSkyTier(string tier)
    {
        _skyTier = tier;
        Console.WriteLine($"[sky] tier: {tier}");
        if (_shaders is null) return;   // before the content is loaded: startup does the rest
        ReleaseOtherSkies();
        CreateSkyTier();
        SyncSkyOutput();
        _creditsOverlayRenderer.ShowHdCredits = tier == "hd";
        _alephGlimpseRenderer.InvalidateAll();
        // What was prepared for the old tier says nothing about the new one.
        if (_warmQueue is not null) ResetSectorWarmup(_warmWorld, _warmMission);
    }

    /// <summary>Tell the sky which sectors exist and which one comes next (P862's warm-up calls this).</summary>
    private void PrepareProceduralSkies(bool ready, short ownSector, bool docked)
    {
        if (!ProceduralSkyOn && !_newSkyComing || !ready || _proceduralSky is null) return;
        lock (_session.Gate)
        {
            var clusters = _session.World.Clusters;
            if (_skiesKnownFor != (_warmMission, clusters.Count) && clusters.Count > 0)
            {
                _skiesKnownFor = (_warmMission, clusters.Count);
                _proceduralSky!.KnowSectors(clusters.Values);
            }
            // From the hangar the next thing seen is the base's own sector.
            if (docked && clusters.TryGetValue(ownSector, out var home)) _proceduralSky!.Expect(home);
        }
    }

    private (long Mission, int Sectors) _skiesKnownFor;

    private void DrawProceduralSky(Matrix view, Matrix projection, Vector3 cameraEye)
    {
        var sky = _frame.Sky;
        _spaceVisualFrame = _spaceMotion.Step(_visuals, view, cameraEye, _nowSeconds,
            ((long)(sky?.ClusterId ?? -1) << 32) ^ ((long)_cameraMode << 16) ^ 4L);
        if (sky is null) return;   // no sector yet: black
        if (_skySectorProcedural != sky)
        {
            _skySectorProcedural = sky;
            _proceduralSky!.View(sky.Value);
        }
        _proceduralSky!.SetLightning(_visuals.IsOn(VisualFlags.SkyLightningKey), _nowSeconds);
        NativeScene.DrawSky(_proceduralSky!, view, projection, cameraEye, _spaceVisualFrame);
    }

    /// <summary>The dust near the ship stays, in the sector's colour.</summary>
    private void TintDust()
    {
        if (!ProceduralSkyOn) return;
        var tint = _proceduralSky!.DustTint;
        for (int i = 0; i < _drawDustViews.Count; i++)
            _drawDustViews[i] = _drawDustViews[i] with { Rgb = _drawDustViews[i].Rgb * tint };
    }
}
