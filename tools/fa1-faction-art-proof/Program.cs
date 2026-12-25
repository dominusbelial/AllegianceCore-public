// FA1 — the faction pictures behind the team lobby and the loadout, in the real client on a real server in the same process.
//
//   fa1-faction-art-proof lobby|loadout OUT_DIR WIDTHxHEIGHT classic|modern CIV [LOOK...]
//       One picture of that screen for each look (off, classic, a, b).
//   fa1-faction-art-proof all OUT_DIR WIDTHxHEIGHT LOOK
//       The lobby and the loadout pictures of all factions, with the client's own lobby panel in front.
//   fa1-faction-art-proof check [quick]
//       For every faction, look and window shape: how well the text reads, no emblem lost, no allocations while drawing, and the
//       size of each frame's upload. Prints FA1_CHECK_PASS. quick: the four hardest factions at 1280x720, for the test.
//   fa1-faction-art-proof live OUT_DIR WIDTHxHEIGHT classic|modern
//       The picture follows the marked team; clicks, the wheel and the turning ship work in front of it.
//   fa1-faction-art-proof off OUT_DIR WIDTHxHEIGHT classic|modern
//       Hashes of the three screens with "off". OffPixels.cs also builds against the code before FA1, to compare.
//
// Reads ALLEGIANCE_ARTWORK_PATH. Run from the repository root, on a display: xvfb-run -a -s "-screen 0 5120x2160x24",
// ALSOFT_DRIVERS=null.
using System.Globalization;
using System.Reflection;
using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal static partial class Program
{
    private static readonly string[] Looks = ["off", "classic", "a", "b"];

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string work = Path.Combine(Path.GetTempPath(), "fa1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(work, "player.json"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", work);
        Environment.SetEnvironmentVariable("ALLEGIANCE_NOVSYNC", "1");
        try
        {
            switch (args)
            {
                case [("lobby" or "loadout") and var screen, var output, var size, var hud, var civ, .. var looks]: Shots(work, screen == "lobby", output, size, hud, int.Parse(civ), looks.Length == 0 ? Looks : looks); return 0;
                case ["all", var output, var size, var look]: All(work, output, size, look); return 0;
                case ["check"]: Check(quick: false); return 0;
                case ["check", "quick"]: Check(quick: true); return 0;
                case ["live", var output, var size, var hud]: Live(work, output, size, hud); return 0;
                case ["off", var output, var size, var hud]: OffPixels.Run(work, output, size, hud); return 0;
                default: Console.Error.WriteLine("Use: lobby|loadout OUT_DIR WxH classic|modern CIV [LOOK...] | all OUT_DIR WxH LOOK | live|off OUT_DIR WxH classic|modern | check [quick]"); return 2;
            }
        }
        finally { try { Directory.Delete(work, true); } catch (IOException) { } }
    }

    private static HangarClient Boot(string work, string size, string hud, int civ)
    {
        var client = new HangarClient(work, [.. size.Split('x').Select(int.Parse)], hud, civ, ready: false);
        client.Server.Missions[0].Stage = MissionStage.NotStarted;   // so that the client waits in the lobby
        client.Until(() => State(client) == "ReadyCheck", 40);
        client.Game.IsFixedTimeStep = false;
        if (hud == "jet") Visuals(client).SetToggle(VisualFlags.JetSkinKey, true);
        var skins = client.Field<Allegiance.ClientCore.MonoGame.Rendering.Skins.HudSkinSwitcher>("_hudSkins");
        skins.Request(hud); client.Call("CommitHudSkinChange");   // the HUD and the screens change together
        return client;
    }

    private static string State(HangarClient client) => client.Field<object>("_state").ToString()!;
    private static VisualOptions Visuals(HangarClient client) => client.Field<VisualOptions>("_visuals");
    private static FactionArtRenderer? Art(HangarClient client) => client.Field<FactionArtRenderer?>("_factionArt");

    private static void Choose(HangarClient client, string look)
    {
        Visuals(client).SetChoice(VisualFlags.FactionArtLookKey, Array.IndexOf(Looks, look));
        // Until everything is read and the soft change is over.
        double from = client.Field<double>("_nowSeconds");
        client.Until(() => client.Field<double>("_nowSeconds") > from + 2.5 && (look == "off" || Art(client) is { Last.Ready: > 0, Last.Bytes: 0 }), 60);
    }

    private static Color[] Picture(HangarClient client)
    {
        client.Set("_hullPreviewSpin", .8f);
        client.Frame();
        return Pixels(client.Game.GraphicsDevice);
    }

    private static Color[] Pixels(GraphicsDevice device)
    {
        var view = device.PresentationParameters;
        var pixels = new Color[view.BackBufferWidth * view.BackBufferHeight];
        device.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        return pixels;
    }

    private static void Shots(string work, bool lobby, string output, string size, string hud, int civ, string[] looks)
    {
        using var client = lobby ? Boot(work, size, hud, civ) : new HangarClient(work, [.. size.Split('x').Select(int.Parse)], hud, civ);
        if (!lobby) client.OpenLoadout();
        foreach (string look in looks) { Choose(client, look); client.Save(Picture(client), Path.Combine(output, $"{(lobby ? "lobby" : "loadout")}-{civ}-{hud}-{size}-{look}")); }
    }

    /// <summary>Every icon name for which the artwork has a lobby picture and some core a faction.</summary>
    private static readonly string[] Icons = ["belters", "bios", "crimson", "dn_faphbk", "effix", "faohbk", "gataaran", "ictrainer", "ironleague", "lizards", "p1_", "rixian", "ta_drac", "technoflux", "weed_valk"];

    private static void Until(FactionArtRenderer art, FactionArtLook look, string icon)
    {
        for (int i = 0; !art.IsReady(icon); i++) { art.Prepare(look, icon); art.Pump(); Thread.Sleep(5); if (i > 4000) throw new TimeoutException(icon); }
    }

    private static void All(string work, string output, string size, string look)
    {
        using var client = Boot(work, size, "modern", 25);
        Choose(client, "off");
        var kind = (FactionArtLook)Array.IndexOf(Looks, look);
        var device = client.Game.GraphicsDevice; var view = device.Viewport;
        var batch = client.Field<SpriteBatch>("_spriteBatch");
        using var art = new FactionArtRenderer(batch, client.Field<Texture2D>("_whitePixel"), client.Field<Allegiance.ClientCore.MonoGame.Assets.IAssetSource>("_assets"));
        Vector3[] teams = [new(.9f, .3f, .2f), new(.3f, .55f, .95f), new(.85f, .75f, .25f), new(.35f, .8f, .4f)];
        double now = 100;
        for (int i = 0; i < Icons.Length; i++)
        {
            Until(art, kind, Icons[i]);
            foreach (bool lobby in new[] { true, false })
            {
                device.Clear(Color.Black);
                void Draw(double at)
                {
                    if (lobby) art.DrawLobby(kind, view, Icons[i], teams[i % 4], at);
                    else art.DrawLoadout(kind, view, new Rectangle((int)(view.Width * .28f), (int)(view.Height * .08f), (int)(view.Width * .36f), (int)(view.Height * .62f)), Icons[i], teams[i % 4], at);
                }
                Draw(now); Draw(now + 1);   // the second one after the soft change
                if (lobby) LobbyPanel(client);
                client.Save(Pixels(device), Path.Combine(output, $"all-{size}-{(lobby ? "lobby" : "loadout")}-{look}-{i:00}-{Icons[i]}"));
            }
            now += 2;
        }
    }

    /// <summary>The client's own lobby panel, without its backdrop.</summary>
    private static void LobbyPanel(HangarClient client)
    {
        var rows = client.Field<IReadOnlyList<ReadyCheckLayout.Row>>("_readyRows");
        var frame = Allegiance.ClientCore.MonoGame.Rendering.Screens.PanelScreenFrames.ReadyCheckFrame(rows, client.Game.GraphicsDevice.Viewport,
            client.Field<SpriteFont>("_hudSmall"), client.Field<SpriteFont>("_hudBig"), null, backdrop: false);
        client.Call("DrawLobbyPanel", frame);
        client.Call("DrawReadyCheckChat", true);
    }

    private static void True(bool ok, string what) { if (!ok) throw new InvalidOperationException("not true: " + what); }

    /// <summary>For <see cref="HangarClient"/>: the built client content, linked.</summary>
    internal static void CopyContent(string to)
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string from = Path.GetFullPath(Path.Combine("src/Allegiance.ClientCore.MonoGame/bin", config, "net10.0/Content"));
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.CreateSymbolicLink(target, file);
        }
    }
}
