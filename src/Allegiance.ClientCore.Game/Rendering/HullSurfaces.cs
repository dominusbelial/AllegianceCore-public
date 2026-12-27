using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HH1 — the <see cref="RayMesh"/> of each model that was hit, made at its first hit. Small models at once; the large ones of a remodel
/// on another thread, so that a hit never holds up a frame.</summary>
public sealed class HullSurfaces
{
    /// <summary>Corners in a model that is sorted at once: about a millisecond.</summary>
    internal const int AtOnce = 3 * 1500;

    private readonly Dictionary<IReadOnlyList<MdlMesh>, Task<RayMesh>> _made = new(ReferenceEqualityComparer.Instance);

    /// <summary>The surface, or null while it is being made or when the model has none.</summary>
    /// <param name="read">For a model that keeps no geometry in main memory (a loaded remodel): reads it again, on another thread.</param>
    public RayMesh? Of(IReadOnlyList<MdlMesh> model, Func<IReadOnlyList<MdlMesh>>? read = null)
    {
        if (!_made.TryGetValue(model, out var task)) _made[model] = task = read is null ? Start(model) : Task.Run(() => RayMesh.From(read()));
        return task.IsCompletedSuccessfully && task.Result.Triangles > 0 ? task.Result : null;
    }

    private static Task<RayMesh> Start(IReadOnlyList<MdlMesh> model)
    {
        int corners = 0;
        foreach (var mesh in model) corners += mesh.Indices.Length;
        return corners <= AtOnce ? Task.FromResult(RayMesh.From(model)) : Task.Run(() => RayMesh.From(model));
    }
}
