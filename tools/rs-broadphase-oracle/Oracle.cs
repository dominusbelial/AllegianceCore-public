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
    public static string Dump(int step,string label,IReadOnlyList<Collider> colliders,string filter,bool enabled,bool control=false,bool actual=false)
    {
        var s=new StringBuilder();
        if(control){foreach(var c in colliders)s.Append($"{step}|{label}|{c.Ordinal}{Scalars(c)}\n");return s.Append($"{step}|{label}|count|{colliders.Count}\n").ToString();}
        var predicate=Filter(filter,actual);
        var pairs=enabled?BroadPhase.OverlappingPairs(colliders,predicate).ToArray():[];
        int all=BroadPhase.OverlappingPairs(colliders).Count();
        var brute=enabled?BroadPhase.OverlappingPairsBruteForce(colliders).Where(p=>predicate is null||predicate(colliders[p.I],colliders[p.J])).ToArray():[];
        string algorithm="empty";int axis=0,covering=0,n=colliders.Count;
        if(enabled&&n>=2)
        {
            axis=(int)typeof(BroadPhase).GetMethod("WidestAxis",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[colliders,n])!;
            float Axis(Vector3 v)=>axis==0?v.X:axis==1?v.Y:v.Z;
            var sweep=colliders.Select((c,i)=>(Min:Axis(c.BoundsMin),Max:Axis(c.BoundsMax),Index:i)).OrderBy(e=>e.Min).ThenBy(e=>e.Index).ToArray();
            float probe=sweep[n*3/4].Min;covering=sweep.Count(e=>e.Min<=probe&&e.Max>probe);
            algorithm=covering>=Math.Max(2,(n*3+3)/4)?"dense":"sparse";
        }
        s.Append($"{step}|{label}|summary|{n}|{pairs.Length}|{all}|{algorithm}|{axis}|{covering}|{(enabled?1:0)}|{brute.Length}\n");
        foreach(var c in colliders)
        {
            s.Append($"{step}|{label}|collider|{c.Ordinal}|{Id(c.Data)}|{Kind(c.Data)}|{Category(c.Data)}|{Mask(c.Data)}|{(c.IsStatic?1:0)}{Scalars(c)}");
            foreach(var o in new[]{c.Orientation.GetRight(),c.Orientation.GetUp(),c.Orientation.GetBackward()})foreach(float v in Values(o))s.Append($"|{BitConverter.SingleToUInt32Bits(v):x8}");
            s.Append($"|{c.Hull?.Hulls.Count??-1}\n");
        }
        for(int k=0;k<pairs.Length;k++)s.Append($"{step}|{label}|pair|{k}|{pairs[k].I}|{pairs[k].J}\n");
        for(int k=0;k<brute.Length;k++)s.Append($"{step}|{label}|brute|{k}|{brute[k].I}|{brute[k].J}\n");
        return s.ToString();
    }
}
