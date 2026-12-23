using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.State;

/// <summary>
/// BB2 — the two world directions an explosion's shock ring grows along. Native passes the exploding object's own
/// forward and right (<c>WinTrek/trekigc.cpp:180-193</c>) and spans the ring's decal with them
/// (<c>effect/explosion.cpp:160-169</c>).
/// </summary>
public readonly record struct ShockRingAxes(Vector3 Forward, Vector3 Right)
{
    /// <summary>What native uses for a blast without an object (<c>WinTrek/trekigc.cpp:195-210</c>).</summary>
    public static readonly ShockRingAxes Point = new(new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f));

    public static ShockRingAxes Of(Orientation orientation) => new(orientation.GetForward(), orientation.GetRight());

    /// <summary>A static object's axes from its exported forward and up.</summary>
    public static ShockRingAxes Of(float[] forward, float[] up)
    {
        var o = new Orientation();
        o.Set(new Vector3(forward[0], forward[1], forward[2]), new Vector3(up[0], up[1], up[2]));
        return Of(o);
    }
}

/// <summary>BB2 — where an explosion's <see cref="ShockRingAxes"/> came from.</summary>
public enum ShockRingSource : byte
{
    /// <summary>A blast without an object: native's fixed axes, as native.</summary>
    Point,
    /// <summary>The object's last orientation known from the server.</summary>
    LastKnown,
    /// <summary>The orientation the object was last drawn with.</summary>
    LastDrawn,
    /// <summary>An object exploded that this client has no orientation for: native's fixed axes as a stand-in.</summary>
    Unknown,
}
