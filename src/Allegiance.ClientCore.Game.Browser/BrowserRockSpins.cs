using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>The attitude of a rock, worked out only after its sphere passes culling. The seconds come
/// from the world (<see cref="State.ClientWorld.AsteroidSpinSeconds"/>, HS1), so a rock keeps its phase
/// while it is off screen or in another sector (native rate × elapsed simulation seconds,
/// Igc/modelIGC.cpp:85-99).</summary>
public sealed class BrowserRockSpins
{
    private readonly Dictionary<short, (AsteroidSpin Spin, Matrix Facing)> _rocks = new();
    public void Register(DataAsteroidIGC rock)
    {
        var facing = new Orientation();
        if (rock.Forward is { Length: 3 } f && rock.Up is { Length: 3 } u) facing.Set(new(f[0], f[1], f[2]), new(u[0], u[1], u[2]));
        _rocks[rock.AsteroidId] = (AsteroidSpin.FromWire(rock.Rotation), PoseConverter.ToXnaRotation(facing));
    }
    public float Angle(short id, double seconds)
    {
        var spin = _rocks[id].Spin;
        spin.SetElapsed(seconds);
        return spin.Angle;
    }
    /// <summary>The turn since the export alone; the target pane adds the facing itself.</summary>
    public Matrix Rotation(short id, double seconds)
    {
        var axis = _rocks[id].Spin.Axis;
        return Matrix.CreateFromAxisAngle(new Vector3(axis.X, axis.Y, axis.Z), Angle(id, seconds));
    }
    /// <summary>The attitude the server collides with: the exported facing, turned on.</summary>
    public Matrix Attitude(short id, double seconds) => _rocks[id].Facing * Rotation(id, seconds);
    public void Clear() => _rocks.Clear();
}
