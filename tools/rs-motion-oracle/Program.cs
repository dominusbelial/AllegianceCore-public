// RS-H35: independent driver invokes unmodified production Core entrypoints.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 2 && args[0] == "hulls")
{
    var core = StaticCore.Load(IgcReader.ParseFile(args[1]));
    // Only used in ignored scratch: never publish decoded private core data.
    using var json = new Utf8JsonWriter(Console.OpenStandardOutput());
    json.WriteStartArray();
    foreach (var hull in core.HullTypes.Values.OrderBy(h => h.HullId))
    {
        json.WriteStartObject(); json.WriteNumber("id", hull.HullId);
        json.WriteNumber("capabilities", (ushort)hull.HabmCapabilities);
        json.WriteStartArray("stats");
        foreach (float f in new[] { hull.Thrust, hull.Speed, hull.Mass, hull.SideMultiplier, hull.BackMultiplier }
            .Concat(hull.MaxTurnRates).Concat(hull.TurnTorques)) json.WriteNumberValue(BitConverter.SingleToUInt32Bits(f));
        json.WriteEndArray(); json.WriteEndObject();
    }
    json.WriteEndArray(); return;
}
if (args.Length == 2 && args[0] == "controls")
{
    using var frames = JsonDocument.Parse(File.ReadAllBytes(args[1]));
    var decoded = frames.RootElement.EnumerateArray().Select(frame => {
        var payload = ShipUpdate.Decode(Convert.FromHexString(frame.GetString()!)).Payload;
        var c = payload.Controls;
        return new { controls = new[] { c.Yaw,c.Pitch,c.Roll,c.Throttle }.Select(BitConverter.SingleToUInt32Bits).ToArray(), state=payload.StateM };
    }).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(decoded)); return;
}
if (args.Length < 1) throw new ArgumentException("usage: rs-motion-oracle SCRIPT [bench SHIPS ITERATIONS]");
using var document = JsonDocument.Parse(File.ReadAllBytes(args[0]));
var root = document.RootElement;
var actors = root.GetProperty("ships").EnumerateArray().Select(Actor.Create).ToArray();
var commands = root.GetProperty("steps").EnumerateArray().Select(Command.Parse).ToArray();
if (args.Length == 4 && args[1] == "bench")
{
    int count = int.Parse(args[2]), iterations = int.Parse(args[3]);
    var fleet = Enumerable.Range(0, count).Select(_ => Actor.Create(root.GetProperty("ships")[0])).ToArray();
    var command = commands.First(c => c.Mode == "execute" && c.Stop > c.Start);
    void Run(int n) { for (int k = 0; k < n; k++) fleet[k % count].Apply(command); }
    Run(10000);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    Run(iterations);
    double elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    Console.WriteLine(JsonSerializer.Serialize(new { ships = count, iterations, nsPerStep = elapsed / iterations, allocatedBytes = allocated }));
    for (int k = 0; k < count; k++) fleet[k].Dump(k, k, "ok");
    return;
}
for (int k = 0; k < commands.Length; k++)
{
    var c = commands[k]; var a = actors[c.Ship];
    a.Dump(k, c.Ship, a.Apply(c));
}

readonly record struct Command(int Ship, string Mode, double Start, double Stop, ControlData Controls, int State, bool Ripcord, float? Fuel)
{
    public static Command Parse(JsonElement e)
    {
        float[] c = e.GetProperty("controls").EnumerateArray().Select(Actor.Float).ToArray();
        static double Time(JsonElement e, string key) => BitConverter.UInt64BitsToDouble(ulong.Parse(e.GetProperty(key).GetString()!, NumberStyles.HexNumber));
        return new(e.GetProperty("ship").GetInt32(), e.GetProperty("mode").GetString()!, Time(e, "start"), Time(e, "stop"),
            new(c[0], c[1], c[2], c[3]), e.GetProperty("state").GetInt32(), e.GetProperty("ripcord").GetBoolean(),
            e.TryGetProperty("fuel", out var f) ? Actor.Float(f) : null);
    }
}
sealed class Actor
{
    public required Ship Ship;
    private static readonly FieldInfo Active = typeof(Ship).GetField("_afterburnerActive", BindingFlags.Instance | BindingFlags.NonPublic)!;
    public static float Float(JsonElement e) => BitConverter.UInt32BitsToSingle(e.GetUInt32());
    public static Actor Create(JsonElement e)
    {
        string hex = e.GetProperty("hull").ValueKind == JsonValueKind.Null ? e.GetProperty("fallback").GetString()! : e.GetProperty("hull").GetString()!;
        var hull = DataHullTypeIGC.Decode(Convert.FromHexString(hex));
        float[] v = e.GetProperty("initial").EnumerateArray().Select(Float).ToArray();
        var orientation = new Orientation(); orientation.SetBasis(v[6],v[7],v[8],v[9],v[10],v[11],v[12],v[13],v[14]);
        var ship = new Ship((short)e.GetProperty("id").GetInt32(), hull, new(v[0],v[1],v[2]), new(v[3],v[4],v[5]), orientation);
        for (int k=0;k<3;k++) ship.SetTurnRate(k,v[15+k]);
        ship.SetFuel(v[18]); ship.Energy=v[19];
        if (e.TryGetProperty("ga",out var gas))
        {
            float[] ga = gas.EnumerateArray().Select(Float).ToArray();
            var body = new byte[1760+268];
            for (int k=0;k<25;k++) BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(1760+160+4*k),ga[k]);
            var core=StaticCore.Load(new IgcFile { Wrapper=IgcWrapper.VersionAndDataSize, Version=1, Body=body,
                BodyLength=body.Length, BytesConsumed=body.Length, Records=[new(IgcObjectType.Constants,1760,0),new(IgcObjectType.Civilization,268,1760)] });
            ship.Mission=Mission.Assemble(core,MissionMap.FromLists([],[],[],[]),[new SideSpec(0,"Synthetic",0)],new NullIgcSite());
            ship.SideId=e.TryGetProperty("unknownSide",out var unknown) && unknown.GetBoolean() ? (short)99 : (short)0;
        }
        if(e.TryGetProperty("ab",out var ab))
        {
            float[] a=ab.EnumerateArray().Select(Float).ToArray();
            var raw=new byte[416];
            BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(376),7);
            BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(400),a[0]);
            BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(404),a[1]);
            BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(408),a[2]);
            var part=DataPartTypeIGC.Decode(raw);
            ship.MountPart(part,1,0,e.TryGetProperty("mountedFraction",out var mounted) ? (byte)(Float(mounted)*240f) : (byte)255);
        }
        return new Actor { Ship=ship };
    }
    public string Apply(Command c)
    {
        var s=Ship; s.SetRipcordModel(c.Ripcord ? new Ship.RipcordTarget(0,0,0) : null);
        s.Controls=c.Controls; s.StateM=c.State;
        if(c.Fuel is {} fuel) s.SetFuel(fuel);
        if(c.Mode=="turret") { s.ExecuteTurretMove(c.Start,c.Stop,s.Orientation); return "ok"; }
        if(c.Mode=="pure")
        {
            var h=s.HullType;
            var i=new ShipKinematics.Inputs(s.Controls,s.StateM,s.EffectiveThrust(),s.EffectiveMaxSpeed(),s.Mass,h.SideMultiplier,h.BackMultiplier,
                s.EffectiveMaxTurnRate(0),s.EffectiveMaxTurnRate(1),s.EffectiveMaxTurnRate(2),s.EffectiveTurnTorque(0),s.EffectiveTurnTorque(1),s.EffectiveTurnTorque(2),
                0,0,c.Ripcord);
            var velocity=s.Velocity; var rates=s.GetTurnRates(new float[3]);
            ShipKinematics.Step(in i,ref velocity,s.Orientation,rates,(float)(c.Stop-c.Start));
            s.Velocity=velocity; for(int k=0;k<3;k++)s.SetTurnRate(k,rates[k]); return "ok";
        }
        try { s.ExecuteMove(c.Start,c.Stop); return "ok"; }
        catch(ArgumentOutOfRangeException ex) when(ex.ParamName=="timeStop") { return "invalid-time"; }
    }
    public void Dump(int step,int index,string outcome)
    {
        var s=Ship; var o=s.Orientation;
        Console.Write($"{step}|{index}|{outcome}");
        void F(float f) => Console.Write($"|{BitConverter.SingleToUInt32Bits(f):x8}");
        void V(Vector3 v) {F(v.X);F(v.Y);F(v.Z);}
        V(s.Position);V(s.Velocity);V(o.GetRight());V(o.GetUp());V(o.GetBackward());
        for(int k=0;k<3;k++)F(s.TurnRates[k]);
        F(s.Fuel);F(s.Energy);F(s.AfterburnerPower);
        Console.WriteLine($"|{s.StateM:x8}|{(s.IsRipcordActive?1:0)}|{((bool)Active.GetValue(s)!?1:0)}");
    }
}
