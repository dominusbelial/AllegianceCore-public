using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

static class Oracle
{
    public const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    public sealed record Tag(ulong Id,int Kind,ushort Category,ushort Mask);
    public static readonly Dictionary<object,ulong> Ids=new(ReferenceEqualityComparer.Instance);
    public static float Float(JsonElement v)=>BitConverter.UInt32BitsToSingle(v.GetUInt32());
    public static double Time(JsonElement v)=>BitConverter.UInt64BitsToDouble(ulong.Parse(v.GetString()!,NumberStyles.HexNumber));
    public static Vector3 Vector(JsonElement v){var a=v.EnumerateArray().Select(Float).ToArray();return new(a[0],a[1],a[2]);}
    public static int Kind(JsonElement v)=>v.GetString() switch {"ship"=>1,"projectile"=>2,"missile"=>3,"probe"=>4,"mine"=>5,"treasure"=>6,"asteroid"=>7,"station"=>8,_=>0};
    public static int Kind(object? v)=>v switch {Tag t=>t.Kind,Ship=>1,Projectile=>2,Missile=>3,Probe=>4,Mine=>5,Treasure=>6,Asteroid=>7,Station=>8,_=>0};
    public static ushort Category(object? v)=>v is Tag t?t.Category:(ushort)(Kind(v)==0?0:1<<(Kind(v)-1));
    public static ushort Mask(object? v)=>v is Tag t?t.Mask:ushort.MaxValue;
    public static ulong Id(object? v)=>v is Tag t?t.Id:v is null?0:Ids[v];
    public static bool Flag(JsonElement v,string key)=>v.TryGetProperty(key,out var x)&&x.ValueKind==JsonValueKind.True;
    public static bool No(JsonElement v,string key)=>v.TryGetProperty(key,out var x)&&x.ValueKind==JsonValueKind.False;
    public static Orientation Orientation(JsonElement v)
    {
        var o=new Orientation();if(!v.TryGetProperty("orientation",out var x))return o;
        var a=x.EnumerateArray().Select(Float).ToArray();o.SetBasis(a[0],a[1],a[2],a[3],a[4],a[5],a[6],a[7],a[8]);return o;
    }
    public static Func<Collider,Collider,bool>? Filter(string name,bool actual=false)
    {
        if(actual && name is "combat" or "native")return (Func<Collider,Collider,bool>)typeof(Sector).GetMethod(name=="combat"?"CombatPair":"NativeContactPair",BindingFlags.Static|BindingFlags.NonPublic)!.CreateDelegate(typeof(Func<Collider,Collider,bool>));
        return name switch {
            "combat"=>(a,b)=>(Kind(a.Data) is 2 or 3 && Kind(b.Data) is 1 or 4 or 7 or 8)||(Kind(b.Data) is 2 or 3 && Kind(a.Data) is 1 or 4 or 7 or 8),
            "asteroid"=>(a,b)=>(Kind(a.Data)==1&&Kind(b.Data)==7)||(Kind(b.Data)==1&&Kind(a.Data)==7),
            "station"=>(a,b)=>(Kind(a.Data)==1&&Kind(b.Data)==8)||(Kind(b.Data)==1&&Kind(a.Data)==8),
            "native"=>(a,b)=>Filter("combat")!(a,b)||(Kind(a.Data)==1&&Kind(b.Data) is 1 or 4 or 5 or 6 or 7 or 8)||(Kind(b.Data)==1&&Kind(a.Data) is 1 or 4 or 5 or 6 or 7 or 8),
            "masks"=>(a,b)=>(Category(a.Data)&Mask(b.Data))!=0&&(Category(b.Data)&Mask(a.Data))!=0,
            _=>null
        };
    }
    public static Collider Collider(JsonElement v,CvhFile[] hulls,int ordinal)
    {
        int kind=Kind(v.GetProperty("kind"));
        ushort category=v.TryGetProperty("category",out var cat)?cat.GetUInt16():(ushort)(kind==0?0:1<<(kind-1));
        ushort mask=v.TryGetProperty("mask",out var m)?m.GetUInt16():ushort.MaxValue;
        var c=new Collider(new Tag(v.GetProperty("id").GetUInt64(),kind,category,mask),Vector(v.GetProperty("position")),Vector(v.GetProperty("velocity")),Orientation(v),
            v.TryGetProperty("hull",out var h)?hulls[h.GetInt32()]:null,Float(v.GetProperty("radius")),Flag(v,"static"),v.TryGetProperty("fallback",out var fb)?fb.GetInt32():HitShape.Sphere){Ordinal=ordinal};
        if(v.TryGetProperty("shape",out var shape))c.Shape=shape.GetInt32();return c;
    }
    static IEnumerable<float> Values(Vector3 v)=>[v.X,v.Y,v.Z];
    static string Scalars(Collider c)
    {
        var s=new StringBuilder();
        foreach(float v in new[]{c.OriginalRadius,c.DesiredRadius,c.Scale,c.EffectiveRadius}.Concat(Values(c.EllipseEquation))
            .Concat(Values(c.Position)).Concat(Values(c.Velocity)).Concat(Values(c.StepStart)).Concat(Values(c.StepStop)).Concat(Values(c.BoundsMin)).Concat(Values(c.BoundsMax)))s.Append($"|{BitConverter.SingleToUInt32Bits(v):x8}");
        return s.Append($"|{c.TrueShape}|{c.Shape}").ToString();
    }
    public static float Duration;
    static readonly Func<Collider,Collider,CollisionTest> Boundary=(Func<Collider,Collider,CollisionTest>)typeof(NarrowPhase).GetMethod("TestBoundaryPair",BindingFlags.NonPublic|BindingFlags.Static)!.CreateDelegate(typeof(Func<Collider,Collider,CollisionTest>));
    static string Bits(Vector3 v)=>$"|{BitConverter.SingleToUInt32Bits(v.X):x8}|{BitConverter.SingleToUInt32Bits(v.Y):x8}|{BitConverter.SingleToUInt32Bits(v.Z):x8}";
    // The narrowphase API has no contact normal/point. Compare diagnostic seed
    // normals and support witnesses at the returned impact time, without H39.
    static string Witness(Collider a,Collider b,CollisionTest t)
    {
        if(!t.Found)return "";
        var pa=a.Position+a.Velocity*t.TCollision;var pb=b.Position+b.Velocity*t.TCollision;
        var o=new Orientation();o.SetRight(b.Orientation.TimesInverse(a.Orientation.GetRight()));o.SetUp(b.Orientation.TimesInverse(a.Orientation.GetUp()));o.SetForward(-b.Orientation.TimesInverse(a.Orientation.GetBackward()));
        var p=b.Orientation.TimesInverse(pa-pb);var d=p;
        if(t.HtsA>=0)d+=a.GetCenter(t.HtsA)*o;if(t.HtsB>=0)d-=b.GetCenter(t.HtsB);d=d.Normalize();
        return Bits(d*b.Orientation)+Bits(pb+a.GetMinExtreme(t.HtsA,p,o,d)*b.Orientation)+Bits(pb+b.GetMaxExtreme(t.HtsB,d)*b.Orientation);
    }
    public static string Dump(int step,string label,IReadOnlyList<Collider> colliders,string filter,bool enabled,bool control=false,bool actual=false)
    {
        var s=new StringBuilder();var predicate=Filter(filter,actual);
        var pairs=enabled?BroadPhase.OverlappingPairs(colliders,predicate).ToArray():[];
        s.Append($"{step}|{label}|summary|{colliders.Count}|{pairs.Length}\n");
        int k=0;
        foreach(var (i,j) in pairs)
        {
            var a=colliders[i];var b=colliders[j];var t=Duration==0?Boundary(a,b):NarrowPhase.TestPair(a,b,Duration);
            s.Append($"{step}|{label}|pair|{k++}|{i}|{j}|{(t.Found?1:0)}|{BitConverter.SingleToUInt32Bits(t.TCollision):x8}|{t.HtsA}|{t.HtsB}"+Witness(a,b,t)+"\n");
        }
        if(Duration>0 && colliders.Count>=2 && enabled)
        {
            var detector=new CollisionDetector();foreach(var c in colliders)detector.Add(c);var hits=detector.Detect(Duration,pairFilter:predicate);
            s.Append($"{step}|{label}|cache|{detector.GeometricPairTests}|{hits.Count}\n");
            foreach(var h in hits)s.Append($"{step}|{label}|hit|{h.A.Ordinal}|{h.B.Ordinal}|{BitConverter.SingleToUInt32Bits(h.TCollision):x8}|{h.HtsA}|{h.HtsB}\n");
        }
        return s.ToString();
    }
}
