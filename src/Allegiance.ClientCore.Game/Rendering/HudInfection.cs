using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>P1170 — the infection gauge as every HUD style shows it: a labelled bar with a mark where it
/// stops fading, and a line saying what to do. The words carry the state; the colour only repeats it.</summary>
public readonly record struct HudInfection(byte Percent, byte HoldPercent, bool Holding, bool Carried = false)
{
    public const string FadesAdvice = "FADES IF NOT HIT", DockAdvice = "DOCK TO CURE", CriticalAdvice = "DOCK NOW TO CURE",
        CarriedAdvice = "DOCK WON'T CURE";   // P1168b: the pilot quit while infected and came back
    internal static readonly string[] Labels = [.. Enumerable.Range(0, 101).Select(p => $"INFECTED {p}%")];

    public bool Critical => Percent >= InfectionState.CriticalPercent;
    public string Label => Labels[Math.Min(Percent, (byte)100)];
    public string Advice => Carried && (Critical || Holding) ? CarriedAdvice : Critical ? CriticalAdvice : Holding ? DockAdvice : FadesAdvice;

    public static HudInfection? From(InfectionState state) =>
        state.Active ? new(state.Percent, state.HoldPercent, state.Holding, state.Carried) : null;
}
