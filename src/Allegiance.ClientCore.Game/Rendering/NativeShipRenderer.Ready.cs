using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core.Imaging;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

public sealed partial class NativeShipRenderer
{
    /// <summary>BR1 — a page's way to a remodel (<see cref="ReadyShip"/>): wait for its files, then one block for each step.</summary>
    private sealed class ReadyJob(NativeShipRenderer owner, LookKey own, string[] overrides) : LookJobBase(owner, own)
    {
        private const string Folder = "remodel/";
        private IEnumerator<HdUploadStep>? _work;
        private double _milliseconds, _worst;
        private int _steps;

        public override HdUploadStep Step()
        {
            long started = Stopwatch.GetTimestamp();
            try
            {
                _work ??= Work().GetEnumerator();
                bool more = _work.MoveNext();
                double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (more && _work.Current == HdUploadStep.Waiting) return HdUploadStep.Waiting;
                _milliseconds += ms; _worst = Math.Max(_worst, ms); _steps++;
                if (more) return HdUploadStep.Progress;
                Console.WriteLine($"[look] '{Own.Stem}' remodel ready: {_milliseconds:F1} ms in {_steps} steps, worst {_worst:F1} ms");
            }
            catch (Exception e)
            {
                Owner._noRemodel.Add(Own.Stem);
                Console.WriteLine($"[look] no remodel for '{Own.Stem}' ({e.Message}); drawing the classic model");
            }
            Dispose();
            return HdUploadStep.Finished;
        }

        public override void Dispose()
        {
            _work?.Dispose();   // closes its files
            _work = null;
            base.Dispose();
        }

        private static string PathOf(string stem) => Folder + stem.ToLowerInvariant() + ".mdl";

        private IEnumerable<HdUploadStep> Work()
        {
            string path = PathOf(Own.Stem);
            while (!ContentFiles.Here(path)) yield return HdUploadStep.Waiting;
            using var from = ContentFiles.Open("Content/" + path);
            var ship = ReadyShip.ReadShip(from);
            string[] names = ship.Textures.Concat(overrides.Where(Owner.RemodelHasTexture)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            string[] textures = names.Where(Owner.RemodelHasTexture).ToArray();
            bool here;
            do
            {
                here = true;
                foreach (string texture in textures) if (!Owner._textures.ContainsKey(new(ShipLook.Remodelled, texture))) here &= ContentFiles.Here(PathOf(texture));
                if (!here) yield return HdUploadStep.Waiting;
            }
            while (!here);
            foreach (string texture in textures)
                foreach (bool _ in Texture(texture)) yield return HdUploadStep.Progress;

            var made = new NativeShipGeometry?[ship.Meshes.Length];
            var points = new PbrVertex[ReadyShip.VertexBlock];
            var plain = new VertexPositionNormalTexture[ReadyShip.VertexBlock];
            var corners = new uint[ReadyShip.IndexBlock];
            byte[] bytes = ReadyShip.VertexBytes(), packed = [];
            for (int m = 0; m < made.Length; m++)
            {
                if (ship.Meshes[m] is not { } mesh) continue;
                var gd = Owner._gd;
                var indices = Made(new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, mesh.Indices, BufferUsage.WriteOnly));
                int last = 0;
                for (int at = 0, n; at < mesh.Indices; at += n)
                {
                    n = ReadyShip.ReadIndices(from, mesh.Indices - at, corners, ref packed, ref last);
                    indices.SetData(at * sizeof(uint), corners, 0, n);
                    yield return HdUploadStep.Progress;
                }
                var pbr = Made(new VertexBuffer(gd, typeof(PbrVertex), mesh.Vertices, BufferUsage.WriteOnly));
                var vertices = Made(new VertexBuffer(gd, typeof(VertexPositionNormalTexture), mesh.Vertices, BufferUsage.WriteOnly));
                int wide = PbrVertex.Declaration.VertexStride, narrow = VertexPositionNormalTexture.VertexDeclaration.VertexStride;
                for (int at = 0, n; at < mesh.Vertices; at += n)
                {
                    n = ReadyShip.ReadVertices(from, mesh.Vertices - at, points, bytes);
                    for (int i = 0; i < n; i++) plain[i] = ReadyShip.Plain(points[i]);
                    pbr.SetData(at * wide, points, 0, n, wide);
                    vertices.SetData(at * narrow, plain, 0, n, narrow);
                    yield return HdUploadStep.Progress;
                }
                int which = m;
                made[m] = NativeShipGeometry.Uploaded(vertices, indices, new(mesh.Parts, mesh.Reach, pbr, () =>
                {
                    using var again = ContentFiles.Open("Content/" + path);
                    return ReadyShip.ReadPlain(again, which);
                }), mesh.MeshRadius, mesh.MaxVertexRadius);
            }
            if (made[0] is not { } hull) throw new InvalidDataException("it has no mesh");
            Owner._parsed[Own] = ship.File;
            if (ship.Sockets is { } sockets) Owner._sockets[Own] = sockets;
            Owner._lookStems[Own] = names;
            Owner._lodLevels[Own] = made.Skip(1).Select(level => level!).ToList();   // null: the caller uses the base mesh
            Owner._models[Own] = hull;
            KeepBuffers();
            ContentFiles.LetGo(path);
            ContentFiles.Here(Folder + Own.Stem.ToLowerInvariant() + ".hit");   // small, and wanted at the first hit
        }

        private IEnumerable<bool> Texture(string stem)
        {
            var key = new LookKey(ShipLook.Remodelled, stem);
            if (Owner._textures.ContainsKey(key)) yield break;
            _ = Owner._remodelHd!.ReverseMeshV(stem);   // reads the file, and remembers
            Texture2D texture = null!;
            foreach (bool _ in ReadyShip.Upload(Owner._gd, "Content/" + PathOf(stem), t => texture = Made(t))) yield return true;
            if (Owner._textures.TryAdd(key, texture)) Taken(texture);   // else another ship has brought it meanwhile
            ContentFiles.LetGo(PathOf(stem));
        }
    }

    /// <summary>What the two kinds of jobs share: their place in the queue, and what they have made until it belongs to the caches.</summary>
    private abstract class LookJobBase(NativeShipRenderer owner, LookKey own) : IHdUploadJob, IDisposable
    {
        protected NativeShipRenderer Owner => owner;
        protected LookKey Own => own;
        private readonly List<GraphicsResource> _made = [];
        public HdUploadPriority Priority { get; set; } = HdUploadPriority.Visible;
        public bool Drawable => false;
        public abstract HdUploadStep Step();

        protected T Made<T>(T resource) where T : GraphicsResource { _made.Add(resource); return resource; }
        protected void Taken(GraphicsResource resource) => _made.Remove(resource);
        protected void KeepBuffers() => _made.RemoveAll(r => r is not Texture2D);

        /// <summary>Drop what did not make it into the caches.</summary>
        public virtual void Dispose()
        {
            if (owner._lookJobs.TryGetValue(own, out var listed) && ReferenceEquals(listed, this)) owner._lookJobs.Remove(own);
            foreach (var resource in _made) resource.Dispose();
            _made.Clear();
        }
    }
}
