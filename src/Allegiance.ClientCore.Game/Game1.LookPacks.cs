using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.LookPacks;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-047 — the player's side of the look packs: finding them at start, their rows in the Ctrl+F6 panel, and the saved
/// choice. The panel is the same in the Classic and the Modern HUD. Without packs nothing here runs and the panel is as before.</summary>
public sealed partial class Game1
{
    private LookPackList? _lookPacks;
    private LookPackArt? _lookPackArt;

    private int LookPackRowCount => _lookPacks?.Count ?? 0;
    private int LookPackFirstRow => VrSettingsFirstRow + VrSettingsRowCount;

    private void LoadLookPacks()
    {
        string sounds = Path.Combine(AppContext.BaseDirectory, Content.RootDirectory, "Sounds");
        var packs = new LookPackList(LookPackList.DefaultFolder, IntroPreferences.Load(_playerPrefsPath).LookPacks,
            () => new LookArtIndex(_assets, stem => File.Exists(Path.Combine(sounds, stem + ".xnb"))));
        if (packs.Count == 0) return;
        _lookPacks = packs;
        _lookPackArt = new LookPackArt(GraphicsDevice, _hdMaterials);
    }

    /// <summary>Once per frame, before the uploads.</summary>
    private void UpdateLookPacks()
    {
        if (_lookPacks is not { } packs) return;
        if (_graphicsSettingsVisible) packs.CheckAll();
        _lookPackArt!.FullDetail = _visuals.ShipFullDetail;
        // Recorded runs and captures need the same picture on every run, so they wait for the checks.
        if (!(_hdMaterials.Streaming ? packs.Update() : packs.Finish())) return;
        _hdMaterials.LookPacks = packs.Active is null ? null : _lookPackArt;
        _lookPackArt.Use(packs.Active);
        _sound?.UsePackSounds(packs.Active?.Sounds);
    }

    private void ToggleLookPack(int index)
    {
        _lookPacks!.Toggle(index);
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        prefs.LookPacks = _lookPacks.On.Count == 0 ? null : [.. _lookPacks.On];
        prefs.Save(_playerPrefsPath);
        if (_optionsPrefsLoaded) _optionsPrefs.LookPacks = prefs.LookPacks;   // its next save must not undo this one
    }

    /// <summary>What there is to say about each pack, on the second line of its row: as much as fits, or everything for the
    /// selected one.</summary>
    private void DrawLookPackNotes(int firstRow, int visibleRows, int width, int bottom)
    {
        int line = _hudSmall.LineSpacing;
        bool Fits(string text) => _hudSmall.MeasureString(text).X <= width - 58;
        (List<string> Lines, int Row, Color Color)? selected = null;
        for (int i = 0; i < LookPackRowCount; i++)
        {
            int panelRow = i + LookPackFirstRow + (JetPaletteRowVisible() ? 1 : 0), row = panelRow - firstRow;
            if (row < 0 || row >= visibleRows) continue;
            var (_, note, bad) = _lookPacks!.Row(i);
            var color = bad ? Color.Orange : Color.LightGray;
            var lines = WrapToFit(note, Fits);
            if (panelRow == _graphicsRow && lines.Count > 1) { selected = (lines, row, color); continue; }
            string shown = lines[0];
            if (lines.Count > 1)
            {
                while (shown.Length > 1 && !Fits(shown + " ...")) shown = shown[..^1];
                shown += " ...";
            }
            _spriteBatch.DrawString(_hudSmall, shown, new Vector2(70, 78 + row * 46 + line), color);
        }
        if (selected is not { } full) return;
        // Over the rows below, or above when the panel ends there.
        int height = full.Lines.Count * line + 8, top = 78 + full.Row * 46 + line;
        if (top + height > bottom) top = Math.Max(40, 78 + full.Row * 46 - height);
        _spriteBatch.Draw(_whitePixel, new Rectangle(44, top, width - 24, height), new Color(38, 24, 10));
        for (int i = 0; i < full.Lines.Count; i++)
            _spriteBatch.DrawString(_hudSmall, full.Lines[i], new Vector2(70, top + 4 + i * line), full.Color);
    }
}
