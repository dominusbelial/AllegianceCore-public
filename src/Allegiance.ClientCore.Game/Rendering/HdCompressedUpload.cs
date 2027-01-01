using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>DesktopGL bridge for BC formats absent from MonoGame 3.8.5.1's enum.
/// MonoGame owns the texture lifetime/binding/samplers; GL receives BC blocks.
/// No SetData/GetData/FromStream call may be made on the returned wrapper.</summary>
public sealed partial class HdCompressedUpload
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Proc(string name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Integer(uint name, out int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Bind(uint target, int texture);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Upload(uint target, int level, uint format, int w, int h, int border, int size, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void UploadPart(uint target, int level, int x, int y, int w, int h, uint format, int size, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Parameter(uint target, uint name, int value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr StringAt(uint name, uint index);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr StringOf(uint name);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint Error();
    private readonly Proc? _proc;
    private readonly Integer _integer;
    private readonly Bind _bind;
    private readonly Upload _upload;
    private readonly UploadPart _uploadPart;
    private readonly Parameter _parameter;
    private readonly Error _error;
    private readonly HashSet<string> _extensions = [];
    private readonly bool _swizzle;
    // Pinned to the DesktopGL package; fail closed if a future framework changes
    // its ownership contract. Reflection is confined to the JIT graphics client.
    private static readonly FieldInfo? TextureId = typeof(Texture2D).BaseType?.GetField("glTexture", BindingFlags.Instance | BindingFlags.NonPublic);
    public bool Bptc { get; }
    /// <summary>BC7 maps can be shown: the card reads them, or they become BC3 while they are read (<see cref="Bc7ToBc3"/>). Not on a web page,
    /// which has one thread for everything.</summary>
    public bool ReadsBc7 => Bptc || Converts;
    private bool Converts => !Bptc && _proc is not null;
    private HdCompressedUpload(Proc proc)
    {
        T Load<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(proc(name));
        _integer = Load<Integer>("glGetIntegerv"); _bind = Load<Bind>("glBindTexture");
        _upload = Load<Upload>("glCompressedTexImage2D"); _error = Load<Error>("glGetError");
        _uploadPart = Load<UploadPart>("glCompressedTexSubImage2D"); _parameter = Load<Parameter>("glTexParameteri");
        _proc = proc;
        var at = Load<StringAt>("glGetStringi");
        _integer(0x821D, out int count);
        for (uint i = 0; i < count; i++) _extensions.Add(Marshal.PtrToStringAnsi(at(0x1F03, i)) ?? "");
        _integer(0x821B, out int major); _integer(0x821C, out int minor);
        bool old = major < 3;
        if (old)
        {
            // The Mac's OpenGL 2.1, which MonoGame asks for, knows none of those three questions. It names everything in one line.
            for (int i = 0; i < 8 && _error() != 0; i++) { }
            _extensions.UnionWith((Marshal.PtrToStringAnsi(Load<StringOf>("glGetString")(0x1F03)) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        if (old && !(_extensions.Contains("GL_ARB_texture_compression_rgtc") && _extensions.Contains("GL_EXT_texture_sRGB") && _extensions.Contains("GL_ARB_texture_rg")) || TextureId is null) throw new NotSupportedException("DesktopGL BC bridge unavailable");
        if (!_extensions.Contains("GL_EXT_texture_compression_s3tc")) throw new NotSupportedException("S3TC unavailable");
        _swizzle = major > 3 || minor >= 3 || _extensions.Contains("GL_ARB_texture_swizzle") || _extensions.Contains("GL_EXT_texture_swizzle");
        Bptc = major > 4 || major == 4 && minor >= 2 || _extensions.Contains("GL_ARB_texture_compression_bptc");
    }
    /// <summary>BR1 — a page calls the graphics library by name instead, and sets this.</summary>
    internal static Func<HdCompressedUpload?>? OnPage { get; set; }

    /// <summary>Runs a constructor of the framework's textures and remembers the number of what it made, where <see cref="NameOf"/> cannot read it.</summary>
    private Func<Func<Texture>, Texture>? _named = null;
    private Func<Texture, int>? _nameOf = null;
    private T Named<T>(Func<T> make) where T : Texture => _named is { } named ? (T)named(make) : make();
    private int NameOf(Texture texture) => _nameOf is { } name ? name(texture)
        : (int)(TextureId?.GetValue(texture) ?? throw new NotSupportedException("MonoGame texture handle"));

    public static HdCompressedUpload? TryCreate()
    {
        if (!HostPlatform.HasDesktopLibraries) return OnPage?.Invoke();   // BR1
        foreach (string lib in new[] { "libSDL2-2.0.so.0", "SDL2.dll", "libSDL2-2.0.0.dylib", "libSDL2.dylib" })
        {
            if (!NativeLibrary.TryLoad(lib, out var handle)) continue;
            try
            {
                if (NativeLibrary.TryGetExport(handle, "SDL_GL_GetProcAddress", out var address))
                    return new(Marshal.GetDelegateForFunctionPointer<Proc>(address));
            }
            catch (Exception e) when (e is NotSupportedException or ArgumentException) { }
            finally { NativeLibrary.Free(handle); }
        }
        return null;
    }
    /// <summary>DW1 — make the bound texture read alpha 1. Its alpha channel holds a damage mask,
    /// which every blended draw would otherwise take for opacity. Without swizzle support the
    /// material is refused, so the caller keeps its native texture.</summary>
    private void MakeOpaque()
    {
        if (!_swizzle && Converts) return;   // Prepare has written the alpha itself
        if (!_swizzle) throw new NotSupportedException("texture swizzle unavailable for a masked colour map");
        _parameter(0x0DE1, 0x8E45, 1); // GL_TEXTURE_SWIZZLE_A = GL_ONE
    }

    /// <summary>Blocks as the card can read them. Any thread.</summary>
    internal void Prepare(Span<byte> blocks, int bc, bool opaque)
    {
        if (!Converts) return;
        if (bc == 7) Bc7ToBc3.Convert(blocks, opaque && !_swizzle);
        else if (bc == 3 && opaque && !_swizzle) Bc7ToBc3.MakeOpaque(blocks);
    }

    public Texture2D Load(GraphicsDevice gd, string path, HdDds dds, int first, bool colorSrgb = true, bool opaque = false)
    {
        _integer(0x8069, out int previous); // GL_TEXTURE_BINDING_2D on current unit
        Texture2D? texture = null;
        try
        {
            // Allocate a compressed placeholder, then redefine each level in its
            // real format. Even staging GPU storage remains compressed.
            texture = Named(() => new Texture2D(gd, Math.Max(1, dds.Width >> first), Math.Max(1, dds.Height >> first), true, SurfaceFormat.Dxt5));
            int id = NameOf(texture);
            _bind(0x0DE1, id);
            if (_error() != 0) throw new InvalidOperationException("GL error before BC upload");
            if (opaque) MakeOpaque();
            using var stream = File.OpenRead(path);
            stream.Position = 148 + Enumerable.Range(0, first).Sum(i => (long)dds.LevelBytes(i));
            for (int i = first; i < dds.Levels; i++)
            {
                byte[] bytes = new byte[dds.LevelBytes(i)]; stream.ReadExactly(bytes);
                Prepare(bytes, dds.Bc, opaque);
                var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    _upload(0x0DE1, i - first, Format(dds.Bc, colorSrgb), Math.Max(1, dds.Width >> i), Math.Max(1, dds.Height >> i), 0, bytes.Length, pinned.AddrOfPinnedObject());
                    if (_error() != 0) throw new InvalidOperationException("GL rejected compressed upload");
                }
                finally { pinned.Free(); }
            }
            return texture;
        }
        catch { texture?.Dispose(); throw; }
        finally { _bind(0x0DE1, previous); }
    }

    /// <summary>MA-020 — a 4x4 texture of zeroes in the format of a real map, for the shader warm-up.</summary>
    public Texture2D Blank(GraphicsDevice gd, int bc, bool colorSrgb)
    {
        _integer(0x8069, out int previous);
        var texture = Named(() => new Texture2D(gd, 4, 4, true, SurfaceFormat.Dxt5));
        var block = GCHandle.Alloc(new byte[16], GCHandleType.Pinned);
        try
        {
            _bind(0x0DE1, NameOf(texture));
            for (int level = 0; level < 3; level++)
                _upload(0x0DE1, level, Format(bc, colorSrgb), 4 >> level, 4 >> level, 0, bc == 4 ? 8 : 16, block.AddrOfPinnedObject());
            return texture;
        }
        finally { block.Free(); _bind(0x0DE1, previous); }
    }

    private uint Format(int bc, bool colorSrgb) => (bc == 7 && !Bptc ? 3 : bc) switch
    {
        7 => colorSrgb ? 0x8E8Du : 0x8E8Cu, 5 => 0x8DBD, 4 => 0x8DBB, 3 => colorSrgb ? 0x8C4Fu : 0x83F3u,
        _ => throw new InvalidDataException("BC format"),
    };

    /// <summary>PW1 — textures filled slice by slice (<see cref="HdMapStream"/>). GL samples
    /// only the finished low mips (GL_TEXTURE_BASE_LEVEL) until a finer level is whole.</summary>
    public sealed class Streamed(HdCompressedUpload gl, GraphicsDevice gd, IReadOnlyList<HdDds> maps,
        IReadOnlyList<int> firstLevels, bool colorSrgb, bool opaque = false) : IHdMapTarget
    {
        public Texture2D[] Textures { get; } = new Texture2D[maps.Count];

        public void Allocate(int map)
        {
            // MonoGame creates and owns the GL name. Its own storage stays 4x4: the real
            // levels are defined below in their final format, so a 4096-texel map does not
            // first allocate a full DXT5 chain. Width/Height of the wrapper are therefore
            // meaningless, and the callers only bind it.
            var dds = maps[map];
            var texture = Textures[map] = gl.Named(() => new Texture2D(gd, 4, 4, true, SurfaceFormat.Dxt5));
            Bound(texture, () =>
            {
                int first = firstLevels[map];
                for (int level = first; level < dds.Levels; level++)
                    gl._upload(0x0DE1, level - first, gl.Format(dds.Bc, colorSrgb), Math.Max(1, dds.Width >> level),
                        Math.Max(1, dds.Height >> level), 0, dds.LevelBytes(level), IntPtr.Zero);
                gl._parameter(0x0DE1, 0x813C, dds.Levels - 1 - first);
                if (opaque) gl.MakeOpaque();
            });
        }

        public void Prepare(in HdSlice slice, byte[] data) => gl.Prepare(data.AsSpan(0, slice.Bytes), maps[slice.Map].Bc, opaque);

        public void Upload(in HdSlice slice, byte[] data)
        {
            var s = slice;
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                Bound(Textures[s.Map], () => gl._uploadPart(0x0DE1, s.Level - firstLevels[s.Map], 0, s.Y, s.Width, s.Height,
                    gl.Format(maps[s.Map].Bc, colorSrgb), s.Bytes, pinned.AddrOfPinnedObject()));
            }
            finally { pinned.Free(); }
        }

        public void SetFinestLevel(int map, int level)
            => Bound(Textures[map], () => gl._parameter(0x0DE1, 0x813C, level - firstLevels[map]));

        private void Bound(Texture2D texture, Action action)
        {
            int id = gl.NameOf(texture);
            gl._integer(0x8069, out int previous);
            try
            {
                // An error left by an earlier pass is not this map's fault.
                for (int i = 0; i < 8 && gl._error() != 0; i++) { }
                gl._bind(0x0DE1, id);
                action();
                if (gl._error() != 0) throw new InvalidOperationException("GL rejected streamed upload");
            }
            finally { gl._bind(0x0DE1, previous); }
        }

        public void Dispose() { foreach (var texture in Textures) texture?.Dispose(); }
    }
}
