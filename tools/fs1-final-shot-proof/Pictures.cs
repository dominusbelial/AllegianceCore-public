using System.Buffers.Binary;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

/// <summary>A film without ffmpeg: every picture a JPEG in an AVI file, which common players open.</summary>
internal sealed class JpegFilm(string path, int width, int height, int perSecond) : IDisposable
{
    private readonly FileStream _file = File.Create(path);
    private readonly List<(int At, int Size)> _index = [];
    private const int Head = 224;   // everything before the first picture

    public void Add(byte[] jpeg, int times)
    {
        if (_file.Length == 0) _file.Write(new byte[Head]);
        for (; times > 0; times--)
        {
            _index.Add(((int)_file.Position - Head + 4, jpeg.Length));
            Chunk("00dc", jpeg);
        }
    }

    private void Chunk(string name, ReadOnlySpan<byte> data)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, data.Length);
        _file.Write(Encoding.ASCII.GetBytes(name)); _file.Write(size); _file.Write(data);
        if (data.Length % 2 == 1) _file.WriteByte(0);
    }

    private static byte[] Numbers(params int[] values) { var b = new byte[values.Length * 4]; Buffer.BlockCopy(values, 0, b, 0, b.Length); return b; }

    public void Dispose()
    {
        if (_file.Length > 0)
        {
            int end = (int)_file.Position, frames = _index.Count, largest = _index.Max(i => i.Size), dc = BitConverter.ToInt32("00dc"u8), jpg = BitConverter.ToInt32("MJPG"u8);
            Chunk("idx1", Numbers([.. _index.SelectMany(i => new[] { dc, 0x10, i.At, i.Size })]));
            int all = (int)_file.Length;
            _file.Position = 0;
            void Text(string s) => _file.Write(Encoding.ASCII.GetBytes(s));
            Text("RIFF"); _file.Write(Numbers(all - 8)); Text("AVI ");
            Text("LIST"); _file.Write(Numbers(192)); Text("hdrl");
            Chunk("avih", Numbers(1_000_000 / perSecond, largest * perSecond, 0, 0x10, frames, 0, 1, largest, width, height, 0, 0, 0, 0));
            Text("LIST"); _file.Write(Numbers(116)); Text("strl");
            Chunk("strh", Numbers(BitConverter.ToInt32("vids"u8), jpg, 0, 0, 0, 1, perSecond, 0, frames, largest, -1, 0, 0, width | height << 16));
            Chunk("strf", Numbers(40, width, height, 1 | 24 << 16, jpg, width * height * 3, 0, 0, 0, 0));
            Text("LIST"); _file.Write(Numbers(end - Head + 4)); Text("movi");
            if (_file.Position != Head) throw new InvalidOperationException($"head is {_file.Position}");
        }
        _file.Dispose();
    }
}

/// <summary>Twelve moments of the film on one picture, half size.</summary>
internal sealed class Sheet(int width, int height)
{
    private static readonly double[] Moments = [-6, -3, -1.5, -0.7, -0.2, 0.05, 0.2, 0.5, 0.9, 1.5, 2.6, 4.2];
    private const int Across = 3;
    private readonly int _w = width / 2, _h = height / 2;
    private readonly Color[] _all = new Color[width / 2 * Across * (height / 2) * ((Moments.Length + Across - 1) / Across)];
    private int _next;

    public void See(double time, byte[] rgba)
    {
        while (_next < Moments.Length && time >= Moments[_next])
        {
            int left = _next % Across * _w, top = _next / Across * _h;
            for (int y = 0; y < _h; y++)
                for (int x = 0; x < _w; x++)
                {
                    int at = (y * 2 * width + x * 2) * 4;
                    _all[(top + y) * _w * Across + left + x] = new Color((int)rgba[at], rgba[at + 1], rgba[at + 2]);
                }
            _next++;
        }
    }

    public void Save(GraphicsDevice device, string path)
    {
        using var texture = new Texture2D(device, _w * Across, _all.Length / (_w * Across));
        texture.SetData(_all);
        using var file = File.Create(path);
        texture.SaveAsPng(file, texture.Width, texture.Height);
    }
}
