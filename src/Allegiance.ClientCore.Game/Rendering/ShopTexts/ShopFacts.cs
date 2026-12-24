using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One claim of a sentence with the core's numbers in it, and whether they support it.</summary>
public sealed record ShopFact(string Text, bool Holds);

/// <summary>
/// The numbers behind the sentences (MA-010, MA-011). The basis column of a sentence file is a list of claims, separated by "; ":
/// <c>dmg.heavy > dmg.light</c>, <c>range > range@PW Gat Gun 1</c>, <c>hull = max(hull)</c>, <c>fits:ER Nanite 1 = 1</c>, or a number alone
/// (<c>lock</c>). <c>@Name</c> reads another owned item of the same kind; <c>max()</c> and <c>min()</c> run over the same group
/// (ships a player can buy, guns, homing and other missiles, ...).
/// </summary>
public sealed class ShopFacts
{
    /// <summary>Armour classes of the damage table: native <c>ConstantsDamageComment</c>, Igc/missionigc.cpp:4246-4299.</summary>
    private static readonly string[] Armour = ["rock", "light", "medium", "heavy", "superheavy", "utility", "smallbase", "bigbase",
        "shield", "smallbaseshield", "bigbaseshield", "probe", "tinybase", "tinybaseshield", "bigshipshield"];

    private static readonly string[] Bonus = ["speed", "thrust", "turn", "torque", "stationhull", "stationrepair", "stationshield",
        "stationshieldrefill", "shiphull", "shipshield", "shieldrefill", "scan", "signature", "energy", "gunrange", "energygunrange",
        "missileturn", "miningspeed", "miningyield", "minercapacity", "teleport", "gundamage", "missiledamage", "researchcost", "researchtime"];

    private readonly StaticCore _core;
    private readonly Dictionary<short, DataPartTypeIGC> _parts;
    private readonly Dictionary<(ShopTextKind, string), ShopTextItem> _byName;
    private readonly Dictionary<ShopTextItem, (string Group, Dictionary<string, double> Values)> _facts = [];
    private readonly Dictionary<(string Kind, short Id), ResearchNode> _nodes;

    public IReadOnlyList<ShopTextItem> Items { get; }

    public ShopFacts(StaticCore core)
    {
        _core = core;
        Items = ShopTexts.OwnedItems(core, ShopTexts.Faction);
        _byName = Items.ToDictionary(i => (i.Kind, i.Name));
        _parts = [];
        _nodes = [];
        if (Items.Count == 0) return;   // the core does not have the faction
        short civ = core.Civilizations.Values.First(c => c.Name == ShopTexts.Faction).CivilizationId;
        var tree = new ResearchTree(core, civ);
        _parts = tree.Parts.ToDictionary(p => p.PartId);
        _nodes = tree.Nodes.ToDictionary(n => (n.Kind, n.Id));
        foreach (var item in Items) _facts[item] = Read(item);
    }

    public ShopTextItem? Find(ShopTextKind kind, string name) => _byName.TryGetValue((kind, name), out var item) ? item : null;

    public IReadOnlyList<ShopFact> Check(ShopTextItem item, string basis) =>
        [.. basis.Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(claim => Claim(item, claim.Trim()))];

    /// <summary>Whether the core supports every claim; false too when a claim names something this core does not have.</summary>
    public bool Supports(ShopTextItem item, string basis)
    {
        try { return Check(item, basis).All(f => f.Holds); }
        catch (InvalidDataException) { return false; }
    }

    private ShopFact Claim(ShopTextItem item, string claim)
    {
        foreach (string op in new[] { ">=", "<=", ">", "<", "=" })
        {
            int at = claim.IndexOf($" {op} ", StringComparison.Ordinal);
            if (at < 0) continue;
            string left = claim[..at], right = claim[(at + op.Length + 2)..];
            double a = Value(item, left), b = Value(item, right);
            bool holds = op switch { ">" => a > b, "<" => a < b, ">=" => a >= b, "<=" => a <= b, _ => a == b };
            bool number = double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            return new(number && op == "=" ? $"{left} = {Show(a)}" : $"{left} {Show(a)} {op} {(number ? "" : right + " ")}{(right.Contains(" * ") ? $"({Show(b)})" : Show(b))}", holds);
        }
        return new($"{claim} {Show(Value(item, claim))}", true);
    }

    private static string Show(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private double Value(ShopTextItem item, string term)
    {
        // "3 * dmg.light"
        int times = term.IndexOf(" * ", StringComparison.Ordinal);
        if (times > 0) return Value(item, term[..times]) * Value(item, term[(times + 3)..]);
        if (double.TryParse(term, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return number;
        if (term.StartsWith("fits:", StringComparison.Ordinal))
        {
            var (part, ship) = At(term[5..], ShopTextKind.Part, item);
            return Fits(ship, part) ? 1 : 0;
        }
        if (term.StartsWith("on:", StringComparison.Ordinal))
            return Fits(Named(ShopTextKind.Ship, term[3..]), item) ? 1 : 0;
        if (term.StartsWith("opens:", StringComparison.Ordinal)) return Opens(item, term[6..]) ? 1 : 0;
        if (term.StartsWith("max(", StringComparison.Ordinal) || term.StartsWith("min(", StringComparison.Ordinal))
        {
            string key = term[4..^1], group = _facts[item].Group;
            var all = _facts.Values.Where(f => f.Group == group).Select(f => f.Values[key]);
            return term[1] == 'a' ? all.Max() : all.Min();
        }
        int other = term.IndexOf('@');
        var from = other < 0 ? item : Named(item.Kind, term[(other + 1)..]);
        string name = other < 0 ? term : term[..other];
        return _facts[from].Values.TryGetValue(name, out double value) ? value
            : throw new InvalidDataException($"{item.Name}: there is no number '{name}' for {from.Name}");
    }

    private (ShopTextItem Part, ShopTextItem Ship) At(string term, ShopTextKind kind, ShopTextItem item)
    {
        int other = term.IndexOf('@');
        return other < 0 ? (Named(kind, term), item) : (Named(kind, term[..other]), Named(ShopTextKind.Ship, term[(other + 1)..]));
    }

    private ShopTextItem Named(ShopTextKind kind, string name) => Find(kind, name)
        ?? throw new InvalidDataException($"the faction owns no {kind} called '{name}'");

    /// <summary>Hull masks: <c>IhullTypeIGC::CanMount</c>, Igc/hullTypeIGC.h:163-176, as <c>ShopModel.SlotOffers</c>; a gun needs one mount that takes it.</summary>
    private bool Fits(ShopTextItem ship, ShopTextItem part)
    {
        var hull = _core.HullTypes[ship.Id];
        var p = _parts[part.Id];
        return p.EquipmentType == EquipmentType.Weapon
            ? hull.Hardpoints.Any(h => (p.PartMask & ~h.PartMask) == 0)
            : hull.PmEquipment[(int)p.EquipmentType] is var mask && mask != 0 && (p.PartMask & ~mask) == 0;
    }

    /// <summary>The tech or station gives something that the named item needs (native sideigc.h:237-280, stationIGC.h:383-391).</summary>
    private bool Opens(ShopTextItem item, string name)
    {
        var node = _nodes[(NodeKind(item.Kind), item.Id)];
        foreach (var wanted in Items.Where(i => i.Name == name && i != item))
        {
            byte[] needs = wanted.Kind switch
            {
                ShopTextKind.Ship => _core.HullTypes[wanted.Id].TtbmRequired,
                ShopTextKind.Part => _parts[wanted.Id].TtbmRequired,
                _ => _nodes[(NodeKind(wanted.Kind), wanted.Id)].Required,
            };
            for (int i = 0; i < needs.Length; i++) if ((needs[i] & (node.Effects[i] | node.Local[i])) != 0) return true;
        }
        return false;
    }

    private static string NodeKind(ShopTextKind kind) => kind switch
    {
        ShopTextKind.Tech => "develop", ShopTextKind.Station => "station", _ => "drone",
    };

    private (string, Dictionary<string, double>) Read(ShopTextItem item)
    {
        var v = new Dictionary<string, double>();
        void Damage(double amount, int type)
        {
            for (int i = 0; i < Armour.Length; i++) v["dmg." + Armour[i]] = amount * _core.Constants.DamageConstants[type][i];
        }
        void Can(short bits, params (string Name, int Bit)[] names)
        {
            foreach (var (name, bit) in names) v[name] = (bits & bit) != 0 ? 1 : 0;
        }
        switch (item.Kind)
        {
            case ShopTextKind.Ship:
            {
                var h = _core.HullTypes[item.Id];
                v["price"] = h.Price; v["mass"] = h.Mass; v["signature"] = h.Signature; v["speed"] = h.Speed;
                v["turn"] = Math.Round(h.MaxTurnRates[0] * 180 / Math.PI, 1); v["scan"] = h.ScannerRange; v["fuel"] = h.MaxFuel;
                v["energy"] = h.MaxEnergy; v["ammo"] = h.MaxAmmo; v["hull"] = h.HitPoints; v["armour"] = h.DefenseType;
                v["guns"] = h.MaxFixedWeapons; v["turrets"] = h.MaxWeapons - h.MaxFixedWeapons;
                v["missiles"] = h.CapacityMagazine; v["packs"] = h.CapacityDispenser;
                Can(h.HabmCapabilities, ("captures", 0x01), ("rescues", 0x02), ("pod", 0x04), ("landsoncarrier", 0x10), ("cannotteleport", 0x20),
                    ("allteleporttoit", 0x40), ("carrier", 0x400), ("smallteleporttoit", 0x1000), ("teleportstosmall", 0x2000),
                    ("miner", 0x4000), ("builder", 0x8000));
                return (h.GroupId >= 0 ? "ship" : "drone ship", v);
            }
            case ShopTextKind.Part: return Part(item, v, Damage, Can);
            case ShopTextKind.Tech:
            {
                var d = _core.Developments[item.Id];
                v["price"] = d.Price;
                for (int i = 0; i < Bonus.Length; i++) v["bonus." + Bonus[i]] = d.Gas[i];
                return ("tech", v);
            }
            case ShopTextKind.Station:
            {
                var s = _core.StationTypes[item.Id];
                v["price"] = s.Price; v["hull"] = s.MaxArmorHitPoints; v["shield"] = s.MaxShieldHitPoints; v["scan"] = s.ScannerRange;
                Can(s.SabmCapabilities, ("unload", 0x01), ("start", 0x02), ("restart", 0x04), ("teleport", 0x08), ("capturable", 0x10),
                    ("land", 0x20), ("repair", 0x40), ("reload", 0x100), ("victory", 0x200), ("landbigships", 0x1000), ("rescues", 0x2000));
                // Igc/asteroidigc.cpp:134-136.
                Can(s.AabmBuild, ("rock.any", 0x08), ("rock.uranium", 0x10), ("rock.silicon", 0x20), ("rock.carbon", 0x40));
                return ("station", v);
            }
            default:
            {
                var d = _core.DroneTypes[item.Id];
                v["price"] = d.Price;
                v["miner"] = d.PilotType == 0 ? 1 : 0; v["lays"] = d.EtidLaid >= 0 ? 1 : 0;
                if (_core.ProbeTypes.TryGetValue(d.EtidLaid, out var tower))
                {
                    v["range"] = Range(tower.ProjectileTypeId); v["life"] = tower.Lifespan;
                }
                if (_core.MineTypes.TryGetValue(d.EtidLaid, out var mine)) { v["radius"] = mine.MineRadius; v["life"] = mine.Lifespan; }
                v["carrier"] = (_core.HullTypes[d.HullTypeId].HabmCapabilities & 0x400) != 0 ? 1 : 0;
                return ("drone", v);
            }
        }
    }

    private double Range(short projectile) => _core.ProjectileTypes.TryGetValue(projectile, out var shot) ? Math.Round(shot.Speed * shot.Lifespan) : 0;

    private (string, Dictionary<string, double>) Part(ShopTextItem item, Dictionary<string, double> v, Action<double, int> damage,
        Action<short, (string, int)[]> can)
    {
        var p = _parts[item.Id];
        v["price"] = p.Price; v["mass"] = p.Mass; v["signature"] = p.Signature;
        if (_core.Launchers.TryGetValue(item.Id, out var launcher)) { v["amount"] = launcher.Amount; v["salvo"] = launcher.LaunchCount; }
        switch (p.Type)
        {
            case DataPartTypeIGC.Weapon w:
            {
                var shot = _core.ProjectileTypes[w.ProjectileTypeId];
                double perSecond = (shot.Power + shot.BlastPower) / w.DtimeBurst;
                v["dps"] = perSecond; v["range"] = Range(w.ProjectileTypeId); v["blast"] = shot.BlastRadius;
                v["ammo"] = w.CAmmoPerShot / w.DtimeBurst; v["energy"] = w.EnergyPerShot / w.DtimeBurst;
                damage(perSecond, shot.DamageType);
                return ("gun", v);
            }
            case DataPartTypeIGC.MissileLauncher m:
            {
                var t = _core.MissileTypes[m.ExpendableTypeId];
                v["reach"] = Math.Round(t.InitialSpeed * t.Lifespan + t.Acceleration * t.Lifespan * t.Lifespan / 2);
                v["acceleration"] = t.Acceleration; v["turn"] = Math.Round(t.TurnRate * 180 / Math.PI); v["lock"] = t.LockTime; v["leads"] = t.MaxLock;
                v["reload"] = t.LoadTime; v["decoyproof"] = t.ChaffResistance; v["blast"] = t.BlastRadius; v["spread"] = t.Dispersion;
                can(t.EabmCapabilities, [("captures", 0x01), ("alephbomb", 0x06)]);
                damage(t.Power, t.DamageType);
                return ("missile", v);
            }
            case DataPartTypeIGC.MineLauncher m:
            {
                var t = _core.MineTypes[m.ExpendableTypeId];
                v["power"] = t.Power; v["radius"] = t.MineRadius; v["life"] = t.Lifespan; v["endurance"] = t.Endurance;
                damage(t.Power, t.DamageType);
                return ("mine", v);
            }
            case DataPartTypeIGC.ProbeLauncher m:
            {
                var t = _core.ProbeTypes[m.ExpendableTypeId];
                v["scan"] = t.ScannerRange; v["life"] = t.Lifespan; v["hull"] = t.HitPoints; v["probesignature"] = t.Signature;
                v["opensafter"] = t.DtRipcord; v["range"] = Range(t.ProjectileTypeId);
                v["blast"] = _core.ProjectileTypes.TryGetValue(t.ProjectileTypeId, out var shot) ? shot.BlastRadius : 0;
                can(t.EabmCapabilities, [("shootsships", 0x40), ("shootsmissiles", 0x80), ("teleport", 0x10), ("rescues", 0x2000)]);
                return ("probe", v);
            }
            case DataPartTypeIGC.ChaffLauncher m:
                v["strength"] = _core.ChaffTypes[m.ExpendableTypeId].ChaffStrength;
                return ("decoy", v);
            case DataPartTypeIGC.Shield s: v["strength"] = s.MaxStrength; v["refill"] = s.RateRegen; return ("shield", v);
            case DataPartTypeIGC.Cloak c: v["hides"] = c.MaxCloaking; v["energy"] = c.EnergyConsumption; return ("cloak", v);
            case DataPartTypeIGC.Afterburner a:
                v["push"] = a.MaxThrust; v["fuel"] = a.FuelConsumption * a.MaxThrust;   // Igc/afterburnerIGC.cpp, IncrementalUpdate
                v["ramp"] = a.OnRate;
                return ("booster", v);
            case DataPartTypeIGC.Pack k: v["packtype"] = k.PackType; v["amount"] = k.Amount; return ("pack", v);
            default: throw new InvalidDataException($"{item.Name}: unknown part");
        }
    }
}
