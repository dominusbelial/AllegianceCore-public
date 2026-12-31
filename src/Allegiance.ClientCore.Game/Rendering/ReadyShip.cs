using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using SimVec = Allegiance.Core.Collision.Vector3;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BR1 — a remodelled ship prepared ahead, for a page. Preparing one takes a desktop's worker a good part of a second (reading the
/// model, tangents, engine openings); a page has one thread, so its picture would stand still. <c>tools/br1-ready-looks</c> does that work
/// once, with the desktop's own code, and the page only copies the result to the graphics card, slice by slice.
///
/// <para>A ready file has the name of the file it stands for. Remodels are painted for reversed rows
/// (<see cref="HdMaterialRenderer.ReverseMeshV"/>), so only those vertices are stored; the plain ones differ in one sign.</para></summary>
internal static class ReadyShip
{
    private const uint ShipMark = 0x31534C41, TextureMark = 0x31544C41;   // "ALS1", "ALT1"
    internal const int VertexBlock = 2048, IndexBlock = 16384;
    private const int PackedVertex = 12 + 8 + 6 + 8;

    internal sealed record Mesh(NativeStationPart[] Parts, int Vertices, int Indices, float MeshRadius, float MaxVertexRadius, float Reach);
    internal sealed record Ship(MdlFile File, string[] Textures, EngineSocket[]? Sockets, Mesh?[] Meshes);
    internal sealed record Texture(int Width, int Height, int Levels);

    // ── writing (the tool) ─────────────────────────────────────────────

    /// <param name="classic">The original's model of the same name, or null; engine openings are looked for at its frames.</param>
    public static void WriteShip(Stream to, string stem, byte[] model, byte[]? classic, Func<string, bool> textureExists)
    {
        var file = MdlFile.Parse(model);
        var textures = HdPrewarm.TextureStems(file, new(stem, null), textureExists).ToArray();
        if (textures.FirstOrDefault(t => !textureExists(t)) is { } missing) throw new InvalidDataException($"texture '{missing}' is missing");
        IReadOnlyList<EngineSocket>? sockets = null;
        if (classic is not null)
        {
            var original = MdlFile.Parse(classic);
            sockets = EngineSockets.Measure(file.Meshes, original.Frames, EngineSockets.Measure(original));
        }
        using var w = new BinaryWriter(to, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(ShipMark);
        foreach (var names in new[] { file.Namespaces, file.Imports, file.Exports, textures }) { w.Write(names.Count); foreach (string name in names) w.Write(name); }
        w.Write(file.Frames.Count);
        foreach (var f in file.Frames) { w.Write(f.Name); Floats(f.Position); Floats(f.Forward); Floats(f.Up); }
        w.Write(file.Lights.Count);
        foreach (var l in file.Lights)
        {
            Floats(l.Color); Floats(l.Position);
            foreach (float value in new[] { l.Period, l.Phase, l.RampUp, l.Hold, l.RampDown }) w.Write(value);
        }
        w.Write(sockets?.Count ?? -1);
        foreach (var s in sockets ?? [])
        {
            foreach (var v in new[] { s.Centre, s.AxisA, s.AxisB, s.Frame }) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
            w.Write(s.Hollow); w.Write(s.Spacing); w.Write((int)s.Kind);
        }
        var sources = file.LodLevels.Select(l => l.Meshes).Prepend(file.Meshes).ToArray();
        w.Write(sources.Length);
        var bodies = new List<(PbrVertex[] Vertices, uint[] Indices)>();
        for (int i = 0; i < sources.Length; i++)
        {
            w.Write(i == 0 ? 0f : file.LodLevels[i - 1].PixelRadius);
            w.Write(sources[i].Count);
            foreach (var m in sources[i]) { w.Write(m.TextureStem is not null); if (m.TextureStem is { } own) w.Write(own); w.Write(m.TriangleCount); }
            VertexPositionNormalTexture[] vertices; uint[] indices;
            try { NativeShipRenderer.NativeShipGeometry.Merge(sources[i], out vertices, out indices); }
            catch (InvalidDataException) when (i > 0) { w.Write(0); continue; }   // the base mesh is drawn instead
            var ready = PbrVertex.Build(NativeMaterialParts.ReverseTextureV(vertices), indices);
            w.Write(ready.Length); w.Write(indices.Length);
            w.Write(NativeShipResolver.MergedRadius(sources[i]));
            w.Write(NativeShipResolver.MaxVertexRadius(sources[i], i == 0 ? NativeShipResolver.LevelsForRadius(stem, file) : null));
            w.Write(vertices.Max(v => v.Position.Length()));
            bodies.Add((ready, indices));
        }
        foreach (var (vertices, indices) in bodies) { WriteIndices(w, indices); WriteVertices(w, vertices); }

        void Floats(float[] values) { w.Write((byte)values.Length); foreach (float value in values) w.Write(value); }
    }

    /// <summary>A block holds one attribute after the other, because equal kinds of numbers compress better.</summary>
    internal static void WriteVertices(BinaryWriter w, PbrVertex[] all)
    {
        for (int at = 0; at < all.Length; at += VertexBlock)
        {
            var block = all.AsSpan(at, Math.Min(VertexBlock, all.Length - at));
            foreach (var v in block) { w.Write(v.Position.X); w.Write(v.Position.Y); w.Write(v.Position.Z); }
            foreach (var v in block) { w.Write(v.TexCoord.X); w.Write(v.TexCoord.Y); }
            foreach (var v in block) { Unit(v.Normal.X); Unit(v.Normal.Y); Unit(v.Normal.Z); }
            foreach (var v in block) { Unit(v.Tangent.X); Unit(v.Tangent.Y); Unit(v.Tangent.Z); Unit(v.Tangent.W); }
        }
        void Unit(float value) => w.Write((short)MathF.Round(Math.Clamp(float.IsFinite(value) ? value : 0, -1, 1) * 32767));
    }

    /// <summary>The surface that marks of hits lie on (<see cref="HullSurfaces"/>): the finest level of the model with at most
    /// <see cref="SurfaceTriangles"/> triangles. Sorting a whole remodel's would hold a page's picture for a tenth of a second.</summary>
    /// <returns>False, and nothing written: even the coarsest level is far too large. Hits on it show sparks alone.</returns>
    public static bool WriteSurface(Stream to, byte[] model)
    {
        var file = MdlFile.Parse(model);
        var levels = file.LodLevels.Select(l => l.Meshes).Prepend(file.Meshes).Where(m => m.Sum(p => p.TriangleCount) > 0).ToArray();
        var chosen = levels.FirstOrDefault(m => m.Sum(p => p.TriangleCount) <= SurfaceTriangles) ?? levels.MinBy(m => m.Sum(p => p.TriangleCount));
        if (chosen is null || chosen.Sum(p => p.TriangleCount) > 4 * SurfaceTriangles) return false;
        NativeShipRenderer.NativeShipGeometry.Merge(chosen, out var vertices, out var indices);
        using var w = new BinaryWriter(to, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(vertices.Length); w.Write(indices.Length);
        WriteIndices(w, indices);
        WriteVertices(w, PbrVertex.Build(vertices, indices));
        return true;
    }

    internal const int SurfaceTriangles = 6000;

    public static RayMesh ReadSurface(Stream from)
    {
        Span<byte> counts = stackalloc byte[8];
        from.ReadExactly(counts);
        var points = new Vector3[BinaryPrimitives.ReadInt32LittleEndian(counts)];
        var (normals, order) = (new Vector3[points.Length], new uint[BinaryPrimitives.ReadInt32LittleEndian(counts[4..])]);
        byte[] bytes = VertexBytes(), packed = [];
        var corners = new uint[IndexBlock];
        var block = new PbrVertex[VertexBlock];
        int last = 0;
        for (int at = 0, n; at < order.Length; at += n) { n = ReadIndices(from, order.Length - at, corners, ref packed, ref last); corners.AsSpan(0, n).CopyTo(order.AsSpan(at)); }
        for (int at = 0, n; at < points.Length; at += n)
        {
            n = ReadVertices(from, points.Length - at, block, bytes);
            for (int i = 0; i < n; i++) (points[at + i], normals[at + i]) = (block[i].Position, block[i].Normal);
        }
        return new(points, normals, order);
    }

    /// <summary>Neighbours in the list are close to each other, so the steps between them mostly fit in one byte.</summary>
    internal static void WriteIndices(BinaryWriter w, uint[] all)
    {
        int last = 0;
        for (int at = 0; at < all.Length; at += IndexBlock)
        {
            using var bytes = new MemoryStream();
            foreach (uint index in all.AsSpan(at, Math.Min(IndexBlock, all.Length - at)))
            {
                int step = (int)index - last;
                last = (int)index;
                for (uint rest = (uint)(step << 1 ^ step >> 31); ; rest >>= 7)
                {
                    bytes.WriteByte((byte)(rest < 128 ? rest : rest | 128));
                    if (rest < 128) break;
                }
            }
            w.Write((int)bytes.Length);
            w.Write(bytes.ToArray());
        }
    }

    /// <summary>The paint, in blocks and at most <paramref name="largest"/> texels wide. The new look shows it without the maps' damage masks. A
    /// page cannot hide such a mask, so it draws this instead of <c>basecolor.dds</c>; the size is the same. The first four bytes stay those of the
    /// original: they tell which way its rows run (<see cref="HdPackSource.HasReversedRows"/>).</summary>
    public static void WriteTexture(Stream to, byte[] file, int largest = 1024, bool flip = false)
    {
        if (file.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(file) != MdlTextureDecoder.MdlMagic) throw new InvalidDataException("not a binary texture");
        var pixels = MdlTextureDecoder.Decode(file, flipVertical: flip, 4096 * 4096 * 4);
        int width = pixels.Width, height = pixels.Height;
        var levels = new List<Rgba32[]> { MemoryMarshal.Cast<byte, Rgba32>(pixels.Rgba.AsSpan(0, pixels.ByteCount)).ToArray() };
        levels.AddRange(NativeShipRenderer.SmallerLevels(pixels));
        while (Math.Max(width, height) > largest) { levels.RemoveAt(0); MipmapChain.NextLevelSize(width, height, out width, out height); }
        using var w = new BinaryWriter(to, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(file.AsSpan(0, 4)); w.Write(TextureMark);
        w.Write(width); w.Write(height); w.Write(levels.Count);
        foreach (var level in levels) { w.Write(BlockPaint.Pack(level, width, height)); MipmapChain.NextLevelSize(width, height, out width, out height); }
    }

    // ── reading (the page) ─────────────────────────────────────────────

    public static Ship ReadShip(Stream from)
    {
        using var r = new BinaryReader(from, System.Text.Encoding.UTF8, leaveOpen: true);
        if (r.ReadUInt32() != ShipMark) throw new InvalidDataException("not a ready ship");
        string[] spaces = Names(), imports = Names(), exports = Names(), textures = Names();
        var frames = new MdlFrame[r.ReadInt32()];
        for (int i = 0; i < frames.Length; i++) frames[i] = new() { Name = r.ReadString(), Position = Floats(), Forward = Floats(), Up = Floats() };
        var lights = new MdlLight[r.ReadInt32()];
        for (int i = 0; i < lights.Length; i++) lights[i] = new(Floats(), Floats(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        int found = r.ReadInt32();
        var sockets = found < 0 ? null : new EngineSocket[found];
        for (int i = 0; i < found; i++) sockets![i] = new(Place(), Place(), Place(), Place(), r.ReadSingle(), r.ReadSingle(), (EngineSocketKind)r.ReadInt32());
        var meshes = new Mesh?[r.ReadInt32()];
        var named = new MdlMesh[meshes.Length][];
        var levels = new List<MdlLodLevel>();
        for (int i = 0; i < meshes.Length; i++)
        {
            float pixels = r.ReadSingle();
            var parts = new NativeStationPart[r.ReadInt32()];
            named[i] = new MdlMesh[parts.Length];
            for (int p = 0, start = 0; p < parts.Length; p++)
            {
                string? own = r.ReadBoolean() ? r.ReadString() : null;
                parts[p] = new(own, start, r.ReadInt32());
                start += parts[p].TriangleCount * 3;
                named[i][p] = new() { Positions = [], TexCoords = [], Normals = [], Indices = [], TextureStem = own };
            }
            if (i > 0) levels.Add(new() { PixelRadius = pixels, Meshes = named[i] });
            int vertices = r.ReadInt32();
            if (vertices > 0) meshes[i] = new(parts, vertices, r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        }
        return new(MdlFile.Named(spaces, imports, exports, frames, lights, named[0], levels), textures, sockets, meshes);

        string[] Names() { var names = new string[r.ReadInt32()]; for (int i = 0; i < names.Length; i++) names[i] = r.ReadString(); return names; }
        float[] Floats() { var values = new float[r.ReadByte()]; for (int i = 0; i < values.Length; i++) values[i] = r.ReadSingle(); return values; }
        SimVec Place() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    }

    public static Texture ReadTexture(Stream from)
    {
        using var r = new BinaryReader(from, System.Text.Encoding.UTF8, leaveOpen: true);
        r.ReadUInt32();
        if (r.ReadUInt32() != TextureMark) throw new InvalidDataException("not a ready texture");
        return new(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
    }

    /// <summary>The graphics card's copy of a ready texture, some rows at a time. The caller gets it at once and owns it.</summary>
    public static IEnumerable<bool> Upload(GraphicsDevice gd, string path, Func<Texture2D, Texture2D> made)
    {
        using var from = ContentFiles.Open(path);
        var (width, height, levels) = ReadTexture(from);
        var texture = made(new Texture2D(gd, width, height, true, SurfaceFormat.Dxt1));
        byte[] bytes = [];
        for (int level = 0; level < levels; level++)
        {
            if (level > 0) MipmapChain.NextLevelSize(width, height, out width, out height);
            int row = (width + 3) / 4 * 8, rows = (height + 3) / 4, most = Math.Max(1, HdSlicePlan.SliceBytes / row);
            for (int y = 0; y < rows; y += most)
            {
                int count = Math.Min(most, rows - y);
                if (bytes.Length < count * row) bytes = new byte[count * row];
                from.ReadExactly(bytes, 0, count * row);
                Rectangle? part = count == rows ? null : new Rectangle(0, y * 4, width, Math.Min(count * 4, height - y * 4));
                texture.SetData(level, part, bytes, 0, count * row);
                if (width >= 256) yield return true;   // the small ones go together
            }
        }
    }

    /// <summary>The next block of a mesh's indices. <paramref name="last"/> goes from block to block, starting at 0.</summary>
    public static int ReadIndices(Stream from, int left, uint[] block, ref byte[] bytes, ref int last)
    {
        Span<byte> size = stackalloc byte[4];
        from.ReadExactly(size);
        int length = BinaryPrimitives.ReadInt32LittleEndian(size), count = Math.Min(IndexBlock, left), at = 0;
        if (length < count || length > count * 5) throw new InvalidDataException("damaged index block");
        if (bytes.Length < length) bytes = new byte[length];
        from.ReadExactly(bytes, 0, length);
        for (int i = 0; i < count; i++)
        {
            uint value = 0;
            for (int shift = 0; ; shift += 7)
            {
                byte part = bytes[at++];
                value |= (uint)(part & 127) << shift;
                if (part < 128) break;
            }
            last += (int)(value >> 1) ^ -(int)(value & 1);
            block[i] = (uint)last;
        }
        return count;
    }

    public static int ReadVertices(Stream from, int left, PbrVertex[] block, byte[] bytes)
    {
        int count = Math.Min(VertexBlock, left);
        from.ReadExactly(bytes, 0, count * PackedVertex);
        var places = MemoryMarshal.Cast<byte, Vector3>(bytes.AsSpan(0, count * 12));
        var points = MemoryMarshal.Cast<byte, Vector2>(bytes.AsSpan(count * 12, count * 8));
        var normals = MemoryMarshal.Cast<byte, short>(bytes.AsSpan(count * 20, count * 6));
        var tangents = MemoryMarshal.Cast<byte, short>(bytes.AsSpan(count * 26, count * 8));
        const float unit = 1f / 32767;
        for (int i = 0; i < count; i++)
        {
            ref var v = ref block[i];
            v.Position = places[i];
            v.TexCoord = points[i];
            v.Normal = new(normals[3 * i] * unit, normals[3 * i + 1] * unit, normals[3 * i + 2] * unit);
            v.Tangent = new(tangents[4 * i] * unit, tangents[4 * i + 1] * unit, tangents[4 * i + 2] * unit, tangents[4 * i + 3] * unit);
        }
        return count;
    }

    public static byte[] VertexBytes() => new byte[VertexBlock * PackedVertex];

    public static VertexPositionNormalTexture Plain(in PbrVertex v) => new(v.Position, v.Normal, new(v.TexCoord.X, 1f - v.TexCoord.Y));

    /// <summary>One mesh whole, for the rare draw that needs vertices nobody expected.</summary>
    public static (VertexPositionNormalTexture[], uint[]) ReadPlain(Stream from, int wanted)
    {
        var ship = ReadShip(from);
        byte[] bytes = VertexBytes(), packed = [];
        var corners = new uint[IndexBlock];
        var points = new PbrVertex[VertexBlock];
        for (int m = 0; ; m++)
        {
            if (ship.Meshes[m] is not { } mesh) continue;
            var indices = new uint[mesh.Indices];
            var vertices = new VertexPositionNormalTexture[mesh.Vertices];
            int last = 0;
            for (int at = 0, n; at < indices.Length; at += n) { n = ReadIndices(from, indices.Length - at, corners, ref packed, ref last); corners.AsSpan(0, n).CopyTo(indices.AsSpan(at)); }
            for (int at = 0, n; at < vertices.Length; at += n) { n = ReadVertices(from, vertices.Length - at, points, bytes); for (int i = 0; i < n; i++) vertices[at + i] = Plain(points[i]); }
            if (m == wanted) return (vertices, indices);
        }
    }
}
