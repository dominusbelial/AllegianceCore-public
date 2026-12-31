using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Brings fire or smoke drawn in a small picture back to the full one along the edges of the ships in front of it
/// (<c>Shaders/SmokeUpscale.fx</c>).</summary>
internal static class SmokeUpscale
{
    public const string ShaderPath = "Content/Shaders/SmokeUpscale.ogl.mgfxo";

    /// <summary>The effect, or null when it lacks a parameter.</summary>
    public static Effect? Usable(Effect? effect) => effect?.Parameters["LowSize"] is not null && effect.Parameters["DepthTexture"] is not null
        && effect.Parameters["SoftnessInv"] is not null ? effect : null;

    /// <param name="covered">the part that is drawn on, in clip space: left, bottom, right, top</param>
    public static void Draw(SpriteBatch batch, Effect effect, Texture2D low, SoftParticleContext soft, BlendState blend, Vector4 covered)
    {
        var viewport = batch.GraphicsDevice.Viewport;
        int width = low.Width, height = low.Height;
        int x0 = Math.Clamp((int)MathF.Floor((covered.X + 1f) / 2f * width) - 1, 0, width), x1 = Math.Clamp((int)MathF.Ceiling((covered.Z + 1f) / 2f * width) + 1, 0, width);
        int y0 = Math.Clamp((int)MathF.Floor((1f - covered.W) / 2f * height) - 1, 0, height), y1 = Math.Clamp((int)MathF.Ceiling((1f - covered.Y) / 2f * height) + 1, 0, height);
        if (x1 <= x0 || y1 <= y0) return;
        effect.Parameters["LowSize"].SetValue(new Vector2(width, height));
        effect.Parameters["SoftnessInv"].SetValue(1f / MathF.Max(1e-6f, soft.SoftnessNormalized));
        effect.Parameters["DepthTexture"].SetValue(soft.Depth);
        batch.Begin(SpriteSortMode.Immediate, blend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, effect);
        float sx = viewport.Width / (float)width, sy = viewport.Height / (float)height;
        batch.Draw(low, new Vector2(x0 * sx, y0 * sy), new Rectangle(x0, y0, x1 - x0, y1 - y0), Color.White, 0f, Vector2.Zero, new Vector2(sx, sy), SpriteEffects.None, 0f);
        batch.End();
        // What is drawn next (debris, sparks) takes the sampler it finds.
        batch.GraphicsDevice.SamplerStates[0] = SamplerState.LinearClamp;
    }
}
