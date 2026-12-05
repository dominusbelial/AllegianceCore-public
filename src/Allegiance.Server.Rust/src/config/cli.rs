use super::*;

pub(super) fn arguments(args: &[String]) -> Result<(String, Vec<(String, String)>)> {
    let mut path = "server.json".to_owned();
    let mut overrides = Vec::new();
    let mut i = 0;
    while i < args.len() {
        let a = &args[i];
        if a == "--config=" { /* Native quirk: leave the existing path alone. */
        } else if let Some(rest) = a.strip_prefix("--") {
            let (key, value) = if let Some((key, value)) = rest.split_once('=') {
                (key, value.to_owned())
            } else {
                i += 1;
                (
                    rest,
                    args.get(i)
                        .ok_or_else(|| {
                            ConfigError::arguments(format!(
                                "--{rest} needs a {}",
                                if rest == "config" { "path" } else { "value" }
                            ))
                        })?
                        .clone(),
                )
            };
            if key == "config" {
                path = value;
            } else {
                overrides.push((key.into(), value));
            }
        } else {
            return Err(ConfigError::arguments(format!(
                "unexpected positional argument '{a}'"
            )));
        }
        i += 1;
    }
    Ok((path, overrides))
}
fn integer(value: &str, key: &str) -> Result<i32> {
    value
        .trim()
        .parse::<i32>()
        .map_err(|_| ConfigError::config(format!("--{key} must be an integer, got '{value}'")))
}
fn option(value: &str, key: &str) -> Result<bool> {
    match value.trim().to_ascii_lowercase().as_str() {
        "1" | "true" | "yes" | "on" => Ok(true),
        "0" | "false" | "no" | "off" => Ok(false),
        _ => Err(ConfigError::config(format!(
            "--{key} must be 0/1 or true/false, got '{value}'"
        ))),
    }
}
fn loose_bool(value: &str) -> bool {
    !value.trim().eq_ignore_ascii_case("false")
}
pub(super) fn apply(
    config: &mut Value,
    args: &[(String, String)],
    schema: &Value,
    layers: &mut BTreeMap<String, String>,
    layer: &str,
) -> Result<()> {
    for (key, value) in args {
        let key = key.to_ascii_lowercase();
        let target = match key.as_str() {
            "identity-issuer" | "identityissuer" => {
                if config["identity"].is_null() {
                    return Err(ConfigError::config(
                        "--identity-issuer requires an identity config block",
                    ));
                }
                Some(("identity.issuer", json!(value)))
            }
            "artpath" | "art" => Some(("artPath", json!(value))),
            "staticcore" => Some(("staticCore", json!(value))),
            "port" => Some(("port", json!(integer(value, "port")?))),
            "updatespersec" | "ups" | "rate" => {
                Some(("updatesPerSecond", json!(integer(value, "updatespersec")?)))
            }
            "capture" | "capturefile" => {
                if value.trim().is_empty() {
                    return Err(ConfigError::config("--capture needs a non-empty file path"));
                }
                Some(("capturePath", json!(value)))
            }
            "verbose" | "consoleverbose" => Some(("consoleVerbose", json!(loose_bool(value)))),
            "warpreentryguard" => Some(("warpReEntryGuard", json!(loose_bool(value)))),
            "reconnect" | "reconnectgrace" | "reconnectgraceseconds" => {
                if config["reconnect"].is_null() {
                    config["reconnect"] = instantiate("ReconnectConfig", schema);
                }
                if key == "reconnect" {
                    Some(("reconnect.enabled", json!(loose_bool(value))))
                } else {
                    let n = value.trim().parse::<f64>().map_err(|_| {
                        ConfigError::config(format!(
                            "--reconnectGrace must be a number of seconds, got '{value}'"
                        ))
                    })?;
                    set(config, "reconnect.enabled", json!(true));
                    layers.insert("reconnect.enabled".into(), layer.into());
                    Some(("reconnect.graceSeconds", json!(n)))
                }
            }
            "hostprofile" | "host-profile" => {
                effective::profile(value)?;
                Some(("hostProfile", json!(value)))
            }
            "expectedplayers" | "expected-players" => {
                let n = value
                    .trim()
                    .parse::<i32>()
                    .ok()
                    .filter(|n| *n > 0)
                    .ok_or_else(|| {
                        ConfigError::config(format!(
                            "--expectedPlayers must be a positive integer, got '{value}'"
                        ))
                    })?;
                Some(("expectedPlayers", json!(n)))
            }
            _ => None,
        };
        if let Some((path, v)) = target {
            set(config, path, v);
            layers.insert(path.into(), layer.into());
            continue;
        }
        let (game_path, v) = match key.as_str() {
            "goal" | "goals" => {
                let goals = if key == "goal" {
                    let mut g = instantiate("MissionGoals", schema);
                    let (k, v) = match value.to_ascii_lowercase().as_str() {
                        "none" => ("conquestPercentage", 0),
                        "conquest" => ("conquestPercentage", 100),
                        "territory" => ("territoryPercentage", 70),
                        "kills" => ("teamKills", 20),
                        "flags" => ("flags", 10),
                        "artifacts" => ("artifacts", 10),
                        "prosperity" => ("teamMoney", 1),
                        "countdown" => ("gameLengthSeconds", 1800),
                        _ => {
                            return Err(ConfigError::config(
                                "goal must be none|conquest|territory|kills|flags|artifacts|prosperity|countdown",
                            ));
                        }
                    };
                    g[k] = json!(v);
                    g
                } else {
                    let raw = parse_lenient(value)?;
                    if raw.is_null() {
                        return Err(ConfigError::config("--goals must be a JSON object"));
                    }
                    let mut g = instantiate("MissionGoals", schema);
                    overlay(
                        &mut g,
                        &raw,
                        "MissionGoals",
                        "",
                        schema,
                        &mut BTreeMap::new(),
                    )?;
                    validate::goals(&g, "--goals")?;
                    g
                };
                ("goals", goals)
            }
            "friendly-fire" | "friendlyfire" | "allowfriendlyfire" => {
                ("allowFriendlyFire", json!(option(value, "friendly-fire")?))
            }
            "allied-viz" | "alliedviz" | "allowalliedviz" => {
                ("allowAlliedViz", json!(option(value, "allied-viz")?))
            }
            "civs" => {
                let ids = value
                    .split(',')
                    .map(|s| s.trim().parse::<i32>())
                    .collect::<std::result::Result<Vec<_>, _>>();
                let games = config["games"].as_array().ok_or_else(|| {
                    ConfigError::config("Object reference not set to an instance of an object.")
                })?;
                let ids=ids.ok().filter(|ids| games.len()==1 && ids.len()==num(&games[0],"teams",0.0) as usize && ids.iter().all(|n|(-1..=32767).contains(n)))
                    .ok_or_else(||ConfigError::config("--civs requires one comma-separated civilization ID per team (-1 = random) and one configured game"))?;
                ("civIds", json!(ids))
            }
            "civseed" | "civ-seed" => {
                let n = value
                    .trim()
                    .parse::<i32>()
                    .map_err(|_| ConfigError::config("--civ-seed requires an integer"))?;
                ("civSeed", json!(n))
            }
            "mapseed" | "map-seed" => {
                let n = integer(value, "map-seed")?;
                let has_game = config["games"]
                    .as_array()
                    .is_some_and(|gs| gs.iter().any(|g| !g["mapGen"].is_null()));
                let entries = config["showcase"]["mapRotation"]["entries"].as_array();
                if !has_game && !entries.is_some_and(|es| es.iter().any(|e| !e["mapGen"].is_null()))
                {
                    return Err(ConfigError::config(
                        "--map-seed requires a game configured with a generated map (a \"mapGen\" block with a topology type), not a file map",
                    ));
                }
                if let Some(entries) = config["showcase"]["mapRotation"]
                    .get_mut("entries")
                    .and_then(Value::as_array_mut)
                {
                    for (i, entry) in entries.iter_mut().enumerate() {
                        if !entry["mapGen"].is_null() {
                            entry["mapGen"]["seed"] = json!(n);
                            layers.insert(
                                format!("showcase.mapRotation.entries[{i}].mapGen.seed"),
                                layer.into(),
                            );
                        }
                    }
                }
                ("mapGen.seed", json!(n))
            }
            _ => continue,
        };
        let games = config["games"].as_array_mut().ok_or_else(|| {
            ConfigError::config("Object reference not set to an instance of an object.")
        })?;
        if games.is_empty() && matches!(game_path, "goals" | "allowFriendlyFire" | "allowAlliedViz")
        {
            let label = match game_path {
                "allowFriendlyFire" => "friendly-fire",
                "allowAlliedViz" => "allied-viz",
                _ => key.as_str(),
            };
            return Err(ConfigError::config(format!(
                "--{label} requires a configured game"
            )));
        }
        for (i, g) in games.iter_mut().enumerate() {
            if game_path == "mapGen.seed" && g["mapGen"].is_null() {
                continue;
            }
            set(g, game_path, v.clone());
            layers.insert(format!("games[{i}].{game_path}"), layer.into());
            if game_path == "goals" {
                g["gameLengthSeconds"] = Value::Null;
                layers.insert(format!("games[{i}].gameLengthSeconds"), layer.into());
            }
        }
    }
    Ok(())
}
