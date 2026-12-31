using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-020 — the player's side of the ship look switch: the key, the graphics row, the saved choice, and what
/// a match loads ahead. <see cref="NativeShipRenderer.ShownLook"/> decides when each ship type really changes over.
/// Without a remodel pack nothing here runs.</summary>
public sealed partial class Game1
{
    private bool _shipLookKeyHeld;
    private (StaticCore Core, long Mission, string Civs)? _lookPreloadFor;
    private Task<string[]>? _lookShipsPlan;
    private string[] _lookShips = [];
    private long _lookPrewarmAgainAt;

    /// <summary>A remodel pack is installed. Null-safe for menu tests without a renderer.</summary>
    private bool HasShipLooks => _nativeShipRenderer is { HasRemodel: true };

    /// <summary>The ships are those that came with the game: nothing was downloaded and no folder was named.</summary>
    private static bool UsesBundledRemodel => Assets.AssetSources.BundledRemodel is { } own && Assets.AssetSources.RemodelPackRoot == own;

    internal static string ShipLookName(ShipLook look) => look == ShipLook.Remodelled ? "Remodelled" : "Classic";
    internal static string ShipLookRowLabel(ShipLook look) => "Ship look: " + ShipLookName(look);

    private void LoadShipLook()
    {
        if (!HasShipLooks) return;
        _nativeShipRenderer.HullTextures = stem => _hullById.Values
            .Where(h => string.Equals(h.ModelName?.Trim(), stem, StringComparison.OrdinalIgnoreCase)).Select(h => h.TextureName);
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        if (UsesBundledRemodel && !prefs.BundledShipsShown)
        {
            prefs.Remodelled = prefs.BundledShipsShown = true;
            prefs.Save(_playerPrefsPath);
        }
        _nativeShipRenderer.Look = prefs.Remodelled ? ShipLook.Remodelled : ShipLook.Classic;
        Task.Run(prefs.PrepareSaving);
        Console.WriteLine($"[look] ships: {ShipLookName(_nativeShipRenderer.Look).ToLowerInvariant()} look (saved)");
    }

    /// <summary>One press is one switch. A press that belongs to a menu, a text field or a dialog is used up there.</summary>
    private void UpdateShipLookInput(KeyboardState keys, bool focused)
    {
        var map = KeyBindingStore.Instance.Map;
        bool down = map.IsDown(keys, InputActionCatalog.SwitchShipLook);
        if (down && !_shipLookKeyHeld && !AppearanceKeyBlocked(map, keys, InputActionCatalog.SwitchShipLook, focused)) SwitchWholeLook();
        _shipLookKeyHeld = down;
    }

    /// <summary>The graphics row: only the ships and stations. The key changes everything (WL1). Applies at once and saves for this player.</summary>
    private void SwitchShipLook()
    {
        if (!HasShipLooks) return;
        var look = _nativeShipRenderer.Look == ShipLook.Classic ? ShipLook.Remodelled : ShipLook.Classic;
        ShowShipLook(look);
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        prefs.Remodelled = look == ShipLook.Remodelled;
        prefs.Save(_playerPrefsPath);
        if (_optionsPrefsLoaded) _optionsPrefs.Remodelled = prefs.Remodelled;   // its next save must not undo this one
        _hudSkinNotice = "SHIPS: " + ShipLookName(look);
        _hudSkinNoticeUntil = _nowSeconds + 2;
        Console.WriteLine($"[look] ships -> {ShipLookName(look).ToLowerInvariant()} (saved)");
    }

    private void ShowShipLook(ShipLook look)
    {
        if (_nativeShipRenderer.Look == look) return;
        _nativeShipRenderer.Look = look;
        _lookPrewarmAgainAt = Environment.TickCount64 + 3000;
    }

    /// <summary>Load the remodels of every ship the match can contain, whichever look is active: that is what makes a
    /// switch immediate, and it is small without the HD maps. False while the HD pre-warm has to wait to learn which
    /// ships have a remodel.</summary>
    private bool PreloadShipLooks(StaticCore core, long mission, string key, short[] civs)
    {
        if (_lookPreloadFor != (core, mission, key))
        {
            _lookPreloadFor = (core, mission, key);
            _lookShips = [];
            static string[] Ships(IEnumerable<HdPrewarm.Model> models) => models.Where(m => m.Ship).Select(m => m.Stem).Distinct().ToArray();
            _lookShipsPlan = HostPlatform.HasThreads ? Task.Run(() => Ships(HdPrewarm.ModelsFor(core, civs))) : OneByOne();

            // BR1 — a page draws pictures between the sides.
            async Task<string[]> OneByOne()
            {
                var models = new List<HdPrewarm.Model>();
                foreach (short civ in civs) { await Task.Delay(30); models.AddRange(HdPrewarm.ModelsFor(core, [civ])); }
                return Ships(models);
            }
        }
        if (_lookShipsPlan is { IsCompleted: true } plan)
        {
            _lookShipsPlan = null;
            // A failed plan only means that ships load when they are first seen.
            if (plan.IsCompletedSuccessfully) _nativeShipRenderer.PreloadLooks(_lookShips = plan.Result);
            else Console.WriteLine($"[look] preload skipped ({plan.Exception?.InnerException?.Message}); remodels load on sight");
        }
        return _nativeShipRenderer.Look == ShipLook.Classic || _lookShipsPlan is null && _lookShips.All(_nativeShipRenderer.LookDecided);
    }

    /// <summary>Straight after a switch the old look's maps were just drawn and cannot be evicted, so a full budget
    /// refuses some of the new ones. Plan once more when they are idle.</summary>
    private bool LookPrewarmAgain()
    {
        if (_lookPrewarmAgainAt == 0 || Environment.TickCount64 < _lookPrewarmAgainAt) return false;
        _lookPrewarmAgainAt = 0;
        return true;
    }

    private HashSet<string> RemodelledShips()
        => HasShipLooks && _nativeShipRenderer.Look == ShipLook.Remodelled
            ? _lookShips.Where(_nativeShipRenderer.HasUsableRemodel).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
}
