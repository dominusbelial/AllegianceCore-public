using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

/// <summary>P1170 — the local pilot's infection as the server reports it (<see cref="InfectionUpdate"/>, 223).
/// The client never estimates it. Read under the session gate.</summary>
public sealed class InfectionState
{
    /// <summary>The second warning; the first comes when the server says the meter holds.</summary>
    public const byte CriticalPercent = 80;
    public const string HoldingWarning = "Infected: dock to cure at a friendly station. It no longer fades.";
    public const string CriticalWarning = "Infection critical: dock now, or you join the hive.";
    /// <summary>P1168b — for a pilot who quit while infected and came back: a dock would not help.</summary>
    public const string CarriedWarning = "You are still infected. Docking will not cure it now.";
    public const string CarriedCriticalWarning = "Infection critical. Docking will not cure it now.";
    public const string CuredNotice = "Infection cured";
    public const string HiveNotice = "You are now with the hive";

    public byte Percent { get; private set; }
    public byte HoldPercent { get; private set; }
    public bool Holding { get; private set; }
    /// <summary>P1168b — brought back after quitting; a dock does not cure it.</summary>
    public bool Carried { get; private set; }
    public bool Active => Percent > 0;

    private bool _warnedHolding, _warnedCritical, _cured;
    // The side that infected this pilot. A conversion is that side becoming the pilot's own, and it reaches
    // the client after the meter has ended, so a lost ship does not forget it.
    private short? _hive;

    internal void Apply(InfectionUpdate m, short? ownShip, Action<string> warn)
    {
        if (m.Reason != InfectionReason.Infected || m.LevelPercent == 0)
        {
            _cured = Active && m.Reason == InfectionReason.Docked;
            if (m.Reason != InfectionReason.Death) _hive = null;
            End();
            return;
        }
        if (m.ShipId != ownShip) return;
        (Percent, HoldPercent, Holding, Carried) = (m.LevelPercent, m.HoldPercent, m.Holding, m.Carried);
        if (m.HiveSideId >= 0) _hive = m.HiveSideId;
        if (Percent >= CriticalPercent && !_warnedCritical)
        {
            _warnedCritical = _warnedHolding = true;
            warn(m.Carried ? CarriedCriticalWarning : CriticalWarning);
        }
        else if (Holding && !_warnedHolding)
        {
            _warnedHolding = true;
            warn(m.Carried ? CarriedWarning : HoldingWarning);
        }
    }

    /// <summary>What to tell the pilot across the screen, once: cured, or now with the hive.</summary>
    public string? TakeNotice(short? mySide, bool matchRunning)
    {
        if (!matchRunning) { _hive = null; _cured = false; return null; }
        if (_hive is { } hive && mySide == hive)
        {
            _hive = null;
            _cured = false;
            End();
            return HiveNotice;
        }
        if (!_cured) return null;
        _cured = false;
        return CuredNotice;
    }

    /// <summary>A warning on screen that no longer holds: the infection ended, or the urgent one replaced it.</summary>
    public bool IsOutdated(string text) => text switch
    {
        HoldingWarning or CarriedWarning => Percent is 0 or >= CriticalPercent,
        CriticalWarning or CarriedCriticalWarning => !Active,
        _ => false,
    };

    private void End()
    {
        Percent = HoldPercent = 0;
        Holding = Carried = _warnedHolding = _warnedCritical = false;
    }

    /// <summary>The pilot leaves their side. That ends the meter, but not the memory of who infected them: a conversion
    /// (P1168) leaves the old side before it joins the hive.</summary>
    internal void LeaveSide() { End(); _cured = false; }

    internal void Reset() { End(); _hive = null; _cured = false; }
}
