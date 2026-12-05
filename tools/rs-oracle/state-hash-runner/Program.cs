using System.Globalization;
using System.Text;

namespace RsOracle.State;

/// <summary>
/// RS-H04 — the state/offer hash proof runner. Runs the shared crowded scenario in a
/// fresh OS process and prints a JSON digest of every <c>StateHash</c>/<c>OfferHash</c>
/// record in tape order plus a byte-exact digest of the published packets. The test
/// spawns it twice and compares the two JSON documents.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        string? tape = null, output = null;
        int ticks = StateHashScenario.DefaultTicks;
        bool journal = true;
        bool dumpWorld = false;
        int perturbPositionTick = -1;
        (int Tick, uint Peer, int Offset)? perturbOffer = null;
        (int Tick, bool Reversed)? tie = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--tape": tape = Next(args, ref i); break;
                case "--out": output = Next(args, ref i); break;
                case "--ticks": ticks = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--journal": journal = Next(args, ref i) != "0"; break;
                case "--dump-world": dumpWorld = true; break;
                case "--perturb-position": perturbPositionTick = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                case "--perturb-offer":
                {
                    var parts = Next(args, ref i).Split(':');
                    if (parts.Length != 3) throw new ArgumentException("--perturb-offer wants tick:peer:offset");
                    perturbOffer = (int.Parse(parts[0], CultureInfo.InvariantCulture),
                        uint.Parse(parts[1], CultureInfo.InvariantCulture),
                        int.Parse(parts[2], CultureInfo.InvariantCulture));
                    break;
                }
                case "--tie":
                {
                    var parts = Next(args, ref i).Split(':');
                    tie = (int.Parse(parts[0], CultureInfo.InvariantCulture),
                        parts.Length > 1 && parts[1] == "reversed");
                    break;
                }
                default: throw new ArgumentException("unknown argument " + args[i]);
            }
        }
        if (journal && tape is null) throw new ArgumentException("--tape is required when recording");

        var options = new StateHashScenario.Options
        {
            Ticks = ticks,
            Journal = journal,
            DumpWorld = dumpWorld,
            PerturbPositionTick = perturbPositionTick,
            PerturbOffer = perturbOffer,
            Tie = tie,
        };
        var result = StateHashScenario.Run(options, tape);
        string json = ToJson(result);
        if (output is not null) File.WriteAllText(output, json + "\n");
        Console.Write(json);
        Console.WriteLine();
        return 0;
    }

    private static string Next(string[] args, ref int i) =>
        i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value for " + args[i]);

    /// <summary>Hand-written JSON (no reflection serializer, so the tool stays
    /// Native-AOT clean if it is ever published).</summary>
    private static string ToJson(StateHashScenario.Result result)
    {
        var json = new StringBuilder();
        json.Append("{\"stateRecords\":").Append(result.StateRecords)
            .Append(",\"offerRecords\":").Append(result.OfferRecords)
            .Append(",\"callbackRecords\":").Append(result.CallbackRecords)
            .Append(",\"joinRecords\":").Append(result.JoinRecords)
            .Append(",\"leaveRecords\":").Append(result.LeaveRecords)
            .Append(",\"tapeBytes\":").Append(result.TapeBytes)
            .Append(",\"captureDigest\":\"").Append(result.CaptureDigest).Append('"')
            .Append(",\"worldDigest\":\"").Append(result.WorldDigest).Append('"')
            .Append(",\"tickMeanMs\":").Append(result.TickMeanMs.ToString("0.###", CultureInfo.InvariantCulture))
            .Append(",\"allocatedPerTick\":").Append(result.AllocatedPerTick)
            .Append(",\"records\":[");
        for (int i = 0; i < result.HashRecords.Count; i++)
        {
            if (i > 0) json.Append(',');
            json.Append('"').Append(result.HashRecords[i].Replace("\"", "\\\"")).Append('"');
        }
        return json.Append("]}").ToString();
    }
}
