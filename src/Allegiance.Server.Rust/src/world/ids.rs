//! C# Mission.NextObjectId and Server.AllocateShipId (P316); native width:
//! Igc/igc.h:477-480. Starting counters/collision skip/exhaustion are C# policy.
//! Allocation alone does NOT reserve an ID. Membership/reservations do that.
#[derive(Debug)]
pub struct WireIds {
    next: i32,
    live: Vec<u32>,
}
impl WireIds {
    pub fn new(next: i32) -> Self {
        Self {
            next,
            live: vec![0; 65536],
        }
    }
    pub fn counter(&self) -> i32 {
        self.next
    }
    pub fn set_counter(&mut self, next: i32) {
        self.next = next;
    }
    pub fn is_live(&self, id: i16) -> bool {
        self.live[id as u16 as usize] != 0
    }
    pub fn retain(&mut self, id: i16) {
        let count = &mut self.live[id as u16 as usize];
        *count = count
            .checked_add(1)
            .expect("wire-ID reference count overflow");
    }
    pub fn release(&mut self, id: i16) {
        let count = &mut self.live[id as u16 as usize];
        assert!(*count > 0, "wire-ID reservation underflow");
        *count -= 1;
    }
    pub fn allocate(&mut self) -> i16 {
        for _ in 0..65536 {
            let candidate = self.next as i16;
            self.next = self.next.wrapping_add(1);
            if !self.is_live(candidate) {
                return candidate;
            }
        }
        self.next.wrapping_sub(1) as i16
    }
}
