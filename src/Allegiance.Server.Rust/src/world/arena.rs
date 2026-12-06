//! Contiguous mission-owned storage. Physical reuse never determines registry order.
//! Port architecture §5; native membership authority: Igc/igc.h:5130-5197.

/// A handle is local to one arena in one world incarnation. Use WorldHandle at
/// externally retained boundaries; slot/generation alone does not identify a world.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub struct Handle {
    pub slot: u32,
    pub generation: u32,
}
#[derive(Debug)]
struct Slot<T> {
    generation: u32,
    value: Option<T>,
}
#[derive(Debug)]
pub struct Arena<T> {
    slots: Vec<Slot<T>>,
    free: Vec<u32>,
    pending: Vec<u32>,
    len: usize,
}
impl<T> Arena<T> {
    pub fn with_capacity(capacity: usize) -> Self {
        Self {
            slots: Vec::with_capacity(capacity),
            free: Vec::with_capacity(capacity),
            pending: Vec::with_capacity(capacity),
            len: 0,
        }
    }
    pub fn insert(&mut self, value: T) -> Handle {
        let slot = if let Some(slot) = self.free.pop() {
            self.slots[slot as usize].value = Some(value);
            slot
        } else {
            let slot = u32::try_from(self.slots.len()).expect("arena exceeds u32 slots");
            self.slots.push(Slot {
                generation: 0,
                value: Some(value),
            });
            slot
        };
        self.len += 1;
        Handle {
            slot,
            generation: self.slots[slot as usize].generation,
        }
    }
    pub fn get(&self, handle: Handle) -> Option<&T> {
        let slot = self.slots.get(handle.slot as usize)?;
        (slot.generation == handle.generation)
            .then_some(slot.value.as_ref())
            .flatten()
    }
    pub fn get_mut(&mut self, handle: Handle) -> Option<&mut T> {
        let slot = self.slots.get_mut(handle.slot as usize)?;
        (slot.generation == handle.generation)
            .then_some(slot.value.as_mut())
            .flatten()
    }
    pub fn remove(&mut self, handle: Handle) -> Option<T> {
        let slot = self.slots.get_mut(handle.slot as usize)?;
        if slot.generation != handle.generation {
            return None;
        }
        let value = slot.value.take()?;
        self.len -= 1;
        // Never wrap back to a stale generation. A saturated slot is retired
        // permanently (a conservative implementation of the quiescence rule).
        if let Some(next) = slot.generation.checked_add(1) {
            slot.generation = next;
            self.pending.push(handle.slot);
        }
        Some(value)
    }
    /// Only the single owner may call this, after publication readers release
    /// their epoch. Deletion invalidates handles immediately, reuse waits here.
    pub fn release_quiescent(&mut self) {
        self.free.append(&mut self.pending);
    }
    pub fn len(&self) -> usize {
        self.len
    }
    pub fn is_empty(&self) -> bool {
        self.len == 0
    }
}

/// Explicit logical order, including repeated registrations of one entity.
/// C# MissionRegistry.Add appends; Delete removes only the first identical
/// member; Get returns the first matching ID. No swap_remove in this list.
#[derive(Debug)]
pub struct Registry {
    members: Vec<(Handle, u64)>,
    next_ordinal: u64,
}
impl Registry {
    pub fn with_capacity(capacity: usize) -> Self {
        Self {
            members: Vec::with_capacity(capacity),
            next_ordinal: 0,
        }
    }
    pub fn add(&mut self, handle: Handle) {
        self.members.push((handle, self.next_ordinal));
        self.next_ordinal = self
            .next_ordinal
            .checked_add(1)
            .expect("membership ordinal exhausted");
    }
    pub fn delete(&mut self, handle: Handle) -> bool {
        if let Some(index) = self.members.iter().position(|&(h, _)| h == handle) {
            self.members.remove(index);
            true
        } else {
            false
        }
    }
    pub fn contains(&self, handle: Handle) -> bool {
        self.members.iter().any(|&(h, _)| h == handle)
    }
    pub fn iter(&self) -> impl Iterator<Item = (Handle, u64)> + '_ {
        self.members.iter().copied()
    }
    pub fn clear(&mut self) {
        self.members.clear();
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn saturated_generation_is_never_reused() {
        let mut a = Arena::with_capacity(1);
        let h = a.insert(1);
        a.slots[0].generation = u32::MAX;
        let last = Handle {
            generation: u32::MAX,
            ..h
        };
        assert_eq!(a.remove(last), Some(1));
        a.release_quiescent();
        assert_eq!(a.insert(2).slot, 1);
        assert!(a.get(last).is_none());
    }
}
