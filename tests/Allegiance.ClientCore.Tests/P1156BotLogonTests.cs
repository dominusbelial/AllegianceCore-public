using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1156 — which secret the bot driver sends, and the real driver against a real Humans vs AI server.</summary>
[Collection("LiveNetwork")]
public sealed class P1156BotLogonTests
{
    private const string Key = "p1156-bot-key-for-tests";

    private static string Resolve(string? bot, string? privilege) => BotLogonSecret.Resolve(name => name switch
    {
        BotLogonSecret.BotVariable => bot,
        BotLogonSecret.PrivilegeVariable => privilege,
        _ => null,
    });

    [Fact]
    public void Each_role_has_its_own_variable_and_two_different_secrets_stop_the_driver()
    {
        Assert.Equal("bot", Resolve("bot", null));
        Assert.Equal("bot", Resolve("bot", ""));
        Assert.Equal("rig", Resolve(null, "rig"));               // as before P1156
        Assert.Equal("rig", Resolve("", "rig"));
        Assert.Equal("both", Resolve("both", "both"));
        Assert.Equal("ABCDEFGHIJKL", Resolve(null, null));
        string message = Assert.Throws<InvalidOperationException>(() => Resolve("bot-value", "rig-value")).Message;
        Assert.DoesNotContain("-value", message);                // names the variables, never the secrets
    }

    [Fact]
    public void A_LAN_match_hands_neither_secret_to_its_bots()
    {
        var overlay = new SkirmishBotSettings { LanPassword = "pw" }.Overlay();
        Assert.Null(overlay[BotLogonSecret.BotVariable]);
        Assert.Null(overlay[BotLogonSecret.PrivilegeVariable]);
    }

    [SkippableTheory]
    [Trait("Tier", "Live")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_backfill_driver_reaches_the_AI_side_only_with_the_secret(bool withSecret)
    {
        Require.Artwork();
        using var rig = new P1072WebSocketBotsLiveTests.Rig(configure: c =>
        {
            c.BotAuthenticationSecret = Key;
            c.Games[0].HumansVsAi = new();
        });
        using var environment = DriverEnvironment.Activate(new Dictionary<string, string?>
        {
            [BotLogonSecret.BotVariable] = withSecret ? Key : null, [BotLogonSecret.PrivilegeVariable] = null,
        });
        using var manager = new BotManager("127.0.0.1", (ushort)rig.Server.BoundPort, backfill: true, transport: new());
        using var stop = new CancellationTokenSource();
        Task driving = new BackfillDriver(manager, 2).RunAsync(stop.Token);
        int Seated(short side) { lock (rig.Gate) return rig.Server.Ships.Count(s => s.Ship.SideId == side); }
        try
        {
            await rig.Until(() => Seated(0) >= 2 && (!withSecret || Seated(1) >= 2), 60);
            if (!withSecret) await Task.Delay(3000);              // several refused tries for the AI side
            Assert.Equal(withSecret ? 2 : 0, Seated(1));
        }
        finally { stop.Cancel(); try { await driving; } catch (OperationCanceledException) { } }
    }
}
