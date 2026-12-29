using System.Diagnostics;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BR1 — a sky picture (2048 x 2048) made ready over several frames. A page has no second thread for it, and in one go it
/// stops the picture for about 0.15 s. The pixels are the same as from <see cref="MdlTextureDecoder"/> with the sky's colour key.</summary>
internal sealed class SlicedSkyTexture : IDisposable
{
    private const int Rows = 32;
    private static uint[]? _colours;
    private readonly byte[] _file;
    private readonly int _width, _height, _pitch, _offset;
    private readonly uint[] _pixels;
    private int _row;
    private Texture2D? _texture;

    private SlicedSkyTexture(GraphicsDevice device, byte[] file, int width, int height, int pitch, int offset)
    {
        (_file, _width, _height, _pitch, _offset) = (file, width, height, pitch, offset);
        _pixels = new uint[width * Rows];
        _texture = new(device, width, height, false, SurfaceFormat.Color);
    }

    /// <summary>Null when the file is missing or in another layout: the ordinary way then handles it.</summary>
    public static SlicedSkyTexture? Open(GraphicsDevice device, IAssetSource assets, string stem)
    {
        if (!assets.Exists(stem + ".mdl")) return null;
        var file = AssetSources.ReadAllBytes(assets, stem + ".mdl");
        try { return MdlTextureDecoder.TryRgb565Rows(file, out int w, out int h, out int pitch, out int offset) ? new(device, file, w, h, pitch, offset) : null; }
        catch (InvalidDataException) { return null; }   // a text stub that names a PNG
    }

    /// <summary>Goes on for about this long; the finished picture belongs to the caller.</summary>
    public Texture2D? Step(double milliseconds)
    {
        var colours = _colours ??= MdlTextureDecoder.KeyedColours(10);
        long start = Stopwatch.GetTimestamp();
        do
        {
            int rows = Math.Min(Rows, _height - _row);
            for (int y = 0; y < rows; y++)
            {
                var from = MemoryMarshal.Cast<byte, ushort>(_file.AsSpan(_offset + (_row + y) * _pitch, _width * 2));
                var to = _pixels.AsSpan(y * _width, _width);
                for (int x = 0; x < from.Length; x++) to[x] = colours[from[x]];
            }
            _texture!.SetData(0, new Rectangle(0, _row, _width, rows), _pixels, 0, rows * _width);
            _row += rows;
            if (_row == _height) { var done = _texture; _texture = null; return done; }
        }
        while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < milliseconds);
        return null;
    }

    public void Dispose() => _texture?.Dispose();
}
