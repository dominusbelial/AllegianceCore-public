using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>PW1 — which HD materials a match needs, and at what detail they fit.</summary>
public static class HdPrewarm
{
    /// <param name="Ship">MA-020 — a hull. Its remodel is loaded ahead for the whole match; a station's (RM1) when its sector is.</param>
    public readonly record struct Model(string Stem, string? Texture, bool Ship = false);
    /// <param name="BytesByQuality">Resident size per detail step, coarsest first.</param>
    public sealed record Candidate(HdPack.Material Material, IReadOnlyList<long> BytesByQuality);
    public readonly record struct Choice(HdPack.Material Material, int Step, long Bytes);

    /// <summary>Every hull and station type these civilizations can own: the own-economy
    /// closure of the tech tree (hull records carry no civilization), the hulls of the
    /// drones it can buy, and the escape pod.</summary>
    public static IReadOnlyList<Model> ModelsFor(StaticCore core, IEnumerable<short> civs)
    {
        var models = new HashSet<Model>();
        foreach (short civ in civs.Distinct())
        {
            if (!core.Civilizations.ContainsKey(civ)) continue;
            var tree = new ResearchTree(core, civ);
            var nodes = tree.ReachableNodes();
            var stations = nodes.Where(n => n.Kind == "station").Select(n => n.Id)
                .Append(tree.Civ.InitialStationTypeId).Where(core.StationTypes.ContainsKey).ToHashSet();
            var techs = nodes.Where(n => n.Kind == "develop").Select(n => n.Effects)
                .Concat(stations.Select(id => core.StationTypes[id].TtbmEffects))
                .Aggregate(tree.Settings.StartingTechs(tree.Civ), (all, effects) => all.Or(TechTreeBitMask.FromBytes(effects)));
            var hulls = tree.Unlocks(techs, stations).Where(u => u.Kind == "hull").Select(u => u.Id)
                .Concat(nodes.Where(n => n.Kind == "drone").Select(n => core.DroneTypes[n.Id].HullTypeId))
                .Append(tree.Civ.Lifepod);
            foreach (short id in stations)
                Add(core.StationTypes[id].ModelName, core.StationTypes[id].TextureName);
            foreach (short id in hulls)
                if (core.HullTypes.TryGetValue(id, out var hull)) Add(hull.ModelName, hull.TextureName, ship: true);
        }
        return models.ToArray();

        void Add(string? model, string? texture, bool ship = false)
        {
            if (!string.IsNullOrWhiteSpace(model)) models.Add(new(model.Trim().ToLowerInvariant(), texture?.Trim(), ship));
        }
    }

    /// <summary>The texture stems the renderers ask the pack for when they draw a model:
    /// each part's own, or the one the model inherits.</summary>
    public static IEnumerable<string> TextureStems(MdlFile mdl, Model model, Func<string, bool> textureExists)
    {
        var stems = mdl.Meshes.Concat(mdl.LodLevels.SelectMany(l => l.Meshes)).Select(m => m.TextureStem)
            .Append(NativeShipResolver.ResolveTextureStem(mdl, model.Texture, model.Stem, textureExists));
        return stems.OfType<string>().Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The distinct (model, texture) pairs to look up. Reads and parses every
    /// model, so it belongs on the thread pool. A missing or damaged model is skipped; the
    /// renderer reports it when it is drawn.</summary>
    public static IReadOnlyList<(string Model, string Texture)> TexturesFor(IEnumerable<Model> models, IAssetSource assets)
    {
        var result = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in models)
        {
            MdlFile mdl;
            try
            {
                if (!assets.Exists(model.Stem + ".mdl")) continue;
                mdl = NativeStationRenderer.DecodeModel(assets, model.Stem);
            }
            catch (Exception) { continue; }   // as the renderers do: any undecodable model
            foreach (string texture in TextureStems(mdl, model, stem => assets.Exists(stem + ".mdl")))
                if (seen.Add(model.Stem + "/" + texture)) result.Add((model.Stem, texture));
        }
        return result;
    }

    /// <summary>Fit the materials into <paramref name="capBytes"/>, largest first. Every
    /// material gets <paramref name="baseStep"/> before any gets more, so a few 4096-texel
    /// stations cannot push the fighters out; then each in turn takes the finest detail
    /// that still fits.</summary>
    public static IReadOnlyList<Choice> Fit(IEnumerable<Candidate> candidates, long capBytes, int baseStep)
    {
        var ordered = candidates.OrderByDescending(c => c.BytesByQuality[^1])
            .ThenBy(c => c.Material.Key, StringComparer.Ordinal).ToArray();
        var steps = new int[ordered.Length];
        long total = 0;
        for (int i = 0; i < ordered.Length; i++)
        {
            long bytes = ordered[i].BytesByQuality[baseStep];
            steps[i] = total + bytes <= capBytes ? baseStep : -1;
            if (steps[i] >= 0) total += bytes;
        }
        for (int i = 0; i < ordered.Length; i++)
        {
            if (steps[i] < 0) continue;
            var sizes = ordered[i].BytesByQuality;
            long rest = total - sizes[baseStep];
            for (int step = sizes.Count - 1; step > baseStep; step--)
                if (rest + sizes[step] <= capBytes) { steps[i] = step; total = rest + sizes[step]; break; }
            // Name the coarsest step of equal size: a smaller map has no finer level.
            while (steps[i] > 0 && sizes[steps[i] - 1] == sizes[steps[i]]) steps[i]--;
        }
        return ordered.Select((c, i) => (c, step: steps[i])).Where(x => x.step >= 0)
            .Select(x => new Choice(x.c.Material, x.step, x.c.BytesByQuality[x.step]))
            .OrderByDescending(c => c.Bytes).ToArray();
    }
}
