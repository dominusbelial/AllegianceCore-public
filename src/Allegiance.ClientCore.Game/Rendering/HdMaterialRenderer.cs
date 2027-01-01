using System.Buffers.Binary;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Reusable native-object PBR boundary: lazy validation, mipmapped maps,
/// bounded LRU residency and the existing sector lighting. All GPU work occurs
/// on the drawing thread. Stations/missiles/etc. can use this same material path.</summary>
public sealed partial class HdMaterialRenderer : IDisposable
{
    public const long DefaultBudgetBytes = 512L * 1024 * 1024;
    /// <summary>TM1 — graphics memory for detailed textures in MiB, for trying out other sizes than the default.</summary>
    public const string BudgetEnvVar = "ALLEGIANCE_HD_TEXTURE_MIB";
    /// <summary>The size a person asked for, kept between 256 MiB and 8 GiB; anything unreadable is the default.</summary>
    public static long BudgetFor(string? mebibytes)
        => long.TryParse(mebibytes, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long mib)
            ? Math.Clamp(mib, 256, 8192) * 1024 * 1024 : DefaultBudgetBytes;
    private readonly GraphicsDevice _gd;
    private readonly HdPackSource _main;
    private readonly ShaderAssetCache _shaders;
    private readonly Dictionary<string, Resident> _resident = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    private long _budget;
    private readonly bool _forceBc3;
    private long _clock;
    private readonly Func<double> _seconds;
    private readonly Dictionary<string, double> _deferredUntil = new(StringComparer.OrdinalIgnoreCase);
    public const double EvictionIdleSeconds = 2;
    private HdCompressedUpload? _compressed;
    private bool _compressedAttempted;
    private Effect? _effect, _sunEffect, _skyEffect;
    private bool _shaderAttempted, _sunShaderAttempted, _skyShaderAttempted;
    private sealed record Resident(Texture2D[] Maps, long Bytes, int Quality)
    {
        public int Quality { get; set; } = Quality;
        public long LastUse { get; set; }
        public double LastUseSeconds { get; set; }
        public double LastDetailSeconds { get; set; }
        /// <summary>PW1 — set only for streamed sets.</summary>
        public StreamHeaders? Headers { get; init; }
    }
    /// <summary>HD-5 — how the pack participates for this renderer: Off (native),
    /// Classic (HD basecolor + native lighting, the new default) or Pbr
    /// (experimental). Single source of truth for every renderer that shares this
    /// instance (ships, stations, missiles, probes, projectiles, asteroids,
    /// treasure, warps).</summary>
    public HdDrawMode Mode { get; set; } = HdDrawMode.Classic;
    /// <summary>P984 — draw the LINEAR HDR variants of the PBR shader
    /// (<c>NativePbrHdr</c> / <c>EffectLitPbrHdr</c>): linear lighting, one sRGB
    /// transfer on write, no in-shader tone curve or clamp. Set from the resolved
    /// <c>visuals.space.hdrPipeline</c> flag AND the float scene target actually
    /// existing (<see cref="VfxPostProcessor.HdrActive"/>); never enabled on its
    /// own, so the native gamma path stays the default.</summary>
    public bool HdrOutput { get; set; }
    /// <summary>Derive the pack participation from the two player settings:
    /// HD textures on/off and the experimental HD lighting (PBR) on/off. Pure and
    /// testable (HD-5).</summary>
    /// <summary>The original look has no detailed textures, whatever the player's quality says.</summary>
    public static HdDrawMode ModeFor(bool hdTextures, bool hdPbr, bool originalLook = false)
        => hdTextures && !originalLook ? (hdPbr ? HdDrawMode.Pbr : HdDrawMode.Classic) : HdDrawMode.Off;
    /// <summary>P916: released schema 1/2/3 binary-atlas maps were generated
    /// from vertically reversed decoder output. Bind those maps with reversed V
    /// on meshes only. Text image imports were exported in file-row order.
    /// This also handles compressed mip chains without decompressing/repacking
    /// them. Decal/image consumers retain their existing convention.</summary>
    public bool ReverseMeshV(string texture, HdPackSource? source = null) => SourceFor("", texture, source).ReverseMeshV(texture);

    /// <summary>MA-019 — the pack that a draw's maps come from: the look's own, or the first one for a
    /// texture the look does not replace.</summary>
    private HdPackSource SourceFor(string model, string? texture, HdPackSource? look)
        => look is not null && texture is not null && look.Owns(model, texture) ? look : _main;

    /// <summary>SU1 — the bright edge on hulls that stand against the sun, or null. A hull it does not touch keeps the stock
    /// shader, so nothing changes there.</summary>
    public Sky.SunRim? Rim { get; set; }

    public EffectLights? Flashes { get; set; }
    public long ResidentBytes { get; private set; }
    public int ResidentMaterials => _resident.Count;
    /// <summary>TM2 — may change while the game runs. A smaller size takes effect as soon as something needs room.</summary>
    public long BudgetBytes { get => _budget; set => _budget = Math.Max(256L << 20, value); }

    public HdMaterialRenderer(GraphicsDevice gd, Func<string, Stream> openNative,
        HdPack? pack = null, long budgetBytes = DefaultBudgetBytes, ShaderAssetCache? shaders = null, Func<double>? seconds = null, bool forceBc3 = false)
    {
        _gd = gd; _main = new(pack ?? new HdPack(), openNative);
        _budget = budgetBytes; _forceBc3 = forceBc3;
        _seconds = seconds ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
        _shaders = shaders ?? ShaderAssetCache.ForDevice(gd);
        _ownsShaders = shaders is null;
    }
    private readonly bool _ownsShaders;

    /// <summary>Native unlit/additive geometry keeps its authored emissive pass,
    /// animation and vertex colours while sharing validation, residency and toggle.
    /// Returns the HD basecolor as a UNORM texture for BasicEffect, or null in
    /// <see cref="HdDrawMode.Off"/> / when unavailable.</summary>
    public Texture2D? EmissiveTexture(string texture)
    {
        if (Mode == HdDrawMode.Off) return null;
        var material = Find("", texture, _main);
        return material is null ? null : MapsFor(material, 256, unlit: true)?[0];
    }

    /// <summary>P862 — resolve a material's HD maps into the residency cache WITHOUT
    /// drawing it, so the frame that first draws a newly entered sector's model does
    /// not decode/upload its HD set (a 2048² basecolor, or the five-map PBR set,
    /// inside the transit frame). Uses the SAME <see cref="MapsFor"/> call the draw
    /// path makes (unlit basecolor in <see cref="HdDrawMode.Classic"/>, the full set
    /// in <see cref="HdDrawMode.Pbr"/>), so the picture is identical; the quality is
    /// chosen for a mid-distance view, and the existing promote-on-approach logic
    /// upgrades it once if the camera gets close. Residency is still bounded by the
    /// existing LRU budget.</summary>
    /// <param name="model">The native model stem (PBR lookup key; ignored by the
    /// classic basecolor lookup, which is keyed by texture).</param>
    /// <param name="texture">The native texture stem the draw path passes.</param>
    /// <param name="projectedPixels">Screen footprint to pick the mip for — pass a
    /// mid-distance size (the warm-up uses <see cref="WarmProjectedPixels"/>).</param>
    /// <returns>1 when a new resident set was created, 0 when it was already
    /// resident, -1 when the pack has no material for this model/texture or the
    /// renderer is in <see cref="HdDrawMode.Off"/>.</returns>
    public int Warm(string? model, string? texture, float projectedPixels = WarmProjectedPixels, HdPackSource? source = null)
    {
        if (Mode == HdDrawMode.Off || string.IsNullOrEmpty(texture)) return -1;
        source = SourceFor(model ?? "", texture, source);
        var material = Find(model ?? "", texture, source, projectedPixels);
        if (material is null) return Streaming && !source.Pack.TryGetResolved(model ?? "", texture, out _) ? 1 : -1;
        bool unlit = Mode != HdDrawMode.Pbr;
        if (Streams(material)) return RequestWarm(material, projectedPixels, unlit) ? 1 : 0;
        string key = material.Key + (unlit ? "|unlit" : "");
        bool resident = _resident.ContainsKey(key);
        if (MapsFor(material, projectedPixels, unlit) is null) return -1;
        return _resident.ContainsKey(key) && !resident ? 1 : 0;
    }

    /// <summary>P862 — the screen-footprint the warm-up asks HD maps for: ~512 px,
    /// i.e. a model a few hundred metres away. A closer view promotes the set (the
    /// existing quality path), a farther one is served by the same resident maps.</summary>
    public const float WarmProjectedPixels = 256f;

    /// <summary>HD-5 — the pack's <b>basecolor</b> (UNORM / sRGB-encoded) for the
    /// native classic path: BasicEffect consumes the encoded samples directly, so
    /// the classic HD material renders with the EXACT native lighting/blending but
    /// a sharper texture. Returns null when the material is unavailable (caller
    /// keeps the native texture). Screen footprint selects the basecolor mip,
    /// mirroring the PBR resolution policy so an up-close hull gets its full
    /// resolution. The caller has already selected Classic mode; this is called
    /// only from that path.</summary>
    public Texture2D? ClassicColor(string? texture, float projectedPixels, HdPackSource? source = null)
    {
        if (texture is null) return null;
        var material = Find("", texture, SourceFor("", texture, source));
        if (material is null) return null;
        return MapsFor(material, projectedPixels, unlit: true)?[0];
    }

    /// <summary>Returns false before changing render state when unavailable, so
    /// the caller executes its identical native BasicEffect fallback. The caller
    /// has already selected Pbr mode (this is only reached from that path).</summary>
    public bool TryDraw(string model, string? texture, Func<VertexBuffer> vertices, IndexBuffer indices,
        int triangles, Matrix world, Matrix view, Matrix projection, float opacity, SectorLighting? lighting, int startIndex = 0, float modelRadius = 1,
        HullWearLook wear = default, HdPackSource? source = null)
    {
        source = SourceFor(model, texture, source);
        var material = Find(model, texture, source);
        if (material is null) return false;
        LoadShader();
        if (_effect is null) return false;
        var center = Vector3.Transform(Vector3.Zero, world * view);
        float scale = Math.Max(world.Right.Length(), Math.Max(world.Up.Length(), world.Backward.Length()));
        float pixels = 2 * modelRadius * scale * Math.Abs(projection.M22) * _gd.Viewport.Height / Math.Max(.001f, 2 * Math.Abs(center.Z));
        var maps = MapsFor(material, pixels);
        if (maps is null) return false;
        // SU1 — only a hull near the direction of the sun, and never a see-through (cloaked) one.
        var rim = Rim is { } r && r.Touches(world.Translation - Matrix.Invert(view).Translation, modelRadius * scale, opacity) && SunShader() is not null ? Rim : null;
        // SK2 — the sky's light has a shader of its own, which can draw the edge too. Without it the light of BasicEffect's kind is lost,
        // but the ambient and second light still have the sky's colour.
        var sky = lighting?.Sky is { } fill && SkyShader() is not null ? lighting.Value.Sky : null;
        var e = sky is not null ? _skyEffect! : rim is null ? _effect : _sunEffect!;
        // UL1 — the four lights of this hull; one that none reaches takes the cheaper shader. A pane (orthographic) is not in the
        // battle, and a see-through hull is cloaked or fading: a light on it would give it away.
        bool flashes = Flashes is { Detail: not Allegiance.ClientCore.State.EffectsDetail.Low, Count: > 0 } lights && projection.M44 == 0 && opacity >= 1f
            && lights.Select(world.Translation, modelRadius * scale) > 0;
        // P984 — technique choice: the HDR variants share every uniform with the
        // native HD-6 ones and only change the lighting domain / output.
        string technique = HdrOutput
            ? (flashes ? "EffectLitPbrHdr" : "NativePbrHdr")
            : (flashes ? "EffectLitPbr" : "NativePbr");
        // DW1 — an undamaged hull keeps the stock technique, so it cannot differ. The browser's
        // compiled effect predates the worn ones and also stays on the stock technique.
        var worn = ShowsWear(material, wear) ? _effect.Techniques[technique + "Worn"] : null;
        if (rim is null && sky is null) e.CurrentTechnique = worn ?? e.Techniques[technique];
        if (sky is { } from)
        {
            // Like the sun techniques: wear and edge are in them, and change nothing at 0.
            e.CurrentTechnique = e.Techniques[HdrOutput ? (flashes ? "EffectLitPbrHdrSky" : "NativePbrHdrSky") : (flashes ? "EffectLitPbrSky" : "NativePbrSky")];
            e.Parameters["WearLook"].SetValue(worn is null ? Vector4.Zero : new Vector4(wear.Seams, wear.Edges, wear.Heavy, wear.Molten));
            e.Parameters["SunRimToward"].SetValue(rim is { } r1 ? new Vector4(r1.Toward, 0) : Vector4.Zero);
            e.Parameters["SunRimColour"].SetValue(rim is { } r2 ? new Vector4(r2.Colour, 0) : Vector4.Zero);
            // A see-through hull is cloaked or fading: a reflection would draw its outline, as an edge would.
            e.Parameters["SkyToward"].SetValue(new Vector4(from.Toward.X, from.Toward.Y, from.Toward.Z, opacity < 1f ? 0f : from.Reflection));
            e.Parameters["SkyColour"].SetValue(new Vector4(from.Colour.X, from.Colour.Y, from.Colour.Z, 0));
        }
        else if (rim is { } edge)
        {
            // The sun techniques include the wear; at 0 it changes nothing.
            e.CurrentTechnique = e.Techniques[HdrOutput ? (flashes ? "EffectLitPbrHdrSun" : "NativePbrHdrSun") : (flashes ? "EffectLitPbrSun" : "NativePbrSun")];
            e.Parameters["WearLook"].SetValue(worn is null ? Vector4.Zero : new Vector4(wear.Seams, wear.Edges, wear.Heavy, wear.Molten));
            e.Parameters["SunRimToward"].SetValue(new Vector4(edge.Toward, 0));
            e.Parameters["SunRimColour"].SetValue(new Vector4(edge.Colour, 0));
        }
        else if (worn is not null)
            e.Parameters["WearLook"].SetValue(new Vector4(wear.Seams, wear.Edges, wear.Heavy, wear.Molten));
        if (flashes)
        {
            e.Parameters["FlashPositions"].SetValue(Flashes!.Positions);
            e.Parameters["FlashColors"].SetValue(Flashes!.Colors);
        }
        e.Parameters["World"].SetValue(world);
        e.Parameters["WorldViewProj"].SetValue(world * view * projection);
        e.Parameters["NormalMatrix"].SetValue(Matrix.Transpose(Matrix.Invert(world)));
        e.Parameters["CameraPosition"].SetValue(Matrix.Invert(view).Translation);
        var light = lighting is { } sector ? SectorLightingEffect.Derive(sector) :
            new SectorLightingEffect.SectorLightSettings(Vector3.Normalize(new(-1, -1, -1)), Vector3.One,
                Vector3.Normalize(new(1, 1, 1)), new(.15f, .2f, .3f), new(.32f, .34f, .36f));
        e.Parameters["KeyDirection"].SetValue(light.KeyDirection);
        e.Parameters["KeyColor"].SetValue(light.KeyColor);
        e.Parameters["AltDirection"].SetValue(light.AltDirection);
        e.Parameters["AltColor"].SetValue(light.AltColor);
        e.Parameters["Ambient"].SetValue(lighting is null ? Vector3.Max(light.Ambient, ShipRenderer.ShipAmbientFloor) : Sky.HullLight.ShipAmbient(lighting));
        e.Parameters["CompressedMaps"].SetValue(material.Compressed ? 1f : 0f);
        e.Parameters["Opacity"].SetValue(Math.Clamp(opacity, 0, 1));
        // HD-6 — per-material tuning (native-faithful ambient + map curves +
        // exposure/tonemap), sourced from the pack manifest or defaults.
        var tuning = source.TuningFor(material);
        e.Parameters["RoughnessScale"].SetValue(tuning.RoughnessScale);
        e.Parameters["RoughnessBias"].SetValue(tuning.RoughnessBias);
        e.Parameters["RoughnessMin"].SetValue(tuning.RoughnessMin);
        e.Parameters["RoughnessMax"].SetValue(tuning.RoughnessMax);
        e.Parameters["MetallicGain"].SetValue(tuning.MetallicGain);
        e.Parameters["MetallicDeadband"].SetValue(tuning.MetallicDeadband);
        e.Parameters["MetallicMin"].SetValue(tuning.MetallicMin);
        e.Parameters["MetallicMax"].SetValue(tuning.MetallicMax);
        e.Parameters["AmbientMetalFloor"].SetValue(tuning.AmbientMetalFloor);
        e.Parameters["Exposure"].SetValue(tuning.Exposure);
        e.Parameters["TonemapThreshold"].SetValue(tuning.TonemapThreshold);
        e.Parameters["TonemapSlope"].SetValue(tuning.TonemapSlope);
        e.Parameters["EnvSheen"].SetValue(sky is null ? tuning.EnvSheen : 0f);   // SK2 — the reflection of the sky takes its place
        for (int i = 0; i < maps.Length; i++) e.Parameters[MapParameters[i]].SetValue(maps[i]);
        var sampler = _gd.SamplerStates[0];
        e.CurrentTechnique.Passes[0].Apply();
        // Station/asteroid UVs wrap; hull/missile callers clamp. All maps must
        // follow the native material's addressing, including after shader Apply.
        for (int i = 0; i < maps.Length; i++) _gd.SamplerStates[i] = sampler;
        _gd.SetVertexBuffer(vertices()); _gd.Indices = indices;
        _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, startIndex, triangles);
        return true;
    }

    private void LoadShader()
    {
        if (_shaderAttempted) return;
        _shaderAttempted = true;
        _effect = _shaders.Load("Content/Shaders/NativePbr.ogl.mgfxo");
    }

    private Effect? SunShader()
    {
        if (_sunShaderAttempted) return _sunEffect;
        _sunShaderAttempted = true;
        return _sunEffect = _shaders.Load("Content/Shaders/NativePbrSun.ogl.mgfxo");
    }

    private Effect? SkyShader()
    {
        if (_skyShaderAttempted) return _skyEffect;
        _skyShaderAttempted = true;
        return _skyEffect = _shaders.Load("Content/Shaders/NativePbrSky.ogl.mgfxo");
    }

    private (bool Hdr, bool Flashes, bool Worn, bool Sun, bool Sky)? _shaderWarmFor;

    /// <summary>MA-020 — draw one tiny triangle with the HD lighting technique that <paramref name="look"/>'s ships will
    /// use, into the kinds of target they are drawn to (the scene, and the target pane or the screen). The driver
    /// compiles a shader at its first draw, and some compile again for other texture formats, targets or vertex
    /// layouts; that was a pause of about 0.4 s in the first frame with an HD-lit ship. Does nothing once done for the
    /// present settings. Call between frames, never while one is drawn.</summary>
    /// <param name="worn">Damage wear is on, so worn hulls need their own technique too.</param>
    /// <param name="sun">SU1 — the new sun is on, so hulls against it need theirs.</param>
    /// <param name="sky">SK2 — the sky lights the hulls, with a shader for all of them.</param>
    public void WarmShader(HdPackSource? look, bool worn, bool sun = false, bool sky = false)
    {
        if (Mode != HdDrawMode.Pbr) return;
        var wanted = (HdrOutput, Flashes is { Detail: not Allegiance.ClientCore.State.EffectsDetail.Low }, worn, sun, sky);
        if (_shaderWarmFor == wanted) return;
        _shaderWarmFor = wanted;
        LoadShader();
        if (_effect is not { } e) return;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        var maps = new List<Texture2D>();
        try
        {
            foreach (string name in HdPack.MapNames) maps.Add(BlankMap(look?.Pack.FormatOf(name), look?.Pack.AnyCompressedMap(name) ?? _main.Pack.AnyCompressedMap(name), name));
            using var vertices = new VertexBuffer(_gd, typeof(PbrVertex), 3, BufferUsage.WriteOnly);
            using var indices = new IndexBuffer(_gd, IndexElementSize.ThirtyTwoBits, 3, BufferUsage.WriteOnly);
            vertices.SetData(PbrVertex.Build([
                new(new(-1, -1, 0), Vector3.UnitZ, Vector2.Zero), new(new(-1, 1, 0), Vector3.UnitZ, Vector2.UnitY),
                new(new(1, -1, 0), Vector3.UnitZ, Vector2.UnitX)], [0, 1, 2]));
            indices.SetData(new uint[] { 0, 1, 2 });
            var effects = new List<(Effect Effect, string Suffix)> { (e, "") };
            if (sun && SunShader() is { } withSun) effects.Add((withSun, "Sun"));
            if (sky && SkyShader() is { } withSky) effects.Add((withSky, "Sky"));
            foreach (var (effect, _) in effects)
            {
                foreach (string name in new[] { "World", "WorldViewProj", "NormalMatrix" }) effect.Parameters[name].SetValue(Matrix.Identity);
                for (int i = 0; i < maps.Count; i++) effect.Parameters[MapParameters[i]].SetValue(maps[i]);
            }
            // UL1 — with explosion light both kinds are in use: a hull that no blast reaches takes the plain one.
            string[] techniques = [.. (wanted.Item2 ? new[] { "NativePbr", "EffectLitPbr" } : ["NativePbr"]).Select(name => name + (HdrOutput ? "Hdr" : ""))];
            foreach (var format in HdrOutput ? new[] { SurfaceFormat.HalfVector4, SurfaceFormat.Color } : [SurfaceFormat.Color])
            {
                using var target = new RenderTarget2D(_gd, 4, 4, false, format, DepthFormat.Depth24);
                _gd.SetRenderTarget(target);
                _gd.BlendState = BlendState.Opaque;
                _gd.DepthStencilState = DepthStencilState.Default;
                _gd.RasterizerState = RasterizerState.CullNone;
                foreach (var (effect, name) in techniques.SelectMany(technique => effects.Select(x => (x.Effect, technique + x.Suffix)).Concat(worn ? [(e, technique + "Worn")] : [])))
                {
                    if (effect.Techniques[name] is not { } pass) continue;
                    effect.CurrentTechnique = pass;
                    pass.Passes[0].Apply();
                    for (int i = 0; i < maps.Count; i++) _gd.SamplerStates[i] = SamplerState.LinearClamp;
                    _gd.SetVertexBuffer(vertices); _gd.Indices = indices;
                    _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, 1);
                }
                _gd.SetRenderTarget(null);
            }
            _gd.SetVertexBuffer(null); _gd.Indices = null;
        }
        finally
        {
            foreach (string name in MapParameters) { e.Parameters[name].SetValue((Texture2D?)null); _sunEffect?.Parameters[name].SetValue((Texture2D?)null); _skyEffect?.Parameters[name].SetValue((Texture2D?)null); }
            for (int i = 0; i < maps.Count; i++) { _gd.Textures[i] = null; maps[i].Dispose(); }
        }
        Console.WriteLine($"[look] HD lighting shader warmed in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms");
    }

    private Texture2D BlankMap(int? format, string? example, string name)
    {
        try
        {
            if (format is { } bc && CompressedAvailable()) return _compressed!.Blank(_gd, bc, colorSrgb: true);   // BR1
            if (example is not null && CompressedAvailable()) return _compressed!.Blank(_gd, HdDds.Read(example, name).Bc, colorSrgb: true);
        }
        catch (Exception problem) when (IsMapError(problem)) { }   // the first draw reports a damaged file
        var plain = new Texture2D(_gd, 1, 1);
        plain.SetData(new[] { Color.White });
        return plain;
    }

    private static readonly string[] MapParameters = ["BaseMap", "NormalMap", "MetalMap", "RoughMap", "EmissionMap"];

    /// <summary>DW1 — the separately uploaded colour map of <see cref="ClassicColor"/> and
    /// <see cref="EmissiveTexture"/> goes to alpha-blended BasicEffect draws (stations, cloaked
    /// hulls), so a damage mask in its alpha must not be sampled. The PBR set keeps the mask; its
    /// shader never uses it as opacity.</summary>
    public static bool ReadsOpaque(HdPack.Material material, bool unlit) => unlit && material.DamageAlpha;

    /// <summary>DW1 — only a material that declares its masks can wear. Any other has alpha 1,
    /// which would read as worn everywhere.</summary>
    public static bool ShowsWear(HdPack.Material material, HullWearLook wear) => material.DamageAlpha && wear.Visible;

    private Texture2D[]? MapsFor(HdPack.Material material, float projectedPixels, bool unlit = false)
    {
        // BasicEffect's unlit path consumes encoded sRGB samples directly.
        // Give it a separately budgeted UNORM color texture (basecolor only —
        // HD-5: the classic path residents just the color map, not the 5-map
        // PBR set); PBR uses sRGB and the full set.
        string key = material.Key + (unlit ? "|unlit" : "");
        string[] names = unlit ? ["basecolor"] : HdPack.MapNames;
        int quality = QualityFor(projectedPixels);
        if (Streams(material)) return StreamedMapsFor(material, key, quality, unlit);
        if (_resident.TryGetValue(key, out var hit))
        {
            // Promote immediately on approach. Demote only after idle, so a far
            // instance cannot replace the close instance's atlas every frame.
            if (quality >= hit.Quality) hit.LastDetailSeconds = _seconds();
            if (!material.Compressed || quality == hit.Quality || quality < hit.Quality && _seconds() - hit.LastDetailSeconds < EvictionIdleSeconds)
            { hit.LastUse = ++_clock; hit.LastUseSeconds = _seconds(); return hit.Maps; }
            foreach (var map in hit.Maps) map.Dispose();
            ResidentBytes -= hit.Bytes; _resident.Remove(key);
        }
        if (_failed.Contains(key)) return null;
        if (_deferredUntil.TryGetValue(key, out double until) && _seconds() < until) return null;
        var maps = new List<Texture2D>();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            // Read only PNG headers before decoding. Include every mip in the
            // budget; do not temporarily allocate the whole pack's textures.
            if (material.Compressed && !CompressedAvailable()) throw new InvalidDataException("compressed textures unsupported");
            string MapPath(string name) => this.MapPath(material, name);
            var headers = material.Compressed ? ReadHeaders(material, names) : [];
            // Map resolution ratios are fixed by the builder. Select each map's
            // mip independently against the same screen footprint.
            var first = headers.Select(h => FirstMip(h, quality)).ToArray();
            var sizes = material.Compressed ? headers.Select((h, i) => h.BytesFrom(first[i])).ToArray() :
                names.Select(name => PngBytes(MapPath(name))).ToArray();
            long bytes = sizes.Sum();
            // Reserve one extra map while PNG decoding uses a temporary GPU
            // surface. The mip-inclusive maximum conservatively bounds staging.
            long peakBytes = bytes + (material.Compressed ? headers.Select((h, i) => h.Bc == 4 ? sizes[i] : 0).DefaultIfEmpty().Max() : sizes.Max());
            if (peakBytes > _budget) throw new InvalidDataException("material exceeds texture memory budget");
            while (ResidentBytes + peakBytes > _budget && _resident.Count > 0)
            {
                var oldest = _resident.MinBy(kv => kv.Value.LastUse);
                // A visible working set can exceed the budget (the HD-1 pilot
                // is ~299 MiB per model). Do not decode/evict it again on every
                // draw: retain recently drawn materials and use native shading
                // for excess models until an idle resident becomes evictable.
                if (_seconds() - oldest.Value.LastUseSeconds < EvictionIdleSeconds)
                {
                    _deferredUntil[key] = _seconds() + .5;
                    return null;
                }
                foreach (var map in oldest.Value.Maps) map.Dispose();
                ResidentBytes -= oldest.Value.Bytes; _resident.Remove(oldest.Key);
            }
            foreach (string name in names)
            {
                if (material.Compressed)
                {
                    int i = maps.Count;
                    maps.Add(_compressed!.Load(_gd, MapPath(name), headers[i], first[i], colorSrgb: !unlit, opaque: ReadsOpaque(material, unlit)));
                    continue;
                }
                using var stream = File.OpenRead(material.MapPath(name));
                using var decoded = Texture2D.FromStream(_gd, stream);
                var pixels = new Color[decoded.Width * decoded.Height]; decoded.GetData(pixels);
                maps.Add(CreateMipmapped(_gd, pixels, decoded.Width, decoded.Height, name));
            }
            var resident = new Resident(maps.ToArray(), bytes, quality) { LastUse = ++_clock, LastUseSeconds = _seconds(), LastDetailSeconds = _seconds() };
            _resident.Add(key, resident); ResidentBytes += bytes;
            _deferredUntil.Remove(key);
            Console.WriteLine($"[hd] '{key}' resident: {bytes / 1048576.0:F2} MiB; total {ResidentBytes / 1048576.0:F2}/{_budget / 1048576.0:F0} MiB (all mips); first upload {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
            return resident.Maps;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        {
            foreach (var map in maps) map.Dispose();
            _failed.Add(key);
            Console.WriteLine($"[hd] '{key}' maps unavailable ({e.Message}); using native material");
            return null;
        }
    }

    /// <summary>Quantized requested resolution, shared by every user of an atlas.</summary>
    private static int QualityFor(float projectedPixels)
        => Math.Clamp((int)Math.Ceiling(Math.Log2(Math.Max(64, projectedPixels * 2))), 6, MaxQuality);
    private const int MaxQuality = 13;
    private static int FirstMip(HdDds map, int quality) => HdDds.SelectFirstMip(map.Width, map.Height, MathF.Pow(2, quality) / 2);

    private bool CompressedAvailable()
    {
        if (!_compressedAttempted) { _compressedAttempted = true; _compressed = HdCompressedUpload.TryCreate(); }
        return _compressed is not null;
    }

    /// <summary>File access only: also called off the drawing thread, once
    /// <see cref="CompressedAvailable"/> has succeeded on it.</summary>
    private HdDds[] ReadHeaders(HdPack.Material material, string[] names)
    {
        var headers = names.Select(name => material.Sizes is { } sizes ? HdDds.Of(sizes[name].Width, sizes[name].Height, sizes[name].Bc) : HdDds.Read(MapPath(material, name), name)).ToArray();
        if (!_compressed!.ReadsBc7 && headers.Any(h => h.Bc == 7))
            throw new InvalidDataException("BC7 unavailable; install the BC3 release zip");
        return headers;
    }

    private string MapPath(HdPack.Material material, string name)
    {
        string fallback = Path.Combine(material.Directory, name + ".fallback.dds");
        return material.Compressed && (name is "basecolor" or "emission") && (_forceBc3 || !_compressed!.Bptc) && File.Exists(fallback)
            ? fallback : material.MapPath(name);
    }

    public static long MipBytes(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        long bytes = 0;
        while (true)
        {
            bytes += (long)width * height * 4;
            if (width == 1 && height == 1) return bytes;
            width = Math.Max(1, width / 2); height = Math.Max(1, height / 2);
        }
    }
    private static long PngBytes(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[24]; stream.ReadExactly(header);
        if (!header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !header[12..16].SequenceEqual("IHDR"u8)) throw new InvalidDataException("invalid PNG header");
        int width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
        int height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
        if (width is < 1 or > 8192 || height is < 1 or > 8192) throw new InvalidDataException("PNG size out of range");
        return MipBytes(width, height);
    }

    public static Texture2D CreateMipmapped(GraphicsDevice gd, Color[] pixels, int width, int height, string map)
    {
        var texture = new Texture2D(gd, width, height, true, SurfaceFormat.Color);
        try
        {
            int level = 0;
            while (true)
            {
                texture.SetData(level++, null, pixels, 0, pixels.Length);
                if (width == 1 && height == 1) break;
                int w = Math.Max(1, width / 2), h = Math.Max(1, height / 2);
                var next = new Color[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        Vector3 sum = Vector3.Zero; float alpha = 0;
                        // Area coverage also retains the last row/column of odd-size PNGs.
                        int x0 = x * width / w, x1 = (x + 1) * width / w;
                        int y0 = y * height / h, y1 = (y + 1) * height / h;
                        for (int sy = y0; sy < y1; sy++)
                            for (int sx = x0; sx < x1; sx++)
                            {
                                var color = pixels[sy * width + sx]; var v = color.ToVector3();
                                if (map is "basecolor" or "emission") v = new(MathF.Pow(v.X, 2.2f), MathF.Pow(v.Y, 2.2f), MathF.Pow(v.Z, 2.2f));
                                if (map == "normal") v = v * 2 - Vector3.One;
                                sum += v; alpha += color.A / 255f;
                            }
                        int count = (x1 - x0) * (y1 - y0); sum /= count; alpha /= count;
                        if (map is "basecolor" or "emission") sum = new(MathF.Pow(sum.X, 1 / 2.2f), MathF.Pow(sum.Y, 1 / 2.2f), MathF.Pow(sum.Z, 1 / 2.2f));
                        if (map == "normal") sum = (sum.LengthSquared() > 1e-10f ? Vector3.Normalize(sum) : Vector3.UnitZ) * .5f + new Vector3(.5f);
                        next[y * w + x] = new Color(new Vector4(sum, alpha));
                    }
                pixels = next; width = w; height = h;
            }
            return texture;
        }
        catch { texture.Dispose(); throw; }
    }

    public void ResetResidency()
    {
        ResetStreaming();
        foreach (var resident in _resident.Values) foreach (var map in resident.Maps) map.Dispose();
        _resident.Clear(); _deferredUntil.Clear(); ResidentBytes = 0; _clock = 0;
    }
    public void Dispose()
    {
        if (Uploads.Sets > 0) LogTotals();
        ResetResidency();
        if (_ownsShaders) _shaders.Dispose();
    }
}
