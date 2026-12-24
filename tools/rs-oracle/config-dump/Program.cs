using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Allegiance.Server;

// JIT-only oracle. Reflection inventories DTO initializers, never reproduces them.
// Run one request per process so real environment/global boot setters stay isolated.
internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly SortedDictionary<string, object?> Types = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Layers = new(StringComparer.Ordinal);
    private static readonly string[] SecretNames = ["secret", "password", "moderatoraccounts", "publickeypem", "enrollmentfile"];
    private static bool Sensitive(string path) => SecretNames.Any(s => path.Contains(s, StringComparison.OrdinalIgnoreCase));
    private static IEnumerable<PropertyInfo> Properties(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.SetMethod is { IsPublic: true } && p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
        .OrderBy(p => p.Name, StringComparer.Ordinal);
    private static string Name(PropertyInfo p) => JsonNamingPolicy.CamelCase.ConvertName(p.Name);
    private static string TypeName(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is { } underlying) return TypeName(underlying) + "?";
        if (t == typeof(string)) return "string";
        if (t == typeof(bool)) return "bool";
        if (t.IsPrimitive || t == typeof(decimal)) return t.Name;
        if (t.IsArray) return TypeName(t.GetElementType()!) + "[]";
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) return TypeName(t.GenericTypeArguments[0]) + "[]";
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>)) return "dictionary:" + TypeName(t.GenericTypeArguments[1]);
        return t.Name;
    }
    private static object? Tree(object? value)
    {
        if (value is null) return null;
        var type = value.GetType();
        if (type.IsPrimitive || value is string or decimal) return value;
        if (value is IDictionary dictionary)
        {
            var result = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in dictionary) result[Convert.ToString(entry.Key, CultureInfo.InvariantCulture)!] = Tree(entry.Value);
            return result;
        }
        if (value is IEnumerable items) return items.Cast<object?>().Select(Tree).ToArray();
        return Properties(type).ToDictionary(Name, p => Tree(p.GetValue(value)));
    }
    private static void Inventory(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsArray) { Inventory(type.GetElementType()!); return; }
        if (type.IsGenericType) { foreach (var arg in type.GenericTypeArguments) Inventory(arg); return; }
        if (type.IsPrimitive || type == typeof(string) || type == typeof(decimal) || Types.ContainsKey(type.Name)) return;
        Types[type.Name] = null;
        var instance = Activator.CreateInstance(type)!;
        var fields = new SortedDictionary<string, object?>();
        foreach (var property in Properties(type))
        {
            fields[Name(property)] = new { type = TypeName(property.PropertyType), @default = Tree(property.GetValue(instance)) };
            Inventory(property.PropertyType);
        }
        Types[type.Name] = fields;
    }
    private static JsonNode? Node(object? value) => JsonSerializer.SerializeToNode(value, Json);
    private static void Mark(JsonNode? input, string path, string layer)
    {
        if (Sensitive(path)) { Layers[path] = layer; return; }
        if (input is JsonObject empty && empty.Count == 0 && (path.EndsWith(".researchPlans", StringComparison.Ordinal) || path.EndsWith(".sideInvitations", StringComparison.Ordinal))) Layers[path] = layer;
        else if (input is JsonObject obj)
            foreach (var (key, val) in obj) Mark(val, path.Length == 0 ? key : path + "." + key, layer);
        else if (input is JsonArray array && array.Count > 0)
            for (int i = 0; i < array.Count; i++) Mark(array[i], $"{path}[{i}]", layer);
        else Layers[path] = layer;
    }
    private static void Flatten(JsonNode? input, string path, SortedDictionary<string, object?> result, string prefix = "")
    {
        if (Sensitive(path)) { result[prefix + path] = new { layer = Layer(path), value = (object?)"<redacted>" }; return; }
        if (input is JsonObject obj && obj.Count > 0)
            foreach (var (key, val) in obj) Flatten(val, path.Length == 0 ? key : path + "." + key, result, prefix);
        else if (input is JsonArray array && array.Count > 0)
            for (int i = 0; i < array.Count; i++) Flatten(array[i], $"{path}[{i}]", result, prefix);
        else result[prefix + path] = new { layer = Layer(path), value = input };
    }
    private static string Layer(string path)
    {
        static int Rank(string value) => value switch { "env" => 3, "CLI" => 2, "file" => 1, _ => 0 };
        return Layers.Where(kv => path == kv.Key || path.StartsWith(kv.Key + ".", StringComparison.Ordinal) || path.StartsWith(kv.Key + "[", StringComparison.Ordinal))
            .OrderBy(kv => Rank(kv.Value)).ThenBy(kv => kv.Key.Length).Select(kv => kv.Value).LastOrDefault() ?? "default";
    }
    private static bool BindingApplies(string name, string value)
    {
        if (name == "ALLEGIANCE_BENCHMARK_METRICS") return value == "1";
        if (name is "ALLEGIANCE_BROADCAST_MAX_PARALLELISM" or "ALLEGIANCE_TICK_PROFILER_INTERVAL" ||
            name.StartsWith("ALLEGIANCE_TRANSPORT_", StringComparison.Ordinal) && name is not ("ALLEGIANCE_TRANSPORT_MODE" or "ALLEGIANCE_TRANSPORT_PROTOCOL" or "ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT" or "ALLEGIANCE_TRANSPORT_CHAT_BUDGET_PROFILE"))
            return int.TryParse(value, out int n) && (name.EndsWith("PRELOGON_TIMEOUT_SECONDS", StringComparison.Ordinal) ? n >= 0 : n > 0 || name == "ALLEGIANCE_TRANSPORT_UDP_PORT" && n == 0);
        if (name == "ALLEGIANCE_SLOW_TICK_MS") return double.TryParse(value, CultureInfo.InvariantCulture, out var n) && n > 0;
        if (name is "ALLEGIANCE_BROADCAST_PARALLEL_BUILD" or "ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT" or "ALLEGIANCE_TICK_PROFILER" or "ALLEGIANCE_TRANSPORT_CHAT_BUDGET_PROFILE") return value.Length > 0;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static void CliLayers(IReadOnlyList<(string Key, string Value)> args, ServerConfig config, string layer)
    {
        foreach (var (key, value) in args)
        {
            string? target = key.ToLowerInvariant() switch
            {
                "artpath" or "art" => "artPath", "staticcore" => "staticCore", "port" => "port",
                "ups" or "rate" or "updatespersec" => "updatesPerSecond", "capture" or "capturefile" => "capturePath",
                "verbose" or "consoleverbose" => "consoleVerbose", "warpreentryguard" => "warpReEntryGuard",
                "reconnect" => "reconnect.enabled", "reconnectgrace" or "reconnectgraceseconds" => "reconnect.graceSeconds",
                "hostprofile" or "host-profile" => "hostProfile", "expectedplayers" or "expected-players" => "expectedPlayers",
                "identityissuer" or "identity-issuer" => "identity.issuer", _ => null,
            };
            if (target is not null) Layers[target] = layer;
            if (key.ToLowerInvariant() is "reconnectgrace" or "reconnectgraceseconds") Layers["reconnect.enabled"] = layer;
            string? gameTarget = key.ToLowerInvariant() switch
            {
                "goal" or "goals" => "goals", "friendly-fire" or "friendlyfire" or "allowfriendlyfire" => "allowFriendlyFire",
                "allied-viz" or "alliedviz" or "allowalliedviz" => "allowAlliedViz", "civs" => "civIds",
                "civseed" or "civ-seed" => "civSeed", "mapseed" or "map-seed" => "mapGen.seed", _ => null,
            };
            if (gameTarget is not null)
                for (int i = 0; i < config.Games.Count; i++)
                {
                    Layers[$"games[{i}].{gameTarget}"] = layer;
                    if (gameTarget == "goals") Layers[$"games[{i}].gameLengthSeconds"] = layer;
                }
            if (gameTarget == "mapGen.seed")
                for (int i = 0; i < config.Games.Count; i++) Layers[$"games[{i}].mapSeed"] = layer; // WP1
            if (key.ToLowerInvariant() is "mapseed" or "map-seed" && config.Showcase.MapRotation is { } rotation)
                for (int i = 0; i < rotation.Entries.Length; i++) Layers[$"showcase.mapRotation.entries[{i}].mapGen.seed"] = layer;
        }
    }
    private static void Canonical(Utf8JsonWriter writer, JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            writer.WriteStartObject();
            foreach (var (key, val) in obj.OrderBy(kv => kv.Key, StringComparer.Ordinal)) { writer.WritePropertyName(key); Canonical(writer, val); }
            writer.WriteEndObject();
        }
        else if (node is JsonArray arr) { writer.WriteStartArray(); foreach (var val in arr) Canonical(writer, val); writer.WriteEndArray(); }
        else if (node is null) writer.WriteNullValue();
        else
        {
            var element = JsonSerializer.SerializeToElement(node, Json);
            if (element.ValueKind == JsonValueKind.Number)
            {
                var raw = element.GetRawText();
                // Canonical numeric spelling: no decimal suffix for integral values.
                if (double.TryParse(raw, CultureInfo.InvariantCulture, out var number) && Math.Abs(number) < 1e16 && number == Math.Truncate(number))
                    writer.WriteRawValue(number.ToString("0", CultureInfo.InvariantCulture));
                else writer.WriteRawValue(raw.Replace("E", "e").Replace("e+", "e").Replace("e-0", "e-"));
            }
            else element.WriteTo(writer);
        }
    }
    private static string Dump(object? value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) Canonical(writer, Node(value));
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static int Main(string[] args)
    {
        var output = Console.Out;
        Console.SetOut(TextWriter.Null); // real resolvers log; stdout is exclusively the contract
        try
        {
            if (args is ["--schema"])
            {
                Environment.SetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH", " ");
                Inventory(typeof(ServerConfig));
                // ExternalPaths is host-dependent; its result is resolved separately per request.
                var fields = (SortedDictionary<string, object?>)Types["ServerConfig"]!;
                fields["artPath"] = new { type = "string", @default = "" };
                output.WriteLine(Dump(new { schemaVersion = 1, types = Types })); return 0;
            }
            var request = JsonNode.Parse(File.ReadAllText(args.Single()))!.AsObject();
            string wd = request["workingDirectory"]?.GetValue<string>() ?? Environment.CurrentDirectory;
            Environment.CurrentDirectory = wd;
            ServerConfigLoader.ArtworkBaseDirectoryForOracle = wd;
            // Explicit env maps are hermetic, including unset vs empty. No inherited operator credentials.
            foreach (DictionaryEntry env in Environment.GetEnvironmentVariables())
                if (((string)env.Key).StartsWith("ALLEGIANCE_", StringComparison.Ordinal)) Environment.SetEnvironmentVariable((string)env.Key, null);
            var envMap = request["env"]?.AsObject() ?? new JsonObject();
            foreach (var (key, val) in envMap) Environment.SetEnvironmentVariable(key, val?.GetValue<string>());
            var cli = request["args"]?.AsArray().Select(a => a!.GetValue<string>()).ToArray() ?? [];
            if (!ServerConfigArguments.TryParse(cli, out var path, out var overrides, out var error))
            { output.WriteLine(Dump(new { error, exitCode = 2 })); return 2; }
            // Normalize the source's key spelling through the schema, retaining duplicate-key last wins.
            Inventory(typeof(ServerConfig));
            using var raw = JsonDocument.Parse(File.ReadAllText(path), Lenient);
            var normalized = Normalize(raw.RootElement, typeof(ServerConfig));
            Mark(normalized, "", "file");
            if (!string.IsNullOrWhiteSpace(envMap["ALLEGIANCE_ARTWORK_PATH"]?.GetValue<string>()) && normalized is JsonObject normalizedObject && !normalizedObject.ContainsKey("artPath"))
                Layers["artPath"] = "env";
            var config = ServerConfigLoader.Load(path, overrides);
            var early = new List<(string, string)>();
            foreach (var (env, key) in new[] { ("ALLEGIANCE_GAME_GOALS", "goals"), ("ALLEGIANCE_GAME_ALLOW_FRIENDLY_FIRE", "friendly-fire"), ("ALLEGIANCE_GAME_ALLOW_ALLIED_VIZ", "allied-viz") })
                if (envMap[env]?.GetValue<string>() is { } val && !string.IsNullOrWhiteSpace(val)) early.Add((key, val));
            CliLayers(early, config, "env");
            CliLayers(overrides, config, "CLI");
            var effective = new Server().ResolveConfigForOracle(config, request["cpus"]?.GetValue<int>() ?? 8);
            var bindings = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "bindings.json")))!.AsObject();
            // These boot env setters mutate DTOs; all other env values affect only
            // the effective projection, leaving the file/CLI snapshot intact.
            foreach (string name in new[] { "ALLEGIANCE_BOTS_CIV_STRATEGY", "ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS", "ALLEGIANCE_MINIMUM_CLIENT_VERSION" })
                if (envMap[name]?.GetValue<string>() is { } text && BindingApplies(name, text))
                    foreach (var target in bindings[name]!.AsArray()) Layers[target!.GetValue<string>()] = "env";
            var result = new SortedDictionary<string, object?>();
            Flatten(Node(Tree(config)), "", result);
            foreach (var (env, target) in bindings)
                if (envMap[env]?.GetValue<string>() is { } text && BindingApplies(env, text))
                    foreach (var t in target!.AsArray())
                    {
                        string name = t!.GetValue<string>();
                        if (env == "ALLEGIANCE_TICK_PROFILER" && name == "profiler.csvPath" && text is "0" or "false" or "off") continue;
                        Layers[name] = "env";
                    }
            foreach (var (key, value) in effective)
            {
                var lookup = key.Replace(".resolvedGoals", ".goals", StringComparison.Ordinal);
                var prior = Layers.GetValueOrDefault(key);
                Layers[key] = Layer(lookup);
                Flatten(Node(Tree(value)), key, result, "effective.");
                if (prior is null) Layers.Remove(key); else Layers[key] = prior;
            }
            var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.v1.json")))!;
            foreach (var row in manifest["settings"]!.AsArray())
                if (row!["kind"]!.GetValue<string>() == "environment")
                {
                    string name = row["id"]!.GetValue<string>()["environment.".Length..];
                    result["environment." + name] = new { layer = envMap.ContainsKey(name) ? "env" : "default", value = envMap[name] };
                }
            output.WriteLine(Dump(new { schemaVersion = 1, settings = result })); return 0;
        }
        catch (Exception e)
        {
            // Never echo user-supplied values from parse/validation errors for secret-bearing requests.
            string message = e.Message;
            if (Sensitive(message)) message = "invalid sensitive configuration (details redacted)";
            output.WriteLine(Dump(new { error = message, exitCode = 1 })); return 1;
        }
        finally { Console.SetOut(output); }
    }
    private static JsonNode? Normalize(JsonElement input, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (input.ValueKind == JsonValueKind.Array)
        {
            var element = type.IsArray ? type.GetElementType()! : type.GenericTypeArguments.FirstOrDefault() ?? typeof(object);
            return new JsonArray(input.EnumerateArray().Select(v => Normalize(v, element)).ToArray());
        }
        if (input.ValueKind == JsonValueKind.Object && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            var dictionary = new JsonObject();
            foreach (var entry in input.EnumerateObject())
            {
                string key = short.TryParse(entry.Name, out var number) ? number.ToString(CultureInfo.InvariantCulture) : entry.Name;
                dictionary[key] = Normalize(entry.Value, type.GenericTypeArguments[1]);
            }
            return dictionary;
        }
        if (input.ValueKind != JsonValueKind.Object || type.IsGenericType) return JsonNode.Parse(input.GetRawText());
        var result = new JsonObject();
        foreach (var member in input.EnumerateObject())
            if (Properties(type).FirstOrDefault(p => Name(p).Equals(member.Name, StringComparison.OrdinalIgnoreCase)) is { } property)
                result[Name(property)] = Normalize(member.Value, property.PropertyType);
        return result;
    }
}
