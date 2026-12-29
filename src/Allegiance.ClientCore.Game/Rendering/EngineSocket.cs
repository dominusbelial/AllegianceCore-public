using System;
using System.Collections.Generic;
using Allegiance.Core;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>EG1 — how an engine's opening was found.</summary>
public enum EngineSocketKind
{
    /// <summary>A rim that closes around a hollow, with or without a plug or an inner ring in it.</summary>
    Opening,
    /// <summary>The engine ends in a flat or pointed cap without a hollow.</summary>
    Cap,
    /// <summary>No engine could be made out at the frame: <see cref="EngineNozzles.DefaultRadius"/>, on the hull if there is any.</summary>
    None,
}

/// <summary>EG1 — the seat of a lit engine in the model's own units and axes (nose +Z): the middle of the opening at its rear rim, and
/// the largest ellipse that stays inside the rim, as two half-axes across the ship.</summary>
/// <param name="Frame">The native "thrust" point it belongs to.</param>
/// <param name="Hollow">How far the hull goes in behind the rim, on average; 0 for a cap.</param>
/// <param name="Spacing">Distance to the nearest other seat.</param>
public readonly record struct EngineSocket(SimVec Centre, SimVec AxisA, SimVec AxisB, SimVec Frame, float Hollow, float Spacing, EngineSocketKind Kind)
{
    /// <summary>The radius of a round opening of the same area.</summary>
    public float Radius => MathF.Sqrt(Across(AxisA) * Across(AxisB));

    /// <summary>The seat's longer and shorter half-width across the ship. The axes' Z is the slant of the rim.</summary>
    public static float Across(SimVec axis) => MathF.Sqrt(axis.X * axis.X + axis.Y * axis.Y);
}

/// <summary>EG1 — finds the opening of the engine at each "thrust" frame of the model that is drawn. <see cref="EngineNozzles"/> asks how
/// far it is from the frame to the nearest wall, so a plug, an inner ring or a stepped rim makes the opening too small and too deep.
/// Here the hull is looked at from behind, as a map of depths, and cut at one depth after the other: the opening is the hollow that the
/// rearmost closed rim encloses. Costs some milliseconds for a hull, so it runs when a model is loaded, never in flight.</summary>
public static class EngineSockets
{
    /// <summary>Largest opening, in model units: a wider hollow is a bay of the hull, not an engine.</summary>
    public const float MaxRadius = 1.1f;

    /// <summary>An ellipse is used when an opening is longer than wide by this factor; otherwise a circle.</summary>
    public const float OvalFrom = 1.18f;

    private const int Cells = 112;
    private const float Aft = 1.2f, Forward = 1.6f, LevelStep = 0.04f, Recess = 0.035f, Miss = float.MaxValue;

    /// <summary>A remodel's opening narrower than this part of the classic model's is a detail inside the engine.</summary>
    private const float DetailBelow = 0.85f;

    /// <summary>Frames nearer together than this, across the ship, belong to one engine.</summary>
    private const float SameEngine = 0.06f;

    private const float MaxSlant = 1.2f, GrilleFrom = 0.35f;

    /// <summary>Largest seat on a tail without an outline of its own around the frame.</summary>
    private const float MaxOpenCap = 0.35f;

    public static IReadOnlyList<EngineSocket> Measure(MdlFile model) => Measure(model.Meshes, model.Frames);

    /// <summary>One seat per engine, in the order of the "thrust" frames; frames that share an engine share its seat.</summary>
    /// <param name="classic">The classic model's seats, when <paramref name="meshes"/> are its remodel and <paramref name="frames"/> are
    /// still the classic ones. A remodel fills an opening with rings, struts and a grille; the artist's opening is then the wider one, laid
    /// on the remodel's surface.</param>
    public static IReadOnlyList<EngineSocket> Measure(IReadOnlyList<MdlMesh> meshes, IReadOnlyList<MdlFrame> frames, IReadOnlyList<EngineSocket>? classic = null)
    {
        var points = new List<SimVec>();
        foreach (var frame in frames)
            if (NativeFrameAnchors.IsThrust(frame)) points.Add(new SimVec(frame.Position[0], frame.Position[1], frame.Position[2]));
        var sockets = new EngineSocket[points.Count];
        if (sockets.Length == 0) return sockets;
        var map = new Map();
        for (int i = 0; i < sockets.Length; i++)
        {
            float spacing = float.MaxValue;
            for (int j = 0; j < points.Count; j++)
                if (Beside(points[j], points[i]) is var distance and > SameEngine) spacing = MathF.Min(spacing, distance);
            // Small engines are looked at again from nearer, so that every opening is some 20 cells wide or more.
            var found = map.Look(meshes, points, i, 1.6f, spacing);
            for (float half = 0.8f; half > 0.15f && found.Kind != EngineSocketKind.None && found.Radius < 0.32f * half; half *= 0.5f)
                if (map.Look(meshes, points, i, half, spacing) is { Kind: not EngineSocketKind.None } nearer
                    && nearer.Radius > 0.75f * found.Radius) found = nearer;
            if (Nearest(classic, points[i]) is { Kind: not EngineSocketKind.None } wide && found.Radius < DetailBelow * wide.Radius)
                found = map.Lay(meshes, wide, found);
            sockets[i] = found;
        }
        // Two frames on one engine: one bulb.
        var seats = new List<EngineSocket>();
        foreach (var socket in sockets)
            if (!seats.Exists(s => (s.Centre - socket.Centre).Length() < 0.5f * MathF.Max(s.Radius, socket.Radius))) seats.Add(socket);
        sockets = [.. seats];
        for (int i = 0; i < sockets.Length; i++)
        {
            float spacing = float.MaxValue;
            for (int j = 0; j < sockets.Length; j++)
                if (j != i && (sockets[j].Centre - sockets[i].Centre).Length() is var distance) spacing = MathF.Min(spacing, distance);
            sockets[i] = sockets[i] with { Spacing = spacing };
        }
        return sockets;
    }

    /// <summary>The booster's exhaust ports with each flame in the middle of the opening it belongs to; the smoke-only ports stay.</summary>
    public static IReadOnlyList<ExhaustPort> Seated(IReadOnlyList<ExhaustPort> ports, IReadOnlyList<EngineSocket> sockets)
    {
        var seated = new ExhaustPort[ports.Count];
        for (int i = 0; i < seated.Length; i++)
            seated[i] = ports[i].Flame && Nearest(sockets, ports[i].Centre) is { } seat ? ports[i] with { Centre = seat.Centre } : ports[i];
        return seated;
    }

    private static EngineSocket? Nearest(IReadOnlyList<EngineSocket>? seats, SimVec frame)
    {
        EngineSocket? nearest = null;
        for (int i = 0; i < (seats?.Count ?? 0); i++)
            if (nearest is not { } best || (seats![i].Frame - frame).Length() < (best.Frame - frame).Length()) nearest = seats![i];
        return nearest;
    }

    private static float Beside(SimVec a, SimVec b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>The hull from behind: for each cell the first surface that a ray along +Z meets.</summary>
    private sealed class Map
    {
        private readonly float[] _depth = new float[Cells * Cells];
        private readonly byte[] _mark = new byte[Cells * Cells];
        private readonly int[] _stack = new int[Cells * Cells];
        private readonly bool[] _shape = new bool[Cells * Cells], _best = new bool[Cells * Cells];
        private SimVec _at;
        private float _half;
        private List<SimVec> _points = [];
        private int _own;

        public EngineSocket Look(IReadOnlyList<MdlMesh> meshes, List<SimVec> points, int own, float half, float spacing)
        {
            var at = points[own];
            (_at, _half, _points, _own) = (at, half, points, own);
            Fill(meshes);
            const int middle = Cells / 2 * Cells + Cells / 2;
            float centreDepth = _depth[middle], cap = MathF.Min(MaxRadius, half * 0.9f);
            float bestLevel = 0f, bestRadius = 0f, widest = 0f;
            for (int pass = 0; pass < 2; pass++)
                for (float level = -Aft; level <= Forward; level += LevelStep)
                {
                    float radius = Hollow(at.Z + level, middle);
                    if (radius <= 0f || radius > cap) continue;
                    if (pass == 0) { widest = MathF.Max(widest, radius); continue; }
                    if (radius < 0.55f * widest) continue;   // the rearmost rim, but not a bolt hole in front of the real one
                    (bestLevel, bestRadius) = (at.Z + level, radius);
                    Array.Copy(_shape, _best, _best.Length);
                    break;
                }
            var kind = EngineSocketKind.Opening;
            // A hollow deep inside, in front of a closed cap, cannot be seen.
            bool hidden = centreDepth != Miss && bestRadius > 0f && centreDepth < bestLevel - 0.45f;
            if (bestRadius <= 0f || hidden)
            {
                if (centreDepth == Miss || centreDepth > at.Z + Forward) return Default(spacing);
                bool outlined = Island(centreDepth + 0.06f, middle) > 0f;
                if (!outlined) for (int i = 0; i < _shape.Length; i++) _shape[i] = _mark[i] == 3;
                (bestLevel, kind) = (centreDepth, EngineSocketKind.Cap);
                Array.Copy(_shape, _best, _best.Length);
                return Fit(bestLevel, spacing, kind, open: !outlined);
            }
            return Fit(bestLevel, spacing, kind);
        }

        /// <summary>Puts the classic model's opening on this hull: as far back as the hull goes near the edge of it.</summary>
        public EngineSocket Lay(IReadOnlyList<MdlMesh> meshes, in EngineSocket wide, in EngineSocket own)
        {
            (_at, _half) = (new SimVec(wide.Centre.X, wide.Centre.Y, own.Centre.Z), MathF.Max(0.2f, 1.6f * EngineSocket.Across(wide.AxisA)));
            Fill(meshes);
            var seat = wide with { Centre = _at, Hollow = own.Hollow, Kind = own.Kind == EngineSocketKind.None ? wide.Kind : own.Kind };
            return Seat(seat, i => Within(seat, i) is > 0.8f and < 1.15f);
        }

        private EngineSocket Default(float spacing)
        {
            float r = MathF.Min(EngineNozzles.DefaultRadius, spacing * EngineNozzles.MaxSpacingFraction);
            return new(_at, new SimVec(r, 0, 0), new SimVec(0, r, 0), _at, 0f, spacing, EngineSocketKind.None);
        }

        private float Cell => 2f * _half / Cells;
        private float X(int cell) => _at.X + (cell % Cells + 0.5f) * Cell - _half;
        private float Y(int cell) => _at.Y + (cell / Cells + 0.5f) * Cell - _half;

        private void Fill(IReadOnlyList<MdlMesh> meshes)
        {
            Array.Fill(_depth, Miss);
            float back = _at.Z - Aft, front = _at.Z + Forward + 2f, cell = Cell;
            foreach (var mesh in meshes)
            {
                var p = mesh.Positions;
                for (int t = 0; t + 2 < mesh.Indices.Length; t += 3)
                {
                    int a = 3 * mesh.Indices[t], b = 3 * mesh.Indices[t + 1], c = 3 * mesh.Indices[t + 2];
                    float ax = p[a] - _at.X + _half, ay = p[a + 1] - _at.Y + _half, az = p[a + 2];
                    float bx = p[b] - _at.X + _half, by = p[b + 1] - _at.Y + _half, bz = p[b + 2];
                    float cx = p[c] - _at.X + _half, cy = p[c + 1] - _at.Y + _half, cz = p[c + 2];
                    if (MathF.Max(az, MathF.Max(bz, cz)) < back || MathF.Min(az, MathF.Min(bz, cz)) > front) continue;
                    float area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
                    if (MathF.Abs(area) < 1e-9f) continue;
                    int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx)) / cell)), x1 = Math.Min(Cells - 1, (int)MathF.Floor(MathF.Max(ax, MathF.Max(bx, cx)) / cell));
                    int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy)) / cell)), y1 = Math.Min(Cells - 1, (int)MathF.Floor(MathF.Max(ay, MathF.Max(by, cy)) / cell));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = (x + 0.5f) * cell, py = (y + 0.5f) * cell;
                            float u = ((px - ax) * (cy - ay) - (cx - ax) * (py - ay)) / area, v = ((bx - ax) * (py - ay) - (px - ax) * (by - ay)) / area;
                            if (u < -1e-4f || v < -1e-4f || u + v > 1.0001f) continue;
                            float z = az + u * (bz - az) + v * (cz - az);
                            if (z >= back && z < _depth[y * Cells + x]) _depth[y * Cells + x] = z;
                        }
                }
            }
        }

        /// <summary>The radius of the hollow around the middle in the cut at <paramref name="level"/>, 0 when its rim is not closed.
        /// Leaves its shape in <see cref="_shape"/>, with whatever stands in it.</summary>
        private float Hollow(float level, int middle)
        {
            for (int i = 0; i < _mark.Length; i++) _mark[i] = _depth[i] > level + Recess ? (byte)1 : (byte)0;   // 1 = further in than the cut
            for (int i = 0; i < Cells; i++)       // 2 = open to the outside
            {
                Flood(i, 1, 2); Flood((Cells - 1) * Cells + i, 1, 2);
                Flood(i * Cells, 1, 2); Flood(i * Cells + Cells - 1, 1, 2);
            }
            // One hollow after the other: does it hold, or enclose, the middle?
            for (int start = 0; start < _mark.Length; start++)
            {
                if (_mark[start] != 1) continue;
                if (Flood(start, 1, 3) >= 12 && Encloses(3, middle) is var area and > 0) return MathF.Sqrt(area / MathF.PI) * Cell;
                Flood(start, 3, 4);
            }
            return 0f;
        }

        /// <summary>The radius of the solid part around the middle in the cut at <paramref name="level"/>; 0 when it fills the picture.</summary>
        private float Island(float level, int middle)
        {
            for (int i = 0; i < _mark.Length; i++) _mark[i] = _depth[i] <= level ? (byte)1 : (byte)0;
            if (Flood(middle, 1, 3) < 12) return 0f;
            for (int i = 0; i < Cells; i++)
                if (_mark[i] == 3 || _mark[(Cells - 1) * Cells + i] == 3 || _mark[i * Cells] == 3 || _mark[i * Cells + Cells - 1] == 3) return 0f;
            float radius = MathF.Sqrt(Encloses(3, middle) / MathF.PI) * Cell;
            return radius <= MaxRadius ? radius : 0f;
        }

        /// <summary>Marks what the cells of <paramref name="value"/> enclose, themselves included, in <see cref="_shape"/>, and returns
        /// its area in cells if the middle is part of it.</summary>
        private int Encloses(byte value, int middle)
        {
            Array.Clear(_shape);
            int count = 0;
            for (int i = 0; i < Cells; i++)
            {
                Push(i); Push((Cells - 1) * Cells + i); Push(i * Cells); Push(i * Cells + Cells - 1);
            }
            while (count > 0)
            {
                int c = _stack[--count], x = c % Cells, y = c / Cells;
                if (x > 0) Push(c - 1);
                if (x < Cells - 1) Push(c + 1);
                if (y > 0) Push(c - Cells);
                if (y < Cells - 1) Push(c + Cells);
            }
            int area = 0;
            for (int i = 0; i < _shape.Length; i++) { _shape[i] = !_shape[i]; if (_shape[i]) area++; }
            return _shape[middle] ? area : 0;

            void Push(int cell) { if (!_shape[cell] && _mark[cell] != value) { _shape[cell] = true; _stack[count++] = cell; } }
        }

        private int Flood(int start, byte from, byte to)
        {
            if (_mark[start] != from) return 0;
            int count = 0, total = 0;
            _stack[count++] = start; _mark[start] = to;
            while (count > 0)
            {
                int c = _stack[--count], x = c % Cells, y = c / Cells; total++;
                if (x > 0) Push(c - 1);
                if (x < Cells - 1) Push(c + 1);
                if (y > 0) Push(c - Cells);
                if (y < Cells - 1) Push(c + Cells);
            }
            return total;

            void Push(int cell) { if (_mark[cell] == from) { _mark[cell] = to; _stack[count++] = cell; } }
        }

        private bool HoldsAnother()
        {
            for (int i = 0; i < _points.Count; i++)
            {
                if (Beside(_points[i], _at) <= SameEngine) continue;
                int x = (int)MathF.Floor((_points[i].X - _at.X + _half) / Cell), y = (int)MathF.Floor((_points[i].Y - _at.Y + _half) / Cell);
                if (x >= 0 && y >= 0 && x < Cells && y < Cells && _best[y * Cells + x]) return true;
            }
            return false;
        }

        /// <summary>The plane through the hull's surface at the edge of a seat, so that the seat also touches a slanted rim all round.
        /// A plane that would be too steep, or that the surface does not support, stays square to the ship.</summary>
        /// <param name="edge">Which cells count.</param>
        private EngineSocket Seat(EngineSocket seat, Func<int, bool> edge)
        {
            float level = seat.Centre.Z, gx = 0f, gy = 0f, middle = level;
            for (int pass = 0; pass < 3; pass++)
            {
                double n = 0, x = 0, y = 0, z = 0, xx = 0, yy = 0, xy = 0, xz = 0, yz = 0;
                for (int i = 0; i < _depth.Length; i++)
                {
                    if (_depth[i] == Miss || !edge(i)) continue;
                    double px = X(i) - seat.Centre.X, py = Y(i) - seat.Centre.Y, pz = _depth[i];
                    if (Math.Abs(pz - (middle + gx * px + gy * py)) > (pass == 0 ? 0.6 : pass == 1 ? 0.2 : 0.08)) continue;
                    n++; x += px; y += py; z += pz; xx += px * px; yy += py * py; xy += px * py; xz += px * pz; yz += py * pz;
                }
                if (n < 12) break;
                x /= n; y /= n; z /= n; xx = xx / n - x * x; yy = yy / n - y * y; xy = xy / n - x * y; xz = xz / n - x * z; yz = yz / n - y * z;
                double det = xx * yy - xy * xy;
                if (det < 1e-9) break;
                gx = (float)((xz * yy - yz * xy) / det); gy = (float)((yz * xx - xz * xy) / det);
                float steep = MathF.Sqrt(gx * gx + gy * gy);
                if (steep > MaxSlant) { gx *= MaxSlant / steep; gy *= MaxSlant / steep; }
                middle = (float)(z - gx * x - gy * y);
            }
            middle -= Covered(seat, middle, gx, gy);
            float Rise(SimVec axis) => gx * axis.X + gy * axis.Y;
            return seat with
            {
                Centre = new SimVec(seat.Centre.X, seat.Centre.Y, middle),
                AxisA = new SimVec(seat.AxisA.X, seat.AxisA.Y, Rise(seat.AxisA)), AxisB = new SimVec(seat.AxisB.X, seat.AxisB.Y, Rise(seat.AxisB)),
            };
        }

        /// <summary>How far the seat has to come back so that a grille in the opening, nearer to the eye than its rim, does not hide
        /// it. A plug or a strut covers less than <see cref="GrilleFrom"/> of the seat and stands in the half sphere.</summary>
        private float Covered(EngineSocket seat, float middle, float gx, float gy)
        {
            int inside = 0, before = 0; double back = 0;
            for (int i = 0; i < _depth.Length; i++)
            {
                if (_depth[i] == Miss || Within(seat, i) >= 0.9f) continue;
                inside++;
                float gap = middle + gx * (X(i) - seat.Centre.X) + gy * (Y(i) - seat.Centre.Y) - _depth[i];
                if (gap > 0.02f) { before++; back += gap; }
            }
            return before > GrilleFrom * inside ? (float)(back / before) : 0f;
        }

        private bool AtTheRim(int cell)
        {
            if (_best[cell]) return false;
            int x = cell % Cells, y = cell / Cells;
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (x + dx is >= 0 and < Cells && y + dy is >= 0 and < Cells && _best[cell + dy * Cells + dx]) return true;
            return false;
        }

        /// <summary>Where a cell lies in a seat: 0 in the middle, 1 at its edge.</summary>
        private float Within(in EngineSocket seat, int cell)
        {
            float x = X(cell) - seat.Centre.X, y = Y(cell) - seat.Centre.Y, a = seat.AxisA.X * seat.AxisA.X + seat.AxisA.Y * seat.AxisA.Y, b = seat.AxisB.X * seat.AxisB.X + seat.AxisB.Y * seat.AxisB.Y;
            float u = (x * seat.AxisA.X + y * seat.AxisA.Y) / a, v = (x * seat.AxisB.X + y * seat.AxisB.Y) / b;
            return MathF.Sqrt(u * u + v * v);
        }

        /// <summary>The largest ellipse of the shape's own proportions around its middle that stays inside it.</summary>
        private EngineSocket Fit(float level, float spacing, EngineSocketKind kind, bool open = false)
        {
            double n = 0, sx = 0, sy = 0, xx = 0, yy = 0, xy = 0;
            for (int i = 0; i < _best.Length; i++)
                if (_best[i]) { n++; sx += X(i); sy += Y(i); }
            float mx = (float)(sx / n), my = (float)(sy / n);
            // Engines on one plate or behind one opening share it: each keeps its own frame as its middle.
            bool shared = open || HoldsAnother();
            if (shared) (mx, my) = (_at.X, _at.Y);
            for (int i = 0; i < _best.Length; i++)
                if (_best[i]) { double x = X(i) - mx, y = Y(i) - my; xx += x * x; yy += y * y; xy += x * y; }
            double mean = (xx + yy) / 2, spread = Math.Sqrt((xx - yy) * (xx - yy) / 4 + xy * xy);
            float stretch = (float)Math.Sqrt((mean + spread) / Math.Max(mean - spread, 1e-9)), angle = (float)(0.5 * Math.Atan2(2 * xy, xx - yy));
            if (stretch < OvalFrom || shared) (stretch, angle) = (1f, 0f);
            stretch = MathF.Min(stretch, 6f);
            float ca = MathF.Cos(angle), sa = MathF.Sin(angle), least = float.MaxValue;
            // The cell outside the shape that is nearest in the ellipse's own measure sets its size.
            for (int i = 0; i < _best.Length; i++)
            {
                if (_best[i]) continue;
                float x = X(i) - mx, y = Y(i) - my, a = (x * ca + y * sa) / stretch, b = y * ca - x * sa;
                least = MathF.Min(least, a * a + b * b);
            }
            float across = MathF.Max(MathF.Sqrt(least) - 0.5f * Cell, 0.5f * Cell);
            // The outline of a whole tail that the engine is only a corner of: a seat of its own at the frame.
            if (kind == EngineSocketKind.Cap && !shared && MathF.Sqrt((mx - _at.X) * (mx - _at.X) + (my - _at.Y) * (my - _at.Y)) > 0.5f * across)
                return Fit(level, spacing, kind, open: true);
            if (shared) across = MathF.Min(across, 0.46f * spacing);
            if (open) across = MathF.Min(across, MaxOpenCap);
            float hollow = 0f;
            if (kind == EngineSocketKind.Opening)
                for (int i = 0; i < _best.Length; i++) if (_best[i]) hollow += Math.Clamp(_depth[i] - level, 0f, 1f) / (float)n;
            var seat = new EngineSocket(new SimVec(mx, my, level), new SimVec(ca * across * stretch, sa * across * stretch, 0), new SimVec(-sa * across, ca * across, 0),
                _at, hollow, spacing, kind);
            return Seat(seat, kind == EngineSocketKind.Opening ? AtTheRim : i => Within(seat, i) < 1f);
        }
    }
}
