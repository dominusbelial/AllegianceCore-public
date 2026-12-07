//! Dictionary/HashSet enumeration uses .NET entry slots, with LIFO hole reuse.
use std::{collections::HashMap, hash::Hash};

pub struct Slots<K, V> {
    pub(crate) entries: Vec<Option<(K, V)>>,
    index: HashMap<K, usize>,
    free: Vec<usize>,
    peak: usize,
}
impl<K: Copy + Eq + Hash, V> Default for Slots<K, V> {
    fn default() -> Self {
        Self {
            entries: Vec::new(),
            index: HashMap::new(),
            free: Vec::new(),
            peak: 0,
        }
    }
}
impl<K: Copy + Eq + Hash, V> Slots<K, V> {
    pub fn len(&self) -> usize {
        self.index.len()
    }
    pub fn is_empty(&self) -> bool {
        self.index.is_empty()
    }
    pub fn get(&self, key: K) -> Option<&V> {
        self.index
            .get(&key)
            .and_then(|i| self.entries[*i].as_ref().map(|e| &e.1))
    }
    pub fn get_mut(&mut self, key: K) -> Option<&mut V> {
        let i = *self.index.get(&key)?;
        self.entries[i].as_mut().map(|e| &mut e.1)
    }
    pub fn insert(&mut self, key: K, value: V) {
        if let Some(&i) = self.index.get(&key) {
            self.entries[i] = Some((key, value));
            return;
        }
        let count = self.index.len() + 1;
        if count > self.peak {
            self.peak = count;
            // Keep occupancy below half the retained table capacity. Deletion
            // tombstones can then be rehashed in place rather than causing a
            // random-seed-dependent growth allocation under a steady window.
            // Only a new concurrent high-water count may grow this index.
            self.index.reserve(count * 2 - self.index.len());
        }
        let i = if let Some(i) = self.free.pop() {
            self.entries[i] = Some((key, value));
            i
        } else {
            self.entries.push(Some((key, value)));
            self.entries.len() - 1
        };
        self.index.insert(key, i);
    }
    pub fn remove(&mut self, key: K) -> Option<V> {
        let i = self.index.remove(&key)?;
        self.free.push(i);
        self.entries[i].take().map(|e| e.1)
    }
    pub fn iter(&self) -> impl Iterator<Item = (K, &V)> {
        self.entries.iter().flatten().map(|e| (e.0, &e.1))
    }
    pub fn clear(&mut self) {
        self.entries.clear();
        self.index.clear();
        self.free.clear();
    }
}
