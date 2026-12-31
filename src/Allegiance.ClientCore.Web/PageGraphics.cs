using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BR1 — the bridge for block compressed textures on a page. The graphics library is linked into the program, so its functions are
/// called by name. The framework does not tell the number of a texture; numbers are given out in order, so the one between two that are taken
/// just before and after is the texture's.</summary>
public sealed unsafe partial class HdCompressedUpload
{
    private static readonly ConditionalWeakTable<Texture, object> PageNames = [];

    internal static void UseOnPage() => OnPage = static () =>
    {
        try { return new(); }
        catch (NotSupportedException e) { Console.WriteLine($"[graphics] {e.Message}"); return null; }
    };

    private HdCompressedUpload()
    {
        _integer = static (uint name, out int value) => { int got = 0; glGetIntegerv(name, &got); value = got; };
        _bind = static (target, texture) => glBindTexture(target, (uint)texture);
        _upload = static (target, level, format, w, h, border, size, data) => glCompressedTexImage2D(target, level, format, w, h, border, size, (void*)data);
        _uploadPart = static (target, level, x, y, w, h, format, size, data) => glCompressedTexSubImage2D(target, level, x, y, w, h, format, size, (void*)data);
        _parameter = static (target, name, value) => glTexParameteri(target, name, value);
        _error = static () => glGetError();
        _integer(0x821D, out int count);
        for (uint i = 0; i < count; i++) _extensions.Add(Marshal.PtrToStringAnsi((IntPtr)glGetStringi(0x1F03, i)) ?? "");
        // Phones have other formats. There the game keeps the original's pictures.
        if (!_extensions.Contains("GL_EXT_texture_compression_rgtc") || !_extensions.Contains("GL_WEBGL_compressed_texture_s3tc"))
            throw new NotSupportedException("this browser cannot read the new look's textures");
        Bptc = _extensions.Contains("GL_EXT_texture_compression_bptc");
        _swizzle = false;
        _storage = static (target, levels, inside, w, h) => glTexStorage2D(target, levels, inside, w, h);
        _storageTried = true;
        _makeTexture = static (int n, ref uint name) => { uint made; glGenTextures(1, &made); name = made; };
        _dropTexture = static (int n, ref uint name) => { uint gone = name; glDeleteTextures(1, &gone); };
        _makeBuffer = static (int n, ref uint name) => { uint made; glGenBuffers(1, &made); name = made; };
        _dropBuffer = static (int n, ref uint name) => { uint gone = name; glDeleteBuffers(1, &gone); };
        _bindBuffer = static (target, buffer) => glBindBuffer(target, buffer);
        _bufferData = static (target, size, data, usage) => glBufferData(target, (int)size, (void*)data, usage);
        _plain = static (target, level, inside, w, h, border, format, type, data) => glTexImage2D(target, level, inside, w, h, border, format, type, (void*)data);
        _plainPart = static (target, level, x, y, w, h, format, type, data) => glTexSubImage2D(target, level, x, y, w, h, format, type, (void*)data);
        _named = Between;
        _nameOf = static texture => PageNames.TryGetValue(texture, out var name) ? (int)name : throw new NotSupportedException("a texture of another part of the game");
    }

    private Texture Between(Func<Texture> make)
    {
        uint before = 0, after = 0;
        _makeTexture!(1, ref before);
        var texture = make();
        _makeTexture(1, ref after);
        _dropTexture!(1, ref before);
        _dropTexture(1, ref after);
        if (after != before + 2) { texture.Dispose(); throw new NotSupportedException($"the texture's number is unknown ({before}, {after})"); }
        PageNames.Add(texture, (int)before + 1);
        return texture;
    }

    [DllImport("*")] private static extern void glGetIntegerv(uint name, int* value);
    [DllImport("*")] private static extern byte* glGetStringi(uint name, uint index);
    [DllImport("*")] private static extern uint glGetError();
    [DllImport("*")] private static extern void glBindTexture(uint target, uint texture);
    [DllImport("*")] private static extern void glGenTextures(int count, uint* names);
    [DllImport("*")] private static extern void glDeleteTextures(int count, uint* names);
    [DllImport("*")] private static extern void glGenBuffers(int count, uint* names);
    [DllImport("*")] private static extern void glDeleteBuffers(int count, uint* names);
    [DllImport("*")] private static extern void glBindBuffer(uint target, uint buffer);
    [DllImport("*")] private static extern void glBufferData(uint target, int size, void* data, uint usage);
    [DllImport("*")] private static extern void glTexParameteri(uint target, uint name, int value);
    [DllImport("*")] private static extern void glTexStorage2D(uint target, int levels, uint inside, int w, int h);
    [DllImport("*")] private static extern void glTexImage2D(uint target, int level, int inside, int w, int h, int border, uint format, uint type, void* data);
    [DllImport("*")] private static extern void glTexSubImage2D(uint target, int level, int x, int y, int w, int h, uint format, uint type, void* data);
    [DllImport("*")] private static extern void glCompressedTexImage2D(uint target, int level, uint format, int w, int h, int border, int size, void* data);
    [DllImport("*")] private static extern void glCompressedTexSubImage2D(uint target, int level, int x, int y, int w, int h, uint format, int size, void* data);
}
