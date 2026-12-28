// CLI surface belongs only to this loopback proof tool, never ServerConfig.
internal sealed record BattleOptions(string Artwork, string Assets, string Scratch, int Bots, int Seconds, bool Guests = false,
    string? MapGen = null, int MapSeed = 1073, int[]? CivIds = null, int HttpsPort = 8443, int LobbyPort = 8049, short Lives = short.MaxValue,
    string? QuickPlayConfig = null, bool? QuickPlayBalance = null, bool Open = false, bool AiPilot = false)
{
    internal static BattleOptions Parse(string[] args)
    {
        if (args.Length < 3) throw new ArgumentException("p1051-browser-host ARTWORK PUBLISHED_WWWROOT SCRATCH [--bots 0..50] [--seconds N] [--lives 0..32767] [--guests 0|1] [--open 0|1] [--ai-pilot 0|1] [--map-gen SingleRing|PinWheel|DoubleRing] [--map-seed N] [--civ-ids A,B] [--https-port N] [--lobby-port N]");
        int bots = 0, seconds = 0, mapSeed = 1073, httpsPort = 8443, lobbyPort = 8049; bool guests = false; string? mapGen = null;
        int[]? civIds = null; short lives = short.MaxValue;
        string? quickPlayConfig = null; bool? quickPlayBalance = null; bool open = false, aiPilot = false;
        var seen = new HashSet<string>();
        for (int i = 3; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !seen.Add(args[i])) throw new ArgumentException("Invalid battle option.");
            if (args[i] is "--quick-play-config") { quickPlayConfig = args[i + 1]; continue; }
            if (args[i] is "--civ-ids")
            {
                string[] values = args[i + 1].Split(',');
                if (values.Length != 2 || !int.TryParse(values[0], out int first) || first < 0
                    || !int.TryParse(values[1], out int second) || second < 0)
                    throw new ArgumentException("--civ-ids requires two nonnegative civilization IDs.");
                civIds = [first, second];
                continue;
            }
            if (args[i] is "--map-gen")
            {
                mapGen = args[i + 1];
                if (mapGen is not ("SingleRing" or "PinWheel" or "DoubleRing"))
                    throw new ArgumentException("--map-gen must be SingleRing, PinWheel or DoubleRing.");
                continue;
            }
            if (!int.TryParse(args[i + 1], out int value)) throw new ArgumentException("Invalid battle option.");
            switch (args[i])
            {
                case "--guests" when value is 0 or 1: guests = value == 1; break;
                case "--quick-play-balance" when value is 0 or 1: quickPlayBalance = value == 1; break;
                case "--open" when value is 0 or 1: open = value == 1; break;
                case "--ai-pilot" when value is 0 or 1: aiPilot = value == 1; break;
                case "--bots" when value is >= 0 and <= 50: bots = value; break;
                case "--lives" when value is >= 0 and <= short.MaxValue: lives = (short)value; break;
                case "--seconds" when value is >= 1 and <= 21600: seconds = value; break;
                case "--map-seed": mapSeed = value; break;
                case "--https-port" when value is > 1023 and <= 65535: httpsPort = value; break;
                case "--lobby-port" when value is > 1023 and <= 65535: lobbyPort = value; break;
                default: throw new ArgumentException("--bots must be 0..50; --seconds must be 1..21600; --lives must be 0..32767; --guests must be 0 or 1; --map-gen SingleRing|PinWheel|DoubleRing; --map-seed N.");
            }
        }
        if (httpsPort == lobbyPort) throw new ArgumentException("Proof ports must differ.");
        return new(args[0], args[1], args[2], bots, seconds, guests, mapGen, mapSeed, civIds, httpsPort, lobbyPort, lives, quickPlayConfig, quickPlayBalance, open, aiPilot);
    }
}
