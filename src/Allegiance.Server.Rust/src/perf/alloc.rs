//! Opt-in counting global allocator (`perf-count-alloc` cargo feature).
//!
//! Why it exists: RUST_SERVER_PLAN.md §3 asks for "the allocate/reallocate/free
//! count per stage with a counting global allocator" and per-thread allocator
//! counts across sim, builders and IO. Rust has no managed heap, so the only
//! honest source is a wrapper around the system allocator. It is **off by
//! default**: the default build compiles no `unsafe` at all (`lib.rs` keeps
//! `forbid(unsafe_code)` unless this feature is enabled), so a production
//! binary is byte-for-byte the same allocator path as before.
//!
//! Safety boundary: the whole crate's only `unsafe` is the four `GlobalAlloc`
//! forwarding calls below. Each forwards the caller's pointer/layout unchanged
//! to [`System`] — the same contract the test-local counting allocators in
//! `tests/Allegiance.Server.Rust.Tests/*_alloc.rs` already use — after one
//! relaxed atomic increment plus one thread-local `Cell` increment (no
//! allocation, no lock, no syscall of its own).
//!
//! Settling: the process (not this module) installs the allocator; tests and
//! the perf oracle install it in their crate root:
//! `#[global_allocator] static A: allegiance_server::perf::alloc::Counting = Counting;`

/// Accumulated allocator activity for one thread or the whole process.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Totals {
    pub allocs: u64,
    pub bytes: u64,
    pub reallocs: u64,
    pub deallocs: u64,
    pub freed_bytes: u64,
}

impl Totals {
    pub const ZERO: Self = Self {
        allocs: 0,
        bytes: 0,
        reallocs: 0,
        deallocs: 0,
        freed_bytes: 0,
    };

    /// Bytes outstanding right now (`bytes - freed_bytes`), saturating at zero.
    pub fn live_bytes(&self) -> u64 {
        self.bytes.saturating_sub(self.freed_bytes)
    }
}

#[cfg(not(feature = "perf-count-alloc"))]
mod absent {
    use super::Totals;

    /// Feature off: the allocator is not installed and the facts are absent.
    pub fn snapshot() -> Option<Totals> {
        None
    }

    pub fn thread() -> Option<Totals> {
        None
    }

    /// No slot is allocated; the host may call this unconditionally.
    pub fn register_thread(_label: &str) -> usize {
        usize::MAX
    }

    pub fn publish() {}

    pub fn threads() -> Vec<(String, Totals)> {
        Vec::new()
    }
}

#[cfg(not(feature = "perf-count-alloc"))]
pub use absent::{publish, register_thread, snapshot, thread, threads};

#[cfg(feature = "perf-count-alloc")]
mod counting {
    use super::Totals;
    use std::alloc::{GlobalAlloc, Layout, System};
    use std::cell::Cell;
    use std::sync::Mutex;
    use std::sync::atomic::{AtomicU64, Ordering::Relaxed};

    static ALLOCS: AtomicU64 = AtomicU64::new(0);
    static BYTES: AtomicU64 = AtomicU64::new(0);
    static REALLOCS: AtomicU64 = AtomicU64::new(0);
    static DEALLOCS: AtomicU64 = AtomicU64::new(0);
    static FREED: AtomicU64 = AtomicU64::new(0);

    thread_local! {
        /// Const-initialised: the first touch allocates nothing, so counting
        /// can never recurse into the allocator.
        static TLS: Cell<Totals> = const { Cell::new(Totals::ZERO) };
        static SLOT: Cell<usize> = const { Cell::new(usize::MAX) };
    }

    static NAMES: Mutex<Vec<String>> = Mutex::new(Vec::new());
    static PUBLISHED: Mutex<Vec<Totals>> = Mutex::new(Vec::new());

    fn add(allocs: u64, bytes: u64, reallocs: u64, deallocs: u64, freed: u64) {
        ALLOCS.fetch_add(allocs, Relaxed);
        BYTES.fetch_add(bytes, Relaxed);
        REALLOCS.fetch_add(reallocs, Relaxed);
        DEALLOCS.fetch_add(deallocs, Relaxed);
        FREED.fetch_add(freed, Relaxed);
        TLS.with(|tls| {
            let mut t = tls.get();
            t.allocs += allocs;
            t.bytes += bytes;
            t.reallocs += reallocs;
            t.deallocs += deallocs;
            t.freed_bytes += freed;
            tls.set(t);
        });
    }

    /// The opt-in counting allocator. Install it as the crate-root
    /// `#[global_allocator]` of the crate that enables `perf-count-alloc`.
    pub struct Counting;

    // SAFETY: every method forwards its pointer/layout to `System` unchanged
    // (same contract as the test-local counters) after relaxed counter
    // increments that allocate nothing and take no lock.
    unsafe impl GlobalAlloc for Counting {
        unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
            add(1, layout.size() as u64, 0, 0, 0);
            unsafe { System.alloc(layout) }
        }

        unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
            add(1, layout.size() as u64, 0, 0, 0);
            unsafe { System.alloc_zeroed(layout) }
        }

        unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, new_size: usize) -> *mut u8 {
            let grown = new_size.saturating_sub(layout.size()) as u64;
            add(0, grown, 1, 0, 0);
            unsafe { System.realloc(ptr, layout, new_size) }
        }

        unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
            add(0, 0, 0, 1, layout.size() as u64);
            unsafe { System.dealloc(ptr, layout) }
        }
    }

    pub fn snapshot() -> Option<Totals> {
        Some(Totals {
            allocs: ALLOCS.load(Relaxed),
            bytes: BYTES.load(Relaxed),
            reallocs: REALLOCS.load(Relaxed),
            deallocs: DEALLOCS.load(Relaxed),
            freed_bytes: FREED.load(Relaxed),
        })
    }

    pub fn thread() -> Option<Totals> {
        Some(TLS.with(|tls| tls.get()))
    }

    /// Give the calling thread a stable published slot (once per thread).
    pub fn register_thread(label: &str) -> usize {
        SLOT.with(|slot| {
            let current = slot.get();
            if current != usize::MAX {
                return current;
            }
            let index = {
                let mut names = NAMES.lock().unwrap_or_else(|e| e.into_inner());
                let mut published = PUBLISHED.lock().unwrap_or_else(|e| e.into_inner());
                names.push(label.to_owned());
                published.push(Totals::ZERO);
                names.len() - 1
            };
            slot.set(index);
            index
        })
    }

    /// Copy this thread's counters into its published slot (cheap, no allocation).
    pub fn publish() {
        let index = SLOT.with(|slot| slot.get());
        if index == usize::MAX {
            return;
        }
        if let Some(totals) = thread() {
            let mut published = PUBLISHED.lock().unwrap_or_else(|e| e.into_inner());
            if let Some(slot) = published.get_mut(index) {
                *slot = totals;
            }
        }
    }

    pub fn threads() -> Vec<(String, Totals)> {
        let names = NAMES.lock().unwrap_or_else(|e| e.into_inner());
        let published = PUBLISHED.lock().unwrap_or_else(|e| e.into_inner());
        names
            .iter()
            .zip(published.iter())
            .map(|(name, totals)| (name.clone(), *totals))
            .collect()
    }
}

#[cfg(feature = "perf-count-alloc")]
pub use counting::{Counting, publish, register_thread, snapshot, thread, threads};
