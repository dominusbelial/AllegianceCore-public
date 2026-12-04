using System.Net;
using System.Text;
using Allegiance.ClientCore.MonoGame.Chat;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1127ChatContractTests
{
    [Fact]
    public async Task Trim_safe_directory_JSON_retains_the_existing_web_contract()
    {
        using var handler = new Recorder();
        using var http = new HttpClient(handler);
        var client = new LobbyChatClient(http, "https://directory.example/", bearer: () => "test");
        Assert.Equal(42, await client.SendAsync("hello"));
        Assert.True(await client.MuteAsync("pilot"));
        Assert.True(await client.UnmuteAsync("pilot"));
        Assert.Equal(new[] { "{\"channel\":\"directory\",\"text\":\"hello\"}", "{\"accountId\":\"pilot\"}", "{\"accountId\":\"pilot\"}" }, handler.Bodies);
        Assert.All(handler.Authorization, value => Assert.Equal("Bearer test", value));
        var lines = await client.PollAsync(new DirectoryChatLog(), ownAccountId: null);
        var line = Assert.Single(lines!);
        Assert.Equal("Wingmate", line.Sender); Assert.Equal("received", line.Text);
    }

    [Fact]
    public void Frame_owned_chat_clocks_preserve_public_record_init_and_copy_semantics()
    {
        var source = new HudChat([], 0, "", false, 1, "[TEAM] ");
        var edited = source with { NowSeconds = 2, ComposeProgress = .25f };
        Assert.Equal(1, source.NowSeconds); Assert.Equal(0, source.ComposeProgress);
        Assert.Equal(2, edited.NowSeconds); Assert.Equal(.25f, edited.ComposeProgress);
        var buffers = new HudSnapshotBuffers();
        var first = buffers.CaptureChat(source);
        var second = buffers.CaptureChat(edited);
        Assert.Equal(1, first.NowSeconds); Assert.Equal(2, second.NowSeconds);
    }

    private sealed class Recorder : HttpMessageHandler
    {
        internal readonly List<string> Bodies = [];
        internal readonly List<string?> Authorization = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Content is { } content) Bodies.Add(await content.ReadAsStringAsync(ct));
            Authorization.Add(request.Headers.Authorization?.ToString());
            string json = request.Method == HttpMethod.Get
                ? "[{\"SEQUENCE\":\"1\",\"AT\":\"2026-01-01T00:00:00Z\",\"CHANNEL\":\"directory\",\"SENDERID\":\"other\",\"SENDER\":\"Wingmate\",\"TEXT\":\"received\"}]"
                : "{\"sequence\":\"42\"}";
            return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
