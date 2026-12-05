use super::*;

pub(super) fn profile(value: &str) -> Result<bool> {
    match value.trim().to_ascii_lowercase().as_str() {
        "dedicated" | "server" | "default" => Ok(false),
        "shared" | "skirmish" | "training" | "single-player" | "singleplayer" => Ok(true),
        _ => Err(ConfigError::config(format!(
            "unknown hostProfile '{value}' (expected 'dedicated' or 'shared'); set it in server.json hostProfile or $ALLEGIANCE_HOST_PROFILE"
        ))),
    }
}
fn strict_flag(configured: bool, environment: Option<&str>, name: &str) -> Result<bool> {
    match environment
        .map(str::trim)
        .map(str::to_ascii_lowercase)
        .as_deref()
    {
        None | Some("") => Ok(configured),
        Some("1" | "true") => Ok(true),
        Some("0" | "false") => Ok(false),
        _ => Err(ConfigError::config(format!(
            "{name} must be 0/1 or false/true"
        ))),
    }
}
fn positive(
    c: &Value,
    path: &str,
    default: i64,
    e: &BTreeMap<String, String>,
    name: &str,
    zero: bool,
) -> i64 {
    let valid = |n: &i64| if zero { *n >= 0 } else { *n > 0 };
    env(e, name)
        .and_then(|s| s.trim().parse::<i32>().ok())
        .map(i64::from)
        .filter(valid)
        .or_else(|| get(c, path).as_i64().filter(valid))
        .unwrap_or(default)
}
pub(super) fn resolve(
    c: &mut Value,
    inputs: &Inputs,
    schema: &Value,
    layers: &BTreeMap<String, String>,
) -> Result<BTreeMap<String, Value>> {
    let e = &inputs.environment;
    if c["bots"].is_null() {
        return Err(ConfigError::config(
            "Object reference not set to an instance of an object.",
        ));
    }
    for (name, path, allowed, error) in [
        (
            "ALLEGIANCE_BOTS_CIV_STRATEGY",
            "bots.civStrategy",
            false,
            "ALLEGIANCE_BOTS_CIV_STRATEGY must be 0/1, false/true or off/on",
        ),
        (
            "ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS",
            "alwaysRefuseDuplicateLogons",
            true,
            "ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS must be a boolean",
        ),
    ] {
        if let Some(s) = env(e, name).filter(|s| !s.trim().is_empty()) {
            let b = match s.trim().to_ascii_lowercase().as_str() {
                "1" | "true" | "on" => true,
                "0" | "false" | "off" => false,
                "yes" if allowed => true,
                "no" if allowed => false,
                _ => return Err(ConfigError::config(error)),
            };
            set(c, path, json!(b));
        }
    }
    if let Some(v) = env(e, "ALLEGIANCE_MINIMUM_CLIENT_VERSION").filter(|s| !s.trim().is_empty()) {
        c["minimumClientVersion"] = json!(v.trim());
    }
    validate::boot_before_showcase(c)?;
    validate::showcase(c, layers)?;
    if string(c, "showcase.techMode", "") == "research" {
        if c["liveSettings"].is_null() {
            c["liveSettings"] = instantiate("LiveSettingsConfig", schema);
        }
        for (section, kind, flag) in [
            ("testUnlock", "TestUnlockConfig", "allTech"),
            ("testHarness", "TestHarnessConfig", "ignoreTechGate"),
        ] {
            if c["liveSettings"][section].is_null() {
                c["liveSettings"][section] = instantiate(kind, schema);
            }
            c["liveSettings"][section][flag] = json!(false);
        }
    }
    let mut r = BTreeMap::new();
    let tiers = strict_flag(
        bool_at(c, "broadcast.interestTiers", false),
        env(e, "ALLEGIANCE_BROADCAST_TIERS"),
        "ALLEGIANCE_BROADCAST_TIERS",
    )?;
    let snapshot = strict_flag(
        bool_at(c, "broadcast.immutableSnapshot", true),
        env(e, "ALLEGIANCE_BROADCAST_SNAPSHOT"),
        "ALLEGIANCE_BROADCAST_SNAPSHOT",
    )? || tiers;
    let once = strict_flag(
        bool_at(c, "broadcast.encodeOnce", true) && snapshot,
        env(e, "ALLEGIANCE_BROADCAST_ENCODE_ONCE"),
        "ALLEGIANCE_BROADCAST_ENCODE_ONCE",
    )?;
    if once && !snapshot {
        return Err(ConfigError::config(
            "broadcast.encodeOnce requires broadcast.immutableSnapshot",
        ));
    }
    for (p, b) in [
        ("broadcast.interestTiers", tiers),
        ("broadcast.immutableSnapshot", snapshot),
        ("broadcast.encodeOnce", once || tiers),
    ] {
        r.insert(p.into(), json!(b));
    }
    for (p, name, d) in [
        (
            "broadcast.pendingStreamIndex",
            "ALLEGIANCE_BROADCAST_PENDING_STREAM_INDEX",
            false,
        ),
        (
            "broadcast.shipStatusChangeGate",
            "ALLEGIANCE_BROADCAST_SHIP_STATUS_CHANGE_GATE",
            true,
        ),
        (
            "broadcast.gunfireBatch",
            "ALLEGIANCE_BROADCAST_GUNFIRE_BATCH",
            true,
        ),
        (
            "broadcast.fireAudienceCull",
            "ALLEGIANCE_BROADCAST_FIRE_AUDIENCE_CULL",
            false,
        ),
        (
            "sim.nativeBroadcastOrder",
            "ALLEGIANCE_SIM_NATIVE_BROADCAST_ORDER",
            false,
        ),
    ] {
        r.insert(
            p.into(),
            json!(strict_flag(bool_at(c, p, d), env(e, name), name)?),
        );
    }
    if c["sim"].is_null() {
        return Err(ConfigError::config(
            "Object reference not set to an instance of an object.",
        ));
    }
    let ups = num(c, "updatesPerSecond", 20.0).max(1.0);
    let floor = num(c, "broadcast.minUpdateHz", 2.0);
    if !floor.is_finite() || floor < 0.0 {
        return Err(ConfigError::config(
            "broadcast.minUpdateHz must be finite and non-negative (0 disables the floor)",
        ));
    }
    let floor = floor.min(ups);
    let tier1 = num(c, "broadcast.tier1Hz", 5.0);
    let tier2 = num(c, "broadcast.tier2Hz", 2.0);
    let engagement = num(c, "broadcast.engagementRange", 1500.0);
    let mid = num(c, "broadcast.midDistanceRange", 6000.0);
    let epsilon = num(c, "broadcast.promotionEpsilon", 200.0);
    if !tier1.is_finite()
        || tier1 <= 0.0
        || !tier2.is_finite()
        || tier2 <= 0.0
        || !engagement.is_finite()
        || engagement <= 0.0
        || !mid.is_finite()
        || mid < engagement
        || !epsilon.is_finite()
        || epsilon < 0.0
    {
        return Err(ConfigError::config(
            "broadcast tier rates must be finite and positive; midDistanceRange must be >= engagementRange > 0; promotionEpsilon must be finite and >= 0",
        ));
    }
    let tier2 = tier2.max(floor).min(ups);
    let tier1 = tier1.max(tier2).min(ups);
    for (p, v) in [
        ("minUpdateHz", floor),
        ("tier1Hz", tier1),
        ("tier2Hz", tier2),
        ("engagementRange", engagement),
        ("midDistanceRange", mid),
    ] {
        r.insert(format!("broadcast.{p}"), json!(v));
    }
    if !matches!(string(c, "sim.crowdingPenalty", ""), "native" | "off") {
        return Err(ConfigError::config(
            "sim.crowdingPenalty must be native|off",
        ));
    }
    validate::boot_after_showcase(c)?;
    let ncpu = inputs.cpus.max(1) as i64;
    let shared = profile(
        env(e, "ALLEGIANCE_HOST_PROFILE")
            .filter(|s| !s.trim().is_empty())
            .unwrap_or_else(|| {
                get(c, "hostProfile")
                    .as_str()
                    .filter(|s| !s.trim().is_empty())
                    .unwrap_or("dedicated")
            }),
    )?;
    let players =
        if let Some(s) = env(e, "ALLEGIANCE_EXPECTED_PLAYERS").filter(|s| !s.trim().is_empty()) {
            s.trim()
                .parse::<i32>()
                .ok()
                .filter(|n| *n > 0)
                .map(i64::from)
                .ok_or_else(|| {
                    ConfigError::config(format!(
                        "ALLEGIANCE_EXPECTED_PLAYERS must be a positive integer, got '{s}'"
                    ))
                })?
        } else if num(c, "expectedPlayers", 0.0) > 0.0 {
            num(c, "expectedPlayers", 0.0) as i64
        } else {
            c["games"].as_array().map_or(0, |gs| {
                gs.iter()
                    .map(|g| {
                        num(g, "teams", 0.0).max(0.0) as i64
                            * num(g, "maxPlayersPerTeam", 0.0).max(0.0) as i64
                    })
                    .sum()
            })
        }
        .clamp(1, 4096);
    let reserve = if !shared {
        0
    } else {
        match ncpu {
            1..=2 => 1,
            3..=4 => 2,
            5..=8 => 3,
            9..=16 => 4,
            _ => 6,
        }
    };
    let budget = (ncpu - reserve).max(1);
    let mut build_workers = if players >= if shared { 48 } else { 20 } {
        ((players + 15) / 16).clamp(1, (budget - 1).max(1))
    } else {
        1
    };
    let sizing_parallel = build_workers > 1;
    if !sizing_parallel {
        build_workers = 1;
    }
    let sizing_pool = players >= if shared { 48 } else { 12 };
    let transport_workers = if sizing_pool {
        ((players + 3) / 4).clamp(1, budget)
    } else {
        0
    };
    let mut parallel = get(c, "broadcast.parallelBuild")
        .as_bool()
        .unwrap_or(num(c, "broadcast.maxDegreeOfParallelism", 0.0) > 0.0 || sizing_parallel);
    if let Some(s) = env(e, "ALLEGIANCE_BROADCAST_PARALLEL_BUILD").filter(|s| !s.is_empty()) {
        parallel = !matches!(s, "0" | "false" | "off");
    }
    let default_workers = if parallel && build_workers > 1 {
        build_workers
    } else {
        ncpu.max(2) - 1
    };
    let max_parallel = positive(
        c,
        "broadcast.maxDegreeOfParallelism",
        default_workers,
        e,
        "ALLEGIANCE_BROADCAST_MAX_PARALLELISM",
        false,
    )
    .clamp(1, (ncpu.max(2) - 1).max(1));
    r.insert("broadcast.parallelBuild".into(), json!(parallel));
    r.insert(
        "broadcast.maxDegreeOfParallelism".into(),
        json!(max_parallel),
    );
    let mode = env(e, "ALLEGIANCE_TRANSPORT_MODE")
        .filter(|s| !s.is_empty())
        .unwrap_or_else(|| {
            get(c, "transport.mode")
                .as_str()
                .filter(|s| !s.is_empty())
                .unwrap_or(if sizing_pool {
                    "pool"
                } else {
                    "thread-per-peer"
                })
        });
    let pool = match mode.trim().to_ascii_lowercase().as_str() {
        "pool" | "workerpool" | "default" => true,
        "thread-per-peer" | "threadperpeer" | "thread" | "tpp" => false,
        _ => {
            return Err(ConfigError::config(format!(
                "unknown transport.mode '{mode}' (expected 'thread-per-peer' or 'pool'); set it in server.json transport.mode or $ALLEGIANCE_TRANSPORT_MODE"
            )));
        }
    };
    r.insert(
        "transport.mode".into(),
        json!(if pool { "pool" } else { "thread-per-peer" }),
    );
    r.insert(
        "transport.poolWorkers".into(),
        json!(positive(
            c,
            "transport.poolWorkers",
            if pool && transport_workers > 0 {
                transport_workers
            } else {
                ncpu
            },
            e,
            "ALLEGIANCE_TRANSPORT_POOL_WORKERS",
            false
        )),
    );
    for (p, name, d, zero) in [
        ("humanGraceSeconds", "HUMAN_GRACE_SECONDS", 60, false),
        ("maxConnections", "MAX_CONNECTIONS", 1024, false),
        ("maxConnectionsPerIp", "MAX_PER_IP", 64, false),
        ("maxPendingHandshake", "MAX_PENDING_HANDSHAKE", 256, false),
        ("maxFrameBytes", "MAX_FRAME_BYTES", 65536, false),
        (
            "dataFrameReadTimeoutSeconds",
            "DATA_FRAME_TIMEOUT_SECONDS",
            30,
            false,
        ),
        (
            "dataLinkIdleTimeoutSeconds",
            "IDLE_TIMEOUT_SECONDS",
            30,
            false,
        ),
        (
            "preLogonTimeoutSeconds",
            "PRELOGON_TIMEOUT_SECONDS",
            60,
            true,
        ),
    ] {
        r.insert(
            format!("transport.{p}"),
            json!(positive(
                c,
                &format!("transport.{p}"),
                d,
                e,
                &format!("ALLEGIANCE_TRANSPORT_{name}"),
                zero
            )),
        );
    }
    let reliable = env(e, "ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT")
        .filter(|s| !s.is_empty())
        .map_or_else(
            || bool_at(c, "transport.reliableOneShot", false),
            |s| matches!(s, "1" | "true" | "TRUE"),
        );
    r.insert("transport.reliableOneShot".into(), json!(reliable));
    let native_chat = env(e, "ALLEGIANCE_TRANSPORT_CHAT_BUDGET_PROFILE")
        .filter(|s| !s.is_empty())
        .unwrap_or(string(c, "transport.chatBudgetProfile", "dedicated"))
        .eq_ignore_ascii_case("native");
    for (p, n, d) in [
        ("chatBudgetMax", "MAX", if native_chat { 100 } else { 1000 }),
        ("chatBudgetCost", "COST", 20),
        (
            "chatBudgetRefillPerTick",
            "REFILL",
            if native_chat { 1 } else { 5 },
        ),
    ] {
        r.insert(
            format!("transport.{p}"),
            json!(positive(
                c,
                &format!("transport.{p}"),
                d,
                e,
                &format!("ALLEGIANCE_TRANSPORT_CHAT_BUDGET_{n}"),
                false
            )),
        );
    }
    let model = env(e, "ALLEGIANCE_SHIP_UPDATE_MODEL")
        .filter(|s| !s.is_empty())
        .unwrap_or_else(|| {
            get(c, "broadcast.shipUpdateModel")
                .as_str()
                .filter(|s| !s.is_empty())
                .unwrap_or("native")
        });
    let model = match model.trim().to_ascii_lowercase().as_str() {
        "native" | "nat" | "default" => "native",
        "port" | "ports" => "port",
        _ => {
            return Err(ConfigError::config(format!(
                "unknown broadcast.shipUpdateModel '{model}' (expected 'port' or 'native'); set it in server.json broadcast.shipUpdateModel or $ALLEGIANCE_SHIP_UPDATE_MODEL"
            )));
        }
    };
    r.insert("broadcast.shipUpdateModel".into(), json!(model));
    r.insert(
        "hostProfile".into(),
        json!(if shared { "shared" } else { "dedicated" }),
    );
    r.insert("expectedPlayers".into(), json!(players));
    r.insert("sizing.cores".into(), json!(ncpu));
    r.insert("sizing.reservedCores".into(), json!(reserve));
    let native_goto = env(e, "ALLEGIANCE_SIM_NATIVE_GOTOPLAN")
        .filter(|s| !s.trim().is_empty())
        .map_or_else(
            || bool_at(c, "sim.nativeGotoPlan", true),
            |s| {
                !matches!(
                    s.trim().to_ascii_lowercase().as_str(),
                    "0" | "false" | "off"
                )
            },
        );
    r.insert("sim.nativeGotoPlan".into(), json!(native_goto));
    r.insert(
        "liveSettings.timeScale".into(),
        json!(num(c, "liveSettings.timeScale", 1.0).clamp(0.1, 1.0)),
    );
    r.insert(
        "liveSettings.lifepodEnduranceSeconds".into(),
        if !get(c, "liveSettings.lifepodEnduranceSeconds").is_null() {
            get(c, "liveSettings.lifepodEnduranceSeconds").clone()
        } else if bool_at(c, "liveSettings.debugMode", false) {
            json!(1800)
        } else {
            Value::Null
        },
    );
    let version = get(c, "minimumClientVersion")
        .as_str()
        .filter(|s| !s.trim().is_empty())
        .or_else(|| {
            get(c, "lobby.minimumClientVersion")
                .as_str()
                .filter(|s| !s.trim().is_empty())
        });
    r.insert(
        "minimumClientVersion".into(),
        version.map_or(Value::Null, |s| json!(s.trim())),
    );
    let decouple = env(e, "ALLEGIANCE_RECEIVE_DECOUPLE")
        .filter(|s| !s.trim().is_empty())
        .map_or_else(
            || bool_at(c, "receive.decouple", false),
            |s| s == "1" || s.eq_ignore_ascii_case("true"),
        );
    r.insert("receive.decouple".into(), json!(decouple));
    let mut journal = bool_at(c, "journal.enabled", false);
    let mut journal_path = get(c, "journal.path").as_str();
    if let Some(s) = env(e, "ALLEGIANCE_INBOUND_JOURNAL").filter(|s| !s.trim().is_empty()) {
        match s {
            "0" | "false" | "off" => {
                journal = false;
                journal_path = None;
            }
            "1" | "true" | "on" => {
                journal = true;
                journal_path = None;
            }
            _ => {
                journal = true;
                journal_path = Some(s);
            }
        }
    }
    r.insert("journal.enabled".into(), json!(journal));
    r.insert(
        "journal.path".into(),
        json!(
            journal_path
                .filter(|s| !s.trim().is_empty())
                .unwrap_or("inbound-journal.alj")
        ),
    );
    let mut enabled = bool_at(c, "profiler.enabled", false)
        || env(e, "ALLEGIANCE_BENCHMARK_METRICS") == Some("1");
    let mut csv = get(c, "profiler.csvPath").clone();
    if let Some(s) = env(e, "ALLEGIANCE_TICK_PROFILER").filter(|s| !s.is_empty()) {
        match s {
            "0" | "false" | "off" => enabled = false,
            "1" | "true" | "on" => {
                enabled = true;
                csv = Value::Null;
            }
            _ => {
                enabled = true;
                csv = json!(s);
            }
        }
    }
    let interval = positive(
        c,
        "profiler.reportIntervalSeconds",
        5,
        e,
        "ALLEGIANCE_TICK_PROFILER_INTERVAL",
        false,
    );
    let slow = env(e, "ALLEGIANCE_SLOW_TICK_MS")
        .and_then(|s| s.replace(',', "").trim().parse::<f64>().ok())
        .filter(|n| *n > 0.0);
    for (p, v) in [
        ("profiler.enabled", json!(enabled)),
        ("profiler.csvPath", csv),
        ("profiler.reportIntervalSeconds", json!(interval)),
        (
            "profiler.slowTickCapture",
            json!(slow.is_some() || bool_at(c, "profiler.slowTickCapture", false)),
        ),
        (
            "profiler.slowTickMs",
            json!(slow.unwrap_or(num(c, "profiler.slowTickMs", 250.0))),
        ),
    ] {
        r.insert(p.into(), v);
    }
    r.insert(
        "profiler.broadcastBudget".into(),
        json!(strict_flag(
            bool_at(c, "profiler.broadcastBudget", false),
            env(e, "ALLEGIANCE_BROADCAST_TELEMETRY"),
            "ALLEGIANCE_BROADCAST_TELEMETRY"
        )?),
    );
    let protocol = env(e, "ALLEGIANCE_TRANSPORT_PROTOCOL")
        .filter(|s| !s.trim().is_empty())
        .unwrap_or(string(c, "transport.protocol", "tcp"))
        .trim()
        .to_ascii_lowercase();
    if !matches!(protocol.as_str(), "tcp" | "udp") {
        return Err(ConfigError::config("transport.protocol must be tcp or udp"));
    }
    r.insert("transport.protocol".into(), json!(protocol));
    let udp = if let Some(s) = env(e, "ALLEGIANCE_TRANSPORT_UDP_PORT").filter(|s| !s.is_empty()) {
        s.trim()
            .parse::<u16>()
            .map_err(|_| ConfigError::config("invalid transport UDP port"))?
    } else {
        num(c, "transport.udpPort", 0.0) as u16
    };
    r.insert("transport.udpPort".into(), json!(udp));
    r.insert(
        "discovery".into(),
        if c["discovery"].is_null() {
            instantiate("DiscoveryConfig", schema)
        } else {
            c["discovery"].clone()
        },
    );
    r.insert(
        "credentialGuessLimits".into(),
        if c["credentialGuessLimits"].is_null() {
            instantiate("CredentialGuessLimitsConfig", schema)
        } else {
            c["credentialGuessLimits"].clone()
        },
    );
    if let Some(games) = c["games"].as_array() {
        for (i, g) in games.iter().enumerate() {
            r.insert(
                format!("games[{i}].resolvedGoals"),
                validate::resolved_goals(g, c["showcase"]["mapRotation"].is_null())?,
            );
        }
    }
    Ok(r)
}
