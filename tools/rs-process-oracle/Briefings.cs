using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Wire;

namespace RsProcessOracle;

// Calls the unchanged production serializers, encoders AND client decoders.
internal static class Briefings
{
    internal static int Run(string path, bool decode)
    {
        var source = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        var rows = new JsonArray();
        foreach (var input in source)
        {
            if (decode)
            {
                var message = Convert.FromHexString(input!["wireHex"]!.GetValue<string>());
                var fmid = FedMessageHeader.Read(message).Fmid;
                // Production client parsing must accept the other encoder.
                if (fmid == MissionBriefingInfo.Fmid) _ = MissionBriefingInfo.Decode(message);
                else if (fmid == ResearchBriefing.Fmid) _ = ResearchBriefing.Decode(message);
                else throw new InvalidDataException("unexpected briefing kind");
                using var zip = new BrotliStream(new MemoryStream(message[4..]), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                zip.CopyTo(plain);
                rows.Add(new JsonObject { ["name"] = input["name"]!.DeepClone(), ["jsonHex"] = Program.Hex(plain.ToArray()) });
                continue;
            }
            string kind = input!["kind"]!.GetValue<string>();
            string json = input["value"]!.ToJsonString();
            byte[] encoded, payload;
            if (kind == "mission")
            {
                var value = JsonSerializer.Deserialize(json, MissionBriefingInfoJsonContext.Default.MissionBriefingInfo)!;
                encoded = value.Encode();
                payload = JsonSerializer.SerializeToUtf8Bytes(value, MissionBriefingInfoJsonContext.Default.MissionBriefingInfo);
                _ = MissionBriefingInfo.Decode(encoded);
            }
            else
            {
                var value = JsonSerializer.Deserialize(json, ResearchBriefingJsonContext.Default.ResearchBriefing)!;
                encoded = value.Encode();
                payload = JsonSerializer.SerializeToUtf8Bytes(value, ResearchBriefingJsonContext.Default.ResearchBriefing);
                _ = ResearchBriefing.Decode(encoded);
            }
            rows.Add(new JsonObject { ["name"] = input["name"]!.DeepClone(), ["jsonHex"] = Program.Hex(payload), ["wireHex"] = Program.Hex(encoded) });
        }
        Console.WriteLine(rows.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
