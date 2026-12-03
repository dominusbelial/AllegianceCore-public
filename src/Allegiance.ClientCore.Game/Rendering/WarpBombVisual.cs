using System.Collections.Generic;
using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>P758 optional red funnel pulse (visuals.aleph.bombPulse). Native
/// animates the star through AddPulse; it does not swap in bomb geometry.
/// Native: Igc/warpIGC.h:143-161; WinTrek/trekigc.cpp:1594-1599.
/// The native star countdown is independent of this enhancement (P1123).</summary>
public static class WarpBombVisual
{
    /// <summary>A render snapshot of the native bomb event, in simulation seconds.</summary>
    public readonly record struct Countdown(double RemainingSeconds, double DurationSeconds, long Sequence)
    {
        public float StarScale => WarpVortex.StarScaleCountdown(RemainingSeconds, DurationSeconds);
    }

    /// <summary>Both mouth sites receive each bomb event (Igc/warpIGC.h:157-161).
    /// Preserve the latest event at either end, as AlephGeo::OnEvent overwrites
    /// its countdown. This uses the wire deadline, not a draw-time trigger.</summary>
    public static void Capture(ClientWorld world, Dictionary<short, Countdown> output)
    {
        output.Clear();
        double now = world.ServerClockSeconds;
        foreach (var entry in (Dictionary<short, ClientWorld.WarpBombState>)world.WarpBombs)
        {
            var bomb = entry.Value;
            var countdown = new Countdown(bomb.ExplosionServerSeconds - now,
                bomb.CountdownSeconds, bomb.Sequence);
            Add(entry.Key, countdown);
            if (world.Warps.TryGetValue(entry.Key, out var warp)) Add(warp.DestinationId, countdown);
        }
        void Add(short id, Countdown countdown)
        {
            if (!output.TryGetValue(id, out var previous) || previous.Sequence <= countdown.Sequence)
                output[id] = countdown;
        }
    }

    /// <summary>The scene and target preview use identical native/optional star
    /// rules. A pending bomb owns the star regardless of every visual flag.</summary>
    public static float ResolveStarScale(VisualOptions? options, Countdown? bomb, float transitScale)
    {
        if (bomb is { } pending && pending.RemainingSeconds > -WarpVortex.PostExplosionDuration)
            return pending.StarScale;
        return options?.IsOn(VisualFlags.AlephTransitSwellKey) == true ? transitScale : WarpVortex.StarBaseScaleFraction;
    }

    public static float OptionalPulse(VisualOptions options, Countdown countdown, double elapsedSeconds)
        => options.IsOn(VisualFlags.AlephBombPulseKey) ? Pulse(countdown.RemainingSeconds, elapsedSeconds) : 0f;

    /// <summary>The destabilization strength in [0,1] for a bombed aleph.
    /// <paramref name="remainingSeconds"/> ≤ 0 (deadline passed / clock
    /// unresolved) is 0 — after the blast the funnel returns to its idle look.
    /// Otherwise the pulse rises linearly through the final 10 seconds
    /// and beats at ~1.2 Hz (a port visual choice).</summary>
    public static float Pulse(double remainingSeconds, double elapsedSeconds)
    {
        if (remainingSeconds <= 0) return 0f;
        float ramp = remainingSeconds >= 10f ? 0.35f : 0.35f + 0.65f * (float)((10.0 - remainingSeconds) / 10.0);
        float beat = 0.5f + 0.5f * (float)Math.Sin(elapsedSeconds * 2.0 * Math.PI * 1.2);
        return Math.Clamp(ramp * (0.55f + 0.45f * beat), 0f, 1f);
    }
}
