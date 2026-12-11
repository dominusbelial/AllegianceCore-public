"""Reviewed accountability groups, not implementation or acceptance claims.

Only the initial proposal uses these file/member selectors. Strict check.py
requires an explicit declaration in manifest.v1.json.gz; adding a method under
an already owned file never inherits ownership automatically.
"""
from pathlib import Path
import re

RUST = 'src/Allegiance.Server.Rust/src/'
GROUPS = {}


def group(key, session, module, reason):
    GROUPS[key] = dict(session=session, module=RUST + module, disposition='owned', reason=reason)


for key, session, module, reason in [
    ('config', 'RS-H17', 'config.rs', 'Operator schema, precedence, validation and explicit activation/refusal accountability.'),
    ('igc', 'RS-H18', 'data/igc.rs', 'Binary core records, bounded readers and table scalar layout.'),
    ('catalog', 'RS-H19', 'data/catalog.rs', 'Core catalogs, cross references, lookup and research plan inputs.'),
    ('geometry', 'RS-H20', 'data/cvh.rs', 'Physics geometry, hull support, landing bays and weapon hardpoints.'),
    ('file-map', 'RS-H21', 'data/file_map.rs', 'Authored map assembly, homes and world bootstrap.'),
    ('topology', 'RS-H22', 'data/topology.rs', 'Generated topology and seeded map stream.'),
    ('population', 'RS-H23', 'data/population.rs', 'Map resource/objective population and mission RNG consumption.'),
    ('world', 'RS-H24', 'world/arena.rs', 'Serial ownership, ordered registries, incarnation and ID lifecycle.'),
    ('tcp-read', 'RS-H25', 'transport/tcp_read.rs', 'TCP admission, framing, source leases and read deadlines.'),
    ('ingress', 'RS-H26', 'net/ingress.rs', 'Ordered admission/drain, predecode, reservation and carry-over.'),
    ('writer', 'RS-H27', 'net/writer.rs', 'Transport writer, publication completion and mux delivery.'),
    ('udp-frame', 'RS-H28', 'net/udp_frame.rs', 'ADU2 handshake, records, fragmentation and reassembly.'),
    ('udp-schedule', 'RS-H29', 'net/udp_schedule.rs', 'UDP retry, ACK, traversal, fallback and scheduling.'),
    ('ws-upgrade', 'RS-H30', 'net/ws_upgrade.rs', 'WebSocket upgrade, Origin, proxy and source admission.'),
    ('ws-peer', 'RS-H31', 'net/ws_peer.rs', 'WebSocket framing, fragment limits and queued output.'),
    ('directory', 'RS-H32', 'service/directory.rs', 'LAN discovery and directory listing lifecycle.'),
    ('identity', 'RS-H33', 'service/identity.rs', 'Enrollment, identity claims, callsign cache and token trust.'),
    ('logon', 'RS-H34', 'session/logon.rs', 'Logon/version/name/file-list admission, ping and logoff.'),
    ('motion', 'RS-H35', 'sim/motion.rs', 'Ship kinematics, scalar orientation and movement law.'),
    ('stages', 'RS-H36', 'sim/stages.rs', 'Sector stage order, callback placement, time and TiDi.'),
    ('broadphase', 'RS-H37', 'collision/broadphase.rs', 'Collider formation, category predicates and ordered pairs.'),
    ('narrowphase', 'RS-H38', 'collision/narrowphase.rs', 'Continuous sphere/hull collision and hit geometry.'),
    ('contacts', 'RS-H39', 'collision/contacts.rs', 'Ordered contact resolution, separation and collision queues.'),
    ('equipment', 'RS-H40', 'sim/equipment.rs', 'Mounting, hull/part state, ammunition, fuel, shield and energy.'),
    ('fire', 'RS-H41', 'sim/fire.rs', 'Weapon fire, projectile contact, damage and credit.'),
    ('expendable', 'RS-H42', 'sim/expendable.rs', 'Missile, mine, probe, chaff and secondary blast rules.'),
    ('dock', 'RS-H43', 'sim/dock.rs', 'Dock/undock, carrier, passenger/turret, ejection and rescue.'),
    ('transit', 'RS-H44', 'sim/transit.rs', 'Warp/ripcord authorization, routing and transfer.'),
    ('orders', 'RS-H45', 'sim/orders.rs', 'Command slots, navigation, aiming and flight AI.'),
    ('jobs-econ', 'RS-H46A', 'sim/jobs_econ.rs', 'Miner/constructor work and construction callbacks.'),
    ('jobs-support', 'RS-H46B', 'sim/jobs_support.rs', 'NPC support, repair, resupply and chatter.'),
    ('treasure', 'RS-H47', 'sim/treasure.rs', 'Treasure motion, scans, pickup, drops, flags and artifacts.'),
    ('economy', 'RS-H48', 'rules/economy.rs', 'Wallets, donations, income and bucket debits.'),
    ('production', 'RS-H49', 'data/research.rs', 'Research/production selection, loadouts and successor upgrades.'),
    ('visibility', 'RS-H50', 'visibility.rs', 'Per-side sight, discovery latches and scanner knowledge.'),
    ('loss', 'RS-H51', 'rules/loss.rs', 'Death, ejection, score, lives and base loss/capture aftermath.'),
    ('match', 'RS-H52', 'rules/matchplay.rs', 'Countdown, victory predicates, ties, game-over and score views.'),
    ('rotation', 'RS-H52B', 'rules/rotation.rs', 'Match retirement, restart and civilization, home, goal and map rotation.'),
    ('join', 'RS-H53', 'session/join.rs', 'Mission join, roster, side admission and quick-play ordering.'),
    ('team', 'RS-H54', 'session/team/mod.rs', 'Teams, alliances, leadership, ownership and mission parameters.'),
    ('social', 'RS-H55', 'session/social.rs', 'Chat, moderation, ballots, ready/start and command relays.'),
    ('flight', 'RS-H56', 'session/flight.rs', 'Flight/equipment/order ingress validation and dispatch receipts.'),
    ('resume', 'RS-H57', 'session/resume.rs', 'Reconnect grace, retained seat and voluntary side departure.'),
    ('showcase', 'RS-H58', 'rules/showcase.rs', 'Showcase/research/debug presets, LAN end and finale policy.'),
    ('strategy', 'RS-H59', 'rules/strategy.rs', 'Civ portfolio, execution plans and coverage telemetry.'),
    ('publisher', 'RS-H60', 'broadcast.rs', 'Frozen publication, leases, pooling and post-publish order.'),
    ('exports', 'RS-H61', 'broadcast/export.rs', 'Identity/static exports, ship status and audience refresh.'),
    ('poses', 'RS-H62', 'broadcast/pose.rs', 'Ranked poses, cadence, own/mate/turret streams and interest tiers.'),
    ('events', 'RS-H63', 'broadcast/events.rs', 'Combat/status/periodic output and reliable source dependencies.'),
    ('lobby', 'RS-H64', 'service/results.rs', 'Lobby claims, ready/completion, results and HTTP side effects.'),
    ('admin', 'RS-H65', 'service/admin.rs', 'Console, admin authorization, skills, signals and graceful drain.'),
    ('metrics', 'RS-H66', 'service/metrics.rs', 'Capture, counters, CSV/JSONL/text formatting and unchanged parsers.'),
    ('update', 'RS-H67', 'service/update_stage.rs', 'Signed update discovery, verification and staging permission.'),
    ('apply', 'RS-H68', 'service/update_apply.rs', 'Startup staged-update application and recovery.'),
    ('process', 'RS-H69', 'server.rs', 'Host composition accountability; assignment does not claim working process reachability.'),
    ('live', 'RS-H69D', 'server/live.rs', 'Cross-system live graph composition and host callbacks; kernel owners remain separate.'),
]:
    group(key, session, module, reason)

for key, reason in {
    'render-only': 'Client rendering, texture/image authoring or decorative asset processing; dedicated Rust server retains physics readers only (plan section 1).',
    'core-authoring': 'Offline text core import/export and developer asset tooling; dedicated runtime reads binary IGC, existing C# authoring tools are retained.',
    'oracle-only': 'C# test/record/replay instrumentation, test seams and generated serialization metadata; retained oracle/tool infrastructure, not a dedicated game rule.',
    'embedded-host': 'Embedded desktop/Android LAN/skirmish hosting API is retained in C# by RUST_SERVER_PLAN.md section 1; dedicated server remains in scope.',
    'client-transport': 'Client-side WebSocket queue/endpoint implementation is retained unchanged; server WS is assigned to RS-H30/RS-H31.',
}.items():
    GROUPS[key] = dict(session='RS-H69B', module='', disposition='excluded', reason=reason)

# Exact C# file names. Mixed large partials also receive member-level routing.
SERVER = {
    'BotsConfig': 'config', 'BroadcastPool': 'publisher', 'BroadcastSnapshot': 'publisher',
    'BroadcastTelemetry': 'metrics', 'CivIdsJsonConverter': 'config', 'CredentialGuessGuard': 'logon',
    'CrossSideSweepCache': 'exports', 'DiscoveryResponder': 'directory', 'DiscoveryLatch': 'visibility',
    'GoalRotationConfig': 'rotation', 'HomeAssignments': 'file-map', 'InboundJournal.Externals': 'oracle-only',
    'InboundJournal': 'oracle-only', 'InboundPacket': 'ingress', 'InboundTrace': 'ingress',
    'LobbyHeartbeat': 'lobby', 'MapRotationConfig': 'rotation', 'MatchCivilizations': 'rotation',
    'PerPeerRateLimiter': 'social', 'PlayLog': 'metrics', 'PlayerGameProvisioning': 'lobby',
    'PlayerScore': 'loss', 'PlayerWallet': 'economy', 'PodTripTelemetry': 'metrics', 'PoolSizing': 'config',
    'PooledPosePacket': 'poses', 'Program': 'process', 'AssemblyInfo': 'oracle-only',
    'RegisteredCallsignCache': 'identity', 'Server.AdminCheats': 'admin', 'Server.Broadcast': 'exports',
    'Server.BroadcastBuffers': 'publisher', 'Server.BroadcastSnapshot': 'publisher',
    'Server.BroadcastTelemetry': 'metrics', 'Server.BroadcastTestSeams': 'oracle-only',
    'Server.Callbacks': 'live', 'Server.CivCoverage': 'strategy', 'Server.CivStrategy': 'strategy',
    'Server.CollisionRoster': 'broadphase', 'Server.Combat': 'loss', 'Server.CommandRelay': 'social',
    'Server.ConfigOracle': 'oracle-only', 'Server.Console': 'admin', 'Server.CredentialLimits': 'logon',
    'Server.Dispatch': 'flight', 'Server.DispatchParity': 'oracle-only', 'Server.Docking': 'dock',
    'Server.Economy': 'economy', 'Server.Egress': 'metrics', 'Server.FireAudience': 'events',
    'Server.GunfireBatch': 'events', 'Server.Identity': 'identity', 'Server.InterestTiers': 'poses',
    'Server.LanHost': 'embedded-host', 'Server.LastBase': 'showcase', 'Server.Lifecycle': 'process',
    'Server.Lobby': 'join', 'Server.MissionCookies': 'world', 'Server.MissionParams': 'team',
    'Server.Moderation': 'social', 'Server.NativeBroadcastOrder': 'events', 'Server.NativeOwnership': 'team',
    'Server.Periodic': 'match', 'Server.PlayLog': 'metrics', 'Server.PlayerActivity': 'metrics',
    'Server.Privileges': 'social', 'Server.ProbeNotifications': 'events', 'Server.Provisioning': 'lobby',
    'Server.QuickPlay': 'join', 'Server.RankedPose': 'poses', 'Server.ReconnectGrace': 'resume',
    'Server.Replay': 'oracle-only', 'Server.Research': 'production', 'Server.ResearchTelemetry': 'strategy',
    'Server.SchedulingMetrics': 'metrics', 'Server.ShipCommands': 'flight', 'Server.ShipStatusGate': 'exports',
    'Server.ShipWarnings': 'events', 'Server.Showcase': 'showcase', 'Server.SideDeparture': 'resume',
    'Server.SideIntegrity': 'team', 'Server.Skills': 'admin', 'Server.Spectate': 'admin',
    'Server.Squads': 'team', 'Server.StaticMaps': 'catalog', 'Server.TeamCiv': 'team',
    'Server.TeammateScratch': 'poses', 'Server.TickHashes': 'oracle-only', 'Server.Timescale': 'stages',
    'Server.Treasure': 'treasure', 'Server.Update': 'update', 'Server.UpdateCadence': 'poses',
    'Server.WorldRetirement': 'rotation', 'Server': 'process', 'ServerConfig': 'config',
    'ServerConfigArguments': 'config', 'ServerHost': 'ingress', 'ServerJsonContext': 'oracle-only',
    'ShipUpdateRanking': 'poses', 'SimConfig': 'config', 'StandaloneCharacterIds': 'logon',
    'StrategyReceiptJsonContext': 'oracle-only', 'WebSocketAdmission': 'ws-upgrade',
    'WebSocketConfig': 'ws-upgrade', 'WebSocketSendQueue': 'ws-peer',
    'WebSocketServerTransport': 'ws-peer', 'WebSocketTransportFactory': 'ws-upgrade', 'TrapHack': 'flight',
}

CORE = {
    'ConsoleLog': 'metrics', 'ExternalPaths': 'config', 'FileListCrc': 'logon',
    'HdPack': 'render-only', 'MeshyPack': 'render-only', 'IgcFile': 'igc', 'IgcObjectType': 'igc',
    'IgcReader': 'igc', 'IgcRecord': 'igc', 'InFlightPartRules': 'equipment',
    'LobbyProtocol': 'directory', 'ProcessLifetime': 'admin', 'TreasureMountPicker': 'treasure',
    'AlephConeHitTest': 'transit', 'AlephExit': 'transit', 'Bucket': 'economy',
    'CrossRefValidator': 'catalog', 'DevelopmentLogic': 'production', 'DockStation': 'dock',
    'GlobalAttributeSet': 'economy', 'Mission.Countdown': 'match', 'Mission.FileMap': 'population',
    'Mission.GoalObjects': 'population', 'Mission.LastBase': 'match', 'Mission.Lifetime': 'world',
    'Mission.Lookup': 'world', 'Mission.Registry': 'world', 'Mission.ShipLosses': 'loss',
    'Mission.StationKills': 'loss', 'Mission.StationVictory': 'match', 'Mission.TechOverrides': 'production',
    'Mission.Treasure': 'treasure', 'Mission': 'stages', 'MissionGoals': 'match',
    'MissionMap': 'file-map', 'PendingBallot': 'social', 'ResearchPlan': 'catalog',
    'ResearchSettings': 'production', 'ResearchTree': 'production', 'ResolvedWarp': 'transit',
    'Sector.Pickables': 'treasure', 'Sector.Scratch': 'stages', 'Sector.TickOrder': 'contacts',
    'Sector.TrainingVisibility': 'oracle-only', 'Sector': 'stages', 'Side': 'economy',
    'SidePalette': 'render-only', 'SideSpec': 'file-map', 'SkillTelemetry': 'metrics',
    'StaticCore': 'catalog', 'StaticCoreCache': 'catalog', 'SuccessorUpgrade': 'production',
    'TechBitOverrides': 'production', 'TechTreeBitMask': 'catalog', 'TreasureParameters': 'treasure',
    'TreasurePickupGrid': 'treasure', 'WarpDestinationResolver': 'transit',
    'Asteroid': 'jobs-econ', 'AttachLeashSteer': 'orders', 'BlastDamage': 'fire',
    'BuildingEffect': 'jobs-econ', 'Buoy': 'orders', 'CallbackText': 'jobs-support',
    'Chaff': 'expendable', 'ClusterSite': 'stages', 'ClusterWarnings': 'events',
    'ConstructionPhase': 'jobs-econ', 'ControlData': 'motion', 'DamageResult': 'fire',
    'DamageTrack': 'fire', 'DamageTrackClock': 'fire', 'DockApproach': 'dock',
    'DroneChatterCue': 'jobs-support', 'EquipmentTarget': 'production', 'Explosion': 'fire',
    'ExplosionType': 'fire', 'FreeHardware': 'production', 'HitSource': 'fire',
    'IIgcSite': 'stages', 'IOrdnance': 'expendable', 'IgcEnums': 'igc', 'IgcMarkers': 'igc',
    'IgcTime': 'stages', 'LeadSolver': 'orders', 'Mine': 'expendable', 'Missile': 'expendable',
    'MissileIntercept': 'expendable', 'Model': 'world', 'MountedPart': 'equipment',
    'NativeGotoPlan': 'orders', 'NativeSkyMath': 'render-only', 'NavMath': 'orders',
    'NotificationCue': 'events', 'NullIgcSite': 'stages', 'Orientation': 'motion',
    'PodReturnNavigation': 'orders', 'Probe': 'expendable', 'Projectile': 'fire',
    'ProjectileDrawRadius': 'events', 'RecordingIgcSite': 'oracle-only', 'RipcordRules': 'transit',
    'Ship.CommandPlan': 'orders', 'Ship.CommandSlots': 'orders', 'Ship.Equipment': 'equipment',
    'Ship.NativeGotoPlan': 'orders', 'Ship.NpcUpdates': 'jobs-econ', 'Ship.SideDeparture': 'resume',
    'Ship.TickOrder': 'stages', 'Ship.WarpNavigation': 'transit', 'Ship': 'live',
    'ShipControlState': 'motion', 'ShipDetection': 'visibility', 'ShipDodgeLaw': 'orders',
    'ShipKinematics': 'motion', 'ShipWarningMask': 'events', 'SideVisibilityState': 'visibility',
    'Station': 'loss', 'ThingSite': 'world', 'TimeDilationController': 'stages',
    'Treasure': 'treasure', 'TreasureMotion': 'treasure', 'VisibilityMath': 'visibility',
    'Weapon': 'fire', 'WeaponReadyCue': 'equipment',
}

HANDLERS = {}
for _owner, _names in {
    'logon': 'LogonRequest Logoff Ping ReqPingData',
    'join': 'PositionReq PositionAck',
    'team': 'AutoAccept ChangeAlliance ChangeTeamCiv DelPositionReq ForceTeamReady LockLobby LockSides MissionParamsMsg RandomizeTeams SetMissionOwner SetTeamInfo SetTeamLeader SideInactive',
    'social': 'ChatBuoy ChatMessage PlayerReady StartGame Vote',
    'flight': 'ActiveTurretUpdate InactiveTurretUpdate ShipUpdate ViewClusterRequest OrderChange SetWingId HighlightCluster',
    'economy': 'AutoDonate BucketDonate PlayerDonate RequestMoney',
    'production': 'BuyLoadoutRequest',
    'dock': 'BoardShip Docked PromoteRequest',
    'equipment': 'DropPart Reload SwapPart',
    'treasure': 'TreasureAck',
    'transit': 'RipcordRequest',
    'expendable': 'FireExpendableRequest FireMissile',
    'loss': 'Suicide',
    'resume': 'QuitMission QuitSide',
    'showcase': 'ShowcaseFinaleRequest',
}.items():
    HANDLERS.update(dict.fromkeys(_names.split(), _owner))


def proposal(entry):
    path, name = entry['path'], entry['name']
    stem = Path(path).stem
    if entry['kind'] == 'wire-handler':
        return HANDLERS[name]
    if '/Allegiance.Server/' in path:
        key = SERVER[stem]  # Unknown files deliberately have no default.
    elif '/Wire/' in path:
        key = 'wire'  # Replaced with the exact codec family by check.py.
    elif '/Rendering/' in path or '/Visual/' in path:
        key = 'render-only'
    elif '/StaticCoreText/' in path:
        key = 'core-authoring'
    elif '/Determinism/' in path:
        key = 'oracle-only'
    elif '/Audio/' in path:
        key = 'jobs-support'  # Chatter/voice IDs are observable gameplay output.
    elif '/Data/' in path:
        key = 'igc' if stem.startswith(('Data', 'NativeAsteroid')) else 'geometry' if stem in ('MdlFile', 'DirectXMeshFile') else 'render-only'
    elif '/Strategy/' in path:
        key = 'strategy'
    elif '/MapGen/' in path:
        key = 'population' if stem == 'MapGenContext' else 'render-only' if stem == 'GeneratedMapArt' else 'topology'
    elif '/Identity/' in path:
        key = 'identity'
    elif '/Discovery/' in path:
        key = 'directory'
    elif '/Profiling/' in path:
        key = 'metrics'
    elif '/Content/' in path:
        key = 'geometry' if stem in ('HullModelResolver', 'ModelOrientationOverrides') else 'catalog'
    elif '/Transport/' in path:
        key = ('client-transport' if stem.startswith('WebSocket') else
               'udp-frame' if stem in ('UdpTransport', 'UdpTransport.Records') else
               'udp-schedule' if stem.startswith(('UdpTransport.', 'Nat', 'Stun', 'Dual')) else
               'tcp-read' if stem in ('TcpTransport', 'SourceAddressBudget') else
               'metrics' if any(s in stem for s in ('Telemetry', 'Counters', 'Diagnostics', 'Accounting')) else 'writer')
    elif '/Collision/' in path:
        key = ('geometry' if any(s in stem for s in ('Cvh', 'Hull', 'Bay', 'Muzzle', 'HitShape')) else
               'broadphase' if stem in ('BroadPhase', 'Collider') else
               'contacts' if stem in ('Separate', 'CollisionQueue', 'CollisionEvent') else
               'motion' if stem == 'Vector3' else 'narrowphase')
    else:
        key = CORE[stem]
    # Responsibilities within large mixed C# partials. Exact proposals become
    # explicit rows in the manifest; these patterns are never strict fallbacks.
    if stem in ('Ship', 'Server.ShipCommands', 'ServerHost', 'Server.Combat', 'Server.Broadcast', 'Sector', 'Mission'):
        for pattern, candidate in [
            (r'treasure|flag|artifact|pickup', 'treasure'),
            (r'ripcord|warp|teleport', 'transit'),
            (r'rescue|dock|undock|board|turret|passenger|relaunch', 'dock'),
            (r'loadout|buy|purchase|successor|research|development|bucket|upgrade', 'production'),
            (r'donat|wallet|payday|income|money', 'economy'),
            (r'cloak|shield|mount|ammo|fuel|energy|part', 'equipment'),
            (r'mine|builder|construct|ore', 'jobs-econ'),
            (r'repair|chatter|resupply|wingman', 'jobs-support'),
            (r'missile|probe|chaff|expendable', 'expendable'),
            (r'damage|projectile|weapon|blast|fire', 'fire'),
            (r'kill|death|eject|loss|score|capture', 'loss'),
            (r'visibility|scanner|seen|discovery', 'visibility'),
            (r'pose|heavyupdate|lightupdate|interest|cadence', 'poses'),
            (r'export|shipstatus|playerinfo', 'exports'),
            (r'command|goto|steer|aim|dodge|navigate', 'orders'),
            (r'collid|collision|bounce|separat', 'contacts'),
            (r'kinematic|position|orientation|velocity|motion', 'motion'),
        ]:
            if re.search(pattern, name, re.I):
                key = candidate
                break
    return key
