using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private Allegiance.Core.Model.StaticCore? _missionCatalogCore;

    private readonly Dictionary<string, Allegiance.Core.Model.StaticCore> _assetMissionCores = new(StringComparer.OrdinalIgnoreCase);

    // Packaged/Android clients use IAssetSource, while bot sessions use the
    // shared on-disk cache. This resolver runs only at mission entry under Gate.
    private Allegiance.Core.Model.StaticCore? ResolveAssetMissionCore(string name)
    {
        if (name.Length == 0 || name != System.IO.Path.GetFileName(name) || name.Contains('\\')) return null;
        string key = name.EndsWith(".igc", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        if (_assetMissionCores.TryGetValue(key, out var cached)) return cached;
        string file = key + ".igc";
        var core = _assets.Exists(file)
            ? Allegiance.Core.Model.StaticCore.Load(IgcReader.Parse(Assets.AssetSources.ReadAllBytes(_assets, file)))
            : Assets.TextCoreAssets.TryLoad(_assets, key);
        if (core is not null) _assetMissionCores[key] = core;
        return core;
    }

    private (long Generation, short? Side) _investmentContext = (-1, null);
    private void UpdateMissionCatalog()
    {
        Allegiance.Core.Model.StaticCore? core;
        lock (_session.Gate)
        {
            core = _session.World.MissionCore;
            var context = (_session.World.MissionGeneration, _session.World.MySideId);
            if (_investmentContext != context)
            {
                _investmentContext = context;
                _investDefs = null;
                _investActive = false;
                _investCursor = 0;
                _dockedActive = false;
                _shopModel = null;
                _dockOfferTechs = null;
                _dockOfferStationType = -1;
            }
        }
        if (core is not null) UseMissionCore(core);
    }

    /// <summary>Draw with the objects of this core. MA-039b: a recording sets it too, before it starts.</summary>
    private void UseMissionCore(Allegiance.Core.Model.StaticCore core)
    {
        if (ReferenceEquals(core, _missionCatalogCore)) return;
        _missionCatalogCore = core;
        _shopCatalog = ShopCatalog.FromCore(core);
        _projectileTypes = core.ProjectileTypes;
        // P1158 — the ships, HUD and radar read the mission's hulls too, so a hull that
        // only the mission's core has is drawn with its own model and icon.
        UseCatalogHulls();
        _shieldEllipseById.Clear();
        if (_radarIconNames is not null) _radarIconNames = new RadarIconNameCache(_shopCatalog, _hullById);
    }

    /// <summary>Hull id → hull row (P566) and real Length (P333) of the current catalogue.</summary>
    private void UseCatalogHulls()
    {
        _hullById = _shopCatalog?.Hulls.ToDictionary(h => h.HullId) ?? [];
        _hullLengthById = _hullById.ToDictionary(h => h.Key, h => h.Value.Length);
    }

}
