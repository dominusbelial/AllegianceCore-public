//! RS-H71 — budget instrumentation for the Rust server: tick and stage scopes,
//! work counters, per-thread CPU and allocation, whole-window process/cgroup
//! facts, player-seconds, queue depths and pose ages.
//!
//! C# oracle (read only): `src/Allegiance.Core/Profiling/TickProfiler.cs`
//! (`Enter`/`EnterTick`/`EndTick`/`Report` at :224-347,:451-548), the `TickWork`
//! stopwatch and `Step` buckets (`src/Allegiance.Server/Server.Lifecycle.cs:1796`,
//! :2174-2202), `SimPass` (:100 of `Server.Broadcast.cs`) and the rig budget in
//! `docs/plans/RUST_SERVER_PLAN.md` §3. Native source has no per-tick profiler;
//! this plane is C# port policy, so every boundary below cites the C# method.
//!
//! Contract with the process (wired by a later session; never by this module):
//! the single tick owner calls [`window::Perf::begin_tick`], enters
//! [`window::Perf::stage`] scopes around the stages it owns, feeds counters and
//! queue/pose observations, and calls [`window::Perf::end_tick`] at the pass
//! boundary. No clock, file, timer or console is touched by a tick; the host
//! passes a [`crate::service::metrics::Clock`] sample and drains
//! [`crate::service::metrics::Output`] between windows.
//!
//! Zero-cost disabled path (proved in `tests/Allegiance.Server.Rust.Tests/perf.rs`):
//! every entry point is one `enabled` check, a disabled stage scope is a null
//! interior, and neither the clock sampler nor the allocator counter is read.
//!
//! Allocation counting is a **counting global allocator behind the opt-in
//! `perf-count-alloc` cargo feature** ([`alloc`]); the default build has no
//! unsafe shim at all (`#![cfg_attr(not(feature = "perf-count-alloc"),
//! forbid(unsafe_code))]` in `lib.rs`).
//!
//! Fields C# has that Rust cannot produce (named here, reported instead):
//! managed GC generations/pause/heap in `[gcprof]` (`TickProfiler.cs:509-514`)
//! do not exist in Rust; collection fields print `0`, `pause`/`worstPause`
//! print `0.0`, `heapAfterGc` reports process `VmRSS`, and `alloc` reports the
//! counting allocator's window delta (`absent` when the feature is off). See
//! [`window::FIELD_MAP`].

pub mod alloc;
pub mod counters;
pub mod linux;
pub mod samples;
pub mod scope;
pub mod window;
