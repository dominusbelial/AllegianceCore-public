using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>LA1 — the ship behind the launcher, drawn by the game's own ship renderer into a picture of its own. It appears when it is
/// loaded; nothing waits for it.</summary>
public sealed class LauncherShip : IDisposable
{
    /// <summary>The rescue pod of Mars (owner, 2026-12-28).</summary>
    public const string Model = "p1_pod";

    /// <summary>How far the ship reaches from the middle of its picture over a whole turn, in parts of the picture's width: to each side,
    /// up and down. The larger one of both looks.</summary>
    public const float Reach = 0.49f, ReachUp = 0.305f, ReachDown = 0.475f;

    private const int PicturesPerSecond = 30, LargestPicture = 1600;
    private const float DegreesPerSecond = 9f, StillAt = 0.6f + MathF.PI, ViewAngle = 0.5f, FadeSeconds = 0.5f;

    private RenderTarget2D? _picture;
    private (ShipLook Look, bool Dark) _drawn;
    private double _drawnAt = double.MinValue, _since = -1, _turned, _last;
    public Texture2D? Picture => _since < 0 ? null : _picture;
    public float Opacity { get; private set; }

    /// <summary>Before anything of this frame is on the screen: it leaves the caller's target empty.</summary>
    public void Draw(GraphicsDevice gd, NativeShipRenderer ships, ShipLook wanted, bool dark, bool still, int size, double now)
    {
        double step = Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        bool two = ships.MayHaveRemodel(Model);
        if (two && !ships.BothLooksReady(Model)) return;   // asked again at the next frame; it loads in the background
        if (ships.MeshFor(Model) is not { } classic) return;   // no artwork: no ship
        if (!still) _turned += step * DegreesPerSecond;
        if (_since < 0) _since = now;
        Opacity = still ? 1f : (float)Math.Clamp((now - _since) / FadeSeconds, 0, 1);

        size = Math.Clamp(size, 64, LargestPicture);
        var look = two ? wanted : ShipLook.Classic;
        bool fresh = _picture is null || _picture.IsDisposed || _picture.Width != size || _drawn != (look, dark);
        // Detailed textures keep arriving for a moment after the ship can be shown, so a still one is drawn again now and then.
        if (!fresh && now - _drawnAt < (still ? 0.5 : 1.0 / PicturesPerSecond - 0.002)) return;
        if (_picture is null || _picture.Width != size)
        {
            _picture?.Dispose();
            _picture = new RenderTarget2D(gd, size, size, false, SurfaceFormat.Color, DepthFormat.Depth24, 4, RenderTargetUsage.PreserveContents);
        }
        (_drawn, _drawnAt) = ((look, dark), now);

        var before = gd.GetRenderTargets();
        gd.SetRenderTarget(_picture);
        gd.Clear(Color.Transparent);
        var world = Matrix.CreateRotationY(StillAt + MathHelper.ToRadians((float)_turned)) * Matrix.CreateRotationZ(-0.10f);
        var eye = Vector3.Normalize(new Vector3(0f, 0.42f, 1f)) * (1.02f / MathF.Sin(ViewAngle / 2));
        var view = Matrix.CreateLookAt(eye, Vector3.Zero, Vector3.Up);
        // From above and in front, a little from the left; white for the dark ground, slightly brighter shadows on the light one.
        var light = SectorLighting.FromCluster([-0.45f, 0.75f, 0.95f], 0xffffffff) with
        {
            Ambient = dark ? new(0.36f, 0.38f, 0.42f) : new(0.46f, 0.47f, 0.50f),
        };
        string? texture = ships.TextureStemFor(Model, null, look);
        ships.Draw(ships.MeshFor(Model, look) ?? classic, texture is null ? null : ships.TextureFor(texture, look), world, view, Matrix.CreatePerspectiveFieldOfView(ViewAngle, 1f, 0.5f, 20f), 1f,
            classic.ScaleForLength(2f), light, Model, texture, wanted: look);
        gd.SetRenderTargets(before);
    }

    public void Dispose() => _picture?.Dispose();
}
