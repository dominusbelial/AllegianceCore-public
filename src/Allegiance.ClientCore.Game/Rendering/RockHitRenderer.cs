using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>IB1 — draws what hits throw off a rock (<c>visuals.rockHits.look</c> a): stones with the rock's own skin in the sector's light, a
/// little dust in its colour, and a short spray of sparks. Looks only.</summary>
public sealed class RockHitRenderer : IDisposable
{
    private const float Gain = 4f;   // a corner's colour ends at 1, and a dark skin needs more
    private const int MostCorners = 48_000;
    private const int DustPictures = 4;

    private readonly BasicEffect _effect;
    private readonly ParticleBillboardBatcher _batcher;
    private readonly Texture2D[] _dustPictures;
    private readonly List<ParticleBillboard>[] _dust = [.. Enumerable.Range(0, DustPictures).Select(_ => new List<ParticleBillboard>())];
    private readonly List<ParticleBillboardBatcher.AxisQuad> _sparks = [];
    private readonly List<ParticleBillboard> _flashes = [];
    private readonly List<string> _kinds = [];
    private VertexPositionColorTexture[] _corners = new VertexPositionColorTexture[6000];
    private int _used;

    public RockSkins Skins { get; }
    /// <summary>What the last <see cref="Draw"/> did, for proofs.</summary>
    public int LastStones { get; private set; }
    public int LastCorners { get; private set; }

    public RockHitRenderer(GraphicsDevice gd)
    {
        _effect = new BasicEffect(gd) { VertexColorEnabled = true, TextureEnabled = true, LightingEnabled = false, DiffuseColor = new(Gain) };
        _batcher = new ParticleBillboardBatcher(gd);
        _dustPictures = [.. Enumerable.Range(0, DustPictures).Select(i => MakeDust(gd, i))];
        Skins = new RockSkins(gd);
    }

    /// <param name="simple">Low effects: stones and sparks, without grit and dust.</param>
    public void Draw(RockHits hits, Texture2D disc, Vector3 eye, Matrix view, Matrix projection, SectorLighting? sector, bool simple)
    {
        LastStones = LastCorners = 0;
        if (hits.Count == 0) return;
        var light = SectorLightingEffect.Derive(sector ?? new SectorLighting(new(0f, -1f, 0f), new(1f, 1f, 1f), new(0f, 1f, 0f), new(0f, 0f, 0f), new(0.25f, 0.25f, 0.25f)));
        foreach (var list in _dust) list.Clear();
        _sparks.Clear(); _flashes.Clear(); _kinds.Clear();
        for (int i = 0; i < hits.Count; i++)
        {
            string kind = hits[i].Skin;
            if (!_kinds.Contains(kind)) _kinds.Add(kind);
        }

        var gd = _effect.GraphicsDevice;
        (_effect.World, _effect.View, _effect.Projection) = (Matrix.Identity, view, projection);
        foreach (string kind in _kinds)
        {
            var skin = Skins.Of(kind);
            _used = 0;
            // The newest first: past the budget it is the fading ones that go.
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].Skin == kind) Gather(hits[i], (float)(hits.Clock - hits[i].Born), skin, eye, light, simple);
            if (_used == 0) continue;
            (gd.BlendState, gd.DepthStencilState, gd.RasterizerState) = (_batcher.Premultiplied, DepthStencilState.Default, RasterizerState.CullNone);
            gd.SamplerStates[0] = SamplerState.AnisotropicWrap;
            _effect.Texture = skin.Picture;
            _effect.CurrentTechnique.Passes[0].Apply();
            gd.DrawUserPrimitives(PrimitiveType.TriangleList, _corners, 0, _used / 3);
            LastCorners += _used;
        }
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
        for (int i = 0; i < DustPictures; i++)
            if (_dust[i].Count > 0) _batcher.Draw(_dust[i], _dustPictures[i], view, projection, _batcher.Premultiplied);
        if (_sparks.Count > 0) _batcher.DrawAxisQuads(_sparks, disc, view, projection, BlendState.Additive);
        if (_flashes.Count > 0) _batcher.Draw(_flashes, disc, view, projection, BlendState.Additive);
        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
    }

    private static Vector3 LightOn(Vector3 n, in SectorLightingEffect.SectorLightSettings l) =>
        l.Ambient + l.KeyColor * Math.Max(0f, -Vector3.Dot(n, l.KeyDirection)) + l.AltColor * Math.Max(0f, -Vector3.Dot(n, l.AltDirection))
        + (l.ThirdLightEnabled ? l.SkyColor * Math.Max(0f, -Vector3.Dot(n, l.SkyDirection)) : Vector3.Zero);

    private void Gather(in RockHit hit, float age, RockSkins.Skin skin, Vector3 eye, in SectorLightingEffect.SectorLightSettings light, bool simple)
    {
        uint s = EnhancedVfx.Hash(hit.Seed) | 1u;
        float size = MathF.Pow(hit.Force, 0.6f), many = MathF.Pow(hit.Force, 0.7f), fast = MathF.Pow(hit.Force, 0.3f);
        var n = hit.Normal;
        var from = hit.At - eye;
        float away = from.Length(), least = RockHitShape.TooSmall * away;
        var fresh = skin.Fresh;
        var side = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.Y) < 0.9f ? Vector3.Up : Vector3.UnitX));
        var other = Vector3.Cross(n, side);
        Vector3 Way(ref uint r, float wide)
        {
            float a = MathHelper.TwoPi * EnhancedVfx.Rand01(ref r), w = wide * MathF.Sqrt(EnhancedVfx.Rand01(ref r));
            return Vector3.Normalize(n + (side * MathF.Cos(a) + other * MathF.Sin(a)) * w);
        }

        int stones = (int)(RockHitShape.Stones * many * hit.Share + 0.5f);
        int large = (int)(hit.Force * hit.Share);   // a strong hit always breaks off a few
        // From here even the largest is under a pixel.
        if (RockHitShape.StoneHalf * 1.5f * size > least)
            for (int i = 0; i < (simple ? stones : stones * 3); i++)
            {
                bool grit = i >= stones;
                float r = EnhancedVfx.Rand01(ref s), big = grit ? 0f : i < large ? 0.55f + 0.45f * r : r * r * r;   // many small ones, a few large, and grit
                float half = grit ? RockHitShape.StoneHalf * MathF.Sqrt(size) * (0.10f + 0.16f * r) : RockHitShape.StoneHalf * MathF.Pow(size, 0.8f) * (0.35f + 1.15f * big);
                float life = RockHitShape.StoneLife * (0.6f + 0.4f * EnhancedVfx.Rand01(ref s));
                var way = Way(ref s, 1.5f) * (RockHitShape.StoneSpeed * fast * (1.25f - 0.75f * big) * (0.35f + 0.9f * EnhancedVfx.Rand01(ref s)));
                var axis = Vector3.Normalize(new(EnhancedVfx.Rand01(ref s) - 0.5f, EnhancedVfx.Rand01(ref s) - 0.5f, EnhancedVfx.Rand01(ref s) - 0.499f));
                float turn = (3f + 9f * EnhancedVfx.Rand01(ref s)) * age, tone = 0.8f + 0.45f * EnhancedVfx.Rand01(ref s);
                int shape = (int)(EnhancedVfx.Hash(s) % RockHitShape.Shapes);
                if (age >= life || half < least) continue;
                var body = (grit ? RockHitShape.Grit : RockHitShape.Stone)[shape];
                if (!Room(body.At.Length)) break;
                float shown = Math.Min(1f, (1f - age / life) / 0.35f);
                var spin = Matrix.CreateFromAxisAngle(axis, turn);
                var at = from + n * (0.4f * half) + way * ((1f - MathF.Exp(-0.8f * age)) / 0.8f);
                var paint = fresh / skin.Mean * (tone * shown / Gain);
                var shift = new Vector2(0.37f, 0.61f) * (i + shape);
                for (int k = 0; k < body.At.Length; k += 3)
                {
                    var c = paint * LightOn(Vector3.TransformNormal(body.Normal[k], spin), light);
                    var colour = new Color(c.X, c.Y, c.Z, shown);
                    for (int j = k; j < k + 3; j++)
                        _corners[_used++] = new(at + Vector3.TransformNormal(body.At[j], spin) * half, colour, shift + body.Place[j]);
                }
                LastStones++;
            }

        s = EnhancedVfx.Hash(hit.Seed ^ 0x2f1bu) | 1u;
        if (!simple)
        {
            // Fine dust of the rock's own colour, a little paler, that slows down and thins out.
            var powder = Vector3.Lerp(fresh, new(0.5f), 0.25f) * (0.4f * LightOn(n, light) + 0.6f * (light.Ambient + light.KeyColor * 0.6f));
            for (int i = 0, count = (int)(RockHitShape.Dust * MathF.Sqrt(many) * MathF.Sqrt(hit.Share) + 0.5f); i < count; i++)
            {
                float life = (0.6f + 0.4f * EnhancedVfx.Rand01(ref s)) * fast, reach = EnhancedVfx.Rand01(ref s);
                var way = Way(ref s, 0.9f) * (26f * fast * (0.25f + reach));
                float angle = MathHelper.TwoPi * EnhancedVfx.Rand01(ref s), tone = 0.85f + 0.3f * EnhancedVfx.Rand01(ref s);
                uint pick = EnhancedVfx.Hash(s) % DustPictures;
                if (age >= life) continue;
                float local = age / life, slow = (1f - MathF.Exp(-3f * age)) / 3f;
                float half = (2f + 6f * MathF.Sqrt(local) * (0.6f + 0.5f * reach)) * size;
                if (half < least) continue;
                float a = 0.34f * (1f - local) * (1f - local) * Math.Min(1f, age / 0.04f);
                var c = powder * (tone * a);
                _dust[pick].Add(new(from + n * (0.6f * half) + way * slow, half, new Color(c.X, c.Y, c.Z, a), angle + local * (reach - 0.5f)));
            }
        }

        for (int i = 0, count = (int)(RockHitShape.Sparks * many * hit.Share + 0.5f); i < count; i++)
        {
            float life = 0.25f + 0.45f * EnhancedVfx.Rand01(ref s);
            var way = Way(ref s, 1.3f); float speed = (30f + 90f * EnhancedVfx.Rand01(ref s)) * fast;
            if (age >= life) continue;
            float local = age / life, slow = (1f - MathF.Exp(-3f * age)) / 3f, length = Math.Max(0.5f, speed * MathF.Exp(-3f * age) * 0.03f);
            if (length < least) continue;
            var at = from + way * (speed * slow);
            var across = Vector3.Cross(way, at);
            if (across.LengthSquared() < 1e-6f) continue;
            var c = WreckPieces.Glow(1f - 0.8f * local) * (1f - local);
            _sparks.Add(new(at, way * length, Vector3.Normalize(across) * 0.22f * size, new Color(c.X, c.Y, c.Z, 1f)));
        }
        if (age < 0.14f)
        {
            var c = new Vector3(1f, 0.72f, 0.38f) * (1f - age / 0.14f);
            _flashes.Add(new(from + n * 1.5f, (3.5f + 25f * age) * size, new Color(c.X, c.Y, c.Z, 1f), 0f));
        }
    }

    private bool Room(int corners)
    {
        if (_used + corners <= _corners.Length) return true;
        if (_corners.Length >= MostCorners) return false;
        Array.Resize(ref _corners, Math.Min(MostCorners, _corners.Length * 2));
        return _used + corners <= _corners.Length;
    }

    /// <summary>A torn puff of powder: noise in five sizes that thins out to the edge, a little finer than smoke.</summary>
    private static Texture2D MakeDust(GraphicsDevice gd, int which)
    {
        const int size = 128;
        static float Dot(int x, int y, uint seed) => (EnhancedVfx.Hash((uint)(x * 73856093) ^ (uint)(y * 19349663) ^ seed) & 0xFFFF) / 65535f;
        static float Smooth(float x, float y, uint seed)
        {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            float fx = x - ix, fy = y - iy; fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            return MathHelper.Lerp(MathHelper.Lerp(Dot(ix, iy, seed), Dot(ix + 1, iy, seed), fx), MathHelper.Lerp(Dot(ix, iy + 1, seed), Dot(ix + 1, iy + 1, seed), fx), fy);
        }
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f, noise = 0f, weight = 0f;
                for (int o = 0; o < 5; o++) { float k = 1.6f * (1 << o), w = MathF.Pow(0.62f, o); noise += w * Smooth((u + 3f) * k, (v + 3f) * k, (uint)(which * 131 + o * 17 + 1)); weight += w; }
                noise /= weight;
                float r = MathF.Sqrt(u * u + v * v), a = MathHelper.Clamp((0.86f - r - 0.9f * (noise - 0.5f)) / 0.8f, 0f, 1f);
                a = a * a * (3f - 2f * a) * MathHelper.Clamp(0.35f + 1.9f * (noise - 0.3f), 0f, 1f) * MathHelper.Clamp((1f - r) * 6f, 0f, 1f);
                float light = MathHelper.Clamp(0.72f + 0.9f * (noise - 0.5f), 0.4f, 1f) * a;
                px[y * size + x] = new Color(light, light, light, a);
            }
        var tex = new Texture2D(gd, size, size);
        tex.SetData(px);
        return tex;
    }

    public void Dispose()
    {
        Skins.Dispose(); _effect.Dispose(); _batcher.Dispose();
        foreach (var t in _dustPictures) t.Dispose();
    }
}
