using System.Text.Json;
using Allegiance.Core.Wire;
using Allegiance.Server;
namespace RsProcessOracle;

// Inputs/reflection only. Production owns decode, validation, assembly,
// capacity, password adoption, cookie allocation and all snapshot encoding.
internal static class ClaimedGames
{
    internal static int Request(string path)
    {
        var p=new MissionParamsMsg {
            StrGameName="RS-H69K claimed",SzIgcStaticFile="core.igc",NTems=2,
            NMaxPlayersPerTeam=2,NMinPlayersPerTeam=1,NTotalMaxPlayersPerGame=32767,
            ILives=32767,IGoalTerritoryPercentage=100,IGoalConquestPercentage=0,DtGameLength=600,
            FStartingMoney=1,FStartCountdown=3,NInitialMinersPerTeam=0,NMaxDronesPerTeam=4,
            TsiPlayerStart=1,TsiNeutralStart=1,TsiPlayerRegenerate=1,TsiNeutralRegenerate=1,
            RgCivId=[0,1,-1,-1,-1,-1],StrGamePassword="h69k-public",
        };
        foreach(int bit in new[]{MissionParamsMsg.BitAllowEmptyTeams,MissionParamsMsg.BitAllowDevelopments,
            MissionParamsMsg.BitAllowShipyardPath,MissionParamsMsg.BitAllowTacticalPath,MissionParamsMsg.BitAllowExpansionPath,
            MissionParamsMsg.BitAllowSupremacyPath,MissionParamsMsg.BitAllowDefections,MissionParamsMsg.BitAutoStart})p[bit]=true;
        if(p.Invalid(true) is {} error)throw new InvalidDataException(error);
        File.WriteAllText(path,JsonSerializer.Serialize(new {id="synthetic-valid-request",serverId="process-1",core="core.igc",map="map.igc",gameName=p.StrGameName,paramsWire=Convert.ToBase64String(p.Encode()),state="Claimed"},new JsonSerializerOptions{WriteIndented=true})+"\n");
        return 0;
    }
    internal static int Probe(string[] args)
    {
        Program.Configured=true;Program.ConfigPath=args[0];
        var stdout=Console.Out;Console.SetOut(TextWriter.Null);
        try {
            using var server=Program.Boot(args[0]);
            var claim=JsonSerializer.Deserialize<ClaimedGame>(File.ReadAllText(args[1]),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
            if(Program.Call(server,"ProvisionPlayerGame",claim) is null)throw new InvalidDataException("production refused claim");
            return RsProcessOracle.Probe.Write(server,stdout);
        } finally {Console.SetOut(stdout);}
    }
}
