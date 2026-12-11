using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
namespace RsProcessOracle;

// Public synthetic pilot driver; shipped transports, CRC and codecs are used
// unchanged. Native reports retain the last authoritative position/velocity;
// the authored aim and controls are inputs, never an injected damage result.
internal sealed partial class FlightClient : ITransportSite,IDisposable
{
    readonly object gate=new();
    readonly ITransport transport;
    readonly Uri uri;
    readonly SortedDictionary<ushort,long> counts=[];
    Exception? failure;
    bool ready,lost;
    short ship=-1;
    byte cookie;
    ServerShipUpdate? pose;
    Vector3? firstPosition;
    float distance;
    long frames,controls,fireControls,ownShots;
    double firstFire=-1,lastFire,firstOwnShot=-1,lastOwnShot;
    readonly Stopwatch lifetime=Stopwatch.StartNew();
    int kills,ejects,respawns;
    FlightClient(Uri endpoint)
    {
        uri=endpoint;
        transport=uri.Scheme switch {
            "tcp"=>new TcpTransport(this),
            "ws"=>new WebSocketTransport(this,WebSocketEndpoint.FromConfiguration(uri.AbsoluteUri),"http://localhost"),
            "udp"=>new UdpTransport(this),
            _=>throw new ArgumentException("TCP, WS or UDP required"),
        };
    }
    public void OnPeerJoined(ConnectionId id,string name) {}
    public void OnPeerLeft(ConnectionId id) {}
    public void OnSessionLost() {lock(gate)lost=true;}
    void Observe(ServerShipUpdate update)
    {
        if(update.ShipId!=ship)return;
        pose=update;
        if(cookie<2)return;
        firstPosition??=update.Position;
        distance=Math.Max(distance,(update.Position-firstPosition.Value).Length());
    }
    void OwnShot(ProjectileInstance projectile) {
        if(projectile.LauncherId!=ship)return;
        ownShots++;double now=lifetime.Elapsed.TotalSeconds;if(firstOwnShot<0)firstOwnShot=now;lastOwnShot=now;
    }
    public void OnReceive(ConnectionId from,ReadOnlySpan<byte> bytes)
    {
        try {
            var messages=FedPacket.Unpack(bytes);
            lock(gate) {
                ObserveNormalPacket(bytes,messages);
                frames++;
                foreach(var message in messages) {
                    ushort fmid=FedMessageHeader.Read(message).Fmid;
                    counts[fmid]=counts.GetValueOrDefault(fmid)+1;
                    ObserveNormal(message);
                    switch(fmid) {
                        case LogonAck.Fmid:
                            var ack=LogonAck.Decode(message);if(!ack.FValidated)throw new InvalidOperationException(ack.CharNameOrFailureReason);ship=ack.ShipID;break;
                        case EnterGame.Fmid:ready=true;break;
                        case ProjectileInstance.Fmid:OwnShot(ProjectileInstance.Decode(message));break;
                        case GunfireBatch.Fmid:foreach(var p in GunfireBatch.Decode(message).Records.OfType<ProjectileInstance>())OwnShot(p);break;
                        case SetCluster.Fmid:
                            var cluster=SetCluster.Decode(message);if(cluster.Ship.ShipId==ship){cookie=cluster.Cookie;Observe(cluster.Ship);}break;
                        case SingleShipUpdate.Fmid:Observe(SingleShipUpdate.Decode(message).Ship);break;
                        case ShipReset.Fmid:var reset=ShipReset.Decode(message);if(reset.Ship.ShipId==ship){cookie=reset.Cookie;Observe(reset.Ship);}break;
                        case KillShip.Fmid:if(KillShip.Decode(message).ShipId==ship)kills++;break;
                        case Eject.Fmid:
                            var eject=Eject.Decode(message);if(eject.ShipId==ship){cookie=eject.Cookie;ejects++;}break;
                        case EnterLifepod.Fmid:if(EnterLifepod.Decode(message).ShipId==ship)respawns++;break;
                    }
                }
            }
        } catch(Exception error) {lock(gate)failure=error;}
    }
    void Send(IFedMessage message)=>transport.Send(ConnectionId.Server,FedPacket.Pack([message.Encode()]),true);
    async Task Join(string name,short side)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await transport.JoinAsync(uri.Host,(ushort)uri.Port,name,timeout.Token);
        Send(new LogonRequest {CharacterName=name,ZoneTicket=[],FedsrvVer=LogonRequest.MsgVer,DwCookie=uint.MaxValue,CrcFileList=-1,Time=100,ResumeToken=(uint)(0x69f00000+side)});
        while(true) {
            lock(gate){if(failure is {} error)throw error;if(ship>=0)break;}
            await Task.Delay(5,timeout.Token);
        }
        Send(new PositionReq {SideId=side});
        while(true) {
            lock(gate){if(failure is {} error)throw error;if(ready && cookie>=2 && pose is not null)return;}
            await Task.Delay(5,timeout.Token);
        }
    }
    ServerShipUpdate Current()
    {
        lock(gate){if(failure is {} error)throw error;if(lost)throw new IOException("flight transport lost");return pose!;}
    }
    void Fly(ServerShipUpdate target,double elapsed,bool aimAtTarget)
    {
        var own=Current();
        ControlData input;
        uint clock;
        var orientation=own.Orientation;
        if(!aimAtTarget) {clock=0;input=elapsed<8.5 ? new(0,0,0,1) : new(0,0,0,-.98f);}
        else {
            clock=Math.Max(1,own.Time*50);
            input=new(0,0,0,-1);
            {
                var displacement=target.Position-own.Position;
                var aim=aimAtTarget ? displacement+target.Velocity*(displacement.Length()/300f) : -displacement;
                if(aim.LengthSquared()>1) {orientation=new Orientation();orientation.Set(aim);}
            }
        }
        byte currentCookie;lock(gate)currentCookie=cookie;
        Send(new ShipUpdate {Time=clock,Cookie=currentCookie,Payload=ClientShipUpdate.FromPose(clock,own.Position,own.Velocity,orientation,elapsed>=2 ? 32768 : 0,input,[0,0,0],0)});
        lock(gate){controls++;if(elapsed>=2){fireControls++;if(firstFire<0)firstFire=elapsed;lastFire=elapsed;}}
    }
    object Receipt()
    {
        lock(gate)return new {transport=uri.Scheme,ship,frames,messages=counts.Values.Sum(),byFmid=counts.ToDictionary(p=>p.Key.ToString(),p=>p.Value),controls,fireControls,fireSeconds=firstFire<0 ? 0 : lastFire-firstFire,ownShots,ownFireSeconds=firstOwnShot<0 ? 0 : lastOwnShot-firstOwnShot,moved=distance>1,maxDistance=distance,kills,ejects,respawns};
    }
    public void Dispose()=>transport.Shutdown();
    internal static async Task<int> Run(string[] args)
    {
        using var alpha=new FlightClient(new Uri(args[0]));using var beta=new FlightClient(new Uri(args[1]));
        double seconds=double.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture);
        await alpha.Join("Flight Gold",0);await beta.Join("Flight Blue",1);
        var watch=Stopwatch.StartNew();
        double engage=seconds>=130 ? 123 : Math.Max(2,seconds-7);
        while(watch.Elapsed.TotalSeconds<seconds) {
            alpha.Fly(beta.Current(),watch.Elapsed.TotalSeconds,watch.Elapsed.TotalSeconds>=engage);
            beta.Fly(alpha.Current(),watch.Elapsed.TotalSeconds,false);
            await Task.Delay(50);
        }
        var result=new {seconds=watch.Elapsed.TotalSeconds,clients=new[]{alpha.Receipt(),beta.Receipt()}};
        File.WriteAllText(args[2],JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true})+"\n");
        bool pass;
        lock(alpha.gate)lock(beta.gate)pass=alpha.distance>1 && beta.distance>1 && alpha.ownShots>0 && beta.ownShots>0 && beta.ejects>0 && beta.respawns>0 && (seconds<130 || alpha.lastFire-alpha.firstFire>=120 && beta.lastFire-beta.firstFire>=120 && alpha.lastOwnShot-alpha.firstOwnShot>=120 && beta.lastOwnShot-beta.firstOwnShot>=120);
        Console.WriteLine(pass ? "PROCESS_FLIGHT_CLIENT_PASS" : "PROCESS_FLIGHT_CLIENT_INCOMPLETE");
        return pass ? 0 : 2;
    }
}
