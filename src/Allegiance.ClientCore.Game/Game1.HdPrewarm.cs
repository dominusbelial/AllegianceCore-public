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
    private (StaticCore Core, long Mission, HdDrawMode Mode, string Civs)? _hdPrewarmFor;

    private void UpdateHdUploads()
    {
        if (_hdMaterials is null) return;
        // Recorded benchmarks and offscreen captures need the same picture on every run.
        _hdMaterials.Streaming = _benchReplay is null && _captureSpec is null;
        if (_hdUploadFrame == _hudFrame) return;   // several updates may precede one draw
        _hdUploadFrame = _hudFrame;
        SyncRockRemodel();
        UpdateHdPrewarm();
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
        var wanted = (core, mission, _hdMaterials.Mode, string.Join(", ", civs));
        if (_hdPrewarmFor == wanted) return;
        _hdPrewarmFor = wanted;
        var assets = _assets;
        _hdMaterials.BeginPrewarm(() =>
        {
            var models = HdPrewarm.ModelsFor(core, civs);
            var textures = HdPrewarm.TexturesFor(models, assets);
            Console.WriteLine($"[hd] prewarm: civilizations {wanted.Item4}: {models.Count} hull and station models, {textures.Count} textures");
            return textures;
        });
    }
}
