using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1127ChatTests
{
    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    public void Real_received_channels_system_lines_colours_and_leaders_use_one_pane(string style)
    {
        using var f = new P1127ChatFixture(style);
        foreach (var target in new[] { ChatTarget.Team, ChatTarget.Wing, ChatTarget.FriendlySector, ChatTarget.Individual, ChatTarget.Everyone })
            f.World.ReceiveChat(new ChatMessage { SidSender=10, ChatTarget=(int)target, Message="Hello " + target, CommandID=OrderChange.CidNone });
        f.World.PostSystemLine("Probe was destroyed");
        var chat=f.Capture();
        Assert.Equal(6,chat.Lines.Count);
        Assert.Equal(new HudColor(.2f*.75f,.6f*.75f,.75f,1),chat.LineColors![0]);
        Assert.All(chat.LeaderLines!.Take(5),Assert.True);
        Assert.Null(chat.LineColors[5]); Assert.False(chat.LeaderLines![5]);
        Assert.Contains("Probe was destroyed",chat.Lines[5]);
        Assert.Equal("[TEAM Alpha] ",chat.Recipient); Assert.Equal("ALL",chat.FilterLabel);
    }
    [Fact]
    public void The_native_all_filter_hides_system_and_all_lines_but_retains_team_chat()
    {
        using var f=new P1127ChatFixture(filtered:true);
        f.World.PostSystemLine("hidden system");
        f.World.ReceiveChat(new ChatMessage { SidSender=11, ChatTarget=(int)ChatTarget.Everyone, Message="hidden all", CommandID=OrderChange.CidNone });
        f.World.ReceiveChat(new ChatMessage { SidSender=11, ChatTarget=(int)ChatTarget.Team, Message="team", CommandID=OrderChange.CidNone });
        Assert.Single(f.Capture().Lines); Assert.Contains("team",f.Capture().Lines[0]);
    }
    [Fact]
    public void Overflow_scroll_and_long_lines_preserve_the_desktop_window_and_content()
    {
        using var f=new P1127ChatFixture(); f.SeedLines();
        var latest=f.Capture().Lines.ToArray(); Assert.Equal(ChatRenderer.MaxVisible,latest.Length);
        Assert.Contains("Line 19",latest[^1]);
        f.History(new(Keys.PageUp)); f.History(default);
        var older=f.Capture(); Assert.True(older.Offset>0); Assert.NotEqual(latest,older.Lines);
        f.Head.Set("_nowSeconds",22d); f.History(default); Assert.Equal(0,f.Capture().Offset);
        f.World.ReceiveChat(new ChatMessage { SidSender=11, ChatTarget=(int)ChatTarget.Team, Message=new string('x',300), CommandID=OrderChange.CidNone });
        Assert.Contains(new string('x',300),f.Capture().Lines[^1]);
    }
    [Theory]
    [InlineData(0, ChatTarget.Team, 0)]
    [InlineData(1, ChatTarget.Everyone, 0)]
    [InlineData(2, ChatTarget.Wing, 0)]
    [InlineData(3, ChatTarget.FriendlySector, 1)]
    public void Compose_channel_cycle_types_and_sends_the_actual_wire_message(int tabs, ChatTarget expected, short recipient)
    {
        using var f=new P1127ChatFixture(); f.Press(Keys.Enter);
        for(int i=0;i<tabs;i++) f.Press(Keys.Tab);
        f.Type("typed message"); f.Animate();
        Assert.Equal("typed message",f.Capture().Input);
        f.Press(Keys.Enter); Assert.False(f.Capture().Input.Length>0);
        var wire=ChatMessage.Decode(f.Transport.Messages.Single());
        Assert.Equal((int)expected,wire.ChatTarget); Assert.Equal(recipient,wire.OidRecipient);
        Assert.Equal("typed message",wire.Message); Assert.Equal(OrderChange.CidNone,wire.CommandID);
    }
    [Fact]
    public void Cancel_and_delete_do_not_send_and_typed_tab_does_not_retarget()
    {
        using var f=new P1127ChatFixture(); f.Press(Keys.Enter); f.Type("abc");
        f.Press(Keys.Back); Assert.Equal("ab",f.Capture().Input);
        f.Press(Keys.Tab); Assert.Equal("[TEAM Alpha] ",f.Capture().Recipient);
        f.Cancel(); Assert.Empty(f.Capture().Input); Assert.Empty(f.Transport.Messages);
    }
    [Fact]
    public void Renames_colours_and_leader_changes_invalidate_cached_rows()
    {
        using var f=new P1127ChatFixture();
        f.World.ReceiveChat(new ChatMessage { SidSender=11, ChatTarget=(int)ChatTarget.Team, Message="hello", CommandID=OrderChange.CidNone });
        string first=f.Capture().Lines[0];
        f.World.Apply(new ExportShip { ShipId=11,HullId=1,SideId=0,CharacterName="New name" });
        f.World.Apply(new SetTeamLeader { SideId=0,ShipId=11 });
        Assert.NotEqual(first,f.Capture().Lines[0]); Assert.True(f.Capture().LeaderLines![0]);
    }
    [Theory]
    [InlineData("Classic", false)]
    [InlineData("Modern", false)]
    [InlineData("Classic", true)]
    [InlineData("Modern", true)]
    public void Warm_chat_capture_projection_snapshot_and_animation_allocate_zero(string style,bool composing)
    {
        using var f=new P1127ChatFixture(style); f.SeedLines();
        if(composing) { f.Press(Keys.Enter); f.Type("warm compose"); }
        void Step() { f.Animate(); f.History(default); _=f.Capture(); _=f.Signature(); }
        for(int i=0;i<1000;i++) Step();
        long allocated;
        using(new NoGcAllocationWindow())
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++) Step();
            allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if(allocated!=0)
        {
            var diagnostics=new List<string>();
            var model=f.Build();
            foreach(var (name,step) in new (string,Action)[] { ("build",()=>f.Build()),("project",()=>f.Project(model)),("snapshot",()=>f.Buffers.CaptureChat(model)),("history",()=>f.History(default)),("animate",f.Animate) })
            {
                long start=GC.GetAllocatedBytesForCurrentThread(); for(int i=0;i<100;i++) step();
                diagnostics.Add(name+":"+(GC.GetAllocatedBytesForCurrentThread()-start));
            }
            Assert.Fail("allocated="+allocated+"; "+string.Join(",",diagnostics));
        }
        Assert.Equal(0,allocated);
    }
    [Fact]
    public void Signature_uses_the_actual_shared_hull_parts_and_cloak_rule()
    {
        using var f=new P1127ChatFixture(); Assert.Equal(50,f.Signature());
        var catalog=(ShopCatalog)f.Head.Get("_shopCatalog")!;
        f.Head.Set("_shopCatalog",catalog with { Parts = catalog.Parts.Select(p=>p.PartId==100?p with { Signature=.25f }:p).ToArray() });
        Assert.Equal(50,f.SignatureState(0));
        Assert.Equal(75,f.SignatureState(ShipControlState.AllWeapons));
        Assert.Equal(0,f.SignatureState(ShipControlState.CloakActive));
        f.Head.Set("_shopCatalog",null); Assert.Null(f.Signature());
    }
}
