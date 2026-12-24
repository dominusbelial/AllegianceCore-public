using Allegiance.ClientCore.State;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>P1170 — the infection gauge as every HUD style shows it: a labelled bar with a mark where it
/// stops fading, and a line saying what to do. The words carry the state; the colour only repeats it.
/// P1189 — for a converted pilot under a Cure Lance it is the cure gauge, with words of its own.</summary>
public readonly record struct HudInfection(byte Percent, byte HoldPercent, bool Holding, bool Carried = false, bool Cure = false)
{
    public const string FadesAdvice = "FADES IF NOT HIT", DockAdvice = "DOCK TO CURE", CriticalAdvice = "DOCK NOW TO CURE",
        CarriedAdvice = "DOCK WON'T CURE";   // P1168b: the pilot quit while infected and came back
    public const string StopAdvice = "DOCK TO STOP IT", CriticalStopAdvice = "DOCK NOW TO STOP", CarriedStopAdvice = "DOCK WON'T STOP";
    internal static readonly string[] Labels = [.. Enumerable.Range(0, 101).Select(p => $"INFECTED {p}%")];
    internal static readonly string[] CureLabels = [.. Enumerable.Range(0, 101).Select(p => $"BEING CURED {p}%")];

    public bool Critical => Percent >= InfectionState.CriticalPercent;
    public string Label => (Cure ? CureLabels : Labels)[Math.Min(Percent, (byte)100)];
    /// <summary>The longest text of each line, so the gauge keeps its width while the number changes.</summary>
    internal string[] Widest => Cure ? [CureLabels[100], CriticalStopAdvice, StopAdvice, CarriedStopAdvice, FadesAdvice]
        : [Labels[100], CriticalAdvice, FadesAdvice];
    public string Advice => Cure ? CureAdvice : Carried && (Critical || Holding) ? CarriedAdvice : Critical ? CriticalAdvice : Holding ? DockAdvice : FadesAdvice;

    private string CureAdvice => Carried && (Critical || Holding) ? CarriedStopAdvice : Critical ? CriticalStopAdvice : Holding ? StopAdvice : FadesAdvice;

    public static HudInfection? From(InfectionState state) =>
        state.Active ? new(state.Percent, state.HoldPercent, state.Holding, state.Carried, state.Cure) : null;
}
