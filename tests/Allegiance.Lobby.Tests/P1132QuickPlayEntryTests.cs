using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Allegiance.ClientCore.Browser.Assets;
using Allegiance.Lobby.BrowserPreview;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Allegiance.Lobby.Tests;

public sealed class P1132QuickPlayEntryTests
{
    [Theory]
    [InlineData("/?play=1", "/play/menu.html?play=1")]
    [InlineData("/?play=1&server=abc-123&side=1&hull=12&return=https://other.invalid", "/play/menu.html?play=1&server=abc-123")]
    [InlineData("/?play=1&server=..%2Fapi", "/play/menu.html?play=1")]
    [InlineData("/?play=1&server=https://other.invalid", "/play/menu.html?play=1")]
    public async Task Host_root_redirects_only_closed_entry_flags(string request, string target)
    {
        string root = Path.Combine(Path.GetTempPath(), "p1132-bundle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "menu.html"), "Menu");
            File.WriteAllText(Path.Combine(root, "index.html"), "Preview");
            byte[] art = [1, 2, 3];
            File.WriteAllBytes(Path.Combine(root, "fig05.mdl"), art);
            string hash = Convert.ToHexStringLower(SHA256.HashData(art));
            var asset = new PreviewAsset($"art/fig05.{hash}.mdl", "fig05.mdl", art.Length, hash, "application/octet-stream");
            File.WriteAllText(Path.Combine(root, "asset-manifest.json"), JsonSerializer.Serialize(new PreviewManifest(1, [asset]), PreviewJson.Default.PreviewManifest));
            using var app = new LobbyTestApp { BrowserPreviewConfiguration = new BrowserPreviewSettings
                { Enabled = true, Prefix = "/play", BundlePath = root, ArtworkPath = root } };
            using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var response = await client.GetAsync(request);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(target, response.Headers.Location!.OriginalString);
            // HttpClient canonicalizes escaped unreserved digits before sending;
            // the pure BrowserEntry matrix separately covers raw %31.
            foreach (string ignored in new[] { "/?play=%2531", "/?play=true", "/?Play=1", "/?play=0" })
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ignored)).StatusCode);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Disabled_browser_build_keeps_the_ordinary_lobby_root()
    {
        using var app = new LobbyTestApp();
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/?play=1")).StatusCode);
    }
}
