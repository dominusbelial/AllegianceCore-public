using Allegiance.ClientCore.MonoGame.Audio;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA-016 — draws the shared <see cref="VoiceCaptions"/> in both HUD styles. They
/// come last and take only free room: low in the middle when it is empty, else the
/// nearest place clear of everything the HUD drew this frame. A caption keeps its
/// place until something needs it, and is left out when there is no room at all.
/// </summary>
public partial class HudRenderer
{
    private const float CaptionPad = 6f;
    private static readonly float[] CaptionWidths = [560f, 380f, 260f, 180f, 130f];

    private sealed class CaptionBlock
    {
        public required VoiceCaption Caption;
        public required SpriteFont Font;
        public float Scale;
        public readonly List<string>?[] Lines = new List<string>?[CaptionWidths.Length];
        public readonly Point[] Sizes = new Point[CaptionWidths.Length];
        public int Width;          // index into CaptionWidths
        public Rectangle Box;      // empty while it has no place
        public bool Seen;
        private string? _speakerRun;
        public string SpeakerRun(int length) => _speakerRun?.Length == length ? _speakerRun : _speakerRun = Lines[Width]![0][..length];
    }

    private readonly List<CaptionBlock> _captionBlocks = new(VoiceCaptions.MaxVisible);
    private VoiceCaptions? _captions;

    /// <summary>Where each visible caption was drawn last (tests, proofs).</summary>
    public IEnumerable<Rectangle> CaptionBoxes => _captionBlocks.Where(b => !b.Box.IsEmpty).Select(b => b.Box);

    /// <summary>MA027 — the cabin gives way to the captions where they were drawn last; one that is
    /// up keeps its place.</summary>
    internal void ProtectCaptions(CockpitFootprints into)
    {
        foreach (var block in _captionBlocks)
            if (!block.Box.IsEmpty) into.AddBox(block.Box, 10f);
    }

    /// <summary>The captions this HUD draws; null leaves every frame as it was.</summary>
    public VoiceCaptions? Captions { get => _captions; set { _captions = value; _captionBlocks.Clear(); } }

    private void BeginCaptions()
    {
        if (_captions is not { Busy: true }) return;
        Layout.BeginCaptionRoom();
        foreach (var block in _captionBlocks) if (!block.Box.IsEmpty) Layout.LabelsYieldTo(block.Box);
    }

    // A slanted line is a row of small boxes, not one big one.
    private void KeepCaptionsOffLine(Vector2 a, Vector2 b, float thickness)
    {
        int steps = Math.Max(1, (int)(MathF.Min(MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y)) / 24f) + 1);
        int half = (int)MathF.Ceiling(thickness / 2f) + 1;
        for (int i = 0; i < steps; i++)
        {
            var p = Vector2.Lerp(a, b, i / (float)steps);
            var q = Vector2.Lerp(a, b, (i + 1) / (float)steps);
            var box = new Rectangle((int)MathF.Min(p.X, q.X), (int)MathF.Min(p.Y, q.Y),
                (int)MathF.Abs(q.X - p.X) + 1, (int)MathF.Abs(q.Y - p.Y) + 1);
            box.Inflate(half, half);
            Layout.KeepCaptionsOff(box);
        }
    }

    /// <summary>Draw the visible captions over the HUD <see cref="Draw"/> just drew.
    /// <paramref name="alsoClear"/> are shapes other passes draw in this frame.</summary>
    public void DrawCaptions(HudModel model, Viewport viewport, IReadOnlyList<Rectangle>? alsoClear = null)
    {
        if (_captions is not { Visible.Count: > 0 } || !model.Visible || !Layout.TrackCaptionRoom)
        {
            _captionBlocks.Clear();
            return;
        }
        ReserveForCaptions(model, viewport);
        DrawCaptionBlocks(viewport, alsoClear);
    }

    /// <summary>The same captions over a screen that has no flight HUD (the hangar);
    /// <paramref name="screen"/> are that screen's buttons and texts.</summary>
    public void DrawCaptionsOverScreen(Viewport viewport, IReadOnlyList<Rectangle> screen)
    {
        if (_captions is not { Visible.Count: > 0 }) { _captionBlocks.Clear(); return; }
        _viewportWidth = viewport.Width;
        _viewportHeight = viewport.Height;
        Layout.Reset(viewport.Width, viewport.Height);
        Layout.BeginCaptionRoom();
        DrawCaptionBlocks(viewport, screen);
    }

    private void DrawCaptionBlocks(Viewport viewport, IReadOnlyList<Rectangle>? alsoClear)
    {
        if (alsoClear is not null) foreach (var rect in alsoClear) Layout.KeepCaptionsOff(rect);
        var (font, scale) = HudFont(NativeFont.MedVerdana, Math.Clamp(viewport.Height / 680f, 1f, 2.1f));
        foreach (var block in _captionBlocks) block.Seen = false;
        foreach (var caption in _captions!.Visible)
        {
            var block = _captionBlocks.Find(b => b.Caption.Id == caption.Id);
            if (block is null || block.Font != font || block.Scale != scale)
            {
                if (block is not null) _captionBlocks.Remove(block);
                _captionBlocks.Add(block = new() { Caption = caption, Font = font, Scale = scale });
            }
            block.Seen = true;
        }
        _captionBlocks.RemoveAll(b => !b.Seen);

        BeginBatch();
        try
        {
            // The one already up keeps its place, the newer one goes beside it.
            foreach (var block in _captionBlocks) DrawCaption(block, viewport);
        }
        finally { _sb.End(); }
    }

    private void DrawCaption(CaptionBlock block, Viewport viewport)
    {
        if (block.Box.IsEmpty || !Layout.CaptionFits(block.Box))
        {
            var wish = new Point(viewport.Width / 2, (int)(viewport.Height * 0.74f));
            block.Box = Rectangle.Empty;
            float bestCost = float.MaxValue;
            for (int i = 0; i < CaptionWidths.Length; i++)
            {
                float room = MathF.Min(CaptionWidths[i] * MathF.Max(1f, block.Scale), viewport.Width * 0.6f);
                if (block.Lines[i] is null) (block.Lines[i], block.Sizes[i]) = WrapCaption(block, room);
                if (i > 0 && block.Sizes[i] == block.Sizes[i - 1]) continue;
                var size = block.Sizes[i];
                if (Layout.FreeCaptionPlace(size.X, size.Y, wish) is not { } box) continue;
                // Long lines read best: a narrower wrap has to be clearly nearer.
                float cost = Math.Abs(box.Center.Y - wish.Y) + Math.Abs(box.Center.X - wish.X) * 0.6f
                    + i * viewport.Height * 0.08f;
                if (cost >= bestCost) continue;
                (bestCost, block.Box, block.Width) = (cost, box, i);
            }
            if (block.Box.IsEmpty) return;
        }
        var bounds = block.Box;
        Layout.KeepCaptionsOff(new(bounds.X - 2, bounds.Y - 2, bounds.Width + 4, bounds.Height + 4));
        _sb.Draw(_white, bounds, Color.Black * 0.68f);
        if (block.Caption.Urgent) _sb.Draw(_white, new Rectangle(bounds.X, bounds.Y, 3, bounds.Height), Warning);
        var lines = block.Lines[block.Width]!;
        float lineHeight = block.Font.LineSpacing * block.Scale;
        int speaker = block.Caption.Speaker is { } name ? HudFormat.Printable(name).Length + 1 : 0;
        for (int i = 0; i < lines.Count; i++)
        {
            var at = new Vector2(bounds.X + CaptionPad, bounds.Y + 3f + i * lineHeight);
            RenderText(block.Font, lines[i], at, TextMain, block.Scale);
            // The speaker is the start of the first line, in the accent colour.
            if (i == 0 && speaker > 0)
                RenderText(block.Font, speaker < lines[0].Length ? block.SpeakerRun(speaker) : lines[0], at, Accent, block.Scale);
        }
    }

    private static (List<string> Lines, Point Size) WrapCaption(CaptionBlock block, float room)
    {
        string text = HudFormat.Printable(block.Caption.Speaker is { } speaker
            ? speaker + ": " + block.Caption.Text : block.Caption.Text);
        float Measure(string s) => block.Font.MeasureString(s).X * block.Scale;
        var lines = new List<string>();
        string line = "";
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Measure(longer) > room - 2 * CaptionPad) { lines.Add(line); line = word; }
            else line = longer;
        }
        if (line.Length > 0) lines.Add(line);
        float width = lines.Max(Measure);
        return (lines, new((int)MathF.Ceiling(width + 2 * CaptionPad),
            (int)MathF.Ceiling(lines.Count * block.Font.LineSpacing * block.Scale + 6f)));
    }

    /// <summary>The shapes that are neither text nor drawn with the shared
    /// rectangle and line helpers.</summary>
    private void ReserveForCaptions(HudModel model, Viewport viewport)
    {
        float w = viewport.Width, h = viewport.Height;
        var context = model.Context;
        void Around(HudPoint p, float half) =>
            Layout.KeepCaptionsOff(new((int)(p.X - half), (int)(p.Y - half), (int)(2 * half), (int)(2 * half)));

        // The aim: nothing goes near the middle of the view.
        Around(new(w / 2f, h / 2f), h * 0.17f);
        if (context.VelocityMarker is { } velocity) Around(velocity, 24f);
        if (context.ChaseAim is { } aim) Around(aim, 40f);
        if (context.Lock is { } locked) Around(locked.Center, 80f);
        if (context.Lead is { } lead) { Around(lead.Center, 40f); Around(lead.TargetCenter, 40f); }
        if (context.Target is { } target) Around(target.Center, 48f);
        foreach (var contact in context.Contacts)
            if (contact.Selected || contact.BuildSpot) Around(contact.Position, (contact.ScreenRadius ?? 12f) + 16f);

        // Chat: the whole pane with its heading row, even while it is empty, and the
        // line being typed.
        int lines = ChatPaneLayout.ConfiguredLines(context.Chat?.PaneLines ?? ChatPaneLayout.DefaultLines, context.Docked);
        int top = ChatPaneLayout.Top(lines);
        Layout.KeepCaptionsOff(new(ChatPaneLayout.Left(viewport.Width), top - 18, ChatPaneLayout.Width,
            ChatPaneLayout.Height(lines) + 20));
        if (context.Chat is { Composing: true } chat)
        {
            var variant = ComposePaneLayout.Variant(chat.ComposeState == NativeComposeState.NotComposing
                ? NativeComposeState.Chat : chat.ComposeState);
            int left = (int)ComposePaneLayout.Left(viewport.Width, 1f);
            int composeTop = (int)ComposePaneLayout.Top(viewport.Height, variant.PanelHeight, 1f);
            Layout.KeepCaptionsOff(new(left - 24, composeTop - 4, Math.Max(variant.PanelWidth, ChatPaneLayout.Width) + 28,
                variant.PanelHeight + 12));
        }
        // Boundary and crowding warnings keep their rows, so one that comes up never
        // finds a caption there.
        Layout.KeepCaptionsOff(new((int)(w * 0.25f), (int)(h * 0.19f) - 4, (int)(w * 0.5f),
            2 * NativeFontAt(NativeFont.MedVerdana).LineSpacing + 8));
        // The console badges (lives, kills) and the port's text rows at the foot.
        if (model.FlightVisible)
        {
            foreach (float anchor in (ReadOnlySpan<float>)[HudConsoleFormat.LivesBadgeAnchor, HudConsoleFormat.KillsBadgeAnchor])
                if (context.Console is { } console && (HudConsoleFormat.LivesVisible(console.Lives)
                    || HudConsoleFormat.KillsVisible(console.Deathmatch, console.MissionKills)))
                    Layout.KeepCaptionsOff(new((int)HudConsoleFormat.BadgeLeft - 4,
                        (int)HudConsoleFormat.BadgeArtTop(anchor, 40f) - 4, (int)(110 * TextScale), 52));
        }
    }
}
