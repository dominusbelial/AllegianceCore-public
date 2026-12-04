using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Chat;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.TestInfra;

public sealed class P1127ChatFixture : IDisposable
{
    public P1124HudInfoFixture Head { get; } = new();
    public Game1 Game => Head.Game;
    public ClientCore.State.ClientWorld World => Head.World;
    public readonly RecordingTransport Transport = new();
    public readonly HudSnapshotBuffers Buffers = new();
    public delegate float? SignatureBuilder(ClientCore.State.ClientWorld world, ClientCore.State.ShipEntity ship,
        int stateM,bool groupFire,int selectedMount);
    private readonly SignatureBuilder _signature;
    public readonly Func<HudChat> Build;
    public readonly Func<HudChat, HudChat> Project;
    public readonly Action<KeyboardState> Compose, History;
    public readonly Action Cancel, Animate;
    private readonly MethodInfo _text;
    public P1127ChatFixture(string style = "Classic", bool filtered = false)
    {
        var flags = P1124HudInfoFixture.Hidden;
        foreach (string name in new[] { "_chatPane", "_chatRecipient", "_moderation", "_flightChatWindow", "_directoryChat" })
        {
            var field = typeof(Game1).GetField(name, flags)!;
            field.SetValue(Game, field.FieldType == typeof(DirectoryChatLog) ? new DirectoryChatLog() : Activator.CreateInstance(field.FieldType, true));
        }
        Head.Set("_chatBuffer", new StringBuilder());
        Head.Set("_qcMenuPath", new List<QuickChatMenu>()); Head.Set("_qcKeysPrev", new HashSet<Keys>());
        Head.Set("_composeSubjectIds", new List<short>());
        Head.Set("_chatDirectoryScratch", new List<DirectoryChatLine>());
        Head.Set("_chatDirectoryFormats", new Dictionary<DirectoryChatLine,string>());
        Head.Set("_chatInputCache", ""); Head.Set("_chatPaneFilterSeeded", true);
        Head.Set("_chatFilterChatsToAll", filtered);
        if (typeof(Game1).GetField("_pilotProfile",flags) is { } profile)
            profile.SetValue(Game, Activator.CreateInstance(profile.FieldType));
        var settings = new HudSettings { Style = Enum.Parse<HudStyle>(style), ChatLines = 7 };
        Head.Set("_hudSettings", settings);
        Head.Set("_hullById", new Dictionary<short, Allegiance.Core.DataHullTypeIGC> { [1] = P1124HudInfoFixture.Hull with { Signature = .5f } });
        typeof(ClientCore.Session.ConnectionSession).GetField("_transport",flags)!.SetValue(Head.Session,Transport);
        World.Apply(new SetTeamLeader { SideId = 0, ShipId = 10 });
        World.Apply(new ExportShip { ShipId = 11, HullId = 1, SideId = 0, CharacterName = "Wingmate" });
        World.Apply(new PlayerInfo { ShipId = 11, ISide = 0, CharacterName = "Wingmate", PilotType = Ship.PilotTypePlayer });
        typeof(ClientCore.State.EventLog).GetMethod("Clear", BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(World.Events,null);
        Build = Head.Bind<Func<HudChat>>("BuildChatModel");
        Project = Head.Bind<Func<HudChat,HudChat>>("ProjectChatModel");
        Compose = Head.Bind<Action<KeyboardState>>("HandleChatCompose");
        History = Head.Bind<Action<KeyboardState>>("HandleChatHistory");
        Cancel = Head.Bind<Action>("CancelChatComposition"); Animate = Head.Bind<Action>("UpdateChatComposition");
        _signature=Head.Bind<SignatureBuilder>("CaptureOwnSignaturePercent");
        _text = typeof(Game1).GetMethod("OnTextInput",flags)!;
    }
    public HudChat Capture() => Buffers.CaptureChat(Project(Build()));
    public void Press(params Keys[] keys) { Compose(new(keys)); Compose(default); }
    public void Type(string text)
    {
        foreach (char c in text)
        {
            // KNI and MonoGame have opposite constructor argument order and different namespaces.
            var type = _text.GetParameters()[1].ParameterType;
            var args = type.GetConstructors().First().GetParameters()[0].ParameterType == typeof(char)
                ? new object[] { c, Keys.None } : new object[] { Keys.None, c };
            _text.Invoke(Game, [null, Activator.CreateInstance(type,args)]);
        }
    }
    public void SeedLines()
    {
        foreach (var target in new[] { ChatTarget.Team, ChatTarget.Wing, ChatTarget.FriendlySector, ChatTarget.Individual, ChatTarget.Everyone })
            World.ReceiveChat(new ChatMessage { SidSender=11, ChatTarget=(int)target, OidRecipient=10, Message="Hello " + target, CommandID=OrderChange.CidNone });
        World.PostSystemLine("Teleport Probe 2 in Sol was destroyed");
        World.Apply(new KillShip { ShipId=12, BDeathCredit=true, BKillCredit=true, IdCredit=11, TypeCredit=(short)IgcObjectType.Ship });
        World.PostSystemLine("Missing model 'missing': fixture (type 9); placeholder.");
        World.ReceiveChat(new ChatMessage { SidSender=10, ChatTarget=(int)ChatTarget.Team, Message=new string('x',300), CommandID=OrderChange.CidNone });
        AppendOverflow();
        History(default);
    }
    private void AppendOverflow()
    {
        for (int i=0;i<20;i++) World.ReceiveChat(new ChatMessage { SidSender=11, ChatTarget=(int)ChatTarget.Team, Message="Line " + i, CommandID=OrderChange.CidNone });
    }
    public float? Signature() => _signature(World, Head.Own, 0, true, 0);
    public float? SignatureState(int stateM) => _signature(World, Head.Own, stateM, true, 0);
    public void Dispose() { Transport.IsConnected=false; Head.Dispose(); }
    public static string Export(string style, string scenario)
    {
        using var f=new P1127ChatFixture(style,scenario=="filtered");
        var steps=new List<object>();
        void Save(string name) => steps.Add(new { name, chat=JsonSerializer.SerializeToElement(f.Capture()), sends=f.Transport.Messages.Select(Convert.ToHexString).ToArray() });
        foreach (var target in new[] { ChatTarget.Team, ChatTarget.Wing, ChatTarget.FriendlySector, ChatTarget.Individual, ChatTarget.Everyone })
        {
            f.World.ReceiveChat(new ChatMessage { SidSender=11, ChatTarget=(int)target, OidRecipient=10, Message="Hello " + target, CommandID=OrderChange.CidNone });
            Save("received-"+target);
        }
        f.World.PostSystemLine("Teleport Probe 2 in Sol was destroyed"); Save("system");
        f.World.Apply(new KillShip { ShipId=12, BDeathCredit=true, BKillCredit=true, IdCredit=11, TypeCredit=(short)IgcObjectType.Ship }); Save("kill");
        f.World.PostSystemLine("Missing model 'missing': fixture (type 9); placeholder."); Save("station");
        f.World.ReceiveChat(new ChatMessage { SidSender=10, ChatTarget=(int)ChatTarget.Team, Message=new string('x',300), CommandID=OrderChange.CidNone }); Save("long");
        f.AppendOverflow(); f.History(default); Save("history");
        f.History(new(Keys.PageUp)); f.History(default); Save("scroll");
        f.Press(Keys.Enter); f.Animate(); f.Head.Set("_nowSeconds",11d); Save("open");
        f.Press(Keys.Tab); f.Type("hello wing"); Save("type");
        f.Press(Keys.Enter); Save("send");
        f.Press(Keys.Enter); f.Type("cancel me"); f.Cancel(); Save("cancel");
        f.Head.Call("ApplyLeftPickSubjects", new Game1.AutopilotTarget(Game1.TargetKind.Ship,11,"Wingmate"),false,true);
        f.Press(Keys.Enter); f.Type("private"); f.Press(Keys.Enter); Save("individual");
        string root=AppContext.BaseDirectory;
        while(!File.Exists(Path.Combine(root,"AllegianceCore.slnx"))) root=Path.GetDirectoryName(root)!;
        f.Head.Set("_quickChatDb", QuickChatMdlParser.Parse(
            File.ReadAllText(Path.Combine(root,"src/Allegiance.ClientCore.MonoGame/Content/quickchat.mdl")),
            File.ReadAllText(Path.Combine(root,"src/Allegiance.ClientCore.MonoGame/Content/sounddef.mdl"))));
        f.Head.Call("OpenQuickChat"); Save("quick-open");
        for(int depth=0;depth<10 && (bool)f.Head.Get("_qcMenuOpen")!;depth++)
        {
            var node=(QuickChatMenu)f.Head.Get("_qcMenuNode")!;
            char c=node.Choices[0].Key;
            var key=(Keys?)typeof(Game1).GetMethod("CharToXnaKey",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[c]);
            f.Head.Call("NavigateQuickChat",new KeyboardState(key!.Value));
            f.Head.Call("NavigateQuickChat",default(KeyboardState));
        }
        Save("quick-send");
        return JsonSerializer.Serialize(new { style,scenario,steps,signature=f.Signature(),feedback=f.World.FeedbackLines });
    }
    public sealed class RecordingTransport : ITransport
    {
        public bool IsConnected { get; set; } = true;
        public ConnectionId LocalId => ConnectionId.Server;
        public ushort BoundPort => 0;
        public readonly List<byte[]> Messages=[];
        public void Host(ushort port=0) { }
        public void Join(string address, ushort port, string playerName) { }
        public void Shutdown() => IsConnected=false;
        public void Send(ConnectionId target, ReadOnlySpan<byte> data, bool guaranteed)
        { foreach(var m in FedPacket.Unpack(data)) Messages.Add(m.ToArray()); }
        public void SendGuaranteedCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int key) => Send(target,data,true);
        public void SendCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int key) => Send(target,data,false);
    }
}
