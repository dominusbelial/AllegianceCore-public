using Allegiance.Core.Sim;

namespace Allegiance.Core.Model;

public sealed partial class Mission
{
    /// <summary>Optional measurement of positive, non-suppressed incoming damage before shield and armor scaling.</summary>
    public Action<Ship, HitKind, float>? ObserveIncomingDamage { get; set; }

    /// <summary>MA043 — the developer hit log (server option <c>hitLocationLog</c>). Null, the default,
    /// costs one null test per hit. Observation only; never hashed and never sent.</summary>
    public HitLocationRecorder? HitLocations { get; set; }

    /// <summary>SB1 — the battle log (server option <c>battleLog</c>). Null, the default, costs one null test per model
    /// added or removed and per contact. Observation only; never hashed and never sent.</summary>
    public Recording.IBattleObserver? Battle { get; set; }

    /// <summary>MA-045 — engines and guns take damage by where a shot lands (ruleset <c>modern-1</c>). Null, the default:
    /// native's one hull value.</summary>
    public PartDamage? PartDamage { get; set; }

    /// <summary>Who wants the contact point of a hit; null, the default, when nobody does.</summary>
    internal HitContacts? HitContacts => PartDamage?.Contacts ?? HitLocations?.Contacts;

    // Telemetry only: ship losses per victim side, split into ejections (podded)
    // and true deaths, keyed by the killing blow's kind. Native keeps no such
    // tally. A fresh mission after game over starts empty.
    private readonly Dictionary<(short Side, bool Killed, HitKind Kind), int> _shipLosses = new();

    public void RecordShipLoss(short sideId, bool killed, HitKind kind)
        => _shipLosses[(sideId, killed, kind)] = _shipLosses.GetValueOrDefault((sideId, killed, kind)) + 1;

    public string[] ShipLossSummary()
        => Sides.Select(side => $"side {side.Id} {side.Name}: podded {Tally(side.Id, false)}; killed {Tally(side.Id, true)}")
            .ToArray();

    private string Tally(short sideId, bool killed)
    {
        var parts = Enum.GetValues<HitKind>()
            .Select(kind => (kind, count: _shipLosses.GetValueOrDefault((sideId, killed, kind))))
            .Where(p => p.count > 0)
            .Select(p => $"{p.kind.ToString().ToLowerInvariant()} {p.count}");
        return string.Join(", ", parts) is { Length: > 0 } text ? text : "none";
    }
}
