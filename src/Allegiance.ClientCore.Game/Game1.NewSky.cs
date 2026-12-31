using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>BR1 — the new sky on a web page. The page computes it between the pictures and its planet comes over the network, so the original's
/// sky stands in. Clouds, stars, sun, light and planet then change over together: the computed sky over the original's planet picture would
/// be a mix of both.</summary>
public sealed partial class Game1
{
    /// <summary>The player's sky is the new one, but the original's is shown.</summary>
    private bool _newSkyComing;
    private DataClusterIGC? _newSkyFor;

    /// <summary>On a page: true when <paramref name="tier"/> is the new sky and has to be made ready first; it is then the stand-in.</summary>
    private bool SkyWaits(ref string tier)
    {
        _newSkyComing = ContentFiles.ComesInPacks && tier == "procedural" && !ProceduralSkyShown;
        if (!_newSkyComing) return false;
        tier = "native";
        if (_shaders is null || _skyTier == "native") { _skyTier = "native"; return true; }
        return false;   // from another tier: the caller changes to the stand-in
    }
    private int _newLookPercent = 100;
    private long _newLookToldAt;

    /// <summary>Four times a second: the ships of this match whose new form is here, and the sky, which counts as four of them.</summary>
    private void TellNewLook()
    {
        if (!ContentFiles.ComesInPacks || Environment.TickCount64 - _newLookToldAt < 250) return;
        _newLookToldAt = Environment.TickCount64;
        const int sky = 4;
        int ships = _lookShips.Length, here = _lookShips.Count(_nativeShipRenderer.LookDecided);
        bool waiting = _nativeShipRenderer.Look == Assets.ShipLook.Remodelled && ships > 0 && (here < ships || _newSkyComing);
        int percent = waiting ? 100 * (here + (_newSkyComing ? 0 : sky)) / (ships + sky) : 100;
        if (percent == _newLookPercent) return;
        ContentFiles.ShowNewLook(_newLookPercent = percent);
    }

    private bool ProceduralSkyShown => _proceduralSky is not null && ProceduralSkyOn;

    /// <summary>Once per frame, also in the hangar.</summary>
    private void StepNewSky()
    {
        if (!_newSkyComing)
        {
            _newSkyFor = null;
            if (!ProceduralSkyOn && _proceduralSky is not null) ReleaseOtherSkies();   // the player went back to the original's before it was ready
            return;
        }
        if (_shaders is null || _frame.Sky is not { } here || _nativeSky is null) return;
        SkyToShow(here, out bool standIn);
        if (_proceduralSky is null && !standIn) return;   // first something to look at
        _proceduralSky ??= new ProceduralSkyRenderer(GraphicsDevice, small: _skyLowRes || IsMobilePlatform);
        if (_newSkyFor != here) { _newSkyFor = here; _proceduralSky.View(here); }
        if (!_proceduralSky.Ready(here)) return;
        var planet = SectorLook.From(here).Planet;
        // PreparePlanet loads it from the moment there is a new sky.
        if (planet is { } body && _planets is { } planets && planets.Loaded is null && !planets.Failed(body)) return;
        _newSkyComing = false;
        ShowSkyTier("procedural");
        Console.WriteLine("[sky] the new sky takes over");
    }
}
