use super::*;

fn fail(message: impl Into<String>) -> ConfigError {
    ConfigError::config(message)
}
fn range(c: &Value, path: &str, lo: f64, hi: f64, message: &str) -> Result<()> {
    let n = num(c, path, f64::NAN);
    if !n.is_finite() || n < lo || n > hi {
        Err(fail(message))
    } else {
        Ok(())
    }
}
pub(super) fn goals(g: &Value, path: &str) -> Result<()> {
    for (k, lo, hi, suffix) in [
        (
            "conquestPercentage",
            0.0,
            100.0,
            "must be between 0 and 100 (0 disables)",
        ),
        (
            "territoryPercentage",
            0.0,
            100.0,
            "must be between 0 and 100 (100 disables)",
        ),
        (
            "teamKills",
            0.0,
            32767.0,
            "must be between 0 and 32767 (0 disables)",
        ),
        (
            "flags",
            0.0,
            100.0,
            "must be between 0 and 100 (0 disables)",
        ),
        (
            "artifacts",
            0.0,
            100.0,
            "must be between 0 and 100 (0 disables)",
        ),
        (
            "teamMoney",
            0.0,
            9.0,
            "must be finite and between 0 and 9 (0 disables)",
        ),
        (
            "gameLengthSeconds",
            0.0,
            f64::MAX,
            "must be finite and nonnegative (0 disables)",
        ),
    ] {
        range(g, k, lo, hi, &format!("{path}.{k} {suffix}"))?;
    }
    Ok(())
}
pub(super) fn resolved_goals(g: &Value, validate_map: bool) -> Result<Value> {
    let name = string(g, "name", "");
    let mut goals = g["goals"].clone();
    if goals.is_null() {
        return Err(fail(format!("game '{name}': goals must be an object")));
    }
    if let Some(n) = g["gameLengthSeconds"].as_f64() {
        if !n.is_finite() || n < 0.0 || n > f64::from(f32::MAX) {
            return Err(fail(format!(
                "game '{name}': gameLengthSeconds must be finite and nonnegative"
            )));
        }
        if num(&goals, "gameLengthSeconds", 0.0) != 0.0
            && num(&goals, "gameLengthSeconds", 0.0) != f64::from(n as f32)
        {
            return Err(fail(format!(
                "game '{name}': gameLengthSeconds conflicts with goals.gameLengthSeconds"
            )));
        }
        goals["gameLengthSeconds"] =
            serde_json::from_str(&(n as f32).to_string()).expect("finite float");
    }
    self::goals(&goals, &format!("game '{name}'.goals"))?;
    if num(&goals, "teamMoney", 0.0) != 0.0 && !bool_at(g, "allowDevelopments", true) {
        return Err(fail(format!(
            "game '{name}': prosperity requires allowDevelopments=true (Igc/igc.h:1484-1489)"
        )));
    }
    let topology = string(g, "mapGen.type", "").to_ascii_lowercase();
    if validate_map
        && num(&goals, "territoryPercentage", 100.0) != 100.0
        && (topology == "brawl"
            || (num(g, "teams", 0.0) == 2.0
                && matches!(topology.as_str(), "singlering" | "doublering")))
    {
        return Err(fail(format!(
            "game '{name}': territory requires a larger generated map (Igc/igc.h:1494-1503)"
        )));
    }
    Ok(goals)
}
pub(super) fn loaded(c: &Value) -> Result<()> {
    let p = &c["playLog"];
    if p.is_null() {
        return Err(fail("playLog must be an object"));
    }
    let path = string(p, "path", "");
    let basename = path.rsplit('/').next().unwrap_or("");
    if path.trim().is_empty()
        || basename.starts_with('.') && basename.rfind('.') == Some(0)
        || !path.to_ascii_lowercase().ends_with(".jsonl")
        || path.contains(['\0', '*', '?'])
    {
        return Err(fail("playLog.path must name a .jsonl file"));
    }
    range(
        p,
        "queueCapacity",
        1.0,
        65536.0,
        "playLog.queueCapacity must be 1..65536",
    )?;
    range(
        p,
        "maxFileBytes",
        1024.0,
        1073741824.0,
        "playLog.maxFileBytes must be 1024..1073741824",
    )?;
    if p["botNames"].as_array().is_none_or(|names| {
        names.len() > 128
            || names.iter().any(|n| {
                n.as_str().is_none_or(|s| {
                    s.trim().is_empty()
                        || s.len() > 128
                        || s == "*"
                        || s[..s.len().saturating_sub(1)].contains('*')
                })
            })
    }) {
        return Err(fail(
            "playLog.botNames requires exact names or trailing-* prefixes (not *)",
        ));
    }
    let gs = c["games"]
        .as_array()
        .ok_or_else(|| fail("Object reference not set to an instance of an object."))?;
    for g in gs {
        resolved_goals(g, c["showcase"]["mapRotation"].is_null())?;
    }
    Ok(())
}
pub(super) fn boot_before_showcase(c: &Value) -> Result<()> {
    websocket(&c["webSocket"])
}

pub(super) fn showcase(c: &Value, layers: &BTreeMap<String, String>) -> Result<()> {
    let s = &c["showcase"];
    if s.is_null() {
        return Err(fail(
            "Object reference not set to an instance of an object.",
        ));
    }
    if !matches!(string(s, "techMode", ""), "unlocked" | "research") {
        return Err(fail("showcase.techMode must be unlocked|research"));
    }
    for (k, lo, hi) in [
        ("incomeMultiplier", 1.0, 10000.0),
        ("finaleTimeoutSeconds", 1.0, 3600.0),
    ] {
        range(
            s,
            k,
            lo,
            hi,
            &format!("showcase.{k} must be finite and between {lo} and {hi}"),
        )?;
    }
    let cap = num(s, "matchCapSeconds", f64::NAN);
    if !cap.is_finite() || (cap != 0.0 && !(60.0..=86400.0).contains(&cap)) {
        return Err(fail(
            "showcase.matchCapSeconds must be finite and either 0 or between 60 and 86400",
        ));
    }
    range(
        s,
        "researchTimeScale",
        1.0,
        64.0,
        "showcase.researchTimeScale must be finite and between 1 and 64",
    )?;
    rotations(c)?;
    if string(s, "techMode", "") == "research" {
        for (section, flag, reason) in [
            ("testUnlock", "allTech", "wallet/tech grant"),
            ("testHarness", "ignoreTechGate", "purchase grant"),
        ] {
            let block = &c["liveSettings"][section];
            if bool_at(block, "enabled", false) {
                return Err(fail(format!(
                    "showcase.techMode=research conflicts with liveSettings.{section}.enabled=true ({reason})"
                )));
            }
            // Explicit-set sentinels are checked against the original file in
            // check_explicit (before resolution mutates either flag).
            if layers.contains_key(&format!("liveSettings.{section}.{flag}"))
                && bool_at(block, flag, true)
            {
                return Err(fail(format!(
                    "showcase.techMode=research conflicts with liveSettings.{section}.{flag}=true"
                )));
            }
        }
        if let Some(gs) = c["games"].as_array() {
            for g in gs {
                if !bool_at(g, "allowDevelopments", true) {
                    return Err(fail(format!(
                        "showcase.techMode=research conflicts with games[{}].allowDevelopments=false",
                        string(g, "name", "")
                    )));
                }
            }
        }
    }
    Ok(())
}
fn rotations(c: &Value) -> Result<()> {
    let rotation = &c["showcase"]["mapRotation"];
    if !rotation.is_null() {
        if !matches!(string(rotation, "mode", ""), "cycle" | "random") {
            return Err(fail("showcase.mapRotation.mode must be cycle|random"));
        }
        let entries = rotation["entries"]
            .as_array()
            .filter(|es| es.len() >= 2)
            .ok_or_else(|| fail("showcase.mapRotation.entries requires at least two entries"))?;
        if bool_at(c, "liveSettings.debugMode", false) {
            return Err(fail(
                "showcase.mapRotation requires liveSettings.debugMode=false (fixed debug topology)",
            ));
        }
        for entry in entries {
            if entry.is_null() || entry["map"].is_null() == entry["mapGen"].is_null() {
                return Err(fail(
                    "showcase.mapRotation entry requires exactly one of map or mapGen",
                ));
            }
            if let Some(name) = entry["map"].as_str()
                && (name.trim().is_empty()
                    || name.contains(['/', '\\'])
                    || name.chars().any(char::is_whitespace))
            {
                return Err(fail(
                    "showcase.mapRotation.map must be a file name without whitespace or directories",
                ));
            }
            let mg = &entry["mapGen"];
            if !mg.is_null() {
                let t = string(mg, "type", "");
                if ![
                    "SingleRing",
                    "DoubleRing",
                    "PinWheel",
                    "DiamondRing",
                    "SnowFlake",
                    "SplitBase",
                    "Brawl",
                    "BigRing",
                    "HiLo",
                    "HiHigher",
                    "Star",
                    "InsideOut",
                    "Grid",
                    "EastWest",
                    "LargeSplit",
                ]
                .iter()
                .any(|x| x.eq_ignore_ascii_case(t))
                {
                    return Err(fail(format!(
                        "showcase.mapRotation: unsupported mapGen.type '{t}'"
                    )));
                }
                if c["games"]
                    .as_array()
                    .is_some_and(|gs| gs.iter().any(|g| string(g, "homeSwap", "") != "off"))
                {
                    return Err(fail(
                        "showcase.mapRotation generated entries require games[].homeSwap=off; generated homes follow their civilization's own rules",
                    ));
                }
                if num(mg, "mapSize", 0.0) < 0.0
                    || num(mg, "mapSize", 0.0) > 1.0
                    || !(0.0..=100.0).contains(&num(mg, "he3Density", 0.0))
                {
                    return Err(fail(
                        "showcase.mapRotation mapGen: mapSize must be 0|1; he3Density must be finite in [0,100]",
                    ));
                }
                for k in [
                    "playerSectorMineableAsteroids",
                    "playerSectorSpecialAsteroids",
                    "playerSectorAsteroids",
                    "playerSectorTreasures",
                    "neutralSectorMineableAsteroids",
                    "neutralSectorSpecialAsteroids",
                    "neutralSectorAsteroids",
                    "neutralSectorTreasures",
                ] {
                    if !(0.0..=1000.0).contains(&num(mg, k, 0.0)) {
                        return Err(fail(
                            "showcase.mapRotation mapGen resource counts must be in [0,1000]",
                        ));
                    }
                }
            }
        }
    }
    let rotation = &c["showcase"]["goalRotation"];
    if !rotation.is_null() {
        for game in c["games"].as_array().into_iter().flatten() {
            if !matches!(string(rotation, "mode", ""), "cycle" | "random") {
                return Err(fail("showcase.goalRotation.mode must be cycle|random"));
            }
            let entries = rotation["entries"]
                .as_array()
                .filter(|es| es.len() >= 2)
                .ok_or_else(|| {
                    fail("showcase.goalRotation.entries requires at least two entries")
                })?;
            let enabled = |g: &Value| {
                num(g, "conquestPercentage", 0.0) != 0.0
                    || num(g, "territoryPercentage", 100.0) != 100.0
                    || [
                        "teamKills",
                        "flags",
                        "artifacts",
                        "teamMoney",
                        "gameLengthSeconds",
                    ]
                    .iter()
                    .any(|k| num(g, k, 0.0) != 0.0)
            };
            if enabled(&resolved_goals(
                game,
                c["showcase"]["mapRotation"].is_null(),
            )?) {
                return Err(fail(
                    "showcase.goalRotation conflicts with fixed goals/gameLengthSeconds",
                ));
            }
            let mut names = std::collections::BTreeSet::new();
            let mut seen = std::collections::BTreeSet::new();
            for entry in entries {
                let name = string(entry, "name", "");
                if name.is_empty()
                    || name.len() > 64
                    || !name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-')
                    || !names.insert(name)
                {
                    return Err(fail(
                        "showcase.goalRotation entry names must be unique ASCII letters/digits/hyphens (1..64)",
                    ));
                }
                if entry["goals"].is_null() {
                    return Err(fail(format!(
                        "showcase.goalRotation '{name}': goals must be an object"
                    )));
                }
                let mut g = game.clone();
                g["goals"] = entry["goals"].clone();
                let resolved = resolved_goals(&g, c["showcase"]["mapRotation"].is_null())?;
                if !enabled(&resolved) || !seen.insert(canonical(&resolved)) {
                    return Err(fail(
                        "showcase.goalRotation entries require distinct, enabled goals",
                    ));
                }
            }
        }
    }
    Ok(())
}

pub(super) fn boot_after_showcase(c: &Value) -> Result<()> {
    if !get(c, "liveSettings.autoNextMatch").is_null() {
        range(
            c,
            "liveSettings.autoNextMatch.intermissionSeconds",
            0.0,
            3600.0,
            "liveSettings.autoNextMatch.intermissionSeconds must be finite and in [0, 3600]",
        )?;
    }
    if !c["reconnect"].is_null() {
        range(
            c,
            "reconnect.graceSeconds",
            0.25,
            300.0,
            "reconnect.graceSeconds must be finite and between 0.25 and 300",
        )?;
    }
    let limits = &c["credentialGuessLimits"];
    if !limits.is_null() && bool_at(limits, "enabled", true) {
        for (k, lo, hi, finite) in [
            ("maxFailuresPerConnection", 1.0, 1000.0, false),
            ("failuresPerWindow", 1.0, 100000.0, false),
            ("windowSeconds", 1.0, 86400.0, true),
            ("baseLockoutSeconds", 0.1, 86400.0, true),
        ] {
            range(
                limits,
                k,
                lo,
                hi,
                &format!(
                    "credentialGuessLimits.{k} must be {}between {lo} and {hi}",
                    if finite { "finite and " } else { "" }
                ),
            )?;
        }
        range(
            limits,
            "maxLockoutSeconds",
            num(limits, "baseLockoutSeconds", 0.1),
            86400.0,
            "credentialGuessLimits.maxLockoutSeconds must be finite, >= baseLockoutSeconds and <= 86400",
        )?;
        range(
            limits,
            "maxTrackedAddresses",
            1.0,
            10000000.0,
            "credentialGuessLimits.maxTrackedAddresses must be between 1 and 10000000",
        )?;
    }
    if !c["discovery"].is_null() {
        if !get(c, "discovery.port").is_null() {
            range(
                c,
                "discovery.port",
                1.0,
                65535.0,
                "discovery.port must be between 1 and 65535",
            )?;
        }
        range(
            c,
            "discovery.rateLimitPerSecond",
            0.0,
            100000.0,
            "discovery.rateLimitPerSecond must be between 0 and 100000",
        )?;
    }
    if bool_at(c, "updates.enabled", false) {
        if string(c, "updates.feedUrl", "").trim().is_empty() {
            return Err(fail("updates.enabled requires updates.feedUrl"));
        }
        if string(c, "updates.publicKeyPem", "").trim().is_empty() {
            return Err(fail("updates.enabled requires updates.publicKeyPem"));
        }
    }
    range(
        c,
        "bots.civStrategyCoverageShare",
        0.0,
        0.25,
        "bots.civStrategyCoverageShare must be between 0 and 0.25",
    )?;
    for g in c["games"].as_array().into_iter().flatten() {
        for entry in g["techBitOverrides"].as_array().into_iter().flatten() {
            let side = num(entry, "side", 0.0);
            let bit = num(entry, "bit", 0.0);
            let name = string(g, "name", "");
            if !(0.0..6.0).contains(&side) {
                return Err(fail(format!(
                    "game '{name}': techBitOverrides side {side} must be 0..5"
                )));
            }
            if !(0.0..400.0).contains(&bit) {
                return Err(fail(format!(
                    "game '{name}': techBitOverrides bit {bit} must be 0..399"
                )));
            }
        }
        for path in [
            "treasure.playerSectorTreasureRate",
            "treasure.neutralSectorTreasureRate",
        ] {
            if !(0.0..=f64::from(1.0f32 / 60.0f32)).contains(&num(g, path, 0.0)) {
                return Err(fail(
                    "Treasure rates must be finite and between 0 and 1/60 per second.",
                ));
            }
        }
    }
    Ok(())
}
// URI handling is deliberately limited to the ASCII DNS/IP forms we can
// validate without a second dependency stack. Non-ASCII configured endpoints
// are refused by name until IDNA behavior is ported by the transport owner.
fn authority(value: &str) -> Option<(&str, &str, Option<u16>)> {
    let (scheme, rest) = value.split_once("://")?;
    let auth = rest.split(['/', '?', '#']).next()?;
    if auth.is_empty() || auth.contains('@') {
        return None;
    }
    let (host, port) = if let Some(after) = auth.strip_prefix('[') {
        let end = after.find(']')?;
        let tail = &after[end + 1..];
        (
            &after[..end],
            if tail.is_empty() {
                None
            } else {
                Some(tail.strip_prefix(':')?.parse::<u16>().ok()?)
            },
        )
    } else if let Some((host, p)) = auth.rsplit_once(':') {
        (host, Some(p.parse::<u16>().ok()?))
    } else {
        (auth, None)
    };
    if host.is_empty()
        || host
            .chars()
            .any(|c| c.is_control() || c.is_whitespace() || matches!(c, '<' | '>' | '\\'))
    {
        return None;
    }
    Some((scheme, host, port))
}
fn loopback(host: &str) -> bool {
    host.eq_ignore_ascii_case("localhost")
        || host
            .parse::<std::net::IpAddr>()
            .is_ok_and(|p| p.is_loopback())
}
fn public_url(value: &str) -> Result<()> {
    let invalid = || {
        fail(
            "Expected a public wss listing endpoint (trusted configuration also permits ws loopback) (Parameter 'route')",
        )
    };
    let (scheme, host, port) = authority(value).ok_or_else(invalid)?;
    if value.trim() != value
        || value.len() > 2048
        || value.contains(['#', '\\'])
        || value.chars().any(char::is_control)
        || port == Some(0)
        || !(scheme.eq_ignore_ascii_case("wss")
            || scheme.eq_ignore_ascii_case("ws") && loopback(host))
    {
        return Err(invalid());
    }
    if !host.is_ascii() {
        return Err(fail(
            "webSocket.publicUrl: non-ASCII/IDNA host resolution is not implemented",
        ));
    }
    let host = host.trim_end_matches('.');
    if host.parse::<std::net::IpAddr>().is_err()
        && (host.len() > 253
            || host.split('.').any(|label| {
                label.is_empty()
                    || label.len() > 63
                    || label.starts_with('-')
                    || label.ends_with('-')
                    || !label
                        .bytes()
                        .all(|c| c.is_ascii_alphanumeric() || c == b'-')
            }))
    {
        return Err(fail(
            "Expected a valid public listing host or trusted configuration host (Parameter 'route')",
        ));
    }
    Ok(())
}
fn websocket(ws: &Value) -> Result<()> {
    if ws.is_null() {
        return Err(fail(
            "Object reference not set to an instance of an object.",
        ));
    }
    if !bool_at(ws, "enabled", false) {
        return Ok(());
    }
    if let Some(value) = ws["publicUrl"].as_str().filter(|s| !s.is_empty()) {
        public_url(value)?;
    }

    if string(ws, "bindAddress", "")
        .parse::<std::net::IpAddr>()
        .is_err()
    {
        return Err(fail("webSocket.bindAddress must be an IP address"));
    }
    let path = string(ws, "path", "");
    if path.len() < 2
        || path.len() > 128
        || !path.starts_with('/')
        || !path
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'/' | b'-' | b'_'))
    {
        return Err(fail("webSocket.path must be a simple absolute path"));
    }
    let origins = ws["allowedOrigins"]
        .as_array()
        .filter(|a| !a.is_empty() && a.len() <= 64)
        .ok_or_else(|| fail("webSocket.allowedOrigins is required (1–64 origins)"))?;
    for origin in origins {
        let s = origin.as_str().unwrap_or("");
        let parsed = authority(s);
        let valid = parsed.is_some_and(|(scheme, host, port)| {
            let origin_only = s
                .split_once("://")
                .is_some_and(|(_, rest)| !rest.contains(['/', '?', '#']));
            let canonical_scheme = scheme == "https"
                || scheme == "http"
                    && bool_at(ws, "allowLoopbackDevelopment", false)
                    && loopback(host);
            let default_port =
                (scheme == "https" && port == Some(443)) || (scheme == "http" && port == Some(80));
            origin_only && canonical_scheme && !default_port && host == host.to_ascii_lowercase()
        });
        if !valid {
            return Err(fail(
                "webSocket.allowedOrigins requires canonical HTTPS origins (HTTP loopback only for development)",
            ));
        }
    }

    if ws["knownProxies"].as_array().is_none_or(|ps| {
        ps.len() > 64
            || ps.iter().any(|p| {
                p.as_str()
                    .unwrap_or("")
                    .parse::<std::net::IpAddr>()
                    .is_err()
            })
    }) {
        return Err(fail(
            "webSocket.knownProxies must contain explicit proxy IP addresses",
        ));
    }
    for k in [
        "maxConnections",
        "maxConnectionsPerIp",
        "maxPendingHandshakes",
        "handshakeAttemptsPerWindow",
        "handshakeAttemptsPerIpPerWindow",
        "maxTrackedSources",
        "maxFragments",
        "maxQueuedEntries",
    ] {
        if num(ws, k, 0.0) <= 0.0 {
            return Err(fail("webSocket limits must be positive"));
        }
    }
    for k in [
        "handshakeWindowSeconds",
        "handshakeTimeoutSeconds",
        "authenticationTimeoutSeconds",
        "fragmentProgressTimeoutSeconds",
        "messageTimeoutSeconds",
        "idleTimeoutSeconds",
        "maxGuaranteedAgeSeconds",
        "sendTimeoutSeconds",
    ] {
        if !(0.0..=3600.0).contains(&num(ws, k, 0.0)) || num(ws, k, 0.0) == 0.0 {
            return Err(fail("webSocket deadlines must be finite and in (0, 3600]"));
        }
    }
    if !(8192.0..=16384.0).contains(&num(ws, "preLogonMaxMessageBytes", 0.0))
        || !(1.0..=33554432.0).contains(&num(ws, "maxQueuedBytes", 0.0))
    {
        return Err(fail(
            "webSocket pre-logon cap must be 8–16 KiB and queue cap 1–32 MiB",
        ));
    }
    Ok(())
}
