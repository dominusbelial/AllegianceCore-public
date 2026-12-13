//! RS-H69 process composition. The tick thread owns sessions; IO owns sockets.
//!
//! C# ownership: Program.cs:17-48, Server.Lifecycle.cs:65-301,918-1088,
//! 2861-2945. Native serial loop: FedSrv/FedSrv.CPP:4237-4254,8245-8278.
//! An explicit process fixture substitutes cold world inputs, never a transport
//! or a client. Unsupported runtime settings retain H17's startup refusal.

pub mod bootstrap;
pub mod briefing;
pub mod claimed;
pub mod configured;
pub mod credentials;
mod finale_fixture;
mod io;
mod lifecycle;
mod listing;
pub mod live;
pub mod lobby;
pub mod matchplay;
pub mod output;
pub mod process;
pub mod services;
pub mod session_projection;
pub mod world;

pub use bootstrap::{Bootstrap, Settings, StartupError};
pub use lifecycle::Signals;
pub use process::run;

/// Program.cs:32-37: apply/recover before configuration loads a core or map.
/// A failed stage is logged by H68 and the previous build continues.
pub fn apply_at_startup() -> std::io::Result<()> {
    let executable = std::env::current_exe()?;
    let root = executable
        .parent()
        .ok_or_else(|| std::io::Error::other("executable has no application directory"))?;
    let mut lines = Vec::new();
    crate::service::update_apply::apply_pending_at_startup(root, &mut lines);
    for line in lines {
        println!("{line}");
    }
    Ok(())
}
