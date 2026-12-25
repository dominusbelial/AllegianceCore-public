using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>RS1 — how an Aleph Resonator looks in flight (<c>visuals.resonator.look</c>). Classic is native: a missile like any
/// other. A is the port's own: a pulsing electric head that stays visible from far away, and a glowing track with two
/// strands that wind around it.</summary>
public enum ResonatorLook { Classic, Charged }

/// <summary>The points of light of the flying resonators. Remembers where each one was; draws nothing itself.</summary>
public sealed class ResonatorGlow
{
    internal const float TrackSeconds = 3.5f, StepMetres = 2f, StrandRadius = 6f, HeadMinimumAngle = 0.011f;
    private const int MaxPoints = 700;
    private sealed class Track { public readonly List<(Vector3 At, Vector3 Way, double Born, int Index)> Points = []; public int Next; public Vector3 Head; public double Seen; }
    private readonly Dictionary<short, Track> _tracks = [];
    private readonly List<short> _gone = [];

    public static ResonatorLook Of(VisualOptions? options)
        => (ResonatorLook)(options?.Choice(VisualFlags.ResonatorLookKey) ?? VisualFlags.Find(VisualFlags.ResonatorLookKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>One flying resonator, in world metres.</summary>
    public void Fly(short id, Vector3 at, Vector3 forward, double now)
    {
        if (!_tracks.TryGetValue(id, out var track)) _tracks[id] = track = new() { Head = at };
        var way = at - track.Head;
        float length = way.Length();
        if (length > 400f) { track.Points.Clear(); track.Head = at; }   // the id is in use again
        else if (length >= StepMetres)
        {
            var unit = way / length;
            int steps = Math.Min((int)(length / StepMetres), 120);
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
            track.Points.RemoveAll(p => now - p.Born > TrackSeconds);
            bool flying = now - track.Seen < 0.1;
            if (!flying && track.Points.Count == 0) { _gone.Add(id); continue; }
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
    }

    public void Clear() => _tracks.Clear();

    private static Color Glow(int r, int g, int b, float strength) => new(r, g, b, (int)(255 * Math.Clamp(strength, 0f, 1f)));
}
