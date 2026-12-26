using System.Collections.Concurrent;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.Flight;

/// <summary>
/// OS2 — the collision shapes (<c>.cvh</c>) the own-ship bounce needs, read one after another off the game thread so
/// that entering a sector costs no frame. Until a shape is there, or when the artwork has none, <see cref="Get"/> says
/// null, and the client does not bounce off that body. Except for <paramref name="read"/>, game thread only.
/// </summary>
/// <param name="read">Model name to shape, null when there is no file. Runs on a worker.</param>
public sealed class CollisionShapes(Func<string, CvhFile?> read)
{
    private readonly Dictionary<string, CvhFile?> _shapes = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<(string Model, CvhFile? Shape)> _read = new();
    private Task _worker = Task.CompletedTask;

    /// <summary>Changes when a shape has arrived.</summary>
    public int Version { get; private set; }

    /// <summary>Take in what the worker has read. Once a frame.</summary>
    public void Collect()
    {
        while (_read.TryDequeue(out var done))
        {
            _shapes[done.Model] = done.Shape;
            if (done.Shape is not null) Version++;
        }
    }

    /// <summary>The shape, or null: not read yet (it is asked for now), or none.</summary>
    public CvhFile? Get(string model)
    {
        if (_shapes.TryGetValue(model, out var shape)) return shape;
        Ask(model);
        return null;
    }

    // Apart from Get, whose usual answer would else allocate for the worker's closure too.
    private void Ask(string model)
    {
        _shapes[model] = null;
        _worker = _worker.ContinueWith(_ => _read.Enqueue((model, Read(model))), TaskScheduler.Default);
    }

    /// <summary>Ask again for what was missing: the browser fetches a sector's files while it is entered.</summary>
    public void RetryMissing()
    {
        if (!_worker.IsCompleted) return;
        foreach (var model in _shapes.Where(s => s.Value is null).Select(s => s.Key).ToArray()) _shapes.Remove(model);
    }

    /// <summary>Wait for everything asked for (tests, measurements).</summary>
    public void Finish() { _worker.Wait(); Collect(); }

    private CvhFile? Read(string model)
    {
        try
        {
            if (read(model) is not { } shape) return null;
            // Builds the tables a contact needs, which would otherwise cost the first touch.
            _ = new Collider(null, Vector3.Zero, Vector3.Zero, Orientation.Identity, shape, shape.Radius, isStatic: true);
            return shape;
        }
        catch (Exception e)
        {
            Console.WriteLine($"[sim] collision shape {model} not usable: {e.Message}");
            return null;
        }
    }
}
