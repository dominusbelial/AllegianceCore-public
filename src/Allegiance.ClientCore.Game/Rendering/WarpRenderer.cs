using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.ClientCore.MonoGame.Assets;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// Draws the shared textured warp vortex mesh once per warp instance (P562 —
/// the native <c>AlephGeo</c> art pass). The P242/P258 procedural hourglass
/// silhouette is kept (double horn, per Domingo's explicit scope), but it is
/// now TEXTURED with the original game's flowing <c>alephbmp</c> vortex and
/// driven by native's animated UVs instead of a rigid whole-mesh spin — the
/// "water draining" look.
/// <para>WL1 — the <c>classic</c> look is now the original's single funnel, at the warp's own radius and with the star on its tip.
/// The double horn stays only with <c>aleph.glimpse</c>, whose view of the next sector needs the room.</para>
/// <para>AL2 — all of this is the <c>classic</c> look. The default is look a, drawn by <see cref="AlephLookRenderer"/> or
/// <see cref="AlephLookSimple"/> with the same star core.</para>
/// </summary>
/// <remarks>
/// <para><b>Funnel (textured).</b> A shared double-horn mesh (built per LOD
/// tier by <see cref="WarpMeshFactory"/>) whose per-vertex colour is native's
/// <c>2r(1−r)</c> brightness band (dark pinch &amp; rim, bright mid-band) and
/// whose per-vertex UVs are native's spiral twist, with the inward
/// <c>v</c>-flow recomputed every frame (<see cref="WarpMeshFactory.FlowV"/>).
/// A <see cref="BasicEffect"/> with <c>TextureEnabled</c> +
/// <c>VertexColorEnabled</c> (Gouraud) modulates the per-warp
/// <c>textureName + "bmp"</c> texture by the vertex brightness under the same
/// additive blend / cull-none / no-Z-write state native uses
/// (<c>alephgeo.cpp:215-230</c>). No rigid whole-mesh rotation — the flow is
/// entirely from the animated UVs, exactly as native.</para>
/// <para><b>Star core.</b> Two counter-rotating <c>f02bmp</c> star decals at
/// the pinch (native's <c>Render :190-208</c>, rates <c>+0.25</c> and
/// <c>−0.375</c> rad/s), scaled to <c>0.1 ×</c> the aleph's world rim radius
/// (alephgeo.cpp:160), swelled with 8 pulses on a pending bomb
/// (<see cref="WarpVortex.StarScale"/>). Falls back to the shared soft sprite
/// if the artwork is missing (never invisible).</para>
/// <para><b>Transit swell.</b> <see cref="TriggerTransit"/> records a per-warp
/// swell start; subsequent draws scale the star core up with native's 8-pulse
/// swell curve over <see cref="TransitSwellDurationSeconds"/> then a 0.25 s
/// decay. This transit reuse is a port enhancement, gated by aleph.transitSwell.</para>
/// <para><b>LOD.</b> Native's four <c>(countDepth, countSection)</c> tiers
/// (<c>alephgeo.cpp:239-251</c>) are selected by the warp's projected on-screen
/// pixel radius against native's 64 / 32 / 16 thresholds.</para>
/// </remarks>
public sealed class WarpRenderer : IDisposable
{
    /// <summary>Seconds for the transit star swell to run its 8 pulses before
    /// the 0.25 s decay. (Native's event duration is caller-supplied; this is
    /// the port's transit-event duration.)</summary>
    public const float TransitSwellDurationSeconds = 1.2f;

    /// <summary>
    /// P237/P238 — the scale multiplier for the rendered warp funnel, applied
    /// by <see cref="Game1"/> when it composes each warp's world matrix. Its
    /// value is aliased to <see cref="Sector.WarpVisualScale"/> (2.5x, live
    /// flight-tested — see that member's own doc comment and
    /// <see cref="WarpMeshFactoryTests"/>.VisualScaleMultiplier test).
    /// </summary>
    public const float VisualScaleMultiplier = Sector.WarpVisualScale;

    /// <summary>
    /// P585 — the funnel-vortex BRIGHTNESS boost (≥1) applied while an opt-in
    /// transit pulse is active on this warp (<c>--aleph-glimpse on</c> only; 1.0
    /// when off/resting, so the native look is unchanged). Multiplies the
    /// baked-in vertex colours before the additive funnel draw, brightening the
    /// whole vortex briefly.
    /// </summary>
    public const float IdleFunnelBoost = 1f;

    /// <summary>Peak funnel brightness multiple during a transit pulse.</summary>
    public const float PeakFunnelBoost = 2.6f;

    // The scene and target-pane preview share this owner. Both must read the
    // same live flags and unconditional bomb snapshot, even after a toggle.
    public VisualOptions? Visuals { get; set; }
    public IReadOnlyDictionary<short, WarpBombVisual.Countdown>? BombCountdowns { get; set; }

    // AL1 — the looks of visuals.aleph.look. Classic touches none of this.
    /// <summary>Supplies AlephLook.fx when a look is first drawn; null or a null result means the simple meshes.</summary>
    public Func<Effect?>? LookShader { get; set; }
    /// <summary>The Low effects setting: draw the looks as simple meshes.</summary>
    public bool SimpleLooks { get; set; }
    /// <summary>This sector's sky for <see cref="AlephLook.Bent"/>; null while it is being prepared.</summary>
    public TextureCube? LookSky { get; set; }
    /// <summary>The clock of the looks, in seconds. The classic funnel keeps its own, which every draw advances.</summary>
    public double LookSeconds { get; set; }
    /// <summary>True when the last look was drawn as simple meshes (for tests and proofs).</summary>
    public bool LookWasSimple { get; private set; }
    private AlephLookRenderer? _look;
    private AlephLookSimple? _simple;
    private bool _lookTried;
    private readonly Dictionary<string, (Texture2D Texture, AlephPalette Palette)> _palettes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ParticleBillboard[] _starPair = new ParticleBillboard[2], _starOne = new ParticleBillboard[1];

    private readonly GraphicsDevice _gd;
    private readonly Assets.IAssetSource _assets;
    private readonly AssetContentRevision _contentRevision;
    private readonly NativeEffectTextures _native;
    private readonly WarpMesh[] _lodMeshes;
    private readonly DynamicVertexBuffer[] _lodBuffers;   // VertexPositionColorTexture, one per tier
    private readonly IndexBuffer[] _lodIndices;
    private readonly VertexPositionColorTexture[][] _scratch;
    private readonly HdMaterialRenderer _hd;
    private readonly bool _ownsHd;
    private readonly BasicEffect _effect;
    private readonly RasterizerState _cullNone;
    private readonly BlendState _additive;
    private readonly ParticleBillboardBatcher _batcher;
    private readonly Dictionary<string, string?> _funnelStems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D> _funnelTexture = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<short, float> _swellTrigger = new();
    private Texture2D? _starTexture;
    private float _time;
    // P568 — per-aleph diagnostics: set ALLEGIANCE_DEBUG_WARP=1 to log each
    // warp's draw metrics (tier, world rim radius, camera distance, texture
    // size / mean luminance, active sampler). Throttled to ~once/sec per warp
    // so it can run in a live window without flooding.
    private readonly Dictionary<short, int> _diagFrame = new();
    private readonly Dictionary<Texture2D, float> _diagMeanLum = new();
    private static readonly bool _diagEnabled =
        Environment.GetEnvironmentVariable("ALLEGIANCE_DEBUG_WARP") is { Length: > 0 } s &&
        (s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase));

    public WarpRenderer(GraphicsDevice gd, IAssetSource assets, HdMaterialRenderer? hd = null)
    {
        _gd = gd;
        _hd = hd ?? new HdMaterialRenderer(gd, NativeMaterialParts.NativeReader(assets));
        _ownsHd = hd is null;
        _assets = assets;
        _contentRevision = new(assets);
        _missingLogged = new(assets);
        _native = NativeEffectTextures.Load(gd, assets);

        // Build one mesh per native LOD tier (finest first).
        int tiers = WarpMeshFactory.LodTiers.Length;
        _lodMeshes = new WarpMesh[tiers * 2];   // the original's funnel, then the double horn
        _lodBuffers = new DynamicVertexBuffer[_lodMeshes.Length];
        _lodIndices = new IndexBuffer[_lodMeshes.Length];
        _scratch = new VertexPositionColorTexture[_lodMeshes.Length][];
        for (int i = 0; i < _lodMeshes.Length; i++)
        {
            var (depth, section) = WarpMeshFactory.LodTiers[i % tiers];
            var mesh = i < tiers ? WarpMeshFactory.GenerateNative(depth, section) : WarpMeshFactory.Generate(depth, section);
            _lodMeshes[i] = mesh;
            _scratch[i] = new VertexPositionColorTexture[mesh.VertexCount];
            _lodBuffers[i] = new DynamicVertexBuffer(
                gd, typeof(VertexPositionColorTexture), mesh.VertexCount, BufferUsage.WriteOnly);
            _lodIndices[i] = new IndexBuffer(
                gd, IndexElementSize.ThirtyTwoBits, mesh.Indices.Length, BufferUsage.WriteOnly);
            _lodIndices[i].SetData(mesh.Indices);
        }

        _effect = new BasicEffect(gd)
        {
            TextureEnabled = true,
            VertexColorEnabled = true,
        };
        _cullNone = new RasterizerState { CullMode = CullMode.None };

        // Native additive blend (alephgeo.cpp:219 SetBlendMode(BlendModeAdd)):
        // SRCALPHA/ONE — the (mostly black) aleph texture's painted pixels add,
        // its black surround contributes 0, and whatever is BEHIND the warp
        // stays visible brightened rather than painted over.
        _additive = new BlendState
        {
            ColorSourceBlend = Blend.SourceAlpha,
            AlphaSourceBlend = Blend.SourceAlpha,
            ColorDestinationBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            ColorBlendFunction = BlendFunction.Add,
            AlphaBlendFunction = BlendFunction.Add,
        };

        _batcher = new ParticleBillboardBatcher(gd);
        _starTexture = _native.TextureFor(NativeEffectTextures.AlephStem);
    }

    /// <summary>
    /// Record a ship transit through the aleph identified by
    /// <paramref name="warpId"/> so its star core plays the optional transit swell. Safe to
    /// call any frame; idempotent (later transits just restart the timeline).
    /// </summary>
    public void TriggerTransit(short warpId) => _swellTrigger[warpId] = _time;

    /// <summary>Old-sector arrival swells must not survive a cluster reset.</summary>
    public void ResetTransits() => _swellTrigger.Clear();

    /// <summary>
    /// Draw the shared warp vortex at <paramref name="world"/> under the
    /// provided view/projection, animating the native inward UV flow each
    /// frame. The caller bakes the real per-instance radius scale and
    /// camera-relative translation into <paramref name="world"/> (as
    /// <see cref="Game1"/> does); <paramref name="worldRadius"/> is that
    /// funnel's WORLD rim radius (Radius ×
    /// <see cref="VisualScaleMultiplier"/>) used to size the star core;
    /// <paramref name="textureName"/> selects the per-warp funnel texture
    /// (<c>textureName + "bmp"</c>, native <c>LoadAleph</c>); <paramref
    /// name="warpId"/> keys the transit-swell timeline.
    /// </summary>
    public void Draw(Matrix world, Matrix view, Matrix projection, double deltaSeconds,
        float worldRadius, string textureName, short warpId, float funnelBoost = IdleFunnelBoost,
        float destabilize = 0f, bool advanceClock = true)
    {
        // P805b — the target-pane preview renders the SAME funnel art (native's
        // preview draws the aleph's own ThingGeo) but must not advance the shared
        // animation clock a second time in the frame; the scene pass owns it.
        if (advanceClock) _time += (float)Math.Max(0.0, deltaSeconds);

        var look = AlephLookShape.Of(Visuals);
        if (look != AlephLook.Classic)
        {
            DrawLook(look, world, view, projection, worldRadius, textureName, warpId, funnelBoost, destabilize);
            return;
        }

        // --- Funnel: the original's textured vortex --------------------------------
        bool native = Visuals?.IsOn(VisualFlags.AlephGlimpseKey) != true;
        // Everyone else gives an aleph the port's larger size; the target pane (no perspective) already frames it.
        if (native && projection.M44 == 0f)
        {
            world = Matrix.CreateScale(1f / VisualScaleMultiplier) * world;
            worldRadius /= VisualScaleMultiplier;
        }
        int tier = SelectLodTier(world, projection, worldRadius) + (native ? 0 : WarpMeshFactory.LodTiers.Length);
        var nativeTexture = FunnelTexture(textureName);
        string? stem = _funnelStems.GetValueOrDefault(textureName);
        var hdTexture = stem is null ? null : _hd.EmissiveTexture(stem);
        UpdateFunnelVertices(tier, _time, funnelBoost, destabilize,
            hdTexture is not null && _hd.ReverseMeshV(stem!));
        _effect.Texture = hdTexture ?? nativeTexture;
        _effect.World = world;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.CurrentTechnique.Passes[0].Apply();

        _gd.BlendState = _additive;
        _gd.DepthStencilState = DepthStencilState.DepthRead;   // test, no Z-write (native :221)
        _gd.RasterizerState = _cullNone;                       // hollow funnel (native :218)
        // P568 — native's funnel UVs wrap (u ∈ [0,4] around the circumference,
        // v ∈ [0,2] radially; alephgeo.cpp:128-137) and D3D9's default address
        // mode is WRAP, so the vortex tiles around the funnel. The real window
        // runs ship/station/missile passes first that all leave
        // SamplerStates[0] = LinearClamp, which CLAMPS those UVs to the
        // texture's black border and makes the funnel effectively invisible
        // (measured ~190× fewer lit pixels). Pin the funnel sampler to WRAP
        // explicitly so it never depends on whatever a previous pass left, and
        // restore the caller's sampler after (P339 B2 — don't leak).
        var prevSampler = _gd.SamplerStates[0];
        _gd.SamplerStates[0] = SamplerState.LinearWrap;
        _gd.SetVertexBuffer(_lodBuffers[tier]);
        _gd.Indices = _lodIndices[tier];
        _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _lodMeshes[tier].TriangleCount);

        // --- Star core: two counter-rotating f02 decals, on the tip (alephgeo.cpp:188-208) ---
        DrawStarCore(native ? Matrix.CreateTranslation(0f, 0f, -1f) * world : world, view, projection, worldRadius, warpId, native);

        // P568 — per-aleph diagnostics (throttled; ALLEGIANCE_DEBUG_WARP=1).
        MaybeLogDiag(warpId, world, worldRadius, tier);

        // Restore the caller's expectations (P339 B2 — don't leak additive /
        // depth-read / cull-none / wrap into later passes).
        _gd.SamplerStates[0] = prevSampler;
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>AL1 — one aleph in a new look, with native's star (and its bomb countdown) at the same place and size as in
    /// the classic look.</summary>
    private void DrawLook(AlephLook look, in Matrix world, in Matrix view, in Matrix projection, float worldRadius,
        string textureName, short warpId, float gain, float destabilise)
    {
        LoadedLook();
        var texture = FunnelTexture(textureName);
        if (!_palettes.TryGetValue(textureName, out var known) || !ReferenceEquals(known.Texture, texture))
            _palettes[textureName] = known = (texture, PaletteOf(texture));
        // The preview pane has an orthographic camera and no eye to be inside.
        bool perspective = projection.M44 == 0f;
        LookWasSimple = SimpleLooks || _look is null;
        // An orthographic picture has no distance to fade with.
        float pixels = perspective ? PixelRadius(world, projection, worldRadius) : 1000f;
        float rims = perspective ? world.Translation.Length() / worldRadius : 0f;
        float fade = AlephLookRenderer.Fade(look, pixels, rims);
        gain *= AlephLookRenderer.Light(look, rims);
        if (LookWasSimple)
        {
            float distance = world.Translation.Length();
            var axis = new Vector3(world.M31, world.M32, world.M33) / (worldRadius * worldRadius);
            float opacity = perspective
                ? AlephLookRenderer.Opacity(new Vector3(MathF.Sqrt(MathF.Max(0f, distance * distance / (worldRadius * worldRadius)
                    - MathF.Pow(Vector3.Dot(world.Translation, axis), 2))), 0f, -Vector3.Dot(world.Translation, axis))) : 1f;
            (_simple ??= new AlephLookSimple(_gd)).Draw(look, world, view, projection, LookSeconds, known.Palette, gain, destabilise, opacity, fade);
        }
        else
            _look!.Draw(look, world, view, projection, worldRadius, LookSeconds, known.Palette, gain, destabilise,
                null, pixels, fade);

        DrawStarCore(world, view, projection, worldRadius, warpId);
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>AL1 — the background half of the bent look: the sector's sky, bent around this aleph. Drawn right after the sky.
    /// Nothing to do for the other looks, for the cheap form, or before the sky is known.</summary>
    public void DrawBentSky(in Matrix world, in Matrix view, in Matrix projection, float worldRadius)
    {
        if (LookSky is null || SimpleLooks || AlephLookShape.Of(Visuals) != AlephLook.Bent || LoadedLook() is not { } renderer) return;
        float pixels = PixelRadius(world, projection, worldRadius);
        renderer.Draw(AlephLook.Bent, world, view, projection, worldRadius, LookSeconds, AlephPalette.Default, 1f, 0f,
            LookSky, pixels, AlephLookRenderer.Fade(AlephLook.Bent, pixels, 0f));
        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private AlephLookRenderer? LoadedLook()
    {
        if (!_lookTried)
        {
            _lookTried = true;
            if (LookShader?.Invoke() is { } effect) _look = new AlephLookRenderer(effect);
        }
        return _look;
    }

    private AlephPalette PaletteOf(Texture2D texture)
    {
        // Without artwork the funnel texture is a white dot, which says nothing about the colour.
        if (ReferenceEquals(texture, _native.SoftFallback) || texture.Format != SurfaceFormat.Color) return AlephPalette.Default;
        var pixels = new Color[texture.Width * texture.Height];
        try { texture.GetData(pixels); }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException) { return AlephPalette.Default; }
        return AlephPalette.FromPixels(pixels);
    }

    private void DrawStarCore(Matrix world, Matrix view, Matrix projection, float worldRadius, short warpId, bool native = false)
    {
        var relPos = new Vector3(world.M41, world.M42, world.M43);   // camera-relative centre

        float transitScale = _swellTrigger.TryGetValue(warpId, out float trig)
            ? WarpVortex.TransitStarScale(_time, trig, TransitSwellDurationSeconds, relPos.Length() / worldRadius)
            : WarpVortex.StarBaseScaleFraction;
        WarpBombVisual.Countdown? bomb = BombCountdowns is not null && BombCountdowns.TryGetValue(warpId, out var countdown)
            ? countdown : null;
        float starScale = WarpBombVisual.ResolveStarScale(Visuals, bomb, transitScale);
        float starSize = starScale * worldRadius * (native ? 2f : 1f);   // native: 0.1 × radius to each side (engine/context.cpp:211-224)

        var tex = _starTexture ?? _native.SoftFallback;
        if (_starTexture is null)
        {
            // Fallback: one symmetric soft star (no rotation needed).
            _starOne[0] = new ParticleBillboard(relPos, starSize * 0.5f, Color.White, 0f);
            _batcher.Draw(_starOne, tex, view, projection);
            return;
        }

        // Two counter-rotating decals (native alephgeo.cpp:190-208).
        _starPair[0] = new ParticleBillboard(relPos, starSize * 0.5f, Color.White, WarpVortex.StarRateA * _time);
        _starPair[1] = new ParticleBillboard(relPos, starSize * 0.5f, Color.White, WarpVortex.StarRateB * _time);
        _batcher.Draw(_starPair, tex, view, projection);
    }

    private void UpdateFunnelVertices(int tier, float time, float funnelBoost, float destabilize = 0f, bool reverseV = false)
    {
        var mesh = _lodMeshes[tier];
        var pos = mesh.Positions;
        var col = mesh.Colors;
        var uv = mesh.Uvs;
        var v = _scratch[tier];
        int n = mesh.VertexCount;
        // The time-flow component of native's v is shared across all vertices
        // this frame; per-vertex v = timeFlow + baseV (baseV = r).
        float timeFlow = (time / 10f) % 1f;
        if (timeFlow < 0f) timeFlow += 1f;
        float boost = Math.Clamp(funnelBoost, 0f, 8f);
        // P758 — a destabilized (bombed) aleph burns red-hot: the red channel is
        // driven up and green/blue down with the WarpBombVisual pulse strength,
        // an optional port flourish (aleph.bombPulse), alongside native star swell.
        float d = Math.Clamp(destabilize, 0f, 1f);

        for (int vi = 0; vi < n; vi++)
        {
            // P585 — the funnel-brightness boost scales the baked colour up
            // (clamped at 255/channel) so the additive funnel burns brighter
            // during an opt-in transit pulse; 1.0 leaves the native look intact.
            float r = col[vi * 4] * boost, g = col[vi * 4 + 1] * boost, b = col[vi * 4 + 2] * boost;
            if (d > 0f)
            {
                r = MathF.Min(1f, r + d * (1f - r));
                g *= 1f - 0.75f * d;
                b *= 1f - 0.75f * d;
            }
            v[vi] = new VertexPositionColorTexture(
                new Vector3(pos[vi * 3], pos[vi * 3 + 1], pos[vi * 3 + 2]),
                new Color(Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f), col[vi * 4 + 3]),   // colours are floats in [0,1] (WarpMesh.Colors)
                new Vector2(uv[vi * 2], reverseV ? 1f - timeFlow - uv[vi * 2 + 1] : timeFlow + uv[vi * 2 + 1]));
        }
        _lodBuffers[tier].SetData(v);
    }

    private void MaybeLogDiag(short warpId, Matrix world, float worldRadius, int tier)
    {
        if (!_diagEnabled) return;
        if (!_diagFrame.TryGetValue(warpId, out int n)) n = 0;
        // Throttle to once every 60 frames (~1 Hz at 60 FPS).
        if (n % 60 != 0) { _diagFrame[warpId] = n + 1; return; }
        _diagFrame[warpId] = n + 1;

        var rel = new Vector3(world.M41, world.M42, world.M43);
        float dist = rel.Length();

        Texture2D? tex = _effect.Texture;
        float meanLum = -1f;
        string texDesc = "none";
        if (tex is not null)
        {
            texDesc = $"{tex.Width}x{tex.Height}";
            if (!_diagMeanLum.TryGetValue(tex, out meanLum))
            {
                var px = new Color[tex.Width * tex.Height];
                try { tex.GetData(px); } catch { px = Array.Empty<Color>(); }
                if (px.Length > 0)
                {
                    long s = 0;
                    foreach (var c in px) s += (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                    meanLum = (float)s / px.Length;
                }
                _diagMeanLum[tex] = meanLum;
            }
        }

        Console.WriteLine(
            $"[warp-diag] #{warpId} drawn=true tier={tier} worldRimRadius={worldRadius:0.#} " +
            $"camDist={dist:0.#} tex={texDesc} texMeanLum={(meanLum < 0 ? "n/a" : meanLum.ToString("0.#"))} " +
            $"sampler={(_gd.SamplerStates[0]?.ToString() ?? "null")}");
    }

    /// <summary>
    /// Pick the native LOD tier whose on-screen pixel radius threshold the
    /// warp meets (near = finest). Computes the warp's projected radius in
    /// pixels from its camera distance and the projection's vertical FOV,
    /// against native's 64/32/16 cutoffs (alephgeo.cpp:246-248).
    /// </summary>
    private int SelectLodTier(Matrix world, Matrix projection, float worldRadius)
    {
        float px = PixelRadius(world, projection, worldRadius);
        if (px > 64f) return 0;   // finest (8×32)
        if (px > 32f) return 1;   // 4×16
        if (px > 16f) return 2;   // 2×16
        return 3;                 // 2×8
    }

    private float PixelRadius(in Matrix world, in Matrix projection, float worldRadius)
    {
        var relPos = new Vector3(world.M41, world.M42, world.M43);
        float dist = relPos.Length();
        float tanHalfFov = 1f / MathF.Max(projection.M22, 1e-5f);
        int vpHeight = Math.Max(_gd.Viewport.Height, 1);
        return (worldRadius / MathF.Max(dist, 1e-5f)) * (vpHeight * 0.5f) / tanHalfFov;
    }

    /// <summary>
    /// The funnel vortex texture. Native loads the warp's own
    /// <c>textureName + "bmp"</c> (<c>LoadAleph</c>, trekigc.cpp). For
    /// aleph-family warp names (<c>aleph</c>/<c>homealeph</c>/<c>neutralaleph</c>)
    /// that IS the vortex art and is honoured per-warp. However the actual
    /// <c>m2xspiderw.igc</c> warp names are planet surfaces
    /// (<c>plnt19</c>/<c>plnt42</c>, 1024² full-coverage — the task's
    /// "textureName is aleph for all 46 warps" spot-check is DISPROVEN by the
    /// data), which would paint a solid planet over the funnel and destroy the
    /// water-draining look. So a non-aleph name falls back to the canonical
    /// <c>alephbmp</c> vortex — the look the art pass exists to deliver.
    /// </summary>
    private Texture2D FunnelTexture(string textureName)
    {
        if (_contentRevision.Changed())
            foreach (var key in _funnelTexture.Keys.ToArray())
            {
                string preferred = (IsAlephFamily(key) ? key : "aleph") + "bmp";
                if (string.Equals(_funnelStems.GetValueOrDefault(key), preferred, StringComparison.OrdinalIgnoreCase)) continue;
                _funnelTexture[key].Dispose(); _funnelTexture.Remove(key); _funnelStems.Remove(key);
            }
        if (_funnelTexture.TryGetValue(textureName, out var t)) return t;
        _lastLoadedStem = null;
        Texture2D tex;
        if (IsAlephFamily(textureName))
            tex = LoadTextureFile(textureName) ?? LoadTextureFile("aleph") ?? _native.SoftFallback;
        else
            tex = LoadTextureFile("aleph") ?? LoadTextureFile(textureName) ?? _native.SoftFallback;
        _funnelStems[textureName] = _lastLoadedStem;
        // A fallback is not a successful asset lookup: retry after promotion.
        if (_lastLoadedStem is not null) _funnelTexture[textureName] = tex;
        return tex;
    }

    private static bool IsAlephFamily(string textureName) =>
        textureName.Contains("aleph", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Decode a funnel texture by stem (<c>stem + "bmp"</c>). On a
    /// case-sensitive filesystem the igc name is lowercase (<c>"aleph"</c>)
    /// while the artwork file is capitalised (<c>Alephbmp.mdl</c>), so a failed
    /// exact lookup falls back to a case-insensitive match in the artwork root.
    /// P749 — never lets a missing/unlisted/unreadable optional texture escape:
    /// any fault is swallowed and returns null so the caller falls back to the
    /// soft placeholder (logged once per stem).</summary>
    private readonly AssetMissCache _missingLogged;
    private string? _lastLoadedStem;
    private Texture2D? LoadTextureFile(string stem)
    {
        if (_missingLogged.Contains(stem)) return null;
        try
        {
            string rel = stem + "bmp.mdl";
            if (!_assets.Exists(rel))
            {
                rel = FindCaseInsensitive(stem + "bmp.mdl") ?? "";
                if (rel.Length == 0) return null;
            }

            var bytes = TryReadOptional(_assets, rel);
            if (bytes is null) return null;
            var res = NativeEffectTextures.Resolve(bytes, flipVertical: false);
            if (res.Kind == NativeEffectTextures.NativeTextureKind.Binary)
            {
                _lastLoadedStem = Path.GetFileNameWithoutExtension(rel);
                return UploadOpaque(res.Texture!);
            }
            if (res.Kind == NativeEffectTextures.NativeTextureKind.Png && res.PngName is not null
                && _assets.Exists(res.PngName))
            {
                _lastLoadedStem = Path.GetFileNameWithoutExtension(rel);
                using (var s = _assets.OpenRead(res.PngName!))
                    return Texture2D.FromStream(_gd, s);
            }
            return null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException
                                   or ObjectDisposedException or System.Runtime.InteropServices.ExternalException
                                   or ArgumentException)
        {
            // P749 — an optional warp texture that is missing, unlisted in the
            // manifest, or corrupt must fall back to the soft placeholder, never
            // crash the player. Log once per stem so a broken install is visible
            // without flooding every frame.
            if (_missingLogged.Add(stem))
                Console.WriteLine($"[warp] texture '{stem}bmp' unavailable ({ex.GetType().Name}: {ex.Message}) — using the soft fallback");
            return null;
        }
    }

    /// <summary>
    /// P749 — guarded read of an optional artwork file. Returns the bytes, or
    /// null when the file is absent, unlisted in the player manifest, or
    /// unreadable — swallowing the controlled faults (never the programmer
    /// bugs) so a player-mode optional texture falls back instead of crashing.
    /// Static and GPU-free so tests drive it directly.
    /// </summary>
    internal static byte[]? TryReadOptional(Assets.IAssetSource assets, string relativePath)
    {
        try
        {
            if (!assets.Exists(relativePath)) return null;
            using var s = assets.OpenRead(relativePath);
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException
                                   or ObjectDisposedException or System.Runtime.InteropServices.ExternalException
                                   or ArgumentException)
        {
            return null;
        }
    }

    private string? FindCaseInsensitive(string rel)
    {
        foreach (var f in _assets.Enumerate("."))
            if (string.Equals(f, rel, StringComparison.OrdinalIgnoreCase))
                return f;
        return null;
    }

    private Texture2D UploadOpaque(MdlTexture tex)
    {
        int w = tex.Width, h = tex.Height;
        var surface = new Texture2D(_gd, w, h);
        var colors = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int si = (y * w + x) * 4;
                colors[y * w + x] = new Color(
                    (int)tex.Rgba[si], (int)tex.Rgba[si + 1], (int)tex.Rgba[si + 2], 255);
            }
        surface.SetData(colors);
        return surface;
    }

    public void Dispose()
    {
        foreach (var b in _lodBuffers) b?.Dispose();
        foreach (var i in _lodIndices) i?.Dispose();
        foreach (var t in _funnelTexture.Values) t?.Dispose();
        if (_ownsHd) _hd.Dispose();
        _look?.Dispose();   // the shader itself belongs to the shader cache
        _simple?.Dispose();
        _effect.Dispose();
        _cullNone.Dispose();
        _additive.Dispose();
        _batcher.Dispose();
        _native.Dispose();
    }
}
