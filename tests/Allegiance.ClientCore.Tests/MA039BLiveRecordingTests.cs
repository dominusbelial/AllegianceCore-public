using Allegiance.ClientCore.Replay;
using Allegiance.Core.Model;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Live = Allegiance.ClientCore.Tests.MA039LiveMatchRecordingTests;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-039b — makes the small recordings that are committed for MA039BOlderRecordingsTests.</summary>
[Trait("Tier", "Live")]
[Trait("Requires", "Artwork")]
public sealed class MA039BLiveRecordingTests
{
    public const string WriteVariable = "MA039B_WRITE_RECORDING";

    /// <summary>Set the variable to a new file name to record a short match of bots around one scripted client. Only
    /// for a new file format: the files already committed stay as they are, they stand for the players' old files.</summary>
    [SkippableFact]
    public async Task Record_a_short_match_for_the_fixtures()
    {
        string? path = Environment.GetEnvironmentVariable(WriteVariable);
        Skip.If(string.IsNullOrEmpty(path), WriteVariable + " is not set");
        Require.Artwork();
        string folder = Path.Combine(Path.GetTempPath(), "ma039b-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var host = await SkirmishHost.StartAsync(new() { Size = SkirmishSize.Small, Seed = 39, StartCountdownSeconds = 3,
                TechMode = "unlocked", StartAsSpectator = false, Goals = new MissionGoals { GameLengthSeconds = 40 } });
            var (session, recorder, tap) = await Live.Join(host, new MatchRecordingLibrary(folder));
            using (session) await Live.Until(() => tap.AtEnd is not null, 300, "the match did not end", Live.Fly(session));
            recorder.Finish(MatchResult.Left);
            await recorder.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            var first = new MatchRecordingLibrary(folder).List(MA039MatchRecordingTests.Version)[^1];
            Assert.Null(first.Problem);
            File.Copy(first.Path, path!, overwrite: false);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
