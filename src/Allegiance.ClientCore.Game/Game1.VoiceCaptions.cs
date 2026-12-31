using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

public partial class Game1
{
    // MA-016 — captions for voice lines. The sound manager reports each listed line
    // it really plays; the shared model decides what shows; the active Classic or
    // Modern HUD draws it. Off (the default) nothing listens and nothing is drawn.
    private readonly VoiceCaptions _voiceCaptions = new();
    private readonly List<string> _captionReadable = new();
    private readonly List<Rectangle> _captionClear = new();
    // Boxes drawn after the captions, as they were last frame; empty when not shown.
    private Rectangle _firstFlightPromptBox, _quickPlayNoticeBox;
    private Func<string, bool>? _classicChatFits, _modernChatFits;

    private void ApplyVoiceCaptions(bool on)
    {
        if (on && !_voiceCaptions.Enabled) _voiceCaptions.UseCatalog(VoiceCaptionCatalog.Load(VoiceCaptionCatalog.ShippedPath));
        _voiceCaptions.Enabled = on;
        if (_sound is not null) _sound.LineListener = on ? _voiceCaptions : null;
        if (_hudRenderer is not null) _hudRenderer.Captions = on ? _voiceCaptions : null;
        if (_modernHudRenderer is not null) _modernHudRenderer.Captions = on ? _voiceCaptions : null;
    }

    /// <summary>The Classic or Modern renderer in use; the experimental Jet skin
    /// (<c>hud.jetSkin</c>, off) has a layout of its own and no captions.</summary>
    private HudRenderer? CaptionHud => ActiveHud.Id switch
    {
        HudSkinIds.Classic => _hudRenderer,
        HudSkinIds.Modern => _modernHudRenderer,
        _ => null,
    };

    // Lobby and slideshow screens show their own text (chat, slides).
    private void DropCaptionsOutsideFlight()
    {
        if (_voiceCaptions.Busy && (_state != ClientState.Flying || LocalSpectating || _directorActive)) _voiceCaptions.Clear();
    }

    /// <summary>Captions over the flight HUD, before the panels a player opens.</summary>
    private void DrawFlightCaptions(HudModel model)
    {
        if (!_voiceCaptions.Enabled || _state != ClientState.Flying || _directorActive || _nativeHangarScreen) return;
        if (CaptionHud is not { } hud) return;
        UpdateCaptions(model, hud);
        if (_vrEyesDrawn) return;   // the VR zones are cut from the HUD image; none is for captions
        var vp = GraphicsDevice.Viewport;
        _captionClear.Clear();
        if (_voiceCaptions.Visible.Count > 0) CollectFlightShapes(model, hud, vp.Width, vp.Height);
        KeepOffLateBoxes();
        hud.DrawCaptions(model, vp, _captionClear);
    }

    // What this frame draws outside the HUD renderer: the map, the command bar, and
    // Classic's own text rows, pod and death art.
    private void CollectFlightShapes(HudModel model, HudRenderer hud, int width, int height)
    {
        if (_minimapExpanded)
        {
            int w = (int)MathF.Min(width * 0.80f, 1040f), h = (int)MathF.Min(height * 0.66f, 640f);
            _captionClear.Add(new((width - w) / 2, (height - h) / 2, w, h));
        }
        if (_dockedActive || _investActive) KeepOffDockedObjectives(width, height);
        if (CommandCameraActive)
            _captionClear.Add(new((int)CommandBarLayout.Left(width, 1f) - 4, (int)CommandBarLayout.Top(height, 1f) - 4,
                CommandBarLayout.PanelWidth + 8, CommandBarLayout.PanelHeight + 28));
        if (hud == _modernHudRenderer) return;
        void Row(string text, float y)
        {
            var size = _hudSmall.MeasureString(text);
            _captionClear.Add(new(12, (int)y - 6, (int)size.X + 24, (int)size.Y + 12));
        }
        if (!_classicFootBox.IsEmpty) _captionClear.Add(_classicFootBox);   // CH1
        bool foot = model.Context.FootLinesVisible && !HudInk.NativePlaces;
        if (foot && model.Context.FlightPartsLine is { } parts) Row(parts, height - FlightPartsLineFromFoot);
        if (foot && model.Context.CargoLine is { } cargo) Row(cargo, height - CargoLineFromFoot);
        float top = ChatPaneLayout.BottomFromTop + 6;
        foreach (string line in model.Context.CommandLines)
        {
            var size = _hudSmall.MeasureString(line);
            _captionClear.Add(new((int)((width - size.X) / 2) - 4, (int)top - 2, (int)size.X + 8, (int)size.Y + 4));
            top += size.Y + 4;
        }
        if (model.PodVisible)
        {
            var (x, y) = LifepodPanelLayout.PanelTopLeft(width, height);
            _captionClear.Add(new(x - 4, y - 4, LifepodPanelLayout.PanelWidth + 8, LifepodPanelLayout.PanelHeight + 8));
        }
    }

    // HudRenderer.DrawDockedObjectives draws these rows afterwards.
    private void KeepOffDockedObjectives(int width, int height)
    {
        if (_frameObjectives.Length > 0)
            _captionClear.Add(new(width / 4, height - 156 - (_frameObjectives.Length - 1) * 26, width / 2,
                _frameObjectives.Length * 26 + 12));
    }

    /// <summary>Captions over the hangar, which has no flight HUD and no chat list.</summary>
    private void DrawHangarCaptions()
    {
        if (!_voiceCaptions.Enabled || !_nativeHangarScreen || CaptionHud is not { } hud) return;
        UpdateCaptions(null, hud);
        var vp = GraphicsDevice.Viewport;
        _captionClear.Clear();
        if (_voiceCaptions.Visible.Count > 0)
        {
            foreach (var action in HangarControls.Actions(_frameDevelopments))
                _captionClear.Add(HangarScreen.Rect(vp.Width, vp.Height, action));
            _captionClear.Add(HangarScreen.HoverTextRect(vp.Width, vp.Height));
            _captionClear.Add(HangarScreen.InTurretRect(vp.Width, vp.Height));
            KeepOffDockedObjectives(vp.Width, vp.Height);
        }
        KeepOffLateBoxes();
        hud.DrawCaptionsOverScreen(vp, _captionClear);
    }

    private void KeepOffLateBoxes()
    {
        if (!_firstFlightPromptBox.IsEmpty) _captionClear.Add(_firstFlightPromptBox);
        if (!_quickPlayNoticeBox.IsEmpty) _captionClear.Add(_quickPlayNoticeBox);
        if (!_infectionNoticeBox.IsEmpty) _captionClear.Add(_infectionNoticeBox);
        if (!OwnLines.IsEmpty) _captionClear.Add(OwnLines);
    }

    // A line the player can already read in the chat list or as a tip gets no caption.
    private void UpdateCaptions(HudModel? model, HudRenderer hud)
    {
        if (!_voiceCaptions.Busy) { _voiceCaptions.Update(_nowSeconds); return; }
        _captionReadable.Clear();
        if (model is { Visible: true })
        {
            if (model.ChatHistoryVisible && model.Context.Chat is { } chat)
                for (int i = 0; i < Math.Min(ChatRenderer.MaxVisible, chat.Lines.Count); i++) _captionReadable.Add(chat.Lines[i]);
            if (model.Context.Console is { } console)
            {
                _captionReadable.AddRange(console.OrdinaryTips);
                foreach (var tip in console.CriticalTips) _captionReadable.Add(tip.Text);
            }
        }
        var fits = hud == _modernHudRenderer
            ? _modernChatFits ??= line => _modernHudRenderer.ChatLineFits(line)
            : _classicChatFits ??= line => _chatRenderer.ChatLineFits(line);
        _voiceCaptions.Update(_nowSeconds, _captionReadable, fits);
    }
}
