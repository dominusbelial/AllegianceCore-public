// P1127 scratch overlay: ordinary compose/send handlers and read-only receipts.
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    public bool ReviewChatEnabled { get; set; } = true;
    public void ReviewChatSettings(bool history, bool filterAll)
    {
        _chatHistoryVisible = history; _chatFilterChatsToAll = filterAll;
        _chatPlayerChatsOnly = false; _chatPaneFilterSeeded = true; ApplyChatPaneFilter();
    }
    public void ReviewChatCompose(string channel, short recipient, string text, bool send)
    {
        if (LiveComposeState != NativeComposeState.NotComposing) CancelChatComposition();
        var binding = KeyBindingStore.Instance.Map.BindingOf("StartChat");
        HandleChatCompose(new KeyboardState(binding.Key)); HandleChatCompose(default);
        if (channel == "Individual")
            _chatRecipient.SetIndividual(recipient, _session.World.MyShipId ?? -1, id => ShipInMission(_session.World,id));
        else _chatRecipient.SetChannel(Enum.Parse<ChatTarget>(channel));
#if BROWSER
        FlightChatText(text);
#else
        foreach(char c in text) OnTextInput(null, new Microsoft.Xna.Framework.TextInputEventArgs(c,Keys.None));
#endif
        if (send) { HandleChatCompose(new KeyboardState(binding.Key)); HandleChatCompose(default); }
    }
    public object ReviewChatInfo()
    {
        var world = _session.World; var own = world.Ships[world.MyShipId!.Value];
        var chat=ProjectChatModel(BuildChatModel());
        return new { utc=DateTimeOffset.UtcNow, own.SectorId, own.StationId, own.ShipId,
            own.CharacterName, signature=CaptureOwnSignaturePercent(world,own,own.Latest!.StateM,_groupFire,_selectedMount), chat, liveState=LiveComposeState.ToString(), history=_chatHistoryVisible,
            ordinary=_ordinaryTips, critical=_criticalTips.Select(t=>t.Text).ToArray(),
            kills=world.Events.Kills.Select(k=>new { k.ShipId,k.BDeathCredit,k.BKillCredit }).ToArray(),
            rawChats=world.Events.Chats.Select(m=>new { m.Message,m.SidSender,m.ChatTarget,m.OidRecipient,m.VoiceOver }).ToArray(),
            radar=ReviewRadarInfo(),cost=ReviewChatCost() };
    }
    private readonly int[] _reviewChatTimes=new int[10001];
    private long _reviewChatFrames,_reviewChatTicks,_reviewChatAllocated,_reviewChatMaxAllocated;
    public void ReviewChatResetCost()
    {
        Array.Clear(_reviewChatTimes); _reviewChatFrames=_reviewChatTicks=_reviewChatAllocated=_reviewChatMaxAllocated=0;
        ReviewChatDrawing.Reset();
    }
    private void ReviewChatRecord(long ticks,long allocated)
    {
        _reviewChatFrames++;_reviewChatTicks+=ticks;_reviewChatAllocated+=allocated;
        _reviewChatMaxAllocated=Math.Max(_reviewChatMaxAllocated,allocated);
        int micros=(int)(ticks*1_000_000/System.Diagnostics.Stopwatch.Frequency);
        _reviewChatTimes[Math.Min(micros,_reviewChatTimes.Length-1)]++;
    }
    private object ReviewChatCost()
    {
        long cumulative=0;int p95=0;
        for(int i=0;i<_reviewChatTimes.Length;i++) { cumulative+=_reviewChatTimes[i];if(cumulative>=_reviewChatFrames*.95){p95=i;break;} }
        return new { frames=_reviewChatFrames,meanMs=_reviewChatFrames==0?0:1000d*_reviewChatTicks/System.Diagnostics.Stopwatch.Frequency/_reviewChatFrames,
            p95Ms=p95/1000d,allocatedBytes=_reviewChatAllocated,maxAllocatedBytes=_reviewChatMaxAllocated,
            drawing=new { ReviewChatDrawing.Frames,ReviewChatDrawing.Bytes,ReviewChatDrawing.MaxBytes } };
    }
}
internal static class ReviewChatDrawing
{
    internal static long Frames,Bytes,MaxBytes;
    internal static void Reset() { Frames=Bytes=MaxBytes=0; }
    internal static void Record(long before)
    {
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Frames++;Bytes+=bytes;MaxBytes=Math.Max(MaxBytes,bytes);
    }
}
