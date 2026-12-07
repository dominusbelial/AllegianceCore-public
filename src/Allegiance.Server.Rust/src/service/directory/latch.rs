//! Discovered-object membership latch — port of `DiscoveryLatch.cs:1-113`.
//!
//! One bitset row per (kind, object id), one bit per recipient slot. Ids outlive
//! object destruction: only the original recipient removal (or a rotation reset)
//! clears a bit, and a removal bumps `removal_version` so viewer caches can
//! invalidate. The C# type is sim-thread owned and allocates during Add (row
//! growth), exactly as here.

use std::collections::HashMap;

/// Membership key: (kind, wire object id).
pub type ObjectKey = (u8, i16);

#[derive(Clone, Debug, Default)]
pub struct Latch {
    objects: HashMap<ObjectKey, Vec<u64>>,
    slots: HashMap<u32, usize>,
    free_slots: Vec<usize>,
    count: usize,
    removal_version: i64,
}

impl Latch {
    pub fn new() -> Self {
        Self::default()
    }

    /// Total live memberships.
    pub fn count(&self) -> usize {
        self.count
    }

    /// Bumped by every removal batch/clear.
    pub fn removal_version(&self) -> i64 {
        self.removal_version
    }

    /// Distinct (kind, id) rows.
    pub fn object_count(&self) -> usize {
        self.objects.len()
    }

    /// Add one membership; `false` when the recipient already holds that bit.
    pub fn add(&mut self, recipient: u32, kind: u8, id: i16) -> bool {
        let slot = match self.slots.get(&recipient) {
            Some(&slot) => slot,
            None => {
                let slot = self.free_slots.pop().unwrap_or(self.slots.len());
                self.slots.insert(recipient, slot);
                slot
            }
        };
        let word = slot >> 6;
        let bits = 1u64 << (slot & 63);
        let words = self
            .objects
            .entry((kind, id))
            .or_insert_with(|| vec![0u64; word + 1]);
        if word >= words.len() {
            let length = (words.len() * 2).max(word + 1);
            words.resize(length, 0);
        }
        if words[word] & bits != 0 {
            return false;
        }
        words[word] |= bits;
        self.count += 1;
        true
    }

    /// Remove one recipient: clear its slot everywhere and free the slot.
    pub fn remove_peer(&mut self, recipient: u32) {
        let Some(slot) = self.slots.remove(&recipient) else {
            return;
        };
        let word = slot >> 6;
        let bits = 1u64 << (slot & 63);
        for words in self.objects.values_mut() {
            if word >= words.len() || words[word] & bits == 0 {
                continue;
            }
            words[word] &= !bits;
            self.count -= 1;
        }
        self.free_slots.push(slot);
        self.removal_version += 1;
    }

    /// Remove a whole cohort with one directory walk (the migration path).
    pub fn remove_peers(&mut self, recipients: &[u32]) {
        if recipients.is_empty() || self.slots.is_empty() {
            return;
        }
        let slot_count = self.slots.len() + self.free_slots.len();
        let mut masks: Vec<u64> = Vec::new();
        for &recipient in recipients {
            let Some(slot) = self.slots.remove(&recipient) else {
                continue;
            };
            if masks.is_empty() {
                masks = vec![0u64; slot_count.div_ceil(64)];
            }
            masks[slot >> 6] |= 1u64 << (slot & 63);
            self.free_slots.push(slot);
        }
        if masks.is_empty() {
            return;
        }
        let words = masks.len();
        for row in self.objects.values_mut() {
            for index in 0..words.min(row.len()) {
                self.count -= (row[index] & masks[index]).count_ones() as usize;
                row[index] &= !masks[index];
            }
        }
        self.removal_version += 1;
    }

    /// Drop every row, slot and pending free slot.
    pub fn clear(&mut self) {
        self.slots.clear();
        self.free_slots.clear();
        self.objects.clear();
        self.count = 0;
        self.removal_version += 1;
    }

    /// Retire empty rows and oversized storage (the rotation boundary).
    pub fn trim_excess_if_worthwhile(&mut self) {
        let mut remove = Vec::new();
        let mut trim = Vec::new();
        for (&key, words) in &self.objects {
            let used = words
                .iter()
                .rposition(|word| *word != 0)
                .map_or(0, |last| last + 1);
            if used == 0 {
                remove.push(key);
            } else if words.len() > 2 * used {
                trim.push((key, words[..used].to_vec()));
            }
        }
        for (key, words) in trim {
            self.objects.insert(key, words);
        }
        for key in remove {
            self.objects.remove(&key);
        }
        if self.slots.is_empty() {
            self.free_slots.clear();
        }
    }

    /// Canonical view: rows sorted by (kind, id) with their whole word arrays,
    /// slots sorted by recipient.
    pub fn rows(&self) -> Vec<(ObjectKey, Vec<u64>)> {
        let mut rows: Vec<(ObjectKey, Vec<u64>)> = self
            .objects
            .iter()
            .map(|(&key, words)| (key, words.clone()))
            .collect();
        rows.sort_by_key(|(key, _)| *key);
        rows
    }

    /// Canonical view: (recipient, slot) sorted by recipient.
    pub fn slot_rows(&self) -> Vec<(u32, usize)> {
        let mut rows: Vec<(u32, usize)> = self.slots.iter().map(|(&r, &s)| (r, s)).collect();
        rows.sort_by_key(|(recipient, _)| *recipient);
        rows
    }
}
