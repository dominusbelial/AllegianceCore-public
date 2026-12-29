using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the briefing before a match as the original made it: MissionBriefDialog, Artwork/missionbrief.mdl.</summary>
internal static class NativeBriefingPane
{
    internal readonly record struct Sector(float X, float Y, bool Own);

    public const int Width = 503, Height = 403;
    public const string Back = "missionbriefbkgndbmp";

    public static void Build(NativePane pane, string title, string objective, string body, string tip, int? seconds, string teamIcon, string civIcon,
        IReadOnlyList<Sector> sectors, IReadOnlyList<(int From, int To)> ways, string close, Action dismiss)
    {
        pane.Picture(Back, 0, 0, Width, Height, keyed: false);
        if (teamIcon.Length > 0) pane.Picture(teamIcon, 8, 160);
        if (civIcon.Length > 0) pane.Picture(civIcon, 10, 162);
        pane.Write(title, 95, 170, Color.White, NativeFont.LgBoldVerdana, 262);
        pane.Write(objective, 95, 195, Color.White, NativeFont.MedBoldVerdana, 262);
        pane.Paragraph(body, 27, 240, 306, 131, 13, Color.White, NativeFont.MedVerdana);
        pane.Paragraph(tip, 225, 82, 250, 66, 13, Color.White, NativeFont.MedVerdana);
        pane.Write(seconds is { } left ? $"{left}" : "...", 406, 333, Color.White, NativeFont.LargeBoldFont, 36, NativePane.Align.Center, size: 1.4f);
        pane.Write(close, 27, Height - 20, HudInk.CortText);
        pane.Click(0, 0, Width, Height, dismiss);
        const int mapX = 365, mapY = 177, mapW = 120, mapH = 96;
        pane.Picture("sectormapbkgndbmp", mapX, mapY, mapW, mapH, keyed: false);
        if (sectors.Count == 0) return;
        float left0 = sectors.Min(s => s.X), top0 = sectors.Min(s => s.Y), wide = MathF.Max(1e-3f, sectors.Max(s => s.X) - left0),
            high = MathF.Max(1e-3f, sectors.Max(s => s.Y) - top0);
        Point At(Sector s) => new(mapX + 10 + (int)((s.X - left0) / wide * (mapW - 20)), mapY + 10 + (int)((s.Y - top0) / high * (mapH - 20)));
        foreach (var (from, to) in ways)
        {
            Point a = At(sectors[from]), b = At(sectors[to]);
            int steps = Math.Max(1, Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)));
            for (int i = 0; i <= steps; i++) pane.Fill(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps, 1, 1, HudInk.CortText);
        }
        foreach (var s in sectors)
        {
            var p = At(s);
            pane.Fill(p.X - 3, p.Y - 2, 7, 5, s.Own ? HudInk.DialogYellow : Color.White);
            pane.Fill(p.X - 2, p.Y - 1, 5, 3, Color.Black);
        }
    }
}
