using System.Reflection;
using System.Text;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;

/// <summary>The parts of the match that exist only since BM1: the popup, and the bots' own words.</summary>
sealed partial class Proof
{
    private bool _wasOpen;
    private int _proposals;
    private double _openedAt;

    partial void Hands()
    {
        bool open = Get<BombRunPopup?>("_bombPopup") is { IsOpen: true };
        if (open && !_wasOpen) { _proposals++; _openedAt = log.T; }
        _wasOpen = open;
        // The first proposal is left alone, at the second another pilot is chosen and assigned, the rest is left alone again.
        if (!open || _proposals != 2 || log.T - _openedAt < 3) return;
        Call("BombRunAct", "BombRunNext");
        log.Say($"   hands: next pilot, now {Get<BombRunPopup?>("_bombPopup")!.MarkedPilot?.Name}; assign");
        Call("BombRunAct", "BombRunAssign");
    }

    partial void Photograph()
    {
        foreach (string skin in new[] { "classic", "modern" })
            foreach (bool map in new[] { false, true })
            {
                var skins = Get<Allegiance.ClientCore.MonoGame.Rendering.Skins.HudSkinSwitcher>("_hudSkins");
                skins.Request(skin); skins.ApplyPending();
                Info("_minimapExpanded").SetValue(game, map);
                var popup = new BombRunPopup();
                popup.Open(7, "Garrison", [new(1, "me", "docked", true), new(2, "Lone Nomad", "flying", true), new(4, "Mad Wolf_bot", "docked in a bomber", true), new(5, "Silver Rider_bot", "docked", true, 450)],
                    4, Get<double>("_nowSeconds") - 3.2, byHand: false);
                Info("_bombPopup").SetValue(game, popup);
                var time = new Microsoft.Xna.Framework.GameTime(TimeSpan.FromSeconds(log.Now), TimeSpan.FromSeconds(1d / 60));
                for (int i = 0; i < 2; i++) Call("Draw", time);
                int w = game.GraphicsDevice.PresentationParameters.BackBufferWidth, h = game.GraphicsDevice.PresentationParameters.BackBufferHeight;
                var pixels = new Microsoft.Xna.Framework.Color[w * h];
                game.GraphicsDevice.GetBackBufferData(pixels);
                using var picture = new Microsoft.Xna.Framework.Graphics.Texture2D(game.GraphicsDevice, w, h);
                picture.SetData(pixels);
                using var file = File.Create(Path.Combine(Pictures!, $"hangar{(map ? "_map" : "")}_{skin}_{w}x{h}.jpg"));
                picture.SaveAsJpeg(file, w, h);
            }
        Info("_bombPopup").SetValue(game, null);
    }

    private readonly Dictionary<string, long> _read = [];
    private double _nextRead;
    partial void Bots()
    {
        if (Host is not { } host || log.Now < _nextRead) return;
        _nextRead = log.Now + 1;
        foreach (string path in Directory.GetFiles(host.DirectoryPath, "*.worker-*.log"))
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long from = _read.GetValueOrDefault(path);
            if (file.Length <= from) continue;
            file.Seek(from, SeekOrigin.Begin);
            var bytes = new byte[file.Length - from];
            file.ReadExactly(bytes);
            int end = Array.LastIndexOf(bytes, (byte)'\n') + 1;
            _read[path] = from + end;
            string worker = Path.GetFileNameWithoutExtension(path);
            foreach (string line in Encoding.UTF8.GetString(bytes, 0, end).Split('\n'))
                if (line.Contains("[bomb-run]")) log.Say($"   {worker[(worker.LastIndexOf('-') + 1)..]}: {line.Trim()}");
        }
    }
}
