// Scratch Core only: no production seam and no translated formation/geometry.
using Allegiance.Core.Collision;
public static class BroadphaseProbe
{
    public static Action<CollisionDetector,bool>? Handler;
    public static void Formed(CollisionDetector d) => Handler?.Invoke(d,false);
    public static IReadOnlyList<CollisionEvent> Detect(CollisionDetector d,float dt,Func<Collider,Collider,bool>? filter=null)
    {
        // Match the original Detect entry, including the <2 early return.
        if(d.Colliders.Count>=2)foreach(var c in d.Colliders)c.SetStep(0,dt);
        Handler?.Invoke(d,true);
        return Array.Empty<CollisionEvent>(); // H38/H39 bodies are outside H37.
    }
}
