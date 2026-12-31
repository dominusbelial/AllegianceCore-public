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
        _skins[key] = new() { Preparing = OneThread.Run("rock skin", () => Prepare(source, texture)) };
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
