using System.Globalization;
using System.Text.Json;
using Allegiance.Core.MapGen;

namespace Allegiance.SinglePlayer.Challenges;

/// <summary>Something wrong in a challenge file, in the core checker's three parts: where, what is wrong, and what a
/// good value looks like.</summary>
public sealed record ChallengeProblem(string Where, string Wrong, string Good)
{
    public override string ToString() => $"{Where}: {Wrong} Good: {Good}";
}

/// <summary>
/// MA-037 — reads one challenge file. The file is data: no field names a file or an address, and a field nobody knows
/// is an error instead of being skipped. All problems are collected, so a file is corrected in one go.
/// Guide: docs/CHALLENGES.md.
/// </summary>
public static class ChallengeFile
{
    public const int MaxBytes = 16 * 1024;
    public const int MaxPilots = 30, MaxMinutes = 180;

    /// <summary>Generated maps for two sides. DiamondRing needs three (Igc/mapmakerigc.cpp:1930-1934).</summary>
    public static readonly string[] MapTypes = Enum.GetValues<MapGenType>().Where(t => t != MapGenType.DiamondRing).Select(t => t.ToString()).ToArray();

    public static (Challenge? Challenge, IReadOnlyList<ChallengeProblem> Problems) Read(string text)
    {
        var problems = new List<ChallengeProblem>();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 8 });
        }
        catch (JsonException ex)
        {
            return (null, [new($"line {(ex.LineNumber ?? 0) + 1}", "this is not readable JSON.", "quotes around names, a comma between fields, every bracket closed.")]);
        }
        using (document)
        {
            var file = new Section(document.RootElement, "", problems);
            var challenge = ReadChallenge(file, problems);
            return problems.Count == 0 ? (challenge, problems) : (null, problems);
        }
    }

    private static Challenge ReadChallenge(Section file, List<ChallengeProblem> problems)
    {
        int version = file.Whole("version", 1, 9999);
        string name = file.Text("name", 40, "Hold the Line"), story = file.Text("story", 200, "The enemy is coming, and there are more of them.");

        var map = file.Part("map");
        var chosen = new ChallengeMap
        {
            Type = Enum.Parse<MapGenType>(map.Word("type", MapTypes, MapGenType.Brawl.ToString(), required: true)),
            Seed = map.Whole("seed", 0, int.MaxValue),
            Size = map.Whole("size", 0, 1, 0),
            // Native's own limits for a game, Igc/igc.h:1359-1411.
            HomeRocks = map.Maybe("homeRocks", 0, 40), HomeHe3Rocks = map.Maybe("homeHe3Rocks", 0, 9), HomeSpecialRocks = map.Maybe("homeSpecialRocks", 0, 9),
            NeutralRocks = map.Maybe("neutralRocks", 0, 40), NeutralHe3Rocks = map.Maybe("neutralHe3Rocks", 0, 9), NeutralSpecialRocks = map.Maybe("neutralSpecialRocks", 0, 9),
            He3Density = map.Has("he3Density") ? map.Number("he3Density", 0, 9) : null,
        };
        map.Finish();

        var you = ReadSide(file.Part("you"), smallest: 2);
        var enemy = ReadSide(file.Part("enemy"), smallest: 1);
        var skill = Enum.Parse<SkirmishDifficulty>(file.Word("botSkill", Enum.GetNames<SkirmishDifficulty>(), nameof(SkirmishDifficulty.Normal)));
        double money = file.Number("startMoney", 0, 9, 1);

        var options = new ChallengeOptions();
        if (file.Has("options"))
        {
            var o = file.Part("options");
            options = new()
            {
                Speed = Enum.Parse<SkirmishSpeed>(o.Word("speed", Enum.GetNames<SkirmishSpeed>(), nameof(SkirmishSpeed.Normal))),
                Tech = o.Word("tech", ["research", "unlocked"], "research"),
                BotsStrikeEarly = o.Yes("botsStrikeEarly", false), BotGunners = o.Yes("botGunners", true), FriendlyFire = o.Yes("friendlyFire", false),
                Lives = (short)o.Whole("lives", 0, 100, Allegiance.Core.Wire.MissionDef.UnlimitedLives),
                KillsToWin = (short)o.Whole("killsToWin", 1, 1000, 0),
            };
            o.Finish();
        }

        var goal = ReadGoal(file.Part("goal"));
        double? limit = file.Has("timeLimitMinutes") ? file.Number("timeLimitMinutes", 1, MaxMinutes) : null;
        file.Finish();

        if (goal.Type == ChallengeGoalType.HoldBase && limit is not null)
            problems.Add(new("timeLimitMinutes", "a hold-base goal has its own time.", "leave this field out."));
        if (options.KillsToWin > 0 && goal.Type == ChallengeGoalType.Kills && goal.Count > options.KillsToWin)
            problems.Add(new("goal.count", $"the match already ends at {options.KillsToWin} kills (options.killsToWin), so this cannot be reached.", $"{options.KillsToWin} or fewer."));
        return new()
        {
            Version = version, Name = name, Story = story, Map = chosen, You = you, Enemy = enemy, BotSkill = skill, StartMoney = money,
            Options = options, Goal = goal, TimeLimitMinutes = limit,
        };
    }

    private static ChallengeSide ReadSide(Section side, int smallest)
    {
        var races = SkirmishOptions.Civilizations;
        string race = side.Word("race", races.Select(r => r.Name).ToArray(), races[0].Name, required: true);
        int pilots = side.Whole("pilots", smallest, MaxPilots);
        side.Finish();
        return new(race, races.First(r => r.Name == race).Id, pilots);
    }

    private static ChallengeGoal ReadGoal(Section goal)
    {
        string name = goal.Word("type", ChallengeGoals.All.Select(k => k.Name).ToArray(), ChallengeGoals.All[0].Name, required: true);
        var kind = ChallengeGoals.All.First(k => k.Name == name);
        var read = new ChallengeGoal(kind.Type)
        {
            Minutes = kind.Fields.Contains("minutes") ? goal.Number("minutes", 1, MaxMinutes) : 0,
            Station = kind.Fields.Contains("station") && goal.Word("station", ["home", "any"], "home", required: true) == "any" ? ChallengeStation.Any : ChallengeStation.Home,
            Count = kind.Fields.Contains("count") ? goal.Whole("count", 1, 1_000_000) : 0,
            YourKills = goal.Whole("yourKills", 0, 1000, 0), YourLosses = goal.Maybe("yourLosses", 0, 1000),
        };
        goal.Finish();
        return read;
    }

    /// <summary>One object of the file. It hands out checked values and knows which fields nobody asked for.</summary>
    private sealed class Section
    {
        private readonly string _path;
        private readonly List<ChallengeProblem> _problems;
        private readonly Dictionary<string, JsonElement> _fields = new(StringComparer.Ordinal);
        private readonly HashSet<string> _asked = new(StringComparer.Ordinal);
        private readonly bool _missing;

        internal Section(JsonElement? element, string path, List<ChallengeProblem> problems)
        {
            _path = path;
            _problems = problems;
            if (element is not { ValueKind: JsonValueKind.Object } found)
            {
                _missing = true;   // said once here; the fields inside stay quiet
                problems.Add(new(path.Length == 0 ? "the file" : path, element is null ? "this part is missing." : "this must be a group of fields.", "{ ... }"));
                return;
            }
            foreach (var field in found.EnumerateObject())
                if (!_fields.TryAdd(field.Name, field.Value)) Say(field.Name, "this field is there twice.", "each field once.");
        }

        private string At(string name) => _path.Length == 0 ? name : _path + "." + name;
        private void Say(string name, string wrong, string good) => _problems.Add(new(At(name), wrong, good));
        internal bool Has(string name) { _asked.Add(name); return _fields.ContainsKey(name); }
        internal Section Part(string name) { _asked.Add(name); return new(_fields.TryGetValue(name, out var e) ? e : null, At(name), _problems); }

        private bool Take(string name, bool required, string good, out JsonElement value)
        {
            _asked.Add(name);
            if (_fields.TryGetValue(name, out value)) return true;
            if (required && !_missing) Say(name, "this field is missing.", good);
            return false;
        }

        internal double Number(string name, double least, double most, double? otherwise = null)
        {
            string good = string.Create(CultureInfo.InvariantCulture, $"a number from {least} to {most}.");
            if (!Take(name, otherwise is null, good, out var value)) return otherwise ?? least;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && number >= least && number <= most) return number;
            Say(name, $"{Shown(value)} does not work here.", good);
            return otherwise ?? least;
        }

        internal int Whole(string name, int least, int most, int? otherwise = null)
        {
            string good = string.Create(CultureInfo.InvariantCulture, $"a whole number from {least} to {most}.");
            if (!Take(name, otherwise is null, good, out var value)) return otherwise ?? least;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= least && number <= most) return number;
            Say(name, $"{Shown(value)} does not work here.", good);
            return otherwise ?? least;
        }

        internal int? Maybe(string name, int least, int most) => Has(name) ? Whole(name, least, most) : null;

        internal bool Yes(string name, bool otherwise)
        {
            if (!Take(name, false, "", out var value)) return otherwise;
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
            Say(name, $"{Shown(value)} does not work here.", "true or false, without quotes.");
            return otherwise;
        }

        internal string Word(string name, string[] words, string otherwise, bool required = false)
        {
            string good = "one of " + string.Join(", ", words) + ".";
            if (!Take(name, required, good, out var value)) return otherwise;
            if (value.ValueKind == JsonValueKind.String && words.FirstOrDefault(w => string.Equals(w, value.GetString(), StringComparison.OrdinalIgnoreCase)) is { } word) return word;
            Say(name, $"{Shown(value)} is not known.", good);
            return otherwise;
        }

        internal string Text(string name, int longest, string example)
        {
            string good = $"one line of 1 to {longest} characters, for example \"{example}\"";
            if (!Take(name, true, good, out var value)) return "";
            if (value.ValueKind != JsonValueKind.String) { Say(name, "this must be words in quotes.", good); return ""; }
            string text = value.GetString()!.Trim();
            if (text.Length == 0) Say(name, "this is empty.", good);
            else if (text.Length > longest) Say(name, $"this has {text.Length} characters.", good);
            else if (text.Any(char.IsControl)) Say(name, "this has a line break or another hidden character.", good);
            return text;
        }

        internal void Finish()
        {
            foreach (string name in _fields.Keys.Where(n => !_asked.Contains(n)))
                Say(Clean(name), "no field has this name here.", "one of " + string.Join(", ", _asked) + ".");
        }

        private static string Shown(JsonElement value) => value.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? "a group" : Clean(value.GetRawText());
        private static string Clean(string text)
        {
            text = new(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
            return text.Length > 40 ? text[..40] + "..." : text;
        }
    }
}
