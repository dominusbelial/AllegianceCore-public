//! RS-H50 — the discovery latch (C# `src/Allegiance.Server/DiscoveryLatch.cs`,
//! P1103): per-(kind, object id) bitsets over recipient slots, with slot recycle
//! and no id-reuse invalidation. Object IDs intentionally outlive destruction, so
//! a destroyed object whose ID a new object reuses does not re-announce; only a
//! recipient leave / rotation reset clears bits (the C# class doc).
//!
//! This is the membership structure the host's cross-side discovery sweep feeds
//! (`Server.Broadcast.SweepCrossSideDiscoveryExports`, `Server.cs:605`). It is a
//! **C#-port design**, not a native object; the native rule it encodes is
//! `ShowObject`'s once-per-(side, object) export (`FedSrv/FedSrv.CPP:10766-10775`).
use std::collections::BTreeMap;

#[derive(Clone, Debug, Default)]
pub struct DiscoveryLatch {
    objects: BTreeMap<(u8, i16), Vec<u64>>,
    slots: BTreeMap<u32, usize>,
    free_slots: Vec<usize>,
    count: usize,
    removal_version: u64,
}

impl DiscoveryLatch {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn count(&self) -> usize {
        self.count
    }

    pub fn removal_version(&self) -> u64 {
        self.removal_version
    }

    pub fn object_count(&self) -> usize {
        self.objects.len()
    }

    /// Whether `recipient` currently holds a slot (the C# `_slots` entry).
    pub fn has_slot(&self, recipient: u32) -> bool {
        self.slots.contains_key(&recipient)
    }

    /// Whether no recipient holds a slot (C# `_slots.Count == 0`).
    pub fn slots_empty(&self) -> bool {
        self.slots.is_empty()
    }

    /// `DiscoveryLatch.Add` — true on the first add for (recipient, kind, id).
    pub fn add(&mut self, recipient: u32, kind: u8, id: i16) -> bool {
        let slot = match self.slots.get(&recipient) {
            Some(&slot) => slot,
            None => {
                let slot = self.free_slots.pop().unwrap_or(self.slots.len());
                self.slots.insert(recipient, slot);
                slot
            }
        };
        let key = (kind, id);
        let word = slot >> 6;
        let words = self.objects.entry(key).or_default();
        if word >= words.len() {
            words.resize((words.len() * 2).max(word + 1), 0);
        }
        let bit = 1u64 << (slot & 63);
        if words[word] & bit != 0 {
            return false;
        }
        words[word] |= bit;
        self.count += 1;
        true
    }

    /// `DiscoveryLatch.RemovePeer` — one recipient leaves; every bit it owned drops.
    pub fn remove_peer(&mut self, recipient: u32) {
        let Some(slot) = self.slots.remove(&recipient) else {
            return;
        };
        let word = slot >> 6;
        let bit = 1u64 << (slot & 63);
        for words in self.objects.values_mut() {
            if word >= words.len() || words[word] & bit == 0 {
                continue;
            }
            words[word] &= !bit;
            self.count -= 1;
        }
        self.free_slots.push(slot);
        self.removal_version += 1;
    }

    /// `DiscoveryLatch.RemovePeers` — the migration cohort, one directory walk.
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
                masks.resize((slot_count + 63) >> 6, 0);
            }
            masks[slot >> 6] |= 1u64 << (slot & 63);
            self.free_slots.push(slot);
        }
        if masks.is_empty() {
            return;
        }
        for words in self.objects.values_mut() {
            for i in 0..words.len().min(masks.len()) {
                self.count -= (words[i] & masks[i]).count_ones() as usize;
                words[i] &= !masks[i];
            }
        }
        self.removal_version += 1;
    }

    pub fn clear(&mut self) {
        self.slots.clear();
        self.free_slots.clear();
        self.objects.clear();
        self.count = 0;
        self.removal_version += 1;
    }

    /// `DiscoveryLatch.TrimExcessIfWorthwhile` — retire empty rows and oversized
    /// storage only at the existing P884b rotation boundary. Never changes `count`
    /// or `removal_version`.
    pub fn trim_excess_if_worthwhile(&mut self) {
        self.objects.retain(|_, words| {
            let used = words.iter().rposition(|&w| w != 0).map_or(0, |i| i + 1);
            if used == 0 {
                return false;
            }
            if words.len() > 2 * used {
                words.truncate(used);
            }
            true
        });
        if self.slots.is_empty() {
            self.free_slots.clear();
            self.free_slots.shrink_to_fit();
        }
    }
}
