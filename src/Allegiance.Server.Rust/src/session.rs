//! Session-plane state machines of the game server.
//!
//! RS-H34 owns the logon / ping / leave admission path
//! (`src/Allegiance.Server/Server.Dispatch.cs` LOGONREQ, PING and LOGOFF
//! handlers plus `ReleasePeer`). Later sessions add their own submodules here;
//! this file only declares them.

pub mod logon;

pub mod join;

pub mod team;

pub mod social;

pub mod flight;

pub mod resume;
