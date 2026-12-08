using Allegiance.Core.Model;
using Allegiance.Core.Sim;
namespace Allegiance.Core;
// Pure observations in ignored original-source copies, never production seams.
public static class TransitProbe {
 public static Action<Ship,string>? Deny;
 public static Action<Ship,short,bool>? Member;
 public static Action<Ship,short,float,float>? Exit;
 public static Action<Ship,Ship.RipcordTarget,short,bool>? Start;
 public static Action<Ship,string>? Ripcord;
}
