using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>PW1 — drives the streamed HD maps: one upload slot per rendered frame, and a
/// pre-warm of the match's hulls and stations once its civilizations are known.</summary>
public sealed partial class Game1
{
    private uint _hdUploadFrame = uint.MaxValue;
    private long _hdPrewarmNextCheck;
    private (StaticCore Core, long Mission, HdDrawMode Mode, string Civs, ShipLook Look)? _hdPrewarmFor;

    /// <summary>MA-020 — set by tools/ma019-look-proof only: it switches looks inside a recorded battle.</summary>
    private readonly bool _streamInReplay = Environment.GetEnvironmentVariable("ALLEGIANCE_PROOF_STREAM_IN_REPLAY") == "1";

    private void UpdateHdUploads()
    {
        if (_hdMaterials is null) return;
        // Recorded benchmarks and offscreen captures need the same picture on every run.
        _hdMaterials.Streaming = (_benchReplay is null || _streamInReplay) && _captureSpec is null;
        if (_hdUploadFrame == _hudFrame) return;   // several updates may precede one draw
        _hdUploadFrame = _hudFrame;
        SyncRockRemodel();
        UpdateHdPrewarm();
        UpdateLookComparison();            // MA-022
        UpdateLookPacks();   // MA-047
        _nativeShipRenderer.PumpLooks();   // MA-020
        if ((HasShipLooks || SunOn || SkyLightOn) && _hdMaterials.Streaming)
            _hdMaterials.WarmShader(_nativeShipRenderer.HdSourceOf(ShipLook.Remodelled), _visuals.IsOn(VisualFlags.ShipDamageWearKey), SunOn, SkyLightOn);
        bool flying = _state == ClientState.Flying && !_dockedActive;
        double budget = flying ? WarmupFlightFrameMs : WarmupIdleFrameMs;
        double spent = _warmFrame == _hudFrame ? _warmBudget?.SpentMs ?? 0 : 0;
        _hdMaterials.PumpUploads(Math.Max(0, budget - spent), flying);
    }

    private void UpdateHdPrewarm()
    {
        if (_state is not (ClientState.ReadyCheck or ClientState.Flying))
        {
            // Resident maps stay (a rematch reuses them); only pending work stops.
            if (_hdPrewarmFor is not null) { _hdPrewarmFor = null; _hdMaterials.CancelPrewarm(); }
            _lookPreloadFor = null;
            return;
        }
        if (Environment.TickCount64 < _hdPrewarmNextCheck) return;
        _hdPrewarmNextCheck = Environment.TickCount64 + 250;
        EnsureWarmupConfigured();
        if (!_warmEnabled || !_hdMaterials.Streaming) return;
        StaticCore? core;
        long mission;
        short[] civs;
        lock (_session.Gate)
        {
            var world = _session.World;
            core = world.MissionCore;
            mission = world.MissionGeneration;
            civs = world.SideCivilizations.Values.Select(c => c.CivId).Distinct().Order().ToArray();
        }
        if (core is null || civs.Length == 0) return;
        // A team that changes its civilization, or a random one that is drawn, plans again;
        // maps already resident are kept.
        var wanted = (core, mission, _hdMaterials.Mode, string.Join(", ", civs), HasShipLooks ? _nativeShipRenderer.Look : ShipLook.Classic);
        // BR1 — a page draws the classic look from the original's files, and nobody wants to wait for ships that are not shown.
        if (ContentFiles.ComesInPacks && (!HasShipLooks || _nativeShipRenderer.Look == ShipLook.Classic)) return;
        if (HasShipLooks && !PreloadShipLooks(core, mission, wanted.Item4, civs)) return;
        if (_hdPrewarmFor == wanted && !LookPrewarmAgain()) return;
        _hdPrewarmFor = wanted;
        var assets = _assets;
        // MA-020 — only the active look's maps are pre-warmed; a ship without a remodel uses its classic ones.
        var remodelled = RemodelledShips();
        _hdMaterials.BeginPrewarm(() =>
        {
            if (ContentFiles.ComesInPacks) return [];   // there is no second pack
            var models = HdPrewarm.ModelsFor(core, civs);
            var textures = HdPrewarm.TexturesFor(remodelled.Count == 0 ? models : models.Where(m => !m.Ship || !remodelled.Contains(m.Stem)), assets);
            Console.WriteLine($"[hd] prewarm: civilizations {wanted.Item4}: {models.Count} hull and station models, {textures.Count} textures");
            return textures;
        }, remodelled.SelectMany(s => _nativeShipRenderer.TexturesOf(s, ShipLook.Remodelled).Select(t => (s, t))).ToArray(),
            _nativeShipRenderer.HdSourceOf(ShipLook.Remodelled));
    }
}
