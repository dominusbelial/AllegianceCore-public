using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.StaticCoreText;

namespace Allegiance.Tools.Core2Txt;

/// <summary>An expansion that must not be built. Carries every problem found, not only the first.</summary>
public sealed class ExpansionException(IReadOnlyList<string> problems)
    : Exception(string.Join(Environment.NewLine, problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>The manifest (<c>expansion.json</c>) of a versioned row folder.</summary>
public sealed class ExpansionManifest
{
    public sealed record BaseCore(string File, string Sha256);

    public string Name { get; init; } = "";
    public BaseCore Base { get; init; } = new("", "");
    public string Output { get; init; } = "";
    /// <summary>Id space → inclusive [first, last].</summary>
    public Dictionary<string, int[]> ReservedIds { get; init; } = new();
    public int[] ReservedTechBits { get; init; } = [];
    /// <summary>P1189 — reserved bits that the server gives, so no record has to.</summary>
    public int[] TechBitsGrantedByServer { get; init; } = [];
    /// <summary>Our model name → the stock model that stands in for it.</summary>
    public Dictionary<string, string> ModelFallbacks { get; init; } = new();
    /// <summary>Our shot texture name → the stock shot texture that stands in for it (files are <c>NAMEbmp.mdl</c>).</summary>
    public Dictionary<string, string> TextureFallbacks { get; init; } = new();
}

/// <summary>One new row. <paramref name="Source"/> says where it came from, for messages.</summary>
public sealed record NewRow(string Table, string Source, string[] Cells);

public sealed record ExpansionBuild(byte[] Bytes, int Version, string Sha256,
    IReadOnlyList<(IgcObjectType Type, int Id)> Added);

/// <summary>
/// P1157: stock core + a folder of new rows = an expansion core.
///
/// <para>Rows can only be added. A row either spells out every column or names a
/// stock row to copy (<c>copyFrom</c>) and the columns that differ, so the folder
/// never contains original game data. The copy happens at build time, from the
/// builder's own <c>PCore001.igc</c>.</para>
///
/// <para>Native <c>Text2Core</c> accepts almost anything: a missing
/// <c>GlobalAttributes</c> row leaves the civilization's attributes unset
/// (<c>Igc/missionigc.cpp:2248-2301</c>), long names are cut, unknown numbers
/// become 0. This builder refuses all of those.</para>
/// </summary>
public static class ExpansionBuilder
{
    /// <summary>The compiled core is exported again and compared, except in these
    /// columns, which native writes as comments and never reads back.</summary>
    private static readonly HashSet<string> CommentColumns =
        ["COPY OF NAMES", "COPY OF NAME MDL"];

    /// <summary>Columns printed as <c>3 (Disruptor)</c>: only the number counts. Value = exclusive limit.</summary>
    private static readonly Dictionary<string, int> DamageColumns = new()
    {
        ["DAMAGE TYPE"] = CoreTable.CDmgidMax, ["DAMAGE CONSTANT ID"] = CoreTable.CDmgidMax,
        ["DEFENSE CONSTNAT ID"] = CoreTable.CDefidMax, ["DEFENSE CONSTANT ID"] = CoreTable.CDefidMax,
        ["DEFENSE CONSTANT ID (COMMENT)"] = CoreTable.CDefidMax,
        ["ARMOR DEFENSE ID"] = CoreTable.CDefidMax, ["SHIELD DEFENSE ID"] = CoreTable.CDefidMax,
    };

    private static readonly HashSet<string> TechColumns =
        ["TECH REQUIRED", "TECH EFFECT", "TECH SELF", "STARTING TECH", "STARTING TECH NODEV"];

    private static readonly string[] ExpendableTables =
        ["ExpendableMissiles", "ExpendableMines", "ExpendableChaff", "ExpendableProbes"];

    /// <summary>Which id space each table defines, and in which column. Parts and
    /// expendables share one id space across several tables.</summary>
    private static readonly (string Table, string Column, string Space)[] Definitions =
    [
        ("Civilizations", "ID", "civilization"), ("TypesOfShips", "ID", "hull"),
        ("TypesOfStations", "ID", "station"), ("TypesOfProjectiles", "ID", "projectile"),
        ("Developments", "ID", "development"), ("TypesOfDrones", "ID", "drone"),
        ("TypesOfTreasures", "ID", "treasure"),
        ("Weapons", "ID", "part"), ("Shields", "ID", "part"), ("Cloaks", "ID", "part"),
        ("Afterburners", "ID", "part"), ("Packs", "ID", "part"), ("Expendables", "PART ID", "part"),
        .. ExpendableTables.Select(t => (t, "ID", "expendable")),
    ];

    /// <summary>Every column that points at another record. -1 (native NA) means "none"
    /// unless the reference is required.</summary>
    private static readonly (string Table, string Column, string Space, bool Required)[] References =
    [
        ("Civilizations", "POD HULL TYPE ID", "hull", true),
        ("Civilizations", "INITIAL STATION TYPE ID", "station", true),
        ("TypesOfShips", "SUCCESSOR HULL ID", "hull", false),
        ("TypesOfShips", "PREFERRED PART TYPES", "part", false),
        ("Hardpoints", "SHIP TYPE ID", "hull", true), ("ShipsSFX", "ID", "hull", true),
        ("TypesOfStations", "SUCCESSOR STATION TYPE ID", "station", false),
        ("TypesOfStations", "CON DRONE ID", "drone", false), ("StationsSFX", "ID", "station", true),
        ("Weapons", "PROJECTILE TYPE ID", "projectile", true),
        ("ExpendableProbes", "PROJECTILE TYPE ID", "projectile", false),
        ("Expendables", "EXPENDABLE ID", "expendable", true),
        ("TypesOfDrones", "HULL TYPE ID", "hull", true),
        ("TypesOfDrones", "EXPENDABLE TYPE ID", "expendable", false),
        .. new[] { "Weapons", "Shields", "Cloaks", "Afterburners", "Packs", "Expendables" }
            .Select(t => (t, "SUCCESSOR PART ID", "part", false)),
    ];

    // ---- reading the folder -------------------------------------------------

    private static readonly JsonDocumentOptions Json = new() { CommentHandling = JsonCommentHandling.Skip };

    public static ExpansionManifest ReadManifest(string folder)
    {
        string path = Path.Combine(folder, "expansion.json");
        ExpansionManifest? m;
        try
        {
            m = JsonSerializer.Deserialize<ExpansionManifest>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip,
                UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            });
        }
        catch (JsonException e) { throw new ExpansionException([$"{path}: {e.Message}"]); }
        var problems = new List<string>();
        if (m is null) throw new ExpansionException([$"{path}: empty manifest"]);
        if (!IsFileName(m.Base.File)) problems.Add("expansion.json: base.file must be a plain file name");
        if (!IsFileName(m.Output) || !m.Output.EndsWith(".igc", StringComparison.OrdinalIgnoreCase))
            problems.Add("expansion.json: output must be a plain .igc file name");
        if (string.Equals(m.Base.File, m.Output, StringComparison.OrdinalIgnoreCase))
            problems.Add("expansion.json: output must not have the stock core's name");
        foreach (var (space, range) in m.ReservedIds)
            if (range is not { Length: 2 } || range[0] > range[1] || range[0] < 0 || range[1] > short.MaxValue)
                problems.Add($"expansion.json: reservedIds.{space} must be [first, last] within 0..{short.MaxValue}");
        foreach (string name in m.ModelFallbacks.Concat(m.TextureFallbacks).SelectMany(kv => new[] { kv.Key, kv.Value }))
            if (!IsFileName(name)) problems.Add($"expansion.json: '{name}' is not a model or texture name");
        if (problems.Count > 0) throw new ExpansionException(problems);
        return m;
    }

    private static bool IsFileName(string s) =>
        s.Length > 0 && s == Path.GetFileName(s) && !s.Contains('\\') && s is not ("." or "..");

    /// <summary>Read <c>rows/&lt;Table&gt;.json</c>, resolving <c>copyFrom</c> against the stock text.</summary>
    public static List<NewRow> ReadRows(string folder, IReadOnlyDictionary<string, List<string[]>> stock)
    {
        var problems = new List<string>();
        var rows = new List<NewRow>();
        foreach (string path in Directory.EnumerateFiles(Path.Combine(folder, "rows")).Order(StringComparer.Ordinal))
        {
            string file = Path.GetFileName(path), table = Path.GetFileNameWithoutExtension(path);
            if (Path.GetExtension(path) != ".json" || !CoreFiles.Names.Contains(table) || table == "Constants")
            {
                problems.Add($"{file}: not a core table that can take new rows");
                continue;
            }
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), Json);
                int n = 0;
                foreach (var row in doc.RootElement.EnumerateArray())
                    if (ReadRow(table, $"{file} row {++n}", row, stock[table], problems) is { } r) rows.Add(r);
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                problems.Add($"{file}: {e.Message}");
            }
        }
        if (rows.Count == 0 && problems.Count == 0) problems.Add("no new rows found");
        if (problems.Count > 0) throw new ExpansionException(problems);
        return rows;
    }

    private static NewRow? ReadRow(string table, string source, JsonElement row, List<string[]> stock, List<string> problems)
    {
        string[] header = Header(table);
        int before = problems.Count;
        foreach (var p in row.EnumerateObject())
            if (p.Name is not ("copyFrom" or "set" or "note")) problems.Add($"{source}: unknown key '{p.Name}'");

        string?[] cells = new string?[header.Length];
        if (row.TryGetProperty("copyFrom", out var from))
        {
            var want = new List<(int Column, string Value)>();
            foreach (var p in from.EnumerateObject())
            {
                int c = Array.IndexOf(header, p.Name);
                if (c < 0) problems.Add($"{source}: copyFrom names unknown column '{p.Name}'");
                else want.Add((c, Scalar(p.Value)));
            }
            var hits = stock.Where(r => want.All(w => Cell(r, w.Column) == w.Value)).ToList();
            if (want.Count == 0 || hits.Count != 1)
                problems.Add($"{source}: copyFrom must match exactly one stock row, matched {(want.Count == 0 ? 0 : hits.Count)}");
            else
                for (int i = 0; i < cells.Length; i++) cells[i] = Cell(hits[0], i);
        }
        if (!row.TryGetProperty("set", out var set))
        {
            problems.Add($"{source}: no 'set'");
            return null;
        }
        foreach (var p in set.EnumerateObject())
        {
            int c = Array.IndexOf(header, p.Name);
            if (c < 0) { problems.Add($"{source}: unknown column '{p.Name}'"); continue; }
            try { cells[c] = Value(p.Name, p.Value, cells[c]); }
            catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException)
            {
                problems.Add($"{source}: column '{p.Name}': {e.Message}");
                cells[c] ??= "";
            }
        }
        for (int i = 0; i < cells.Length; i++)
            if (cells[i] is null)
            {
                if (IsComment(table, header[i])) cells[i] = "";
                else problems.Add($"{source}: column '{header[i]}' has no value and there is no copyFrom");
            }
            else if (cells[i]!.AsSpan().IndexOfAny('\t', '\r', '\n') >= 0)
                problems.Add($"{source}: column '{header[i]}' contains a tab or line break");
        return problems.Count == before ? new NewRow(table, source, cells!) : null;
    }

    private static string Scalar(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString()!,
        JsonValueKind.Number => v.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => throw new InvalidOperationException($"unexpected {v.ValueKind}"),
    };

    private static string Value(string column, JsonElement v, string? copied)
    {
        if (TechColumns.Contains(column) && v.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
        {
            // [bits] = exactly these; { add, remove } = the copied mask, changed.
            var mask = new bool[CoreTable.CTtbMax];
            if (v.ValueKind == JsonValueKind.Array) SetBits(mask, v, true);
            else
            {
                if (copied is null || !CoreTable.FromString(copied, mask))
                    throw new InvalidOperationException("add/remove needs a copied tech mask");
                foreach (var p in v.EnumerateObject())
                    SetBits(mask, p.Value, p.Name switch
                    {
                        "add" => true, "remove" => false,
                        _ => throw new InvalidOperationException($"unknown key '{p.Name}'"),
                    });
            }
            return CoreTable.MaskToString(mask);
        }
        if (v.ValueKind != JsonValueKind.Array) return Scalar(v);
        var items = v.EnumerateArray().Select(Scalar).ToList();
        if (column == "PREFERRED PART TYPES")
            while (items.Count < 14) items.Add("-1"); // c_cMaxPreferredPartTypes
        return string.Join(' ', items);
    }

    private static void SetBits(bool[] mask, JsonElement bits, bool on)
    {
        foreach (var b in bits.EnumerateArray())
        {
            int bit = b.GetInt32();
            if (bit < 0 || bit >= mask.Length) throw new InvalidOperationException($"tech bit {bit} is outside 0..{mask.Length - 1}");
            mask[bit] = on;
        }
    }

    // ---- checking -----------------------------------------------------------

    /// <summary>Everything that is wrong with the new rows. Stock rows are taken as they are:
    /// they define ids but are not judged.</summary>
    public static List<string> Check(ExpansionManifest manifest,
        IReadOnlyDictionary<string, List<string[]>> stock, IReadOnlyList<NewRow> rows)
    {
        var problems = new List<string>();
        IEnumerable<NewRow> New(string table) => rows.Where(r => r.Table == table);
        IEnumerable<string[]> All(string table) =>
            (stock.TryGetValue(table, out var s) ? s : []).Concat(New(table).Select(r => r.Cells));

        // Ids: unique in their space, and inside the range this expansion reserved.
        var ids = Definitions.Select(d => d.Space).Distinct().ToDictionary(s => s, _ => new HashSet<int>());
        foreach (var (table, column, space) in Definitions)
            foreach (var cells in stock.TryGetValue(table, out var s) ? s : [])
                ids[space].Add(CoreTable.ParseInt(Get(table, cells, column)));
        foreach (var (table, column, space) in Definitions)
            foreach (var row in New(table))
            {
                if (!TryInt(Get(table, row.Cells, column), out int id))
                    problems.Add($"{row.Source}: {space} id '{Get(table, row.Cells, column)}' is not a number");
                else if (!ids[space].Add(id)) problems.Add($"{row.Source}: duplicate {space} id {id}");
                else if (!manifest.ReservedIds.TryGetValue(space, out var range) || id < range[0] || id > range[1])
                    problems.Add($"{row.Source}: {space} id {id} is outside this expansion's reserved range");
            }

        foreach (var (table, column, space, required) in References)
            foreach (var row in New(table))
                foreach (string token in CoreTable.Tokens(Get(table, row.Cells, column)).DefaultIfEmpty(""))
                    if (!TryInt(token, out int id) || (id == -1 ? required : !ids[space].Contains(id)))
                        problems.Add($"{row.Source}: '{column}' points at missing {space} '{token}'");

        foreach (var row in New("TypesOfTreasures"))
        {
            var t = CoreTable.Tokens(Get(row.Table, row.Cells, "TREASURES  OBJID TYPE CHANCEPCT")).ToArray();
            for (int i = 0; i + 1 < t.Length; i += 3)
                if (t[i + 1] is "Part" or "Development"
                    && (!TryInt(t[i], out int id) || !ids[t[i + 1].ToLowerInvariant()].Contains(id)))
                    problems.Add($"{row.Source}: treasure points at missing {t[i + 1]} '{t[i]}'");
        }

        foreach (var row in rows)
            for (int i = 0; i < Header(row.Table).Length; i++)
                if (DamageColumns.TryGetValue(Header(row.Table)[i], out int limit)
                    && (!TryInt(FirstToken(row.Cells[i]), out int v) || v < 0 || v >= limit))
                    problems.Add($"{row.Source}: '{Header(row.Table)[i]}' must be 0..{limit - 1}, got '{row.Cells[i]}'");

        // GlobalAttributes has no owner column: a row belongs to a civilization or a
        // development when both id and name agree (see CivilizationCodec.Read).
        var gas = All("GlobalAttributes").Select(c => (Id: c[0], Name: Cell(c, 1))).ToList();
        foreach (var row in New("Civilizations"))
        {
            var key = (Id: Get(row.Table, row.Cells, "ID"), Name: Get(row.Table, row.Cells, "NAME"));
            int n = gas.Count(g => g == key);
            if (n != 1)
                problems.Add($"{row.Source}: civilization {key.Id} '{key.Name}' needs exactly one GlobalAttributes row " +
                             $"with the same id and name, found {n}");
            if (All("Civilizations").Count(c => Get("Civilizations", c, "NAME") == key.Name) > 1)
                problems.Add($"{row.Source}: another civilization is already called '{key.Name}'");
        }
        var owners = All("Civilizations").Select(c => (Id: c[0], Name: Get("Civilizations", c, "NAME")))
            .Concat(All("Developments").Select(c => (Id: c[0], Name: Get("Developments", c, "NAME")))).ToHashSet();
        foreach (var row in New("GlobalAttributes"))
            if (!owners.Contains((row.Cells[0], row.Cells[1])))
                problems.Add($"{row.Source}: no civilization or development with id {row.Cells[0]} and name '{row.Cells[1]}'");

        // Side tables that belong to exactly one record, and gun mounts.
        foreach (var (owner, side) in new[] { ("TypesOfShips", "ShipsSFX"), ("TypesOfStations", "StationsSFX") })
        {
            foreach (var row in New(owner))
                if (All(side).Count(c => c[0] == row.Cells[0]) is var n and not 1)
                    problems.Add($"{row.Source}: needs exactly one {side} row, found {n}");
            foreach (var row in New(side))
                if (stock.TryGetValue(side, out var s) && s.Any(c => c[0] == row.Cells[0]))
                    problems.Add($"{row.Source}: changes the sounds of stock record {row.Cells[0]}");
        }
        foreach (var row in New("Hardpoints"))
            if (stock.TryGetValue("TypesOfShips", out var ships) && ships.Any(c => c[0] == row.Cells[0]))
                problems.Add($"{row.Source}: adds a gun mount to stock hull {row.Cells[0]}");
        foreach (var row in New("TypesOfShips"))
        {
            string mounts = Get(row.Table, row.Cells, "MAX WEAPONS");
            int n = All("Hardpoints").Count(c => c[0] == row.Cells[0]);
            if (mounts != n.ToString(CultureInfo.InvariantCulture))
                problems.Add($"{row.Source}: MAX WEAPONS is {mounts} but there are {n} Hardpoints rows");
            CheckArt(row, "model", "MODEL NAME");
        }
        foreach (var row in New("TypesOfProjectiles"))
            if (Get(row.Table, row.Cells, "MODEL NAME") is { Length: > 0 }) CheckArt(row, "model", "MODEL NAME");
            else CheckArt(row, "texture", "TEXTURE NAME");
        foreach (string kind in new[] { "model", "texture" })
            foreach (var (ours, stand) in Fallbacks(kind))
            {
                if (!StockArt(stock, kind).Contains(stand)) problems.Add($"{kind}Fallbacks: '{stand}' is not a stock {kind}");
                if (StockArt(stock, kind).Contains(ours)) problems.Add($"{kind}Fallbacks: '{ours}' would replace a stock {kind}");
            }

        Dictionary<string, string> Fallbacks(string kind) => kind == "model" ? manifest.ModelFallbacks : manifest.TextureFallbacks;
        void CheckArt(NewRow row, string kind, string column)
        {
            string name = Get(row.Table, row.Cells, column);
            if (!Fallbacks(kind).ContainsKey(name) && !StockArt(stock, kind).Contains(name))
                problems.Add($"{row.Source}: {kind} '{name}' is not used by the stock core and has no {kind}Fallbacks entry");
        }

        CheckTech(manifest, stock, rows, problems);
        return problems;
    }

    /// <summary>The model names, or the shot texture names, the stock core uses.</summary>
    private static HashSet<string> StockArt(IReadOnlyDictionary<string, List<string[]>> stock, string kind) =>
        (kind == "model" ? new[] { "TypesOfShips", "TypesOfStations", "TypesOfProjectiles" } : ["TypesOfProjectiles"])
            .SelectMany(t => (stock.TryGetValue(t, out var s) ? s : [])
                .Select(c => Get(t, c, kind == "model" ? "MODEL NAME" : "TEXTURE NAME")))
            .Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A reserved bit must be free in stock, and a bit that nothing grants would make a row unreachable.</summary>
    private static void CheckTech(ExpansionManifest manifest, IReadOnlyDictionary<string, List<string[]>> stock,
        IReadOnlyList<NewRow> rows, List<string> problems)
    {
        static IEnumerable<int> Bits(string cell)
        {
            var mask = new bool[CoreTable.CTtbMax];
            CoreTable.FromString(cell, mask);
            return Enumerable.Range(0, mask.Length).Where(i => mask[i]);
        }
        var everything = stock.SelectMany(kv => kv.Value.Select(c => (Table: kv.Key, Cells: c))).ToList();
        var used = new HashSet<int>();
        var granted = new HashSet<int>(Enumerable.Range(1, 4)); // research paths, ResearchSettings.StartingTechs
        foreach (var (table, cells, isNew) in everything.Select(r => (r.Table, r.Cells, false))
                     .Concat(rows.Select(r => (r.Table, r.Cells, true))))
            foreach (string column in Header(table).Where(TechColumns.Contains))
                foreach (int bit in Bits(Get(table, cells, column)))
                {
                    if (!isNew) used.Add(bit);
                    if (column.StartsWith("STARTING", StringComparison.Ordinal) || column == "TECH SELF"
                        || (column == "TECH EFFECT" && table is "Developments" or "TypesOfStations"))
                        granted.Add(bit);
                }
        foreach (int bit in manifest.TechBitsGrantedByServer)
            if (!manifest.ReservedTechBits.Contains(bit)) problems.Add($"techBitsGrantedByServer: bit {bit} is not in reservedTechBits");
            else if (!granted.Add(bit)) problems.Add($"techBitsGrantedByServer: a record already gives bit {bit}");
        foreach (int bit in manifest.ReservedTechBits.Where(used.Contains))
            problems.Add($"reservedTechBits: bit {bit} is already used by the stock core");
        foreach (var row in rows)
            foreach (string column in Header(row.Table).Where(TechColumns.Contains))
                foreach (int bit in Bits(Get(row.Table, row.Cells, column)))
                {
                    if (!used.Contains(bit) && !manifest.ReservedTechBits.Contains(bit))
                        problems.Add($"{row.Source}: '{column}' uses new tech bit {bit}, which is not reserved");
                    if (column == "TECH REQUIRED" && !granted.Contains(bit))
                        problems.Add($"{row.Source}: needs tech bit {bit}, which nothing grants");
                }
    }

    // ---- building -----------------------------------------------------------

    /// <summary>Build in memory. The result depends only on the stock bytes and the folder.</summary>
    public static ExpansionBuild Build(byte[] stockBytes, string folder)
    {
        var manifest = ReadManifest(folder);
        string sha = Hex(stockBytes);
        if (!string.Equals(sha, manifest.Base.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new ExpansionException([$"{manifest.Base.File} is not the expected stock core (sha256 {sha}, expected {manifest.Base.Sha256})"]);

        var stockFile = IgcReader.Parse(stockBytes);
        string work = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "expansion-" + Guid.NewGuid().ToString("N"));
        try
        {
            string text = Path.Combine(work, "text");
            StaticCoreRoundtrip.Export(stockFile, text);
            var stock = ReadTables(text);
            var rows = ReadRows(folder, stock);
            var problems = Check(manifest, stock, rows);
            if (problems.Count > 0) throw new ExpansionException(problems);

            foreach (var group in rows.GroupBy(r => r.Table))
                File.AppendAllText(Path.Combine(text, group.Key + ".csv"),
                    string.Concat(group.Select(r => string.Join('\t', r.Cells) + "\r\n")), Encoding.Latin1);

            byte[] body = StaticCoreRoundtrip.ImportBody(text, out _);
            int version = ContentVersion(body);
            var bytes = new byte[8 + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, version);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), body.Length);
            body.CopyTo(bytes, 8);

            var built = IgcReader.Parse(bytes);
            var added = VerifyStockUnchanged(stockFile, built);
            VerifyRowsSurvived(built, rows, Path.Combine(work, "check"));
            return new ExpansionBuild(bytes, version, Hex(bytes), added);
        }
        finally
        {
            if (Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    /// <summary>Native stamps <c>time(0)</c> (<c>missionigc.cpp:2358</c>), which would make every build
    /// different. The version comes from the content instead, so equal versions mean equal cores.</summary>
    private static int ContentVersion(byte[] body)
    {
        int v = BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(body)) & int.MaxValue;
        // 1337 marks a text core (StaticCoreCache.TextVersion).
        return v == Allegiance.Core.Model.StaticCoreCache.TextVersion ? v + 1 : v;
    }

    /// <summary>Every stock record must come first, in order, byte for byte. Returns what follows.</summary>
    internal static List<(IgcObjectType, int)> VerifyStockUnchanged(IgcFile stock, IgcFile built)
    {
        for (int i = 0; i < stock.Records.Count; i++)
        {
            var a = stock.Records[i];
            var b = i < built.Records.Count ? built.Records[i] : default;
            if (i >= built.Records.Count || a.Type != b.Type || !Payload(stock, a).SequenceEqual(Payload(built, b)))
                throw new ExpansionException([$"stock record {i} ({a.Type}) changed during the build"]);
        }
        return built.Records.Skip(stock.Records.Count)
            .Select(r => (r.Type, TypeCodecRegistry.RecordId(r.Type, Payload(built, r)))).ToList();
    }

    private static ReadOnlySpan<byte> Payload(IgcFile f, IgcRecord r) => f.Body.Span.Slice(r.PayloadOffset, r.Size);

    /// <summary>Export the finished core again: a value that was cut, wrapped or read as 0 comes back different.</summary>
    private static void VerifyRowsSurvived(IgcFile built, IReadOnlyList<NewRow> rows, string dir)
    {
        StaticCoreRoundtrip.Export(built, dir);
        var tables = ReadTables(dir);
        var problems = new List<string>();
        foreach (var row in rows)
        {
            string[] header = Header(row.Table);
            string Norm(string[] c, int i) =>
                IsComment(row.Table, header[i]) ? ""
                : DamageColumns.ContainsKey(header[i]) ? FirstToken(Cell(c, i)) : Cell(c, i).TrimEnd();
            int Differences(string[] c) => Enumerable.Range(0, header.Length).Count(i => Norm(c, i) != Norm(row.Cells, i));
            var best = tables[row.Table].MinBy(Differences)!;
            for (int i = 0; i < header.Length; i++)
                if (Norm(best, i) != Norm(row.Cells, i))
                    problems.Add($"{row.Source}: '{header[i]}' = '{row.Cells[i]}' is stored as '{Cell(best, i)}'");
        }
        if (problems.Count > 0) throw new ExpansionException(problems);
    }

    /// <summary>Build to <paramref name="outDir"/>. The stock core is only read; its hash is checked again afterwards.</summary>
    public static (ExpansionBuild Build, string Path) BuildTo(string stockPath, string folder, string outDir)
    {
        var manifest = ReadManifest(folder);
        byte[] stock = File.ReadAllBytes(stockPath);
        var build = Build(stock, folder);
        Directory.CreateDirectory(outDir);
        string target = Path.Combine(outDir, manifest.Output);
        string temp = target + ".tmp";
        File.WriteAllBytes(temp, build.Bytes);
        File.Move(temp, target, overwrite: true);
        if (Hex(File.ReadAllBytes(stockPath)) != Hex(stock))
            throw new ExpansionException([$"{stockPath} changed during the build"]);
        return (build, target);
    }

    private const string OverlayMarker = ".expansion-overlay";

    /// <summary>
    /// A private artwork folder to play the expansion with: links to every stock file, the built core, and a
    /// file for each of our model names. Files in <paramref name="ownArt"/> win; a model without one gets a copy of
    /// its stock stand-in. Returns the models that are still stand-ins.
    /// </summary>
    public static List<string> WriteOverlay(string stockPath, string folder, string overlay, string? ownArt)
    {
        var manifest = ReadManifest(folder);
        string art = Path.GetDirectoryName(Path.GetFullPath(stockPath))!;
        overlay = Path.GetFullPath(overlay);
        if ((overlay + Path.DirectorySeparatorChar).StartsWith(art + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ExpansionException([$"the overlay must not be inside the artwork folder {art}"]);
        if (Directory.Exists(overlay))
        {
            // Only ever replace a folder this command made.
            if (Directory.EnumerateFileSystemEntries(overlay).Any() && !File.Exists(Path.Combine(overlay, OverlayMarker)))
                throw new ExpansionException([$"{overlay} exists and was not made by this command"]);
            foreach (string f in Directory.EnumerateFileSystemEntries(overlay))
                // A link to a folder is a directory to .NET: unlink it, never recurse into stock art.
                if (Directory.Exists(f) && new DirectoryInfo(f).LinkTarget is null) Directory.Delete(f, true);
                else if (Directory.Exists(f)) Directory.Delete(f);
                else File.Delete(f);
        }
        Directory.CreateDirectory(overlay);
        File.WriteAllText(Path.Combine(overlay, OverlayMarker), $"Made by core2txt Expand for {manifest.Name}. Safe to delete.\n");
        BuildTo(stockPath, folder, overlay);

        var own = ownArt is null ? [] : Directory.EnumerateFiles(ownArt).ToList();
        foreach (string f in own)
        {
            if (File.Exists(Path.Combine(art, Path.GetFileName(f))) || Path.GetFileName(f) == manifest.Output)
                throw new ExpansionException([$"{Path.GetFileName(f)} would replace a stock file"]);
            File.Copy(f, Path.Combine(overlay, Path.GetFileName(f)));
        }
        var standIns = new List<string>();
        foreach (var (ours, stand) in manifest.ModelFallbacks) StandIn(ours, stand, ".mdl", ".cvh");
        foreach (var (ours, stand) in manifest.TextureFallbacks) StandIn(ours, stand, "bmp.mdl");
        foreach (string f in Directory.EnumerateFileSystemEntries(art))
        {
            string link = Path.Combine(overlay, Path.GetFileName(f));
            if (!Path.Exists(link)) File.CreateSymbolicLink(link, f);
        }
        return standIns;

        void StandIn(string ours, string stand, params string[] endings)
        {
            if (File.Exists(Path.Combine(overlay, ours + endings[0]))) return;
            standIns.Add($"{ours} is a copy of {stand}");
            foreach (string end in endings)
                // Copies, not links, so that copying real art over them cannot write into the stock folder.
                if (File.Exists(Path.Combine(art, stand + end)))
                    File.Copy(Path.Combine(art, stand + end), Path.Combine(overlay, ours + end), overwrite: true);
        }
    }

    // ---- small helpers ------------------------------------------------------

    public static Dictionary<string, List<string[]>> ReadTables(string dir) =>
        CoreFiles.Names.ToDictionary(n => n, n => CoreTable.ReadCsv(Path.Combine(dir, n + ".csv"))
            .Skip(1).Select(r => r.Select(c => c.TrimEnd('\r')).ToArray()).Where(r => r.Length > 0).ToList());

    public static string Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string[] Header(string table) => CoreFiles.Get(table).Header.Split('\t');
    private static string Cell(string[] cells, int i) => i < cells.Length ? cells[i] : "";
    private static string Get(string table, string[] cells, string column) => Cell(cells, Array.IndexOf(Header(table), column));
    private static string FirstToken(string s) => s.Split(' ', 2)[0];
    private static bool TryInt(string s, out int v) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);

    /// <summary><c>COPY OF NAME</c> is a comment too, except in GlobalAttributes, where it decides the owner.</summary>
    private static bool IsComment(string table, string column) =>
        CommentColumns.Contains(column) || (column == "COPY OF NAME" && table != "GlobalAttributes");
}
