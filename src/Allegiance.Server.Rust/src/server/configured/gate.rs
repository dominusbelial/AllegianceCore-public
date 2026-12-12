//! Conditional activation follows the production owning subsystem, rather
//! than treating nonzero defaults inside a disabled subsystem as active.
//! C# Server.Lifecycle.cs:87-96,175-190,241-250; Server.PlayLog.cs:24-38;
//! ServerConfig.cs:478-487. Unsupported active modes still fail before bind.
use super::*;
use serde_json::Value;

pub fn refused(config: &ResolvedConfig) -> Vec<String> {
    let manifest: Value =
        serde_json::from_str(crate::config::MANIFEST).expect("reviewed config inventory");
    config
        .refused_settings()
        .into_iter()
        .filter(|id| {
            let row = manifest["settings"]
                .as_array()
                .unwrap()
                .iter()
                .find(|r| r["id"] == *id)
                .unwrap();
            let p = row["path"].as_str().unwrap();
            let v = &config.values;
            // C# never opens a disabled journal, play log or profiler. Their
            // numeric/path defaults do not activate the containing service.
            if (p == "journal" || p.starts_with("journal."))
                && p != "journal.enabled"
                && !config.effective["journal.enabled"]
                    .as_bool()
                    .unwrap_or(false)
            {
                return false;
            }
            if (p == "playLog" || p.starts_with("playLog."))
                && p != "playLog.enabled"
                && !flag(v, "playLog.enabled", false)
            {
                return false;
            }
            if (p == "profiler" || p.starts_with("profiler."))
                && p != "profiler.enabled"
                && p != "profiler.broadcastBudget"
                && !config.effective["profiler.enabled"]
                    .as_bool()
                    .unwrap_or(false)
                && !config.effective["profiler.broadcastBudget"]
                    .as_bool()
                    .unwrap_or(false)
            {
                return false;
            }
            if p == "bots.civStrategyCoverageShare" && !flag(v, "bots.civStrategy", false) {
                return false;
            }
            // These are authored showcase-preset policies (P930), not ordinary
            // native game deadlines. Do not promote their unsupported preset mode.
            if ["showcase.finaleTimeoutSeconds", "showcase.matchCapSeconds"].contains(&p)
                && text(v, "showcase.techMode", "unlocked") == "unlocked"
                && v["showcase"]["goalRotation"].is_null()
                && v["games"]
                    .as_array()
                    .is_none_or(|a| a.iter().all(|g| !flag(g, "skirmishPreset", false)))
            {
                return false;
            }
            if p == "transport.poolWorkers"
                && config.effective["transport.mode"] == "thread-per-peer"
            {
                return false;
            }
            if p == "broadcast.maxDegreeOfParallelism"
                && !config.effective["broadcast.parallelBuild"]
                    .as_bool()
                    .unwrap_or(false)
            {
                return false;
            }
            true
        })
        .collect()
}

/// Supported container modes are bounded by their composed host consumers.
/// Every rejection names the original ServerConfig path, never a fallback.
pub fn validate(config: &ResolvedConfig) -> Result<(), StartupError> {
    let v = &config.values;
    let reject = |path: &str, why: &str| {
        Err(StartupError(format!(
            "unsupported setting {path}: refused at startup ({why})"
        )))
    };
    if text(v, "showcase.techMode", "unlocked") != "unlocked" {
        return reject(
            "ServerConfig.Showcase.TechMode",
            "live selected-plan startup is not composed",
        );
    }
    for path in ["showcase.incomeMultiplier", "showcase.researchTimeScale"] {
        if number(v, path, 1.) != 1. {
            return reject(
                &format!("ServerConfig.{path}"),
                "only native economy/research pacing is composed",
            );
        }
    }
    // H60's ordinary process uses immutable capture and shared encodings. The
    // alternate synchronous encoder remains uncomposed, even though H17 can
    // resolve it. The supported true values select the actual H60 pipeline.
    if !config.effective["broadcast.immutableSnapshot"]
        .as_bool()
        .unwrap_or(true)
    {
        return reject(
            "ServerConfig.Broadcast.ImmutableSnapshot",
            "the synchronous output pipeline is not composed",
        );
    }
    if !config.effective["broadcast.encodeOnce"]
        .as_bool()
        .unwrap_or(true)
    {
        return reject(
            "ServerConfig.Broadcast.EncodeOnce",
            "the unshared encoding path is not composed",
        );
    }
    // This owner is serial. Default sizing resolves small games to serial;
    // requesting a parallel build must not be accepted and ignored.
    if config.effective["broadcast.parallelBuild"]
        .as_bool()
        .unwrap_or(false)
    {
        return reject(
            "ServerConfig.Broadcast.ParallelBuild",
            "parallel process builders are not composed",
        );
    }
    if config.effective["transport.mode"].as_str() == Some("pool") {
        return reject(
            "ServerConfig.Transport.Mode",
            "the process currently owns one serial socket drain",
        );
    }
    if v["games"]
        .as_array()
        .is_some_and(|a| a.len() as f64 > number(v, "maxGames", 99.))
    {
        return reject(
            "ServerConfig.MaxGames",
            "configured mission count exceeds the allowed capacity",
        );
    }
    if v["games"].as_array().is_some_and(|a| a.len() > 1) {
        return reject(
            "ServerConfig.Games",
            "one canonical configured mission is currently supported",
        );
    }
    for g in v["games"].as_array().into_iter().flatten() {
        if number(g, "goals.territoryPercentage", 100.) != 100. {
            return reject(
                "ServerConfig.Games.Goals.TerritoryPercentage",
                "simulation finale continuation is not composed",
            );
        }
        if !g["mapGen"].is_null() {
            return reject(
                "ServerConfig.Games.MapGen",
                "ordinary generated-world admission is not certified",
            );
        }
        if text(g, "homeSwap", "off") != "off" || text(g, "civRotation", "off") != "off" {
            return reject(
                if text(g, "homeSwap", "off") != "off" {
                    "ServerConfig.Games.HomeSwap"
                } else {
                    "ServerConfig.Games.CivRotation"
                },
                "varying-configuration rotation belongs to the finale continuation",
            );
        }
        if flag(g, "autoRestart", false) {
            return reject(
                "ServerConfig.Games.AutoRestart",
                "automatic match continuation is not composed",
            );
        }
    }
    Ok(())
}
