using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>LA1 — a sky behind the main menu, its pages and the server list (<c>visuals.menu.sky</c>), where the screen was black. It is
/// the sky the player has chosen for the flight: the computed one, the original's, or the plain stars of the light one, each drawn by the
/// renderer that draws it there. The computed one is made in the background: the menu is there at once and the sky fades in. The
/// player's own picture (GM2) comes first.</summary>
public sealed partial class Game1
{
    /// <summary>A sector of no map. Its sun stays behind the viewer.</summary>
    internal static readonly DataClusterIGC MenuSector = new(StarSeed: 20001, LightDirection: [0.35f, 0.85f, -0.4f], LightColor: 0xFFFFFFFF, ScreenX: 0, ScreenY: 0,
        ClusterId: -7, Debris: 0, Stars: 1200, Name: "Menu", PosterName: "globe7", PlanetName: "", PlanetSinLatitude: 0, PlanetLongitude: 0, PlanetRadius: 0,
        Active: true, HomeSector: false);

    private static readonly DataClusterIGC OriginalMenuSector = MenuSector with { PosterName = "globe1" };
    private bool _menuSkyWhole = true;
    private ISkyRenderer? _menuSky;   // the one that shows the menu's sector; null outside of the menus

    private bool MenuSkyOn => _visuals.IsOn(VisualFlags.MenuSkyKey);

    /// <summary>The view sways: twelve degrees to each side in five minutes, too slow to be seen moving while you read.</summary>
    /// <param name="bright">Where the bright part is. It stands beside the menu's column, not behind it.</param>
    internal static Matrix MenuSkyView(Vector3 bright, double seconds)
    {
        float turn = MathHelper.ToRadians(24f + 12f * MathF.Sin((float)(seconds % 300.0 / 300.0) * MathHelper.TwoPi));
        return Matrix.CreateLookAt(Vector3.Zero, Vector3.Transform(bright, Matrix.CreateRotationZ(turn)), Vector3.UnitZ);
    }

    /// <summary>The original's fire-coloured cloud (globe1) and, seen from the middle, a point a little above its brightest part.</summary>
    private static readonly Vector3 OriginalCloud = new(0.5f, 0.866f, -0.62f);

    /// <summary>The middle of the computed sky's cloud, a little above the middle of the window.</summary>
    internal static readonly Vector3 ComputedCloud = CloudOf(SectorLook.From(MenuSector));

    private static Vector3 CloudOf(SectorLook look)
        => Vector3.Normalize(new(look.CloudDirection.X, look.CloudDirection.Y, 0f)) + new Vector3(0f, 0f, look.CloudDirection.Z - 0.12f);

    /// <summary>False: no sky here, the menu stays black.</summary>
    /// <param name="light">How much of it is left under the page.</param>
    private bool DrawMenuSky(float light)
    {
        if (!MenuSkyOn || PagesInHeadset) { LeaveMenuSky(); return false; }
        ISkyRenderer? sky = ProceduralSkyOn ? _proceduralSky : _skyTier == "native" ? _nativeSky : _skyTier == "hd" ? _hdSky : _blackSky;
        if (sky is null) return false;
        if (_menuSky != sky)
        {
            _menuSky = sky;
            // The flight's own sector is set again when the flight begins.
            _skySectorProcedural = _skySectorNative = _skySectorBlack = _skySectorHd = null;
            // The pictures of the other two are large, or there are none.
            var sector = ProceduralSkyOn ? MenuSector : MenuSector with { PosterName = sky == _nativeSky ? OriginalMenuSector.PosterName : "" };
            if (_proceduralSky is { } computed) { computed.Planet = null; computed.SunSeen = 1f; computed.View(sector); }
            else sky.SetCluster(SkyToShow(sector, out _menuSkyWhole));
        }
        else if (!_menuSkyWhole && sky == _nativeSky)   // BR1 — a page shows stars until the cloud has come
        {
            var shown = SkyToShow(OriginalMenuSector, out _menuSkyWhole);
            if (_menuSkyWhole) sky.SetCluster(shown);
        }
        _proceduralSky?.Pump();

        var gd = GraphicsDevice;
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(55f), gd.Viewport.AspectRatio, 1f, 10000f);
        var bright = sky == _nativeSky ? OriginalCloud : ComputedCloud;
        // Without options: no streaks and no flare in a menu.
        NativeScene.DrawSky(sky, MenuSkyView(bright, _nowSeconds), projection, Vector3.Zero, new SpaceVisualFrame(null, 0f, false));
        // The original's cloud is far brighter than the computed one, and the grey lines at the foot stand on it.
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _spriteBatch.Draw(_whitePixel, gd.Viewport.Bounds, Color.Black * (1f - light * (sky == _nativeSky ? 0.6f : 1f)));
        _spriteBatch.End();
        return true;
    }

    /// <summary>The match has skies of its own: what only the menu needed goes.</summary>
    private void LeaveMenuSky()
    {
        if (_menuSky is not { } sky) return;
        _menuSky = null;
        if (sky == _proceduralSky) _proceduralSky.Forget(MenuSector);
        else if (sky == _nativeSky) _nativeSky.ReleasePictures();
    }
}
