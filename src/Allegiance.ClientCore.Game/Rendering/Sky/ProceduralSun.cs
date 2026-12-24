using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK1's simple sun: a disc and a small glow in the sector's light colour, at the direction that lights the hulls.
/// It is what the procedural sky shows while <c>visuals.space.sun</c> is off; with it on, <see cref="SunRenderer"/> takes both
/// draw slots and nothing of this one is drawn. It never uses the native flare pictures.
/// </summary>
internal sealed class ProceduralSun(GraphicsDevice gd, SkyEffect effect) : IDisposable
{
    /// <summary>Half the width of the disc, in degrees. The glow is <see cref="GlowDegrees"/>.</summary>
    public const float DiscDegrees = 0.55f, GlowDegrees = 5f;
    private readonly Texture2D _disc = ProceduralSkyRenderer.RadialTexture(gd, 64, r => Math.Clamp((0.94f - r) * 14f, 0f, 1f));
    private readonly Texture2D _glow = ProceduralSkyRenderer.RadialTexture(gd, 128, r => 0.42f * MathF.Pow(MathF.Max(0f, 1f - r), 3f));
    private readonly VertexPositionColorTexture[] _quad = new VertexPositionColorTexture[4];

    // Nearly white in the middle, as every bright source looks.
    public void DrawDisc(SkyDraw sky) => Draw(sky, _disc, DiscDegrees, 0.75f, 1f);
    public void DrawGlow(SkyDraw sky) => Draw(sky, _glow, GlowDegrees, 0.15f, sky.SunSeen);

    private void Draw(in SkyDraw sky, Texture2D texture, float degrees, float white, float seen)
    {
        if (!sky.Look.HasSun || seen <= 0f) return;
        var toward = new Vector3(sky.Look.SunDirection.X, sky.Look.SunDirection.Y, sky.Look.SunDirection.Z);
        var side = Vector3.Normalize(Vector3.Cross(Math.Abs(toward.Z) > 0.9f ? Vector3.UnitX : Vector3.UnitZ, toward));
        var top = Vector3.Cross(toward, side);
        var c = System.Numerics.Vector3.SquareRoot(sky.Look.SunColour);
        var colour = new Color(Vector3.Lerp(new Vector3(c.X, c.Y, c.Z), Vector3.One, white));
        float half = MathF.Tan(MathHelper.ToRadians(degrees));
        for (int i = 0; i < 4; i++)
        {
            int u = i & 1, v = i >> 1;
            _quad[i] = new((toward + side * ((2 * u - 1) * half) + top * ((2 * v - 1) * half)) * 5000f, colour, new Vector2(u, v));
        }
        gd.BlendState = BlendState.Additive;
        gd.SamplerStates[0] = SamplerState.LinearClamp;
        effect.Prepare(texture, new Vector3(seen), sky.View, sky.Projection, Matrix.Identity).CurrentTechnique.Passes[0].Apply();
        gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, _quad, 0, 2);
    }

    public void Dispose() { _disc.Dispose(); _glow.Dispose(); }
}
