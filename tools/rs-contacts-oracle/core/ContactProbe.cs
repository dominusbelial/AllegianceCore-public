using Allegiance.Core.Collision;
namespace Allegiance.Core.Collision;
public static class ContactProbe
{
    public static Action<double,CollisionEvent>? Begin;
    public static Action<Collider,Collider,Separate.Result>? Separation;
    public static Action? Debounced;
    public static Action<bool,float>? Damage;
    public static float Amount(bool first,float amount) {Damage?.Invoke(first,amount);return amount;}
}
