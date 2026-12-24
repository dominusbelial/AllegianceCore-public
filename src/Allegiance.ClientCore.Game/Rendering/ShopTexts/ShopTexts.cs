using System.Runtime.CompilerServices;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.ClientCore.MonoGame.Rendering;

public enum ShopTextKind { Ship, Part, Tech, Station, Drone }

/// <summary>One thing a faction can own. Two owned things with the same name are "Name" and "Name #2", in upgrade order.</summary>
public readonly record struct ShopTextItem(ShopTextKind Kind, short Id, string Name);

/// <summary>One line of a sentence file. An empty <see cref="Sentence"/> means that it is known to be missing;
/// <see cref="Doubt"/> then says why. <see cref="Basis"/> is checked against the loaded core (<see cref="ShopFacts"/>).</summary>
public sealed record ShopTextLine(ShopTextKind Kind, string Name, string Sentence, string Basis, string Rule, string Doubt);

/// <summary>
/// MA-010, MA-011: "what is this for?", one plain sentence per item of one faction (<c>visuals.hangar.itemPurpose</c>).
/// Native shows only its own item description, so this is a port addition.
/// <para>The file names items, not numbers. A name alone is not enough: eleven factions have a "Scout". So a name is looked up
/// among the things the faction can own in the loaded core (<see cref="ResearchTree"/>), and only those numbers get a
/// sentence. A core without the faction, a renamed item and another faction's ship therefore show nothing.</para>
/// <para>Cores differ in their numbers too (the training core has a Troop Transport with guns), so a sentence is only shown
/// when the loaded core supports every claim it makes (<see cref="ShopFacts"/>).</para>
/// </summary>
public sealed class ShopTexts
{
    public const int MaxLength = 90;
    public const string Faction = "Iron Coalition";
    private const string Resource = "ShopTexts.iron-coalition.tsv";

    private static readonly Lazy<IReadOnlyList<ShopTextLine>> File = new(() =>
    {
        using var stream = typeof(ShopTexts).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"{Resource} is not in the build");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    });
    private static readonly ConditionalWeakTable<StaticCore, ShopTexts> PerCore = new();

    private readonly Dictionary<short, string> _ships = [], _parts = [];

    private ShopTexts(StaticCore core)
    {
        var facts = new ShopFacts(core);
        foreach (var line in Lines)
            if (line.Kind is ShopTextKind.Ship or ShopTextKind.Part && line.Sentence.Length > 0
                && facts.Find(line.Kind, line.Name) is { } item && facts.Supports(item, line.Basis))
                (item.Kind == ShopTextKind.Ship ? _ships : _parts)[item.Id] = line.Sentence;
    }

    public static IReadOnlyList<ShopTextLine> Lines => File.Value;

    /// <summary>The sentences for a core, worked out once per core; null without one.</summary>
    public static ShopTexts? For(StaticCore? core) => core is null ? null : PerCore.GetValue(core, static c => new ShopTexts(c));

    public string? Ship(short hullId) => _ships.GetValueOrDefault(hullId);
    public string? Part(short? partId) => partId is { } id ? _parts.GetValueOrDefault(id) : null;

    public static IReadOnlyList<ShopTextLine> Parse(string text)
    {
        var lines = new List<ShopTextLine>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            var cells = line.Split('\t');
            if (cells.Length != 6 || !Enum.TryParse<ShopTextKind>(cells[0], out var kind))
                throw new InvalidDataException($"not a sentence line: {line}");
            lines.Add(new(kind, cells[1], cells[2], cells[3], cells[4], cells[5]));
        }
        return lines;
    }

    /// <summary>Everything the faction can buy, build or research with its own technology; empty when the core does not have it.</summary>
    public static IReadOnlyList<ShopTextItem> OwnedItems(StaticCore core, string faction)
    {
        var civ = core.Civilizations.Values.Where(c => c.Name == faction).Select(c => (short?)c.CivilizationId).FirstOrDefault();
        if (civ is null) return [];
        var tree = new ResearchTree(core, civ.Value);
        var nodes = tree.ReachableNodes();
        var techs = tree.Settings.StartingTechs(tree.Civ);
        var stations = nodes.Where(n => n.Kind == "station").Select(n => n.Id).Append(tree.Civ.InitialStationTypeId).Distinct().ToArray();
        foreach (var node in nodes) techs = techs.Or(TechTreeBitMask.FromBytes(node.Effects));
        foreach (short id in stations) techs = techs.Or(TechTreeBitMask.FromBytes(core.StationTypes[id].TtbmEffects));

        var next = tree.Parts.ToDictionary(p => p.PartId, p => p.SuccessorPartId);
        int UpgradesLeft(ShopTextItem item)
        {
            int left = 0;
            for (short id = item.Id; item.Kind == ShopTextKind.Part && left < next.Count && next.TryGetValue(id, out id) && id >= 0;) left++;
            return left;
        }
        return [.. tree.Unlocks(techs, stations)
            .Select(u => new ShopTextItem(u.Kind == "hull" ? ShopTextKind.Ship : ShopTextKind.Part, u.Id, u.Name))
            .Concat(nodes.Select(n => new ShopTextItem(n.Kind switch
            {
                "develop" => ShopTextKind.Tech, "station" => ShopTextKind.Station, _ => ShopTextKind.Drone,
            }, n.Id, n.Name)))
            .Append(new(ShopTextKind.Station, tree.Civ.InitialStationTypeId, core.StationTypes[tree.Civ.InitialStationTypeId].Name))
            .Distinct()
            .GroupBy(i => (i.Kind, i.Name))
            .SelectMany(g => g.OrderByDescending(UpgradesLeft).ThenBy(i => i.Id)
                .Select((i, n) => n == 0 ? i : i with { Name = $"{i.Name} #{n + 1}" }))
            .OrderBy(i => i.Kind).ThenBy(i => i.Id)];
    }
}
