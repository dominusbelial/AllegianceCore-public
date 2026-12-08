using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
namespace Allegiance.Core.Sim;
public static class FireProbe
{
    public static Action<Ship,byte,float,double,Model?,DamageResult>? Received;
    public static Action<Explosion>? Explosion;
    public static Action<IOrdnance,Ship,CollisionEvent,double,Vector3,Vector3,DamageResult>? Impact;
}
