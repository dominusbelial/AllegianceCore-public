using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>FS1 — no black between the end of a match and its final shot. The result takes every ship out of the sector, and the replay needs a
/// second or two to be made ready. So once a base has fallen the finished scene is kept, frame by frame; its last picture stays until
/// the replay begins, and fades into it.</summary>
public sealed partial class Game1
{
    /// <summary>The result follows a base's explosion within this many seconds.</summary>
    private const double EndPictureWindow = 12;

    private RenderTarget2D? _endPicture;
    private int _endPictureLosses;
    private double _endPictureUntil, _endPictureAt, _endPictureFadeFrom = -1;
    private bool _endPictureReady;
    private double _endPictureStopped = -1;

    /// <summary>Where the scene is finished while the match may be about to end; null otherwise.</summary>
    private RenderTarget2D? EndPictureTarget()
    {
        if (_finalShot is not null || Rewatching || PagesInHeadset) return null;
        int losses = _session.World.BaseLosses;
        if (losses != _endPictureLosses)
        {
            _endPictureUntil = losses > _endPictureLosses && FinalShotOn && !LocalSpectating ? _nowSeconds + EndPictureWindow : 0;
            _endPictureLosses = losses;
        }
        if (_session.World.GameOverResult is not null) return null;     // the last picture is waiting
        if (_nowSeconds >= _endPictureUntil)
        {
            DropEndPicture();
            return null;
        }
        // The ships of a side without a base are blown up together with the result (FedSrv/fsmission.cpp). Then the picture from
        // just before stays, not the first flash of the own ship.
        if (_endPictureReady && OwnShipEndsWithTheMatch())
        {
            if (_endPictureStopped < 0) _endPictureStopped = _nowSeconds;
            if (EndPicture.WaitsForResult(_nowSeconds - _endPictureStopped)) return null;
        }
        else _endPictureStopped = -1;
        var screen = GraphicsDevice.PresentationParameters;
        if (_endPicture is null || _endPicture.Width != screen.BackBufferWidth || _endPicture.Height != screen.BackBufferHeight)
        {
            _endPicture?.Dispose();
            _endPicture = new RenderTarget2D(GraphicsDevice, screen.BackBufferWidth, screen.BackBufferHeight, false, SurfaceFormat.Color,
                DepthFormat.Depth24Stencil8, screen.MultiSampleCount, RenderTargetUsage.PreserveContents);
        }
        return _endPicture;
    }

    private bool OwnShipEndsWithTheMatch()
    {
        var world = _session.World;
        if (world.MyShipId is not { } me || world.MySideId is not { } side || !world.Ships.TryGetValue(me, out var own)) return false;
        foreach (var station in world.Stations.Values) if (station.SideId == side) return false;
        if (own.IsDead) return true;
        foreach (var blast in _sceneExplosions) if (blast.ShipId == me && _frameTimeMs - blast.ReceivedLocalMs < 500) return true;
        return false;
    }

    /// <summary>The scene is finished and nothing of the HUD is drawn yet.</summary>
    private void AfterScene(RenderTarget2D? kept)
    {
        if (kept is not null)
        {
            GraphicsDevice.SetRenderTarget(null);
            DrawEndPicture(1f, 0);
            (_endPictureReady, _endPictureAt, _endPictureFadeFrom) = (true, _nowSeconds, -1);
        }
        else if (_endPictureReady && _finalShot is null && _endPictureStopped >= 0) DrawEndPicture(1f, _nowSeconds - _endPictureAt);
        else if (_endPictureReady && _finalShot is not null)
        {
            if (_endPictureFadeFrom < 0) _endPictureFadeFrom = _nowSeconds;
            float left = EndPicture.FadeLeft(_nowSeconds - _endPictureFadeFrom);
            if (left > 0f) DrawEndPicture(left, _nowSeconds - _endPictureAt);
            else DropEndPicture();
        }
    }

    /// <summary>There is no scene in this frame. True: the last picture is shown.</summary>
    private bool HoldEndPicture()
    {
        if (!_endPictureReady || _dockedActive || _nativeHangarScreen || !EndPicture.Holds(ResultWaitsForFinalShot, _nowSeconds - _endPictureAt)) return false;
        DrawEndPicture(1f, _nowSeconds - _endPictureAt);
        return true;
    }

    private void DrawEndPicture(float strength, double age)
    {
        var screen = GraphicsDevice.Viewport;
        float zoom = EndPicture.Zoom(age);
        var middle = new Vector2(screen.Width, screen.Height) / 2f;
        _spriteBatch.Begin(SpriteSortMode.Deferred, strength < 1f ? BlendState.AlphaBlend : BlendState.Opaque, SamplerState.LinearClamp,
            DepthStencilState.None, RasterizerState.CullNone);
        _spriteBatch.Draw(_endPicture!, middle, null, new Color(strength, strength, strength, strength), 0f,
            new Vector2(_endPicture!.Width, _endPicture.Height) / 2f, zoom * screen.Width / _endPicture.Width, SpriteEffects.None, 0f);
        _spriteBatch.End();
    }

    private void DropEndPicture()
    {
        _endPicture?.Dispose();
        (_endPicture, _endPictureReady, _endPictureFadeFrom) = (null, false, -1);
        _endPictureStopped = -1;
    }
}
