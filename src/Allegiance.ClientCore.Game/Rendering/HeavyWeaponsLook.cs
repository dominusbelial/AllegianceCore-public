using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>RS1 — how the big weapons look (<c>visuals.heavyWeapons.look</c>). Classic is native: missiles and probes like any
/// other. A is the port's own. An Aleph Resonator gets a pulsing electric head that stays visible from far away and a glowing
/// track with two strands that wind around it; the heaviest missiles (anti-base, torpedo, nuke, cruise) a burning head and a
/// short track of embers; the Nova Bomb a red heart that beats faster and faster.</summary>
public enum HeavyWeaponsLook { Classic, Glowing }

/// <summary>The points of light of the big weapons. Remembers where each one was; draws nothing itself.</summary>
public sealed class HeavyWeaponsGlow
{
    internal const float TrackSeconds = 3.5f, StepMetres = 2f, StrandRadius = 6f, HeadMinimumAngle = 0.011f;
    private const int MaxPoints = 700;
    /// <summary>From this power on a missile is a heavy one; anti-base missiles have 300 to 500, ordinary ones 100 to 200.</summary>
    public const float HeavyPower = 300f;
    internal const float EmberSeconds = 1.1f, EmberStep = 2.5f, NovaSeconds = 21f, NovaBody = 60f;
    private readonly Dictionary<short, (Vector3 At, double Born, double Seen)> _bombs = [];
    private sealed class Track { public bool Heavy; public readonly List<(Vector3 At, Vector3 Way, double Born, int Index)> Points = []; public int Next; public Vector3 Head; public double Seen; }
    private readonly Dictionary<short, Track> _tracks = [];
    private readonly List<short> _gone = [];

    public static HeavyWeaponsLook Of(VisualOptions? options)
        => (HeavyWeaponsLook)(options?.Choice(VisualFlags.HeavyWeaponsLookKey) ?? VisualFlags.Find(VisualFlags.HeavyWeaponsLookKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>A Nova Bomb that lies there now, in world metres.</summary>
    public void Bomb(short id, Vector3 at, double now) =>
        _bombs[id] = (at, _bombs.TryGetValue(id, out var bomb) && now - bomb.Seen < 1 ? bomb.Born : now, now);

    /// <summary>One flying resonator, or another heavy missile, in world metres.</summary>
    public void Fly(short id, Vector3 at, double now, bool heavy = false)
    {
        if (!_tracks.TryGetValue(id, out var track) || track.Heavy != heavy) _tracks[id] = track = new() { Head = at, Heavy = heavy };
        var way = at - track.Head;
        float length = way.Length();
        if (length > 400f) { track.Points.Clear(); track.Head = at; }   // the id is in use again
        else if (length >= (heavy ? EmberStep : StepMetres))
        {
            var unit = way / length;
            int steps = Math.Min((int)(length / (heavy ? EmberStep : StepMetres)), 120);
            for (int i = 1; i <= steps; i++)
                track.Points.Add((track.Head + unit * (length * i / steps), unit, now, track.Next++));
            if (track.Points.Count > MaxPoints) track.Points.RemoveRange(0, track.Points.Count - MaxPoints);
            track.Head = at;
        }
        track.Seen = now;
    }

    /// <summary>Everything that glows now, relative to the eye.</summary>
    public void Gather(List<ParticleBillboard> into, Vector3 eye, double now)
    {
        into.Clear();
        _gone.Clear();
        foreach (var (id, track) in _tracks)
        {
            float seconds = track.Heavy ? EmberSeconds : TrackSeconds;
            track.Points.RemoveAll(p => now - p.Born > seconds);
            bool flying = now - track.Seen < 0.1;
            if (!flying && track.Points.Count == 0) { _gone.Add(id); continue; }
            if (track.Heavy) { Embers(into, track.Points, track.Head, flying, eye, now); continue; }
            foreach (var (at, way, born, index) in track.Points)
            {
                float age = Math.Clamp((float)((now - born) / TrackSeconds), 0f, 1f), left = 1f - age;
                var centre = at - eye;
                float far = centre.Length() * 0.0016f;   // never thinner than a line of light
                into.Add(new(centre, Math.Max(5f + 9f * age, far * 2f), Glow(70, 90, 255, .26f * left * left), 0f));
                into.Add(new(centre, Math.Max(2.4f * left + .6f, far), Glow(190, 235, 255, .50f * left * left), 0f));
                var side = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) < .9f ? Vector3.Up : Vector3.Right));
                var up = Vector3.Cross(side, way);
                float turn = index * .16f + (float)(now % 60) * 5f, radius = StrandRadius * (.5f + 1.6f * age);
                var arm = (side * MathF.Cos(turn) + up * MathF.Sin(turn)) * radius;
                var strand = Glow(175, 95, 255, .55f * left);
                into.Add(new(centre + arm, Math.Max(2.2f, far * .8f), strand, 0f));
                into.Add(new(centre - arm, Math.Max(2.2f, far * .8f), strand, 0f));
            }
            if (!flying) continue;
            var head = track.Head - eye;
            float beat = .85f + .15f * MathF.Sin((float)(now % 60) * 24f), size = Math.Max(1f, head.Length() * HeadMinimumAngle / 11f);
            into.Add(new(head, 34f * size * beat, Glow(80, 60, 255, .50f), 0f));
            into.Add(new(head, 15f * size * beat, Glow(110, 190, 255, .80f), 0f));
            into.Add(new(head, 8f * size, Glow(255, 255, 255, 1f), 0f));
        }
        foreach (short id in _gone) _tracks.Remove(id);
        _gone.Clear();
        foreach (var (id, bomb) in _bombs)
        {
            if (now - bomb.Seen > 0.1) { if (now - bomb.Seen > 1) _gone.Add(id); continue; }
            float age = Math.Clamp((float)((now - bomb.Born) / NovaSeconds), 0f, 1f);
            float beat = MathF.Pow(.5f + .5f * MathF.Sin((8f + 34f * age * age) * age * NovaSeconds * .4f), 2f);   // faster and faster
            var centre = bomb.At - eye;
            float distance = centre.Length(), size = Math.Max(1f, distance * HeadMinimumAngle / 40f) * (1f + .6f * age);
            centre *= Math.Max(.2f, 1f - NovaBody / Math.Max(distance, 1f));   // in front of its own body
            into.Add(new(centre, 230f * size * (.6f + .4f * beat), Glow(255, 30, 10, .25f + .35f * beat), 0f));
            into.Add(new(centre, 75f * size * (.7f + .3f * beat), Glow(255, 90, 30, .45f + .45f * beat), 0f));
            into.Add(new(centre, 22f * size, Glow(255, 235, 200, .5f + .5f * beat), 0f));
        }
        foreach (short id in _gone) _bombs.Remove(id);
    }

    private static void Embers(List<ParticleBillboard> into, List<(Vector3 At, Vector3 Way, double Born, int Index)> points, Vector3 head,
        bool flying, Vector3 eye, double now)
    {
        foreach (var (at, _, born, _) in points)
        {
            float age = Math.Clamp((float)((now - born) / EmberSeconds), 0f, 1f), left = 1f - age;
            var centre = at - eye;
            float far = centre.Length() * 0.0016f;
            into.Add(new(centre, Math.Max(3.5f + 5f * age, far * 2f), Glow(255, (int)(60 + 100 * left), 20, .30f * left * left), 0f));
            if (age < .5f) into.Add(new(centre, Math.Max(2.6f * left, far), Glow(255, 210, 130, .50f * left * left), 0f));
        }
        if (!flying) return;
        var front = head - eye;
        float size = Math.Max(1f, front.Length() * 0.007f / 8f);
        into.Add(new(front, 16f * size, Glow(255, 90, 20, .45f), 0f));
        into.Add(new(front, 7f * size, Glow(255, 190, 90, .80f), 0f));
        into.Add(new(front, 3f * size, Glow(255, 250, 230, 1f), 0f));
    }

    public void Clear() { _tracks.Clear(); _bombs.Clear(); }

    private static Color Glow(int r, int g, int b, float strength) => new(r, g, b, (int)(255 * Math.Clamp(strength, 0f, 1f)));
}
