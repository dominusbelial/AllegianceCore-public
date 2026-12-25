using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>DS1 — how much damage and missile smoke there is. Native emits per picture: the distance flown since the last one,
/// at least 1 and at most <c>s_iShowSmoke</c> (<c>effect/thinggeo.cpp:711-716,768-775</c>). So its density depends on the frame
/// rate. Here the number per second is the one native has at <see cref="Fps"/>, and the births are spread evenly over time, so
/// every frame rate shows the same smoke.</summary>
public static class NativeSmoke
{
    /// <summary><c>SmokeEffects</c> loads as 3 (<c>WinTrek/WinTrek.cpp:3293,5024-5033</c>), which replaces the 1 of <c>thinggeo.cpp:1679</c>.</summary>
    public const int ShowSmoke = 3;

    /// <summary>The frame rate whose density is shown at all of them.</summary>
    public const float Fps = 60f;

    /// <summary>Puffs per second from one damage vent (<c>thinggeo.cpp:704-716</c>): one per picture, two from 120 units a second, three from 180.</summary>
    public static float DamagePerSecond(float speed) => Fps * Math.Clamp((int)(speed / Fps), 1, ShowSmoke);

    /// <summary>Particle pairs per second from one "rocket" frame at full thrust (<c>thinggeo.cpp:763-775</c>).</summary>
    public static float ExhaustPerSecond(float speed, float size) => Fps * Math.Clamp((int)(2f * speed / Fps / size), 1, ShowSmoke);

    /// <summary>The particles one emitter lets go between <paramref name="now"/> - <paramref name="dt"/> and <paramref name="now"/>.
    /// Birth number k of a rate falls at (k - phase) / rate, so consecutive frames neither skip nor repeat one.</summary>
    /// <param name="newest">Age of the youngest; each earlier one is 1 / rate older.</param>
    public static int Births(double now, float dt, float perSecond, float phase, out float newest)
    {
        newest = 0f;
        if (!(perSecond > 0f) || !(dt > 0f)) return 0;
        double end = now * perSecond + phase, last = Math.Floor(end);
        newest = (float)((end - last) / perSecond);
        return (int)(last - Math.Floor((now - dt) * perSecond + phase));
    }

    /// <summary>A steady start within the first interval, so that ships and vents do not all puff in the same frame.</summary>
    public static float Phase(int id, int point)
    {
        double p = id * 0.6180339887498949 + point * 0.7548776662466927;
        return (float)(p - Math.Floor(p));
    }

    /// <summary>A fixed turn for the whole life of a particle, as native's <c>m_fAngle</c> (<c>effect/particlegeo.cpp:237</c>).</summary>
    public static float Angle(uint seed) => (EnhancedVfx.Hash(seed) & 0xFFFFu) * (MathF.Tau / 65536f);
}

/// <summary>DS1 — who gets the places of a full pool. As long as everything fits, everyone has native's density. When it does
/// not, every emitter keeps the same thin share of a quarter of the pool, and the rest goes to the nearest ones in full. The
/// limit found in one frame applies to the next.</summary>
public sealed class SmokeShare
{
    private const float ForAll = 0.25f, Room = 0.95f;
    private readonly float _room;
    private float[] _distance = new float[1024], _need = new float[1024];
    private int _count;
    private float _near = float.PositiveInfinity, _edge = float.PositiveInfinity, _edgeShare = 1f, _far = 1f;

    public SmokeShare(int capacity) => _room = capacity * Room;

    /// <summary>The part of its smoke an emitter lets go. <paramref name="need"/> is how many particles it has alive at full density.</summary>
    public float Of(float distance, float need)
    {
        if (_count == _need.Length) { Array.Resize(ref _distance, _count * 2); Array.Resize(ref _need, _count * 2); }
        (_distance[_count], _need[_count]) = (distance, need); _count++;
        return distance < _near ? 1f : distance < _edge ? _edgeShare : _far;
    }

    /// <summary>Settles the shares from what was asked for since the last call.</summary>
    public void Settle()
    {
        float total = 0f;
        for (int i = 0; i < _count; i++) total += _need[i];
        (_near, _edge, _edgeShare, _far) = (float.PositiveInfinity, float.PositiveInfinity, 1f, 1f);
        if (total > _room)
        {
            _far = ForAll * _room / total;
            Array.Sort(_distance, _need, 0, _count);
            float left = _room - _far * total;
            int i = 0;
            for (; i < _count && _need[i] * (1f - _far) <= left; i++) left -= _need[i] * (1f - _far);
            _near = Between(i - 1);
            _edge = Between(i);
            _edgeShare = _far + left / _need[Math.Min(i, _count - 1)];
        }
        _count = 0;
    }

    public void Reset() { _count = 0; Settle(); }

    /// <summary>Half way from emitter i to the next one, so that moving a little does not change sides.</summary>
    private float Between(int i) => i < 0 ? float.NegativeInfinity : i + 1 >= _count ? float.PositiveInfinity : (_distance[i] + _distance[i + 1]) * 0.5f;
}

/// <summary>DS1 — where a missile model lets its exhaust go, in the drawn mesh's own axes, and how large it is.</summary>
/// <param name="Rockets">The model's "rocket" frames (<c>thinggeo.cpp:786-788</c>). None: native shows nothing, and neither do we.</param>
/// <param name="Size"><c>0.25 + 0.1 * radius</c> (<c>Igc/missileigc.cpp:53</c>). The radius is the model's own: the type's radius is set
/// only afterwards (<c>:72</c>).</param>
public sealed record MissileExhaust(IReadOnlyList<Vector3> Rockets, float Size)
{
    public static readonly MissileExhaust None = new([], 0.25f);

    public static float SizeFor(float radius) => 0.25f + 0.1f * radius;

    /// <summary>Reads a model. The collision hull holds the radius native uses; without it the mesh's own radius is at most 0.04 off in size.
    /// No missile model has a "smoke" frame, so that part of native's switch (<c>thinggeo.cpp:866-912</c>) has nothing to do here.</summary>
    public static MissileExhaust Read(MdlFile model, IAssetSource? assets = null, string? stem = null)
    {
        var rockets = NativeMissileRenderer.FramePoints(model, f => ShipExhaust.KindOf(f.Name) == ExhaustFrameKind.Rocket);
        if (rockets.Count == 0) return None;
        float radius = NativeShipResolver.MaxVertexRadius(model.Meshes);
        if (assets is not null && stem is not null && assets.Exists(stem + ".cvh"))
            try { radius = CvhReader.Parse(System.Text.Encoding.ASCII.GetString(AssetSources.ReadAllBytes(assets, stem + ".cvh"))).Radius; }
            catch (Exception error) when (error is System.IO.IOException or FormatException or System.IO.InvalidDataException) { }
        return new(rockets, SizeFor(radius));
    }
}
