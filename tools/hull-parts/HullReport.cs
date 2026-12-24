using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;

namespace Allegiance.Tools.HullParts;

/// <summary>One hull type read from the artwork folder, measured and named by <see cref="HullPartRule"/>.</summary>
public sealed record HullReport(DataHullTypeIGC Hull, CvhFile Cvh, Vector3[] Engines, WeaponMount[] Weapons,
    PartMeasure[] Parts, PartName[] Names, float DrawnScale)
{
    /// <summary>Model units to ship units, <c>m_scale</c> (<c>Allegiance/src/Igc/hullTypeIGC.cpp:62</c>).</summary>
    public float Scale => 0.5f * Hull.Length / Cvh.Radius;

    /// <summary>Weapon mounts of the core whose frame is not in the collision file.</summary>
    public int MountsWithoutFrame => Hull.Hardpoints.Length - Weapons.Length;

    /// <summary>Smallest distance between an engine point and a weapon mount, as a share of the radius; null without both.</summary>
    public double? Gap => Engines.Length == 0 || Weapons.Length == 0 ? null
        : Engines.Min(e => Weapons.Min(w => (double)(w.At - e).Length())) / Cvh.Radius;

    /// <summary>Hulls a player can buy: group id 0 or more (<c>Allegiance/src/WinTrek/load.cpp:1601-1606</c>).</summary>
    public static bool IsFlyable(DataHullTypeIGC hull) => hull.GroupId >= 0;

    public static StaticCore LoadCore(string artwork) => StaticCore.Load(IgcReader.ParseFile(Path.Combine(artwork, "PCore001.igc")));

    /// <summary>Null when the hull has no collision file: the game then uses a sphere and there is no part to name.</summary>
    public static HullReport? Read(string artwork, DataHullTypeIGC hull)
    {
        string file = Path.Combine(artwork, hull.ModelName);
        if (!File.Exists(file + ".cvh")) return null;
        var cvh = CvhReader.Parse(File.ReadAllText(file + ".cvh"));
        var model = File.Exists(file + ".mdl") ? MdlFile.Parse(file + ".mdl") : null;
        Vector3[] engines = model is null ? [] : HullPartFacts.EnginePoints(model);
        var weapons = HullPartFacts.WeaponMounts(hull, cvh);
        var parts = HullPartFacts.Measure(cvh, engines, weapons);
        return new(hull, cvh, engines, weapons, parts, HullPartRule.Name(parts, cvh.Radius),
            model is null ? 1f : HullPartFacts.DrawnScale(model, cvh));
    }
}
