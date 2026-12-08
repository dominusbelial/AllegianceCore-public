using Allegiance.Core.Sim;
namespace Allegiance.Core;
// Observation only; no decisions or writes. Pristine process has no hooks.
public static class DockProbe {
 public static Action<Ship,short?>? Membership;
 public static Action<Ship,Ship,bool>? Passenger;
 public static Action<Weapon,Ship?>? Gunner;
 public static Action<Ship,string,short>? Deny;
}

public static class ExpendableProbe { public static Action<Explosion>? Blast; }
