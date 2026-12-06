using System.Net;
using System.Net.Sockets;
using Allegiance.Core.Transport;
using System.Text.Json.Nodes;
namespace RsOutputOracle;
internal static class BotEndpoint
{
    internal static int Run(string[] args)
    {
        bool pool=args[1]=="pool",batch=args[2]=="true";
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();Console.WriteLine(((IPEndPoint)listener.LocalEndpoint).Port);Console.Out.Flush();
        using var socket=listener.AcceptTcpClient();listener.Stop();var stream=socket.GetStream();byte[] header=new byte[5];stream.ReadExactly(header);if(header[0]!=1)throw new InvalidDataException("greeting");byte[] name=new byte[BitConverter.ToUInt32(header,1)];stream.ReadExactly(name);
        var type=typeof(TcpTransport).GetNestedType("PeerSender",Program.F)!;
        var sender=Activator.CreateInstance(type,stream,socket,(Action<DisconnectReason>)(_=>{}))!;
        Program.Set(sender,"BatchWrites",pool && batch);if(pool)Program.Call(sender,"AttachWorker",(Action)(()=>{}));
        var enqueue=type.GetMethod("EnqueueData",Program.F)!.CreateDelegate<Program.EnqueueSpan>(sender);
        var packets=JsonNode.Parse(File.ReadAllText(args[3]))!.AsArray();
        foreach(var packet in packets)enqueue(Convert.FromHexString(packet!.GetValue<string>()),true,0);
        long written=0;var clock=System.Diagnostics.Stopwatch.StartNew();
        while(written<packets.Sum(p=>p!.GetValue<string>().Length/2+5)) {
            if(clock.ElapsedMilliseconds>10000)throw new TimeoutException("Bot output");
            Program.Call(sender,"TryWriteHead");written=(long)Program.Get(sender,"_writtenBytes")!;
        }
        Console.WriteLine("written="+written);Console.Out.Flush();Console.ReadLine();Program.Call(sender,"Close");return 0;
    }
}
