//! C# scheduling partial:140-190. Bounded lazy deadline invalidation, with
//! .NET PriorityQueue's quaternary heap and HashSet entry enumeration order.
use super::Slots;
#[derive(Clone, Copy)]
struct Entry {
    id: u32,
    version: u64,
    due: i64,
}
#[derive(Clone, Copy)]
struct Peer {
    version: u64,
    due: i64,
}
#[derive(Default)]
pub struct Deadlines {
    peers: Slots<u32, Peer>,
    ready: Slots<u32, ()>,
    heap: Vec<Entry>,
}
impl Deadlines {
    pub fn add(&mut self, id: u32) {
        self.peers.insert(id, Peer { version: 0, due: 0 });
    }
    pub fn remove(&mut self, id: u32) {
        self.peers.remove(id);
    }
    pub fn mark_ready(&mut self, id: u32) {
        if self.ready.get(id).is_none() {
            self.ready.insert(id, ());
        }
    }
    pub fn schedule(&mut self, id: u32, due: i64) {
        let Some(p) = self.peers.get_mut(id) else {
            return;
        };
        p.due = due;
        p.version = p.version.wrapping_add(1);
        let entry = Entry {
            id,
            version: p.version,
            due,
        };
        self.push(entry);
        if self.heap.len() > 1024.max(self.peers.len() * 4) {
            self.heap.clear();
            for i in 0..self.peers.entries.len() {
                if let Some((id, p)) = self.peers.entries[i] {
                    self.push(Entry {
                        id,
                        version: p.version,
                        due: p.due,
                    });
                }
            }
        }
    }
    fn push(&mut self, entry: Entry) {
        let mut i = self.heap.len();
        self.heap.push(entry);
        while i > 0 {
            let parent = (i - 1) / 4;
            if entry.due >= self.heap[parent].due {
                break;
            }
            self.heap[i] = self.heap[parent];
            i = parent;
        }
        self.heap[i] = entry;
    }
    fn pop(&mut self) -> Option<Entry> {
        let root = *self.heap.first()?;
        let last = self.heap.pop().unwrap();
        if self.heap.is_empty() {
            return Some(root);
        }
        let mut i = 0;
        while i * 4 + 1 < self.heap.len() {
            let start = i * 4 + 1;
            let mut child = start;
            for j in start + 1..(start + 4).min(self.heap.len()) {
                if self.heap[j].due < self.heap[child].due {
                    child = j;
                }
            }
            if last.due <= self.heap[child].due {
                break;
            }
            self.heap[i] = self.heap[child];
            i = child;
        }
        self.heap[i] = last;
        Some(root)
    }
    fn discard_stale(&mut self) {
        while self
            .heap
            .first()
            .is_some_and(|e| self.peers.get(e.id).is_none_or(|p| p.version != e.version))
        {
            self.pop();
        }
    }
    pub fn collect_due(&mut self, now: i64) {
        self.discard_stale();
        while self.heap.first().is_some_and(|e| e.due <= now) {
            let e = self.pop().unwrap();
            self.mark_ready(e.id);
            self.discard_stale();
        }
    }
    pub fn drain_ready(&mut self, mut run: impl FnMut(u32)) {
        for (id, _) in self.ready.iter() {
            if self.peers.get(id).is_some() {
                run(id);
            }
        }
        self.ready.clear();
    }
    pub fn next_wait(
        &mut self,
        now: i64,
        running: bool,
        retired: bool,
        last_sweep: i64,
    ) -> Option<i32> {
        if !running {
            return None;
        }
        if !self.ready.is_empty() {
            return Some(0);
        }
        self.discard_stale();
        let mut due = self.heap.first().map_or(i64::MAX, |e| e.due);
        if retired {
            due = due.min(last_sweep + 1000);
        }
        if due == i64::MAX {
            None
        } else {
            Some((due - now).clamp(0, i32::MAX as i64) as i32)
        }
    }
    pub fn heap_len(&self) -> usize {
        self.heap.len()
    }
}
