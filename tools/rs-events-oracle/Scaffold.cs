using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
internal static partial class Program {
 static object Publisher(){var a=ST.Assembly;var t=a.GetType("Allegiance.Server.BroadcastPublisher")!;var d=a.GetType("Allegiance.Server.BroadcastDelivery")!;var sink=typeof(Action<,>).MakeGenericType(d,typeof(ReadOnlyMemory<byte>));var dp=Expression.Parameter(d);var bp=Expression.Parameter(typeof(ReadOnlyMemory<byte>));var cb=Expression.Lambda(sink,Expression.Call(typeof(Program).GetMethod(nameof(Offer),F)!,Expression.Convert(dp,typeof(object)),bp),dp,bp).Compile();return t.GetConstructors(F).First(c=>c.GetParameters().Length==4).Invoke([cb,1,true,false]);}
 public static void Offer(object d,ReadOnlyMemory<byte> bytes){if(Measuring)return;int key=(int)d.GetType().GetProperty("Key",F)!.GetValue(d)!;var p=d.GetType().GetProperty("Peer",F)!.GetValue(d)!;uint peer=(uint)p.GetType().GetProperty("Value")!.GetValue(p)!;bool g=(bool)d.GetType().GetProperty("Guaranteed",F)!.GetValue(d)!;lock(Frames)Frames.Add((peer,key,g,bytes.ToArray()));}
    private sealed class LiveClient : ITransportSite
    {
        private readonly TcpTransport _transport;
        private readonly ConcurrentQueue<(ushort Fmid, string Hex)> _frames = new();

        internal LiveClient() => _transport = new TcpTransport(this);

        internal void Connect(ushort port, string name)
            => _transport.Join("127.0.0.1", port, name);

        internal void Send(byte[] message)
            => _transport.Send(ConnectionId.Server, FedPacket.Pack(new[] { message }), guaranteed: true);

        internal JsonArray Dump()
        {
            var array = new JsonArray();
            foreach (var (fmid, hex) in _frames)
                array.Add(new JsonObject { ["fmid"] = (int)fmid, ["hex"] = hex });
            return array;
        }

        public void OnPeerJoined(ConnectionId id, string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }

        public void OnReceive(ConnectionId from, ReadOnlySpan<byte> data)
        {
            byte[][] messages;
            try { messages = FedPacket.Unpack(data); }
            catch (FedCrcException) { return; }
            foreach (var message in messages)
            {
                ushort fmid;
                try { fmid = FedMessageHeader.Read(message).Fmid; }
                catch (ArgumentException) { continue; }
                _frames.Enqueue((fmid, Convert.ToHexString(message).ToLowerInvariant()));
            }
        }

        internal void Dispose() => _transport.Shutdown();
    }

    private static int ClientMode(string portText, short side, string name)
    {
        var console = Console.Out;
        var client = new LiveClient();
        try
        {
            client.Connect(ushort.Parse(portText), name);
            client.Send(new LogonRequest
            {
                CharacterName = name,
                FedsrvVer = LogonRequest.MsgVer,
                Time = 100,
                DwCookie = uint.MaxValue,
                CrcFileList = -1,
            }.Encode());
            WaitUntil(() => _clientFrames(client, 2) > 0, 5000);
            client.Send(new PositionReq { SideId = side }.Encode());
            WaitUntil(() => _clientFrames(client, 128) > 0, 5000);
            for(uint tick=900;tick<=901;tick++) {
                bool second=side!=0;
                var pos=second?(tick==900?new Vector3(900,300,600):new Vector3(910,305,620)):(tick==900?new Vector3(10,20,30):new Vector3(11,22,33));
                uint time=1000000+(tick-900)*50;
                client.Send(new ShipUpdate{Time=time,Cookie=0,Payload=ClientShipUpdate.FromPose(time,pos,new Vector3(1,2,3),Orientation.Identity,32768,new(0,0,0,-1),new float[3],0)}.Encode());
            }
            Thread.Sleep(2000);          // let the pose feed land
            client.Send(new Logoff().Encode());
            Thread.Sleep(300);
        }
        finally
        {
            client.Dispose();
        }
        console.Write(client.Dump().ToJsonString());
        return 0;
    }

    private static int _clientFrames(object client, int fmid)
    {
        var frames = (ConcurrentQueue<(ushort Fmid, string Hex)>)client.GetType()
            .GetField("_frames", F)!.GetValue(client)!;
        return frames.Count(f => f.Fmid == fmid);
    }

    private static void WaitUntil(Func<bool> condition, int millis)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(millis);
        while (DateTime.UtcNow < deadline && !condition()) Thread.Sleep(5);
    }


}
