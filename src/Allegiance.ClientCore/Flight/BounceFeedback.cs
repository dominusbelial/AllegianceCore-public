using Allegiance.Core.Collision;

namespace Allegiance.ClientCore.Flight;

/// <summary>
/// OS2 — one noise and one shake for each bounce of the own ship off a station or rock. The client works the bounce
/// out itself and shows it at the contact, as native does (<c>Igc/shipIGC.cpp:1003-1006</c>, run on the player's own
/// machine); the server's <c>COLLISION_EVENT</c> for the same bounce follows about one way later and is then left out.
/// Where the client did not see the bounce coming, the server's message is what the player hears.
/// </summary>
public sealed class BounceFeedback
{
    /// <summary>The two halves of one bounce are at most this far apart in time. A lost packet is sent again after
    /// a few hundred milliseconds, so the message can be that late.</summary>
    public const double PairSeconds = 1.5;
    /// <summary>... and in space: the two contact points differ by a little steering.</summary>
    public const float PairDistance = 60f;
    /// <summary>The server looks up to one tick ahead, so without delay its message can come first.</summary>
    public const double EarlySeconds = 0.3;

    /// <summary>A ship jammed in a gap bounces in every frame. No more than one noise in this time, as it was when the
    /// server's messages, at most one a tick, were what the player heard.</summary>
    public const double RepeatSeconds = 0.1;

    private double _lastShown = double.NegativeInfinity;
    private readonly (Vector3 At, double Time)[] _predicted = new (Vector3, double)[16];
    private int _next, _count;
    private (Vector3 At, double Time)? _shownEarly;

    /// <summary>The client bounced its ship. True when this bounce is to be heard and felt now.</summary>
    public bool Predicted(Vector3 at, double now)
    {
        _predicted[_next] = (at, now);
        _next = (_next + 1) % _predicted.Length;
        if (_count < _predicted.Length) _count++;
        if (_shownEarly is { } shown)
        {
            _shownEarly = null;
            if (now - shown.Time <= EarlySeconds && Near(at, shown.At)) return false;
        }
        return Show(now);
    }

    /// <summary>The server reports a bounce of the own ship. True when the client had not shown it.</summary>
    public bool FromServer(Vector3 at, double now)
    {
        // Not used up: along a wall the server may split one scrape into more touches than the client did.
        for (int i = 0; i < _count; i++)
            if (now - _predicted[i].Time <= PairSeconds && Near(at, _predicted[i].At)) return false;
        _shownEarly = (at, now);
        return Show(now);
    }

    private bool Show(double now)
    {
        if (now - _lastShown < RepeatSeconds) return false;
        _lastShown = now;
        return true;
    }

    private static bool Near(Vector3 a, Vector3 b) => (a - b).LengthSquared() <= PairDistance * PairDistance;
}
