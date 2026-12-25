// FA1 — the three screens drawn alone, the same on every run. Uses nothing that FA1 added, so it can be built against the code before.
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;

internal static class OffPixels
{
    public static void Run(string work, string output, string size, string hud)
    {
        int[] window = [.. size.Split('x').Select(int.Parse)];
        using var client = new HangarClient(work, window, hud, 3);
        client.OpenLoadout();
        if (VisualFlags.Find("factionArt.look") is not null)
        {
            client.Field<VisualOptions>("_visuals").SetChoice("factionArt.look", 0);
            for (int i = 0; i < 5; i++) client.Frame();
        }
        Report("loadout", client.Still(.8f));
        var state = client.Field<object>("_state").GetType();
        client.Set("_readyRows", new ReadyCheckLayout.Row[] { new(ReadyCheckLayout.Kind.Info, "TEAM Alpha"), new(ReadyCheckLayout.Kind.Info, "TEAM CIV: Ga'Taraan") });
        foreach (string screen in new[] { "SideSelect", "ReadyCheck" })
        {
            client.Set("_state", Enum.Parse(state, screen));
            client.Game.GraphicsDevice.Clear(new Color(40, 90, 140));   // so that what the backdrop lets through counts
            client.Call("Draw" + screen);
            var pixels = new Color[window[0] * window[1]];
            client.Game.GraphicsDevice.GetBackBufferData(pixels);
            Report(screen, pixels);
        }
        void Report(string screen, Color[] pixels)
        {
            client.Save(pixels, Path.Combine(output, $"{screen}-{size}-{hud}"));
            Console.WriteLine($"FA1_OFF {size} {hud} {screen} {HangarClient.Hash(pixels)}");
        }
    }
}
