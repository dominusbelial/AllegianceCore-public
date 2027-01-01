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
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Storage(uint target, int levels, uint inside, int w, int h);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Names(int count, ref uint name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void BindBuffer(uint target, uint buffer);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void BufferData(uint target, IntPtr size, IntPtr data, uint usage);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void CopyImage(uint from, uint fromTarget, int fromLevel, int fromX, int fromY, int fromZ,
        uint to, uint toTarget, int toLevel, int toX, int toY, int toZ, int w, int h, int d);
    private CopyImage? _copyImage;
    private Names? _makeTexture, _dropTexture;
    private const uint UnpackBuffer = 0x88EC, StreamDraw = 0x88E0;
    private Names? _makeBuffer, _dropBuffer;
    private BindBuffer? _bindBuffer;
    private BufferData? _bufferData;
    private Storage? _storage;
    private bool _storageTried;
    private Switch? _enable, _disable;
    private Plain? _plain;
    private PlainPart? _plainPart;

    private void LoadForCubes()
    {
        if (_proc is not { } proc) return;   // BR1 — a page has set them all
        T Load<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(proc(name));
        _enable ??= Load<Switch>("glEnable"); _disable ??= Load<Switch>("glDisable");
        if (!_storageTried)
        {
            _storageTried = true;
            if (proc("glTexStorage2D") is var at && at != IntPtr.Zero) _storage = Marshal.GetDelegateForFunctionPointer<Storage>(at);   // OpenGL 4.2
            if (proc("glCopyImageSubData") is var copy && copy != IntPtr.Zero) _copyImage = Marshal.GetDelegateForFunctionPointer<CopyImage>(copy);   // OpenGL 4.3
            _makeTexture = Load<Names>("glGenTextures"); _dropTexture = Load<Names>("glDeleteTextures");
        }
        _makeBuffer ??= Load<Names>("glGenBuffers"); _dropBuffer ??= Load<Names>("glDeleteBuffers");
        _bindBuffer ??= Load<BindBuffer>("glBindBuffer"); _bufferData ??= Load<BufferData>("glBufferData");
        _plain ??= Load<Plain>("glTexImage2D"); _plainPart ??= Load<PlainPart>("glTexSubImage2D");
    }

    /// <summary>Filter across the edges of cube maps. Without it a line shows along each of the twelve edges. Part of OpenGL 3.2, off by
    /// default there. On only while a planet is drawn, so that nothing else changes.</summary>
    public void Seamless(bool on)
    {
        if (_proc is null) return;   // BR1 — OpenGL ES always does
        LoadForCubes();
        (on ? _enable! : _disable!)(SeamlessCubes);
    }

    /// <summary>Nothing has gone wrong since the last look (proof tools).</summary>
    internal bool CleanErrors() => _error() == 0;

    /// <summary>One cube map, or the flat map of a ring, filled in slices. Do not draw with it before <see cref="Done"/>.</summary>
    public sealed class Cube : IDisposable
    {
        private readonly HdCompressedUpload _gl;
        private readonly PlanetMap _map;
        private int _face, _level, _row, _at = PlanetMap.Header;
        public Texture Texture { get; }
        public bool Done => _face == _map.Faces;
        private bool Flat => _map.Faces == 1;
        private uint Target => Flat ? 0x0DE1u : CubeFace + (uint)_face;
        public long Bytes => _map.Data.Length - PlanetMap.Header;

        public Cube(HdCompressedUpload gl, GraphicsDevice gd, PlanetMap map)
        {
            (_gl, _map) = (gl, map);
            gl.LoadForCubes();
            // MonoGame owns the name; its own storage stays small, as for HdCompressedUpload.Streamed.
            Texture = gl.Named<Texture>(() => Flat ? new Texture2D(gd, 4, 4, true, SurfaceFormat.Dxt5) : new TextureCube(gd, 4, true, SurfaceFormat.Dxt5));
            try
            {
                Bound(() =>
                {
                    if (gl._storage is { } storage)
                    {
                        // All faces and levels in one piece. Level by level the driver makes the whole texture anew each time.
                        storage(Flat ? 0x0DE1u : CubeMap, map.Levels, map.Bc == 0 ? 0x822Au : gl.Format(map.Bc, true), map.Width, map.Height);
                        if (gl._error() == 0) return;
                    }
                    for (_face = 0; _face < map.Faces; _face++)
                        for (int level = 0; level < map.Levels; level++)
                        {
                            var (width, height) = Side(level);
                            var (row, rows) = map.Shape(level);
                            if (map.Bc == 0) gl._plain!(Target, level, 0x822A, width, height, 0, Red, UShort, IntPtr.Zero);
                            else gl._upload(Target, level, gl.Format(map.Bc, true), width, height, 0, row * rows, IntPtr.Zero);
                        }
                    _face = 0;
                });
            }
            catch { Texture.Dispose(); throw; }
        }

        private (int Width, int Height) Side(int level) => (Math.Max(1, _map.Width >> level), Math.Max(1, _map.Height >> level));

        /// <summary>Hand over at most about this many bytes. Returns how many it was.</summary>
        public int Upload(int most)
        {
            int sent = 0;
            // The whole file goes into a buffer of the graphics card first, a plain copy. From there the card fills the
            // texture itself; from our own memory the driver would do it on this thread, 5 to 50 ms for each call.
            if (_buffer == 0)
            {
                _gl._makeBuffer!(1, ref _buffer);
                _gl._bindBuffer!(UnpackBuffer, _buffer);
                var pinned = GCHandle.Alloc(_map.Data, GCHandleType.Pinned);
                try { _gl._bufferData!(UnpackBuffer, _map.Data.Length, pinned.AddrOfPinnedObject(), StreamDraw); }
                finally { pinned.Free(); _gl._bindBuffer!(UnpackBuffer, 0); }
                MakeBlocks();
                return 0;
            }
            _gl._bindBuffer!(UnpackBuffer, _buffer);
            try
            {
                Bound(() =>
                {
                    while (!Done && sent < most)
                    {
                        var (width, tall) = Side(_level);
                        var (row, rows) = _map.Shape(_level);
                        int count = Math.Clamp((most - sent) / row, 1, rows - _row), texels = _map.Bc == 0 ? 1 : 4;
                        int height = Math.Min(count * texels, tall - _row * texels);
                        var from = (IntPtr)_at;
                        if (_map.Bc == 0) _gl._plainPart!(Target, _level, 0, _row, width, height, Red, UShort, from);
                        else if (_blocks != 0 && Math.Min(width, tall) >= 4)   // the last two levels are smaller than a block
                        {
                            // One texel of whole numbers is one block. This path never waits for the driver.
                            _gl._integer(0x8069u, out int flat);
                            _gl._bind(0x0DE1u, (int)_blocks);
                            _gl._plainPart!(0x0DE1u, 0, 0, _row, (width + 3) / 4, count, _map.Bc == 4 ? 0x8228u : 0x8D99u, 0x1405u, from);
                            _gl._bind(0x0DE1u, flat);
                            _gl._copyImage!(_blocks, 0x0DE1u, 0, 0, _row, 0, (uint)_id, Flat ? 0x0DE1u : CubeMap, _level, 0, _row * 4, _face, (width + 3) / 4, count, 1);
                        }
                        else _gl._uploadPart(Target, _level, 0, _row * texels, width, height, _gl.Format(_map.Bc, true), row * count, from);
                        (_at, _row, sent) = (_at + row * count, _row + count, sent + row * count);
                        if (_row < rows) continue;
                        _row = 0;
                        if (++_level == _map.Levels) (_level, _face) = (0, _face + 1);
                    }
                });
            }
            finally { _gl._bindBuffer!(UnpackBuffer, 0); }
            if (Done) DropBuffer();
            return sent;
        }

        private void Bound(Action action)
        {
            int id = _id = _gl.NameOf(Texture);
            uint target = Flat ? 0x0DE1u : CubeMap;
            _gl._integer(Flat ? 0x8069u : CubeBinding, out int previous);
            try
            {
                for (int i = 0; i < 8 && _gl._error() != 0; i++) { }   // an earlier pass's error is not ours
                _gl._bind(target, id);
                action();
                if (_gl._error() is not 0 and var error) throw new InvalidOperationException($"OpenGL refused a planet map (0x{error:X})");
            }
            finally { _gl._bind(target, previous); }
        }

        private uint _buffer, _blocks;
        private int _id;

        /// <summary>A plain texture with one texel for each block of the largest level. Without it the driver fills a compressed texture
        /// on this thread, 4 to 40 ms for each call (measured on an Intel card, 2026-12-26).</summary>
        private void MakeBlocks()
        {
            if (_map.Bc == 0 || _gl._storage is null || _gl._copyImage is null) return;
            _gl._makeTexture!(1, ref _blocks);
            _gl._integer(0x8069u, out int flat);
            _gl._bind(0x0DE1u, (int)_blocks);
            _gl._storage(0x0DE1u, 1, _map.Bc == 4 ? 0x823Cu : 0x8D70u, (_map.Width + 3) / 4, (_map.Height + 3) / 4);   // RG32UI, RGBA32UI
            _gl._bind(0x0DE1u, flat);
        }

        private void DropBuffer()
        {
            if (_buffer != 0) _gl._dropBuffer!(1, ref _buffer);
            if (_blocks != 0) _gl._dropTexture!(1, ref _blocks);
            _buffer = _blocks = 0;
        }

        public void Dispose()
        {
            DropBuffer();
            Texture.Dispose();
        }
    }
}
