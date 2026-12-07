using System.Net;
using System.Net.Sockets;
namespace Allegiance.Core.Transport;
internal static class Hooks {
    internal delegate int SendSpan(ReadOnlySpan<byte> bytes,IPEndPoint endpoint);
    internal static long Now=10000,UnixSeconds=1700000000;
    internal static DateTimeOffset UtcNow=>DateTimeOffset.FromUnixTimeMilliseconds(1700000000000+Now-10000);
    internal static SendSpan? Send;
    internal static Action<ConnectionId,string>? Drop;
    internal static byte[] Secret()=>Enumerable.Range(0,32).Select(i=>(byte)i).ToArray();
    internal static void Entropy(Span<byte> bytes){for(int i=0;i<bytes.Length;i++)bytes[i]=(byte)(160+i);}
    static readonly List<(long Due,Action Complete)> waits=[];
    internal static Task Delay(int ms,CancellationToken ct){
        var tcs=new TaskCompletionSource();long due=Now+ms;
        waits.Add((due,()=>{if(ct.IsCancellationRequested)tcs.SetCanceled(ct);else tcs.SetResult();}));return tcs.Task;
    }
    internal static Task<T> WaitBinding<T>(Task<T> source,int ms,CancellationToken ct){
        var tcs=new TaskCompletionSource<T>();long due=Now+ms;
        void Complete(){if(ct.IsCancellationRequested)tcs.TrySetCanceled(ct);else if(source.IsCompletedSuccessfully)tcs.TrySetResult(source.Result);else tcs.TrySetException(new TimeoutException());}
        bindingChecks.Add(()=>{if(!source.IsCompletedSuccessfully && Now<due && !ct.IsCancellationRequested)return false;Complete();return true;});return tcs.Task;
    }
    static readonly List<Func<bool>> bindingChecks=[];
    internal static void Advance(long now){
        Now=now;
        // Snapshot due work: a continuation schedules relative to this actual turn.
        var ready=waits.Where(w=>w.Due<=now).ToArray();foreach(var w in ready)waits.Remove(w);foreach(var w in ready)w.Complete();
        foreach(var check in bindingChecks.ToArray())if(check())bindingChecks.Remove(check);
    }
    internal static void Timer(int due){}
    internal static void StartWorker(ref Thread? worker){worker=null;}
    internal static void Reset(){Now=10000;waits.Clear();bindingChecks.Clear();}
    internal static string? JoinFailure;
    internal static readonly List<ushort> JoinPorts=[];
    internal static Action? JoinInterceptor;
    internal static Task Join(ITransport transport,string address,ushort port,string name,CancellationToken ct){
        JoinPorts.Add(port);
        if(transport is TcpTransport || JoinFailure=="success")return Task.CompletedTask;
        JoinInterceptor?.Invoke();
        return Task.FromException(JoinFailure switch{
            "timeout"=>new TimeoutException(),"io"=>new IOException(),"socket"=>new SocketException(),
            "cancelled"=>new OperationCanceledException(ct),"argument"=>new ArgumentException(),_=>new InvalidOperationException()});
    }
}
internal interface IScheduleUdpReceiveDiagnostics { ScheduleUdpReceiveDelayWindow DrainReceiveDelay(); }
internal static class ScheduleEgressAccess {
    private delegate void RecordSpan(ReadOnlySpan<byte> frame,bool harness,bool stream,EgressEvent ev,int offset,int count,string protocol);
    internal static void Record(this EgressAccounting value,ReadOnlySpan<byte> frame,bool harness,bool stream,EgressEvent ev,int offset=0,int count=-1,string protocol="tcp")
        =>typeof(EgressAccounting).GetMethod("Record",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.CreateDelegate<RecordSpan>(value)(frame,harness,stream,ev,offset,count,protocol);
}
