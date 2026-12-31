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
        if (!_made.TryGetValue(model, out var task)) _made[model] = task = read is null ? Start(model) : OneThread.Run("hull surface", () => RayMesh.From(read()));
        return task.IsCompletedSuccessfully && task.Result.Triangles > 0 ? task.Result : null;
    }

    private readonly Dictionary<string, RayMesh?> _ready = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>BR1 — a page's surface of a remodel, from a small file made ahead (<see cref="ReadyShip.WriteSurface"/>). Null until it is here.</summary>
    public RayMesh? OfReady(string stem)
    {
        if (_ready.TryGetValue(stem, out var surface)) return surface;
        string path = $"remodel/{stem.ToLowerInvariant()}.hit";
        if (!ContentFiles.Here(path)) return null;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { using var from = ContentFiles.Open("Content/" + path); surface = ReadyShip.ReadSurface(from); }
        catch (Exception e) { Console.WriteLine($"[hull-hits] no surface for '{stem}' ({e.Message})"); }
        ContentFiles.LetGo(path);
        OneThread.Told($"the surface of '{stem}'", started);
        return _ready[stem] = surface is { Triangles: > 0 } ? surface : null;
    }

    private static Task<RayMesh> Start(IReadOnlyList<MdlMesh> model)
    {
        int corners = 0;
        foreach (var mesh in model) corners += mesh.Indices.Length;
        return corners <= AtOnce ? Task.FromResult(RayMesh.From(model)) : OneThread.Run("hull surface", () => RayMesh.From(model));
    }
}
