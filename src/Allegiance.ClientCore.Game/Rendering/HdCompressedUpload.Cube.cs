using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>SK3B — the same bridge for the cube maps of a planet.</summary>
public sealed partial class HdCompressedUpload
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Switch(uint what);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Plain(uint target, int level, int inside, int w, int h, int border, uint format, uint type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void PlainPart(uint target, int level, int x, int y, int w, int h, uint format, uint type, IntPtr data);
    private const uint CubeMap = 0x8513, CubeFace = 0x8515, CubeBinding = 0x8514, SeamlessCubes = 0x884F, Red = 0x1903, UShort = 0x1403;
    private Switch? _enable, _disable;
    private Plain? _plain;
    private PlainPart? _plainPart;

    private void LoadForCubes()
    {
        T Load<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(_proc(name));
        _enable ??= Load<Switch>("glEnable"); _disable ??= Load<Switch>("glDisable");
        _plain ??= Load<Plain>("glTexImage2D"); _plainPart ??= Load<PlainPart>("glTexSubImage2D");
    }

    /// <summary>Filter across the edges of cube maps. Without it a line shows along each of the twelve edges. Part of OpenGL 3.2, off by
    /// default there. On only while a planet is drawn, so that nothing else changes.</summary>
    public void Seamless(bool on)
    {
        LoadForCubes();
        (on ? _enable! : _disable!)(SeamlessCubes);
    }

    /// <summary>Nothing has gone wrong since the last look (proof tools).</summary>
    internal bool CleanErrors() => _error() == 0;

    /// <summary>One cube map, filled in slices. Do not draw with it before <see cref="Done"/>.</summary>
    public sealed class Cube : IDisposable
    {
        private readonly HdCompressedUpload _gl;
        private readonly PlanetMap _map;
        private int _face, _level, _row, _at = PlanetMap.Header;
        public TextureCube Texture { get; }
        public bool Done => _face == 6;
        public long Bytes => _map.Data.Length - PlanetMap.Header;

        public Cube(HdCompressedUpload gl, GraphicsDevice gd, PlanetMap map)
        {
            (_gl, _map) = (gl, map);
            gl.LoadForCubes();
            // MonoGame owns the name; its own storage stays small, as for HdCompressedUpload.Streamed.
            Texture = new TextureCube(gd, 4, true, SurfaceFormat.Dxt5);
            try
            {
                Bound(() =>
                {
                    for (int face = 0; face < 6; face++)
                        for (int level = 0; level < map.Levels; level++)
                        {
                            int side = map.Size >> level;
                            var (row, rows) = map.Shape(level);
                            if (map.Bc == 0) gl._plain!(CubeFace + (uint)face, level, 0x822A, side, side, 0, Red, UShort, IntPtr.Zero);
                            else gl._upload(CubeFace + (uint)face, level, Format(map.Bc, true), side, side, 0, row * rows, IntPtr.Zero);
                        }
                });
            }
            catch { Texture.Dispose(); throw; }
        }

        /// <summary>Hand over at most about this many bytes. Returns how many it was.</summary>
        public int Upload(int most)
        {
            int sent = 0;
            var pinned = GCHandle.Alloc(_map.Data, GCHandleType.Pinned);
            try
            {
                Bound(() =>
                {
                    while (!Done && sent < most)
                    {
                        int side = _map.Size >> _level;
                        var (row, rows) = _map.Shape(_level);
                        int count = Math.Clamp((most - sent) / row, 1, rows - _row), texels = _map.Bc == 0 ? 1 : 4;
                        int height = Math.Min(count * texels, side - _row * texels);
                        var from = pinned.AddrOfPinnedObject() + _at;
                        if (_map.Bc == 0) _gl._plainPart!(CubeFace + (uint)_face, _level, 0, _row, side, height, Red, UShort, from);
                        else _gl._uploadPart(CubeFace + (uint)_face, _level, 0, _row * texels, side, height, Format(_map.Bc, true), row * count, from);
                        (_at, _row, sent) = (_at + row * count, _row + count, sent + row * count);
                        if (_row < rows) continue;
                        _row = 0;
                        if (++_level == _map.Levels) (_level, _face) = (0, _face + 1);
                    }
                });
            }
            finally { pinned.Free(); }
            return sent;
        }

        private void Bound(Action action)
        {
            int id = (int)(TextureId?.GetValue(Texture) ?? throw new NotSupportedException("MonoGame texture handle"));
            _gl._integer(CubeBinding, out int previous);
            try
            {
                for (int i = 0; i < 8 && _gl._error() != 0; i++) { }   // an earlier pass's error is not ours
                _gl._bind(CubeMap, id);
                action();
                if (_gl._error() is not 0 and var error) throw new InvalidOperationException($"OpenGL refused a planet map (0x{error:X})");
            }
            finally { _gl._bind(CubeMap, previous); }
        }

        public void Dispose() => Texture.Dispose();
    }
}
