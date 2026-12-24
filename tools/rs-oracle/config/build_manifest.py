#!/usr/bin/env python3
"""Inventory every frozen config ledger row; runtime support must be promoted by its owner.
The DTO schema is generated separately by the C# oracle, never from this inventory.
"""
import csv
import json
from pathlib import Path
ROOT = Path(__file__).resolve().parents[3]
HERE = Path(__file__).resolve().parent
PREFIX = {
 'ServerConfig':'', 'GameConfig':'games[]', 'ShowcaseConfig':'showcase', 'BotsConfig':'bots',
 'MissionGoals':'games[].goals','TreasureParameters':'games[].treasure','ZombieModeConfig':'games[].zombieMode','HumansVsAiConfig':'games[].humansVsAi','MapGenConfig':'games[].mapGen',
 'LobbyConfig':'lobby','LiveSettingsConfig':'liveSettings','AutoNextMatchConfig':'liveSettings.autoNextMatch',
 'TestHarnessConfig':'liveSettings.testHarness','TestUnlockConfig':'liveSettings.testUnlock',
 'AdminCheatsConfig':'liveSettings.adminCheats','TransportConfig':'transport','BroadcastConfig':'broadcast',
 'ProfilerConfig':'profiler','SimConfig':'sim','ReceiveConfig':'receive','DiscoveryConfig':'discovery',
 'ReconnectConfig':'reconnect','CredentialGuessLimitsConfig':'credentialGuessLimits','UpdatesConfig':'updates',
 'WebSocketConfig':'webSocket','PlayLogConfig':'playLog','ServerIdentityConfig':'identity','JournalConfig':'journal','BattleLogConfig':'battleLog',
 'TechBitOverrideConfig':'games[].techBitOverrides[]','GoalRotationConfig':'showcase.goalRotation',
 'GoalRotationEntry':'showcase.goalRotation.entries[]','MapRotationConfig':'showcase.mapRotation',
 'MapRotationEntry':'showcase.mapRotation.entries[]',
}
ALIASES = {
 'art':'artPath','artpath':'artPath','staticcore':'staticCore','port':'port','ups':'updatesPerSecond',
 'updatespersec':'updatesPerSecond','rate':'updatesPerSecond','capture':'capturePath','capturefile':'capturePath',
 'consoleverbose':'consoleVerbose','verbose':'consoleVerbose','warpreentryguard':'warpReEntryGuard',
 'reconnect':'reconnect.enabled','reconnectgrace':'reconnect.graceSeconds','reconnectgraceseconds':'reconnect.graceSeconds',
 'hostprofile':'hostProfile','host-profile':'hostProfile','expectedplayers':'expectedPlayers','expected-players':'expectedPlayers',
 'identity-issuer':'identity.issuer','identityissuer':'identity.issuer','goal':'games[].goals','goals':'games[].goals',
 'civs':'games[].civIds','civseed':'games[].civSeed','civ-seed':'games[].civSeed','mapseed':'games[].mapGen.seed','map-seed':'games[].mapGen.seed',
 **{k:'games[].allowFriendlyFire' for k in ['friendly-fire','friendlyfire','allowfriendlyfire']},
 **{k:'games[].allowAlliedViz' for k in ['allied-viz','alliedviz','allowalliedviz']},
}
def ledger_rows():
 with (ROOT/'docs/plans/rust-server/ledger/config.csv').open(newline='') as source:
  return list(csv.DictReader(source))

def property_path(owner, name):
 return '.'.join(filter(None,[PREFIX[owner],name[0].lower()+name[1:]]))

def build():
 rows=ledger_rows()
 result=[]
 inert={'ALLEGIANCE_HD_PACK_PATH','ALLEGIANCE_NATIVE_SRC_PATH','ALLEGIANCE_SKY_PACK_PATH'}
 bindings=json.loads((HERE/'bindings.json').read_text())
 supported=json.loads((HERE/'supported.json').read_text())
 ids=[row['owner_class']+'.'+row['name'] for row in rows]
 assert len(ids)==len(set(ids)), 'duplicate ledger ids'
 assert not supported.keys()-set(ids), f'unknown supported ids: {supported.keys()-set(ids)}'
 assert all(isinstance(cite,str) and cite.strip() for cite in supported.values()), 'supported ids require consumer citations'
 for row in rows:
  owner,name=row['owner_class'],row['name']
  if owner=='environment':path='environment.'+name
  elif owner=='Program':path='arguments.config'
  elif owner=='ServerConfig.ApplyCli':path=ALIASES[name.removeprefix('--')]
  else:path=property_path(owner,name)
  sensitive=any(s in name.lower() for s in ['password','secret','moderatoraccounts','publickeypem','enrollmentfile'])
  result.append(dict(id=owner+'.'+name,kind=row['kind'],path=path,status='inert' if name in inert else 'supported' if owner=='Program' or owner+'.'+name in supported else 'refused-at-startup',
                     activation='switch' if owner=='environment' and name in {'ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS','ALLEGIANCE_BENCHMARK_METRICS','ALLEGIANCE_BOTS_CIV_STRATEGY','ALLEGIANCE_BROADCAST_ENCODE_ONCE','ALLEGIANCE_BROADCAST_FIRE_AUDIENCE_CULL','ALLEGIANCE_BROADCAST_GUNFIRE_BATCH','ALLEGIANCE_BROADCAST_PARALLEL_BUILD','ALLEGIANCE_BROADCAST_PENDING_STREAM_INDEX','ALLEGIANCE_BROADCAST_SHIP_STATUS_CHANGE_GATE','ALLEGIANCE_BROADCAST_SNAPSHOT','ALLEGIANCE_BROADCAST_TELEMETRY','ALLEGIANCE_BROADCAST_TIERS','ALLEGIANCE_RECEIVE_DECOUPLE','ALLEGIANCE_SIM_NATIVE_BROADCAST_ORDER','ALLEGIANCE_SIM_NATIVE_GOTOPLAN','ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT'} else 'value',
                     sensitive=sensitive,source=row['source'],consumer=row['behaviour_owner'] or row['owning_rs_h'],
                     reason='client/reference asset locator; not consumed by dedicated server' if name in inert else
                     'shared CLI grammar is implemented' if owner=='Program' else
                     'runtime consumer: '+supported[owner+'.'+name] if owner+'.'+name in supported else
                     'resolution is implemented; backend consumer is not implemented in RS-H17',
                     **({'effectivePaths':bindings.get(name,[])} if owner=='environment' else {})))
 return dict(schemaVersion=1,ledgerRows=len(rows),oracleSha='85ec8623',settings=result)
if __name__=='__main__':
 (HERE/'manifest.v1.json').write_text(json.dumps(build(),indent=2,ensure_ascii=False)+'\n')
