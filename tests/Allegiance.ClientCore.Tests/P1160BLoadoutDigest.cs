using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Model;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1160b — one hash over what the bot loadout chooser buys for a race: every role, at the start,
/// halfway and at the end of its research, at every dock, with the best chooser, the varied one
/// (with its usage counts), the support one and the missing-role fallback.
/// The expected values in <see cref="P1160BLoadoutChoiceTests"/> were made with the code before P1160b.
/// </summary>
internal static class P1160BLoadoutDigest
{
    internal static string Of(StaticCore core, short civ)
    {
        var text = new StringBuilder();
        void Add(string label, TechLoadoutSelector.Selection? s) => text.Append(label).Append('=')
            .Append(s is null ? "none" : s.HullId + ":" + s.Price + ":" + string.Join(',', s.Parts.Select(p => $"{p.PartId}@{p.MountId}x{p.Amount}")))
            .Append('\n');
        var state = new ResearchState(new ResearchTree(core, civ));
        var steps = state.Tree.Generate("PCore001").Steps;
        for (int step = 0; step <= steps.Count; step++)
        {
            if (step > 0) state.Apply(steps[step - 1]);
            if (step != 0 && step != steps.Count / 2 && step != steps.Count) continue;
            foreach (short dock in state.Stations.Order())
            {
                foreach (var role in Enum.GetValues<Showcase.HullRole>())
                {
                    Add($"{step}/{dock}/{role}/best", TechLoadoutSelector.Select(core, civ, role, state.Techs, dock));
                    Add($"{step}/{dock}/{role}/cheap", TechLoadoutSelector.Select(core, civ, role, state.Techs, dock, budget: 500));
                    Add($"{step}/{dock}/{role}/fallback", TechLoadoutSelector.SelectRoleFallback(core, civ, role, state.Techs, dock, long.MaxValue));
                    if (role == Showcase.HullRole.Bomber) continue;   // the varied chooser hands bombers to the best one
                    var hulls = new Dictionary<short, int>();
                    var parts = new Dictionary<short, int>();
                    for (int i = 0; i < 6; i++)
                    {
                        var s = TechLoadoutSelector.SelectVaried(core, civ, role, state.Techs, dock, new(0, 796, i, hulls, parts));
                        Add($"{step}/{dock}/{role}/varied{i}", s);
                        if (s is null) break;
                        hulls[s.HullId] = hulls.GetValueOrDefault(s.HullId) + 1;
                        foreach (var p in s.Parts) parts[p.PartId] = parts.GetValueOrDefault(p.PartId) + 1;
                    }
                }
                Add($"{step}/{dock}/support", TechLoadoutSelector.SelectSupport(core, civ, state.Techs, dock, long.MaxValue));
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }
}
