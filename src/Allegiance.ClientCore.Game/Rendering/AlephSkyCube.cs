using System;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AL1 — this sector's own sky in a cube, for <see cref="AlephLook.Bent"/> to bend. The sky renderer that draws the
/// frame draws it, so the art is shared and any sky tier works. Sampling the finished scene instead would need a second copy
/// of it on four different paths (window, HDR, antialiasing, FSR) and would smear ships.
/// <para>One face per frame until all six exist, then one face now and then, because sky art can arrive late.</para></summary>
public sealed class AlephSkyCube : IDisposable
{
    public const int FaceSize = 1024;
    public const double RefreshSeconds = 1.5;

    private readonly GraphicsDevice _gd;
    private RenderTargetCube? _cube;
    private short _sector = short.MinValue;
    private object? _renderer;
    private int _signature, _face;
    private double _next;

    public AlephSkyCube(GraphicsDevice gd)
    {
        _gd = gd;
        gd.DeviceReset += OnReset;
    }

    /// <summary>The finished cube of the sector asked for last; null while its first six faces are being drawn.</summary>
    public TextureCube? Ready => _face >= 6 ? _cube : null;

    private void OnReset(object? sender, EventArgs e) => _sector = short.MinValue;

    /// <summary>Forget the sector (the look was switched off), and give the memory back.</summary>
    public void Release()
    {
        if (_cube is null) return;
        _cube.Dispose(); _cube = null;
        _sector = short.MinValue; _face = 0;
    }

    /// <summary>Draw at most one face. Changes the render target, so the caller binds its own next.</summary>
    /// <returns>True when a face was drawn.</returns>
    public bool Update(ISkyRenderer sky, short sector, VisualOptions visuals, double seconds, int sunState = 0)
    {
        int signature = (visuals.IsOn(VisualFlags.SimStarsKey) ? 1 : 0) | (visuals.IsOn(VisualFlags.SimGlareKey) ? 2 : 0) | (sunState << 2);
        if (sector != _sector || signature != _signature || !ReferenceEquals(sky, _renderer))
        {
            _sector = sector; _signature = signature; _renderer = sky;
            _face = 0;
        }
        else if (_face >= 6 && seconds < _next && seconds > _next - 2 * RefreshSeconds) return false;
        _cube ??= new RenderTargetCube(_gd, FaceSize, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);

        var face = (CubeMapFace)(_face % 6);
        var (forward, up) = Axes(face);
        _gd.SetRenderTarget(_cube, face);
        _gd.Clear(Color.Black);
        // OpenGL counts the rows of a cube face from the top, and the renderer already turned the picture over for a render
        // target, so the face is drawn as a mirror image: right and left change places.
        var view = Matrix.CreateLookAt(Vector3.Zero, forward, up);
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver2, 1f, 10f, 80000f) * Matrix.CreateScale(-1f, 1f, 1f);
        sky.Draw(view, projection, Vector3.Zero, new SpaceVisualFrame(visuals, 0, true, AdvanceHistory: false));
        _face = _face >= 6 ? 6 + (_face + 1) % 6 : _face + 1;
        _next = seconds + RefreshSeconds;
        return true;
    }

    private static (Vector3 Forward, Vector3 Up) Axes(CubeMapFace face) => face switch
    {
        CubeMapFace.PositiveX => (Vector3.UnitX, Vector3.UnitY),
        CubeMapFace.NegativeX => (-Vector3.UnitX, Vector3.UnitY),
        CubeMapFace.PositiveY => (Vector3.UnitY, -Vector3.UnitZ),
        CubeMapFace.NegativeY => (-Vector3.UnitY, Vector3.UnitZ),
        CubeMapFace.PositiveZ => (Vector3.UnitZ, Vector3.UnitY),
        _ => (-Vector3.UnitZ, Vector3.UnitY),
    };

    public void Dispose()
    {
        _gd.DeviceReset -= OnReset;
        _cube?.Dispose();
        _cube = null;
    }
}
