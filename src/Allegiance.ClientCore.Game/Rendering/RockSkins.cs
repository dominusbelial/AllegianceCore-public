using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>IB1 — the skins of the rocks for the stones broken off them, at most 512 pixels wide. Read and prepared on a worker the first time a
/// rock of that kind is hit; until then, and for a rock without a readable texture, the stones are plain grey.</summary>
public sealed class RockSkins(GraphicsDevice gd) : IDisposable
{
    private const int Widest = 512, MostBytes = 2048 * 2048 * 4;
    private readonly Dictionary<string, Skin> _skins = new(StringComparer.OrdinalIgnoreCase);
    private readonly Skin _plain = new() { Picture = White(gd), Mean = Vector3.One };

    public sealed class Skin
    {
        internal Task<(List<Rgba32[]> Levels, int Width, int Height, Vector3 Mean)>? Preparing;
        public Texture2D? Picture { get; internal set; }
        public Vector3 Mean { get; internal set; }
        public Vector3 Fresh => RockHitShape.Fresh(Mean == Vector3.One ? new(0.42f, 0.40f, 0.38f) : Mean);
    }

    private static Texture2D White(GraphicsDevice gd) { var t = new Texture2D(gd, 1, 1); t.SetData([Color.White]); return t; }

    public void Request(string key, IAssetSource source, string texture)
    {
        if (_skins.ContainsKey(key)) return;
        if (ContentFiles.ComesInPacks) { RequestReady(key, texture); return; }
        _skins[key] = new() { Preparing = OneThread.Run("rock skin", () => Prepare(source, texture)) };
    }

    /// <summary>BR1 — where a page finds a skin made ahead (<see cref="WriteReady"/>); making one holds its picture for a seventh of a second.</summary>
    internal static string ReadyPath(string texture) => $"remodel/{texture.ToLowerInvariant()}.skin";

    private void RequestReady(string key, string texture)
    {
        string path = ReadyPath(texture);
        if (!File.Exists("Content/" + path)) { _skins[key] = new(); return; }   // grey stones
        if (!ContentFiles.Here(path)) return;
        try { using var from = ContentFiles.Open("Content/" + path); _skins[key] = new() { Preparing = Task.FromResult(ReadReady(from)) }; }
        catch (Exception e) { _skins[key] = new() { Preparing = Task.FromException<(List<Rgba32[]>, int, int, Vector3)>(e) }; }
        ContentFiles.LetGo(path);
    }

    internal static void WriteReady(Stream to, IAssetSource source, string texture)
    {
        var (levels, width, height, mean) = Prepare(source, texture);
        using var w = new BinaryWriter(to, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(width); w.Write(height); w.Write(mean.X); w.Write(mean.Y); w.Write(mean.Z); w.Write(levels.Count);
        foreach (var level in levels) { w.Write(level.Length); w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(level.AsSpan())); }
    }

    internal static (List<Rgba32[]> Levels, int Width, int Height, Vector3 Mean) ReadReady(Stream from)
    {
        using var r = new BinaryReader(from, System.Text.Encoding.UTF8, leaveOpen: true);
        int width = r.ReadInt32(), height = r.ReadInt32();
        var mean = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        var levels = new List<Rgba32[]>();
        for (int left = r.ReadInt32(); left > 0; left--)
        {
            var level = new Rgba32[r.ReadInt32()];
            from.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(level.AsSpan()));
            levels.Add(level);
        }
        return (levels, width, height, mean);
    }

    public Skin Of(string key)
    {
        if (!_skins.TryGetValue(key, out var skin)) return _plain;
        if (skin.Preparing is { IsCompleted: true } done)
        {
            skin.Preparing = null;
            if (done.IsCompletedSuccessfully)
            {
                var (levels, width, height, mean) = done.GetAwaiter().GetResult();
                var picture = new Texture2D(gd, width, height, true, SurfaceFormat.Color);
                for (int i = 0; i < levels.Count; i++) picture.SetData(i, null, levels[i], 0, levels[i].Length);
                (skin.Picture, skin.Mean) = (picture, mean);
            }
            else Console.WriteLine($"[rock-hits] no skin for '{key}' ({done.Exception?.GetBaseException().Message}); its stones are grey");
        }
        return skin.Picture is null ? _plain : skin;
    }

    internal static (List<Rgba32[]> Levels, int Width, int Height, Vector3 Mean) Prepare(IAssetSource source, string texture)
    {
        byte[] bytes = AssetSources.ReadAllBytes(source, texture + ".mdl");
        if (NativeStationTexture.ImportedImagePath(bytes) is not null) throw new InvalidDataException("not a binary texture");
        var read = MdlTextureDecoder.Decode(bytes, flipVertical: false, MostBytes);
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Rgba32>(read.Rgba.AsSpan(0, read.ByteCount)).ToArray();
        int width = read.Width, height = read.Height;
        while (Math.Max(width, height) > Widest)
        {
            pixels = MipmapChain.Downsample(pixels, width, height);
            MipmapChain.NextLevelSize(width, height, out width, out height);
        }
        var mean = RockHitShape.Soften(pixels);
        var levels = new List<Rgba32[]> { pixels };
        for (int w = width, h = height, count = MipmapChain.LevelCount(width, height); levels.Count < count; MipmapChain.NextLevelSize(w, h, out w, out h))
            levels.Add(MipmapChain.Downsample(levels[^1], w, h));
        return (levels, width, height, mean);
    }

    public void Dispose()
    {
        foreach (var skin in _skins.Values) skin.Picture?.Dispose();
        _skins.Clear();
        _plain.Picture?.Dispose();
    }
}
