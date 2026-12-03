using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>P1123 — shared desktop/browser dispatch of optional transit visuals.
/// Native ShipWarped has no aleph animation (WinTrek/trekigc.cpp:2976-2991).
/// Bomb star countdowns are handled separately and never gated here.</summary>
public static class AlephVisuals
{
    public static string StartupDescription(VisualOptions options)
        => $"[client] aleph visuals (defaults off): {VisualFlags.AlephGlimpseKey}={OnValue(options.IsOn(VisualFlags.AlephGlimpseKey))} "
            + $"{VisualFlags.AlephTransitSwellKey}={OnValue(options.IsOn(VisualFlags.AlephTransitSwellKey))} "
            + $"{VisualFlags.AlephBombPulseKey}={OnValue(options.IsOn(VisualFlags.AlephBombPulseKey))}; native bomb star swell always on";

    private static string OnValue(bool on) => on ? "on" : "off";

    public static void TriggerTransit(VisualOptions options, short warpId, WarpPulseController pulses,
        Action<short> swell, double now)
    {
        if (options.IsOn(VisualFlags.AlephTransitSwellKey)) swell(warpId);
        if (options.IsOn(VisualFlags.AlephGlimpseKey)) pulses.Trigger(warpId, now);
    }

    public static void DispatchTransits(VisualOptions options, IReadOnlyList<AlephTransitSignal> signals,
        WarpPulseController pulses, Action<short> swell, Action<AlephTransitSignal>? pulseLog, double now)
    {
        // Switching the option off also retires a still-active enhancement.
        if (!options.IsOn(VisualFlags.AlephGlimpseKey)) pulses.Reset();
        foreach (var signal in signals)
        {
            TriggerTransit(options, signal.WarpId, pulses, swell, now);
            if (options.IsOn(VisualFlags.AlephGlimpseKey)) pulseLog?.Invoke(signal);
        }
        pulses.Update(now);
    }
}
