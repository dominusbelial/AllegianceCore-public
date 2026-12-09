//! FedSrv.CPP:2749-2798,4662-4665; TrapHack.cs's explicit soft refusal policy.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TrapKind {
    Log,
    Boot,
    BootNoPlayer,
}
#[derive(Clone, Copy, Debug)]
pub struct Trap {
    pub kind: TrapKind,
    pub check: &'static str,
    pub native_site: &'static str,
}
impl Trap {
    pub const fn boot(check: &'static str, native_site: &'static str) -> Self {
        Self {
            kind: TrapKind::Boot,
            check,
            native_site,
        }
    }
    pub const fn unknown() -> Self {
        Self::boot("false", "FedSrv.CPP:7814")
    }
}
/// Fixed window, eight events per second. A window rollover clears suppressed
/// events exactly as TrapHackRateLimiter.TryAcquire; no peer is disconnected.
#[derive(Clone, Copy, Debug, Default)]
pub struct TrapLimiter {
    pub start: Option<i64>,
    pub count: u32,
    pub suppressed: u64,
}
impl TrapLimiter {
    pub fn acquire(&mut self, now: i64) -> bool {
        if self.start.is_none_or(|s| now - s >= 1000) {
            self.start = Some(now);
            self.count = 1;
            self.suppressed = 0;
            true
        } else if self.count < 8 {
            self.count += 1;
            true
        } else {
            self.suppressed += 1;
            false
        }
    }
    pub fn take_suppressed(&mut self) -> u64 {
        std::mem::take(&mut self.suppressed)
    }
}
