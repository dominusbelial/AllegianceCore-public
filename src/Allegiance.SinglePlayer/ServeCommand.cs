using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Allegiance.Core.Sim;
using Allegiance.Server;

namespace Allegiance.SinglePlayer;

/// <summary>HO1 — <c>--serve</c>: the game program hosts without a window, graphics or a sound device, over ssh as well as in a console.
/// The same choices and rules as the Host page (<see cref="HostSetup"/>), one line of text for each thing that happens.</summary>
public sealed class ServeCommand
{
    public const string Switch = "--serve", ConfigSwitch = "--serve-config";
    public const int Stopped = 0, Broke = 1, WrongArguments = 2, PortTaken = 3, NoArtwork = 4, NoLobby = 5;

    public const string Help = """
        Allegiance --serve [options]      host a game without a window; Ctrl+C ends it

          --name TEXT            the name friends see (LAN game)
          --size SIZE            small 5v5, medium 15v15, large 30v30, epic 60v60 (small)
          --difficulty LEVEL     easy, normal, hard (normal)
          --race NAME            the first side (Iron Coalition)
          --enemy-race NAME      the second side (Ga'Taraan)
          --port NUMBER          TCP and UDP; friends find the game on UDP number + 1 (6073)
          --password-file FILE   the first line of this file is the password
          --password TEXT        the same, but other users of this computer can read it in the list of programs
          --internet             list the game on a lobby, for friends outside your home network
          --lobby ADDRESS        the lobby for --internet, https://...; there is no built-in one
          --after-match WHAT     next: start the next match; stop: end after one match (next)
          --status-every N       seconds between the lines about the match and the load, 0 for none (300)
          --serve-config FILE    these options from a JSON file, for example { "name": "Friday", "size": "medium" }
          --verbose              every line of the server, too
          --serve-help           this text

        Options on the command line win over the file.
        Exit code: 0 ended on request, 1 broke, 2 wrong options, 3 port taken, 4 artwork missing, 5 lobby refused or silent.
        """;

    public HostSetup Setup { get; } = new();
    public int StatusSeconds { get; private set; } = 300;
    public bool Verbose { get; private set; }
    public bool ShowHelp { get; private set; }

    public static bool Wanted(string[] args) => args.Any(a => Name(a) is Switch or ConfigSwitch or "--serve-help");
    private static string Name(string arg) => arg.Split('=', 2)[0];

    /// <summary>Throws an <see cref="ArgumentException"/> with one sentence for the player.</summary>
    public static ServeCommand Parse(string[] args)
    {
        var command = new ServeCommand();
        var given = new List<(string Name, string Value)>();
        for (int i = 0; i < args.Length; i++)
        {
            string[] parts = args[i].Split('=', 2);
            if (!parts[0].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"\"{args[i]}\" is not an option. --serve-help lists them.");
            string name = parts[0][2..];
            if (parts.Length == 2) { given.Add((name, parts[1])); continue; }
            if (name is "serve" or "serve-help" or "internet" or "verbose") { given.Add((name, "true")); continue; }
            if (i + 1 >= args.Length) throw new ArgumentException($"{parts[0]} needs a value.");
            given.Add((name, args[++i]));
        }
        foreach (var (name, value) in given) if (name == "serve-config") command.Read(Find(value));
        foreach (var (name, value) in given) if (name != "serve-config") command.Set(name, value, "--" + name);
        if (command.Setup.Lobby.Length > 0 && !command.Setup.Internet) throw new ArgumentException("A lobby is only used together with --internet.");
        return command;
    }

    /// <summary>The launch scripts change the folder before they start the game, so a file is also looked for where the player was.</summary>
    private static string Find(string file)
        => !File.Exists(file) && !Path.IsPathRooted(file) && Environment.GetEnvironmentVariable("OLDPWD") is { Length: > 0 } before && Path.Combine(before, file) is var there && File.Exists(there) ? there : file;

    private void Read(string file)
    {
        string text;
        try { text = File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new ArgumentException($"The file {file} cannot be read: {e.Message}"); }
        try
        {
            using var json = JsonDocument.Parse(text, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException($"{file} must hold {{ \"name\": \"...\" }}.");
            foreach (var one in json.RootElement.EnumerateObject())
            {
                // "enemyRace" and "enemy-race" are the same option.
                string name = string.Concat(one.Name.Select(c => char.IsUpper(c) ? "-" + char.ToLowerInvariant(c) : c.ToString()));
                if (name is "serve" or "serve-help" or "serve-config") throw new ArgumentException($"\"{one.Name}\" does not belong in {file}.");
                string value = one.Value.ValueKind == JsonValueKind.String ? one.Value.GetString()! : one.Value.GetRawText();
                if (name == "password-file") value = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, value);   // beside this file
                Set(name, value, $"\"{one.Name}\" in {file}");
            }
        }
        catch (JsonException e) { throw new ArgumentException($"{file} is not valid JSON (line {e.LineNumber + 1})."); }
    }

    /// <param name="where">How the player knows this option. Values of the password are never repeated in a message.</param>
    private void Set(string name, string value, string where)
    {
        ArgumentException Wrong(string allowed) => new($"{where} must be {allowed}.");
        switch (name)
        {
            case "serve": break;
            case "serve-help": ShowHelp = true; break;
            case "verbose": Verbose = Flag(); break;
            case "internet": Setup.Internet = Flag(); break;
            case "lobby": Setup.UseLobby(value); break;
            case "name": Setup.Set(HostField.Name, value.Trim()); break;
            case "port":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1024 or > 65534) throw Wrong("a number from 1024 to 65534");
                Setup.Set(HostField.Port, value); break;
            case "password": Setup.Set(HostField.Password, value); break;
            case "password-file":
                try { Setup.Set(HostField.Password, File.ReadLines(Find(value)).FirstOrDefault()?.TrimEnd('\r') ?? ""); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new ArgumentException($"The password file cannot be read: {e.Message}"); }
                break;
            case "size":
                if (!Enum.TryParse<SkirmishSize>(value, true, out var size) || !SkirmishOptions.HostSizes.Contains(size) || char.IsAsciiDigit(value[0])) throw Wrong("small, medium, large or epic");
                Setup.Choose(o => o with { Size = size }); break;
            case "difficulty":
                if (!Enum.TryParse<SkirmishDifficulty>(value, true, out var level) || !Enum.IsDefined(level) || char.IsAsciiDigit(value[0])) throw Wrong("easy, normal or hard");
                Setup.Choose(o => o with { Difficulty = level }); break;
            case "race": { int race = Race(value) ?? throw Wrong(Races); Setup.Choose(o => o with { PlayerCiv = race }); break; }
            case "enemy-race": { int race = Race(value) ?? throw Wrong(Races); Setup.Choose(o => o with { EnemyCiv = race }); break; }
            case "after-match": Setup.StopAfterMatch = value.ToLowerInvariant() switch { "next" => false, "stop" => true, _ => throw Wrong("next or stop") }; break;
            case "status-every":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int every) || every > 86400) throw Wrong("a number of seconds, 0 for none");
                StatusSeconds = every; break;
            default: throw new ArgumentException($"{where} is not a known option. --serve-help lists them.");
        }
        bool Flag() => value.ToLowerInvariant() switch { "true" or "on" or "yes" => true, "false" or "off" or "no" => false, _ => throw Wrong("true or false") };
    }

    private static string Races => string.Join(", ", SkirmishOptions.Civilizations.Select(c => c.Name));
    /// <summary>"iron-coalition", "Ga'Taraan" and "gataraan" are all fine.</summary>
    private static int? Race(string name)
    {
        static string Plain(string text) => string.Concat(text.Where(char.IsLetter)).ToLowerInvariant();
        foreach (var (id, race) in SkirmishOptions.Civilizations) if (Plain(race) == Plain(name)) return id;
        return null;
    }

    // ── running it ──────────────────────────────────────────────────────────

    /// <summary>The whole life of the program: returns its exit code.</summary>
    public static async Task<int> RunAsync(string[] args)
    {
        TextWriter output = Console.Out, errors = Console.Error;
        ServeCommand command;
        SkirmishOptions options;
        try
        {
            command = Parse(args);
            if (command.ShowHelp) { output.WriteLine(Help); return Stopped; }
            options = command.Setup.Create(hostOnly: true);
        }
        catch (ArgumentException e) { errors.WriteLine(e.Message); return WrongArguments; }

        void Say(string line) => output.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}");
        // The server's own lines are for its developers. What went wrong still goes to the error stream.
        if (!command.Verbose) Console.SetOut(TextWriter.Null);
        try
        {
            foreach (string line in Announce(options, command.Setup.StopAfterMatch)) Say(line);
            var game = HostedGame.Start(options, command.Setup.StopAfterMatch);
            using var signals = new Signals(() =>
            {
                if (game.StopAsked) return false;   // the second time the program just ends
                Say("Stopping...");
                game.Stop();
                return true;
            });
            var teller = new HostTeller(options, command.StatusSeconds);
            while (!game.Completion.IsCompleted)
            {
                foreach (string line in teller.Tell(game.Status)) Say(line);
                await Task.WhenAny(game.Completion, Task.Delay(500)).ConfigureAwait(false);
            }
            await game.Completion.ConfigureAwait(false);
            Say("The game has ended.");
            return Stopped;
        }
        catch (Exception e)
        {
            // One sentence; --verbose has the rest.
            errors.WriteLine(command.Verbose ? e.ToString() : e.Message);
            return ExitCode(e);
        }
        finally { Console.SetOut(output); }
    }

    public static int ExitCode(Exception e) => e switch { HostPortException => PortTaken, HostArtworkException => NoArtwork, HostLobbyException => NoLobby, _ => Broke };

    private static IEnumerable<string> Announce(SkirmishOptions o, bool once)
    {
        yield return $"Starting \"{o.GameName}\": {o.Size}, {o.TeamSize} against {o.TeamSize}, {HostSetup.RaceName(o.PlayerCiv)} against {HostSetup.RaceName(o.EnemyCiv)}, bots {o.Difficulty}.";
        yield return $"Password: {(o.Password.Length > 0 ? "yes" : "none")}. After a match {(once ? "the host ends" : "the next one starts")}.";
        if (HostAdvice.For(o.Size, HostAdvice.ThisComputer) is { } advice) yield return advice + ".";
    }

    private sealed class Signals : IDisposable
    {
        private readonly PosixSignalRegistration[] _all;
        /// <param name="stop">False lets the system end the program.</param>
        public Signals(Func<bool> stop) => _all = [.. new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP }.Select(s => PosixSignalRegistration.Create(s, c => c.Cancel = stop()))];
        public void Dispose() { foreach (var one in _all) one.Dispose(); }
    }
}

/// <summary>HO1 — turns what changes in a hosted game into lines of text.</summary>
public sealed class HostTeller(SkirmishOptions options, int statusSeconds)
{
    private HostStatus? _before;
    private long _statusAt;

    public IEnumerable<string> Tell(HostStatus now)
    {
        var before = _before;
        if (ReferenceEquals(before, now)) yield break;
        _before = now;
        if (now.Match is not { } match) yield break;
        if (before?.Match is null)
        {
            yield return "Ready. Friends join at " + (now.Addresses.Count > 0 ? string.Join(" or ", now.Addresses) : $"this computer's address, port {options.HostPort}") + ".";
            yield return $"Find Server shows the game in the same network. A firewall must let in TCP and UDP {options.HostPort} and UDP {options.HostPort + 1}.";
            _statusAt = Environment.TickCount64;
        }
        if (now.Listing != before?.Listing && now.Listing is { } listing) yield return listing + ".";
        if (now.Notice != before?.Notice && now.Notice is { } notice) yield return notice;
        var were = before?.Match?.People ?? [];
        foreach (var person in match.People) if (were.All(p => p.Name != person.Name)) yield return $"{person.Name} joined ({Count(match)}).";
        foreach (var person in were) if (match.People.All(p => p.Name != person.Name)) yield return $"{person.Name} left ({Count(match)}).";
        if (now.LastResult is { } result && result != before?.LastResult)
            yield return $"Match {result.Match} ended after {Clock(result.Seconds)}: {(result.Winner is { } winner ? winner + " won" : "a draw")}.";
        if (match.Stage == MissionStage.Started && before?.Match?.Stage != MissionStage.Started) yield return $"Match {(now.LastResult?.Match ?? 0) + 1} has started.";
        if (statusSeconds > 0 && Environment.TickCount64 - _statusAt >= statusSeconds * 1000L)
        {
            _statusAt = Environment.TickCount64;
            yield return $"Match time {Clock(match.Seconds)}, {Count(match)}, load {now.Load?.Describe()}.";
        }
    }

    public static string Count(HostedMatch match) => $"{match.People.Count} {(match.People.Count == 1 ? "person" : "people")}, {match.Bots} bots";
    public static string Clock(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
