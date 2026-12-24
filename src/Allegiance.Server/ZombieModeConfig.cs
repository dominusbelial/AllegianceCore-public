using Allegiance.Core;
using Allegiance.Core.Sim;

namespace Allegiance.Server;

/// <summary>P1166 — the infection rule of zombie mode (<c>games[].zombieMode</c>). Port-only, off by
/// default. The numbers are the crystal plan's start values and are meant to be tuned.</summary>
public sealed class ZombieModeConfig
{
    public bool Enabled { get; set; }

    /// <summary>Gun part ids that infect. 1010 is the Crystal Lance; a stock core has no such part.</summary>
    public short[] InfectingPartIds { get; set; } = [1010];

    /// <summary>P1189 — gun part ids that bring a converted pilot back; 1011 is the Cure Lance. The numbers below are
    /// the same for both directions. Empty: there is no cure.</summary>
    public short[] CuringPartIds { get; set; } = [1011];

    /// <summary>Share of a ship's full hull these guns must remove to fill the meter.</summary>
    public double FullAtHullShare { get; set; } = 0.5;

    /// <summary>Meter level (0 to 1) from which it no longer fades.</summary>
    public double HoldAtLevel { get; set; } = 0.5;

    /// <summary>Seconds without an infecting hull hit before the meter starts to fade.</summary>
    public double FadeDelaySeconds { get; set; } = 3;

    /// <summary>Seconds a whole meter would take to fade to empty; half a meter takes half as long.</summary>
    public double FadeSeconds { get; set; } = 60;

    /// <summary>Ship classes that cannot be infected; any of <see cref="KnownClasses"/>.</summary>
    public string[] ImmuneClasses { get; set; } = [.. KnownClasses];

    internal static readonly string[] KnownClasses = ["capital", "miner", "constructor", "lifepod", "gunner"];

    internal void Validate()
    {
        static bool Share(double v) => double.IsFinite(v) && v is > 0 and <= 1;
        if (InfectingPartIds is null || (Enabled && InfectingPartIds.Length == 0) || InfectingPartIds.Any(id => id < 0))
            throw new InvalidDataException("games[].zombieMode.infectingPartIds needs at least one part id, none negative");
        if (CuringPartIds is null || CuringPartIds.Any(id => id < 0 || InfectingPartIds.Contains(id)))
            throw new InvalidDataException("games[].zombieMode.curingPartIds must not be negative, nor name a gun that infects");
        if (!Share(FullAtHullShare) || !Share(HoldAtLevel))
            throw new InvalidDataException("games[].zombieMode.fullAtHullShare and holdAtLevel must be above 0 and at most 1");
        if (!double.IsFinite(FadeDelaySeconds) || FadeDelaySeconds < 0 || !double.IsFinite(FadeSeconds) || FadeSeconds <= 0)
            throw new InvalidDataException("games[].zombieMode.fadeDelaySeconds must be 0 or more and fadeSeconds above 0");
        if (ImmuneClasses is null || ImmuneClasses.FirstOrDefault(c => !KnownClasses.Contains(c)) is not null)
            throw new InvalidDataException($"games[].zombieMode.immuneClasses must be any of {string.Join('|', KnownClasses)}");
    }

    internal bool IsImmune(Ship ship) => ImmuneClasses.Any(c => c switch
    {
        "gunner" => ship.ParentShip is not null,
        "lifepod" => ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod),
        "miner" => IsMiner(ship),
        "constructor" => IsConstructor(ship),
        // Native has no capital flag; a hull without c_habmFighter is its capital: warnings
        // (Igc/igc.h:5386-5394) and capital docking bays (Igc/common.cpp:1513-1515) both ask that.
        // Pods, miners and constructors may lack the bit too and have their own classes.
        "capital" => !ship.HullType.HasCapability(DataHullTypeIGC.HabmFighter)
            && !ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod) && !IsMiner(ship) && !IsConstructor(ship),
        _ => false,
    });

    private static bool IsMiner(Ship ship) =>
        ship.PilotType == Ship.PilotTypeMiner || ship.HullType.HasCapability(DataHullTypeIGC.HabmMiner);

    /// <summary>Builders and the minefield/tower layers, which native also treats as builders (igc.h:5364).</summary>
    private static bool IsConstructor(Ship ship) =>
        ship.PilotType is Ship.PilotTypeBuilder or Ship.PilotTypeLayer || ship.HullType.HasCapability(DataHullTypeIGC.HabmBuilder);
}
