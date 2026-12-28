using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One occlusion test to submit: the result slot it uses and the sample it tests.</summary>
public readonly record struct FlareQueryRequest(int Slot, FlareSample Sample);

/// <summary>The GPU half of the async flare occlusion test (faked in the unit tests).
/// Neither method may wait for the GPU.</summary>
public interface IFlareDepthQueries
{
    /// <summary>Number of result slots, i.e. tests that can be in flight at once.</summary>
    int Capacity { get; }

    /// <summary>Submit the tests against the linear-depth target as it stands now.
    /// False when there is no depth target (nothing was submitted).</summary>
    bool Issue(IReadOnlyList<FlareQueryRequest> batch);

    /// <summary>Poll a submitted slot. False while the GPU has not finished it.</summary>
    bool TryGetResult(int slot, out bool sceneNearer);
}

/// <summary>
/// FO1 — runs the flare depth comparison ON the GPU and returns the one-bit answer
/// through a hardware occlusion query, so no pixel is ever copied to the CPU.
///
/// <para>Two tiny passes use shaders the game already has: (1) <c>SoftParticle.fx</c>
/// compares the wanted depth texel with the aleph's threshold and writes 0 (scene
/// nearer) or 1 to one texel of a <see cref="Capacity"/>×1 strip; (2) the stock
/// <see cref="AlphaTestEffect"/> draws one pixel inside an <see cref="OcclusionQuery"/>
/// and keeps it only when that texel is 0. <see cref="OcclusionQuery.IsComplete"/>
/// reads GL_QUERY_RESULT_AVAILABLE, which does not wait.</para>
///
/// <para>A query was chosen over a pixel-buffer readback because glReadPixels into a
/// PBO may still take a synchronous CPU path inside the driver.</para>
///
/// <para>Every failure reads as "visible": the strip clears to white and a pixel must
/// be DRAWN to report occlusion. The render target is left changed; the caller binds
/// its own next (the linear-depth pass follows immediately).</para>
/// </summary>
public sealed class FlareDepthQueries : IFlareDepthQueries, IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly Effect _compare;            // borrowed SoftParticle.fx
    private readonly Func<Texture2D?> _depth;
    private readonly AlphaTestEffect _count;
    private readonly RenderTarget2D _strip;
    private readonly RenderTarget2D _sink;
    private readonly Texture2D _white;
    private readonly OcclusionQuery[] _queries;
    private readonly VertexPositionColorTexture[] _triangle = new VertexPositionColorTexture[3];

    private FlareDepthQueries(GraphicsDevice gd, Effect compare, Func<Texture2D?> depth, int capacity)
    {
        _gd = gd;
        _compare = compare;
        _depth = depth;
        Capacity = capacity;
        _queries = new OcclusionQuery[capacity];
        for (int i = 0; i < capacity; i++) _queries[i] = new OcclusionQuery(gd);
        _strip = new RenderTarget2D(gd, capacity, 1, false, SurfaceFormat.Color, DepthFormat.None);
        _sink = new RenderTarget2D(gd, 1, 1, false, SurfaceFormat.Color, DepthFormat.None);
        _white = new Texture2D(gd, 1, 1);
        _white.SetData(new[] { Color.White });
        _count = new AlphaTestEffect(gd)
        {
            World = Matrix.Identity, View = Matrix.Identity, Projection = Matrix.Identity,
            AlphaFunction = CompareFunction.Less, ReferenceAlpha = 128, Texture = _strip,
        };
    }

    /// <inheritdoc/>
    public int Capacity { get; }

    /// <summary>Create the tester and draw one throwaway test, so the driver's
    /// first-use shader compile happens while loading, not inside a pulse. Null (with
    /// the reason) when the device cannot do it.</summary>
    /// <param name="softParticle">The loaded SoftParticle.fx; borrowed, not disposed.</param>
    public static FlareDepthQueries? TryCreate(GraphicsDevice gd, Effect? softParticle,
        Func<Texture2D?> depth, out string? reason, int capacity = 16)
    {
        reason = null;
        if (softParticle is null) reason = "SoftParticle.fx is not loaded";
        // MonoGame asks for GL_SAMPLES_PASSED, which OpenGL ES and WebGL do not have.
        else if (!HostPlatform.HasDesktopLibraries) reason = "no sample-count queries on OpenGL ES";
        if (reason is not null) return null;
        FlareDepthQueries? made = null;
        try
        {
            made = new FlareDepthQueries(gd, softParticle!, depth, capacity);
            made.Submit(made._white, new[] { new FlareQueryRequest(0, new FlareSample(0, 0, 0, 0.5f)) });
            gd.SetRenderTarget(null);
            return made;
        }
        catch (Exception exception)
        {
            made?.Dispose();
            gd.SetRenderTarget(null);
            reason = $"{exception.GetType().Name}: {exception.Message}";
            return null;
        }
    }

    /// <inheritdoc/>
    public bool Issue(IReadOnlyList<FlareQueryRequest> batch)
    {
        if (_depth() is not { IsDisposed: false } depth) return false;
        Submit(depth, batch);
        return true;
    }

    /// <inheritdoc/>
    public bool TryGetResult(int slot, out bool sceneNearer)
    {
        sceneNearer = false;
        var query = _queries[slot];
        if (!query.IsComplete) return false;
        sceneNearer = query.PixelCount > 0;
        return true;
    }

    private void Submit(Texture2D depth, IReadOnlyList<FlareQueryRequest> batch)
    {
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.None;
        _gd.RasterizerState = RasterizerState.CullNone;

        // Pass 1 — compare. Clamp: a sample queued before a resize stays in bounds.
        _gd.SetRenderTarget(_strip);
        _gd.Clear(Color.White);
        var p = _compare.Parameters;
        p["WorldViewProj"].SetValue(Matrix.Identity);
        p["Near"].SetValue(0f);
        p["InvRange"].SetValue(1f);
        p["SoftnessInv"].SetValue(1e7f);         // a step: 0 = scene nearer, 1 = not
        p["Texture"].SetValue(_white);
        p["DepthTexture"].SetValue(depth);
        _compare.CurrentTechnique = _compare.Techniques["SoftParticle"];
        FillTriangle(Vector2.Zero);
        for (int i = 0; i < batch.Count; i++)
        {
            var (slot, s) = batch[i];
            // The shader samples at (window pixel centre × InvViewportSize). The pixel
            // is (slot+0.5, 0.5), so this scale lands on the wanted texel's centre.
            float u = (Math.Min(s.X, depth.Width - 1) + 0.5f) / depth.Width;
            float v = (Math.Min(s.Y, depth.Height - 1) + 0.5f) / depth.Height;
            p["InvViewportSize"].SetValue(new Vector2(u / (slot + 0.5f), v / 0.5f));
            // View depth = the P585 threshold for every vertex. It goes in all three
            // columns: only one survives compilation, and the shipped GL bytecode is
            // fed the X column where the source says Z (see FLARE_OCCLUSION_ASYNC_FO1.md).
            float threshold = s.AlephNorm - FlareOcclusionProbe.OcclusionMargin;
            var worldView = new Matrix { M41 = -threshold, M42 = -threshold, M43 = -threshold, M44 = 1f };
            p["WorldView"].SetValue(worldView);
            _gd.Viewport = new Viewport(slot, 0, 1, 1);
            _compare.CurrentTechnique.Passes[0].Apply();
            _gd.DrawUserPrimitives(PrimitiveType.TriangleList, _triangle, 0, 1);
        }
        DepthTextureBinding.UnbindDepth(_gd, depth);

        // Pass 2 — count: one pixel, kept only when the texel says "scene nearer".
        _gd.SetRenderTarget(_sink);
        for (int i = 0; i < batch.Count; i++)
        {
            int slot = batch[i].Slot;
            FillTriangle(new Vector2((slot + 0.5f) / Capacity, 0.5f));
            _count.CurrentTechnique.Passes[0].Apply();
            _gd.SamplerStates[0] = SamplerState.PointClamp;
            _queries[slot].Begin();
            _gd.DrawUserPrimitives(PrimitiveType.TriangleList, _triangle, 0, 1);
            _queries[slot].End();
        }
        DepthTextureBinding.UnbindDepth(_gd, _strip);

        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    // One triangle larger than the viewport, with a constant texture coordinate.
    private void FillTriangle(Vector2 uv)
    {
        _triangle[0] = new VertexPositionColorTexture(new Vector3(-4f, -4f, 0.5f), Color.White, uv);
        _triangle[1] = new VertexPositionColorTexture(new Vector3(12f, -4f, 0.5f), Color.White, uv);
        _triangle[2] = new VertexPositionColorTexture(new Vector3(-4f, 12f, 0.5f), Color.White, uv);
    }

    public void Dispose()
    {
        foreach (var query in _queries) query?.Dispose();
        _count.Dispose();
        _strip.Dispose();
        _sink.Dispose();
        _white.Dispose();
    }
}
