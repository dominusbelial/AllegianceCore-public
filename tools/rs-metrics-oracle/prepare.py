#!/usr/bin/env python3
"""Compile original telemetry bodies with deterministic external observations.

Only namespaces/usings and clock/runtime expressions change. No conditions,
format strings, counter arithmetic or output logic are replaced. No repo seam.
Generated files stay under obj/ and are regenerated on every build.
"""
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
OUT = Path(__file__).resolve().parent / 'obj/metrics-source'
SOURCES = [
 'src/Allegiance.Core/Profiling/TickProfiler.cs',
 'src/Allegiance.Core/Profiling/DelayHistogram.cs',
 'src/Allegiance.Core/Profiling/ThreadPoolTelemetry.cs',
 'src/Allegiance.Core/ConsoleLog.cs',
 'src/Allegiance.Server/BroadcastTelemetry.cs',
 'src/Allegiance.Server/Server.BroadcastTelemetry.cs',
 'src/Allegiance.Server/Server.SchedulingMetrics.cs',
 'src/Allegiance.Server/Server.Egress.cs',
 'src/Allegiance.Server/PodTripTelemetry.cs',
 'src/Allegiance.Server/Server.ResearchTelemetry.cs',
 'src/Allegiance.Server/StrategyReceiptJsonContext.cs',
 'src/Allegiance.Server/PlayLog.cs',
 'src/Allegiance.Server/PerPeerRateLimiter.cs',
 'src/Allegiance.Server/TrapHack.cs',
]
def main():
 OUT.mkdir(parents=True, exist_ok=True)
 for source in SOURCES:
  path = ROOT / source
  text = path.read_text()
  if path.name == 'TrapHack.cs':
   text = text[:text.index('/// <summary>P855/SIM-0809 — the server half:')]
  text = text.replace('namespace Allegiance.Core.Profiling;', 'namespace MetricsOracle.Profiling;')
  text = text.replace('using Allegiance.Core.Profiling;', 'using MetricsOracle.Profiling;')
  text = text.replace('namespace Allegiance.Server;', 'namespace MetricsOracle;')
  text = text.replace('namespace Allegiance.Core;', 'namespace MetricsOracle.Core;')
  text = text.replace('DateTimeOffset.UtcNow', 'MetricsOracle.Clock.UtcNow')
  text = text.replace('Environment.TickCount64', 'MetricsOracle.Clock.NowMs')
  text = text.replace('Environment.GetEnvironmentVariable(', 'MetricsOracle.Clock.Environment(')
  preamble = 'using Stopwatch = MetricsOracle.ScriptStopwatch;\nusing GC = MetricsOracle.Runtime;\n'
  if path.name == 'ThreadPoolTelemetry.cs': preamble += 'using ThreadPool = MetricsOracle.ScriptPool;\n'
  if path.name == 'ConsoleLog.cs': preamble += 'using Thread = MetricsOracle.ScriptThread;\n'
  if path.name == 'Server.BroadcastTelemetry.cs': preamble += 'using Allegiance.Server;\n'
  (OUT/path.name).write_text('// Generated from '+source+'; body unchanged except external observation adapters.\n'+preamble+text)
 # Exact original standalone class, with no edits inside the class body.
 source = 'src/Allegiance.Server/Server.UpdateCadence.cs'
 text = (ROOT/source).read_text().split('internal sealed class PoseAgeWindow', 1)[1]
 (OUT/'PoseAgeWindow.cs').write_text('// Original class from '+source+'\nusing System.Globalization;\nnamespace MetricsOracle;\ninternal sealed class PoseAgeWindow'+text)
 # Exact console statements extracted from their owning production methods.
 def statement(source, marker):
  text=(ROOT/source).read_text();start=text.index('Console.WriteLine', text.index(marker) if marker.startswith('private ') else 0) if marker.startswith('private ') else text.rindex('Console.WriteLine',0,text.index(marker))
  return text[start:text.index(');',start)+2]
 payload=statement('src/Allegiance.Server/Server.Broadcast.cs','[egress] window:')
 tidi=statement('src/Allegiance.Server/Server.Timescale.cs','[tidi] scale=')
 queue=statement('src/Allegiance.Server/Server.Timescale.cs','[p634-queue]')
 health=statement('src/Allegiance.Server/Server.Timescale.cs','[p646] drained=')
 wire=(ROOT/'src/Allegiance.Server/Server.Dispatch.cs').read_text().split('var t = _unsupportedLog.Ticket(from.Value);',1)[1].split('            }',1)[0]
 code='namespace MetricsOracle;\ninternal static class SourceLines {\n'
 code+='internal static void Unsupported(Allegiance.Core.Transport.ConnectionId from,int fmid,(bool Emit,long Suppressed,bool Summarize) t) {'+wire+'}\n'
 code+='static long _lastAllocatedBytes,_lastLogDrops;static int _lastGc0,_lastGc1,_lastGc2;\n'
 code+='internal static void Payload(long bytes,long packets,long enqueued,long written,int peers,double windowSecs,int g0,int g1,int g2,long alloc,long logDrops) {double perPeerBps=peers>0?enqueued/windowSecs/peers:0;'+payload+'_lastGc0=g0;_lastGc1=g1;_lastGc2=g2;_lastAllocatedBytes=alloc;_lastLogDrops=logDrops;}\n'
 code+='internal static void Tidi(double _timeScale,double cost,string _timeDilationMode) {'+tidi+'}\n'
 code+='internal static void Queue(int peers,int maxOrd,int maxStr,long maxBytes,long totalBytes,long maxAge) {if(peers==0)return;'+queue+'}\n'
 code+='static long _lastDrained,_lastDeferred,_lastWouldBlockCatches;\ninternal static void Health(int buffered,long drained,long deferred,long wbc) {if(buffered==0&&drained==0)return;'+health+'_lastDrained=drained;_lastDeferred=deferred;_lastWouldBlockCatches=wbc;}\n}\n'
 (OUT/'SourceLines.cs').write_text(code)
 text=(ROOT/'src/Allegiance.Server/Server.UpdateCadence.cs').read_text()
 method=text[text.index('    internal string TakeUpdateAgeReport'):text.index('    private void EmitUpdateAgeWindow')]
 retire=text[text.index('        if (!_viewerPoseCadence.Remove(id, out var state))'):text.index('    internal string TakeUpdateAgeReport')]
 tiers=(ROOT/'src/Allegiance.Server/Server.InterestTiers.cs').read_text().split('    private static string FormatTierAges',1)[1]
 code='using System.Globalization;\nusing Allegiance.Core.Wire;\nnamespace MetricsOracle;\npublic sealed partial class Server {\n'+method+'internal void RetireAge(Allegiance.Core.Transport.ConnectionId id) {\n'+retire+'    private static string FormatTierAges'+tiers
 (OUT/'CadenceReport.cs').write_text(code)
 def method(source,name):
  text=(ROOT/source).read_text();start=text.index(name);a=text.index('{',start);depth=1;b=a+1
  while depth:
   depth+=(text[b]=='{')-(text[b]=='}');b+=1
  return text[start:b]
 snapshot=method('src/Allegiance.Server/Server.BroadcastSnapshot.cs','private void EmitBroadcastSnapshotMetrics()')
 reconnect=method('src/Allegiance.Server/Server.ReconnectGrace.cs','private void EmitReconnectSummary()')
 fire=method('src/Allegiance.Server/Server.FireAudience.cs','internal string TakeFireAudienceReport()')
 match=method('src/Allegiance.Server/Server.Lifecycle.cs','private string MatchupDetails(Mission mission)')
 (OUT/'OwnerReports.cs').write_text('using Allegiance.Core;\nusing Allegiance.Core.Model;\nusing System.Globalization;\nusing Stopwatch=MetricsOracle.ScriptStopwatch;\nnamespace MetricsOracle;\npublic sealed partial class Server {\n'+snapshot+'\n'+reconnect+'\n'+fire+'\n'+match+'\n}')
 matchup=statement('src/Allegiance.Server/Server.Lifecycle.cs','[matchup] mission #').replace('_config.Games.IndexOf(g)','missionIndex').replace('MatchupDetails(mission)','detail')
 over=statement('src/Allegiance.Server/Server.Lobby.cs','[gameover] mission #').replace('_missions.IndexOf(mission)','missionIndex').replace('targets.Length','peers').replace('packet.Length','packetBytes').replace('MatchupDetails(mission)','detail')
 armed=statement('src/Allegiance.Server/Server.Showcase.cs','[finale] research showcase').replace('mission.ResearchEpoch','epoch').replace('request.Winner','armedBy').replace('_config.Showcase.FinaleTimeoutSeconds','timeout')
 deadline=statement('src/Allegiance.Server/Server.Showcase.cs','[finale] deadline winner').replace('result.Winner?.Id ?? GameOver.NA','winner').replace('mission.CountdownValues(result.Criterion)','values').replace('mission.ResearchEpoch','epoch').replace('finale.ArmedBy','armedBy')
 cap=statement('src/Allegiance.Server/Server.Periodic.cs','[finale] cap winner').replace('result.Winner?.Id ?? GameOver.NA','winner').replace('(result.Winner is null ? "draw" : result.Criterion)','criterion').replace('mission.CountdownValues(result.Criterion)','values').replace('now - mission.CountdownStart','elapsed')
 code='using Allegiance.Core.Wire;\nnamespace MetricsOracle;\ninternal static class OwnerLines {\n'
 code+='internal static void Matchup(int missionIndex,string detail){'+matchup+'}\n'
 code+='internal static void Over(int missionIndex,short winnerId,int peers,int packetBytes,string detail){'+over+'}\n'
 code+='internal static void Armed(string epoch,short armedBy,double deadline,int timeout){'+armed+'}\n'
 code+='internal static void Deadline(short winner,string criterion,string values,string epoch,short armedBy){'+deadline+'}\n'
 code+='internal static void Cap(short winner,string criterion,string values,double elapsed){'+cap+'}\n}\n'
 (OUT/'OwnerLines.cs').write_text(code)
 text=(ROOT/'tools/p907-scheduling-proof/LocalHostProof.cs').read_text()
 body=text[text.index('        if (!text.Contains'):text.rindex('    }')]
 (OUT/'ConsumerParsers.cs').write_text('namespace MetricsOracle;\ninternal static class ConsumerParsers {internal static void LocalHost(string input,string output,bool lan){string text=File.ReadAllText(input);'+body+'}}\n')
if __name__ == '__main__': main()
