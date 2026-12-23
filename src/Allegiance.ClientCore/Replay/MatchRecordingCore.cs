using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// MA-039b — a match names ships, stations, weapons and races by numbers from the static core, and the client looks them
/// up in its own copy of that core. This is a short sum over what each number stands for. Two cores with the same sum
/// show the same objects; they may differ in strength, speed or price, which a recording does not depend on.
/// <para>The core's own version word is not enough: every text core has 1337 (<see cref="StaticCoreCache.TextVersion"/>),
/// however often it is edited.</para>
/// </summary>
public static class MatchRecordingCore
{
    /// <summary>Never 0, which means "not known" in a file.</summary>
    public static ulong Content(StaticCore core)
    {
        var text = new StringBuilder();
        void Table<T>(string kind, IReadOnlyDictionary<short, T> rows, Func<T, string> meaning)
        {
            foreach (var (id, row) in rows.OrderBy(r => r.Key))
                text.Append(CultureInfo.InvariantCulture, $"{kind}|{id}|{meaning(row)}\n");
        }
        Table("race", core.Civilizations, c => c.Name);
        Table("hull", core.HullTypes, h => $"{h.Name}|{h.ModelName}");
        Table("station", core.StationTypes, s => $"{s.Name}|{s.ModelName}");
        Table("part", core.PartTypes, p => $"{p.Name}|{p.ModelName}|{p.EquipmentType}|{(p.Type as DataPartTypeIGC.Weapon)?.ProjectileTypeId}");
        Table("launcher", core.Launchers, l => $"{l.ExpendabletypeId}");
        Table("projectile", core.ProjectileTypes, p => $"{p.ModelName}|{p.TextureName}");
        Table("missile", core.MissileTypes, m => $"{m.LauncherName}|{m.ModelName}");
        Table("mine", core.MineTypes, m => $"{m.LauncherName}|{m.ModelName}");
        Table("probe", core.ProbeTypes, p => $"{p.LauncherName}|{p.ModelName}");
        Table("chaff", core.ChaffTypes, c => $"{c.LauncherName}|{c.ModelName}");
        Table("development", core.Developments, d => d.Name);
        Table("drone", core.DroneTypes, d => $"{d.Name}|{d.HullTypeId}");
        Table("treasure", core.TreasureSets, t => t.Name);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()), hash);
        return Math.Max(1, BinaryPrimitives.ReadUInt64LittleEndian(hash));
    }
}
