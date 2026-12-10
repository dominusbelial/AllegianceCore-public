//! CLR 10 ConcurrentDictionary enumeration compatibility for P990 CSV ties.
//! BroadcastTelemetry.SnapshotPeers uses that enumeration before a stable
//! OrderByDescending(bytes). This small order index follows stripe budgets,
//! prime bucket growth, prepend chains, retirement and Clear; it owns no data.
//! Actual CLR shape/order is independently sampled by the C# oracle at 1/4/64
//! boot processor counts. No locking or runtime observation on the record path.
#[derive(Debug)]
pub(super) struct Registry {
    buckets: Vec<Vec<u32>>,
    counts: Vec<usize>,
    budget: usize,
    count: usize,
    initial: usize,
}
impl Registry {
    pub fn new(concurrency: usize) -> Self {
        assert!(concurrency > 0);
        let capacity = prime(31.max(concurrency));
        Self {
            buckets: vec![Vec::new(); capacity],
            counts: vec![0; concurrency],
            budget: capacity / concurrency,
            count: 0,
            initial: capacity,
        }
    }
    pub fn insert(&mut self, id: u32) {
        let bucket = id as usize % self.buckets.len();
        let stripe = bucket % self.counts.len();
        self.buckets[bucket].insert(0, id);
        self.counts[stripe] += 1;
        self.count += 1;
        if self.counts[stripe] > self.budget {
            self.grow();
        }
    }
    fn grow(&mut self) {
        if self.count < self.buckets.len() / 4 {
            self.budget = self.budget.saturating_mul(2).min(i32::MAX as usize);
            return;
        }
        let capacity = prime(self.buckets.len() * 2);
        let locks = if self.counts.len() < 1024 {
            self.counts.len() * 2
        } else {
            self.counts.len()
        };
        let mut buckets = vec![Vec::new(); capacity];
        let mut counts = vec![0; locks];
        for id in self.buckets.iter().flatten().copied() {
            let bucket = id as usize % capacity;
            buckets[bucket].insert(0, id);
            counts[bucket % locks] += 1;
        }
        self.buckets = buckets;
        self.counts = counts;
        self.budget = (capacity / locks).max(1);
    }
    pub fn remove(&mut self, id: u32) {
        let bucket = id as usize % self.buckets.len();
        if let Some(index) = self.buckets[bucket].iter().position(|v| *v == id) {
            self.buckets[bucket].remove(index);
            let stripe = bucket % self.counts.len();
            self.counts[stripe] -= 1;
            self.count -= 1;
        }
    }
    pub fn clear(&mut self) {
        if self.count == 0 {
            return;
        }
        self.buckets = vec![Vec::new(); self.initial];
        self.counts.fill(0);
        self.count = 0;
        self.budget = (self.initial / self.counts.len()).max(1);
    }
    pub fn order(&self) -> Vec<u32> {
        self.buckets.iter().flatten().copied().collect()
    }
    pub fn shape(&self) -> (usize, usize, usize) {
        (self.buckets.len(), self.counts.len(), self.budget)
    }
}
fn prime(min: usize) -> usize {
    const PRIMES: &[usize] = &[
        3, 7, 11, 17, 23, 29, 37, 47, 59, 71, 89, 107, 131, 163, 197, 239, 293, 353, 431, 521, 631,
        761, 919, 1103, 1327, 1597, 1931, 2333, 2801, 3371, 4049, 4861, 5839, 7013, 8419, 10103,
        12143, 14591, 17519, 21023, 25229, 30293, 36353, 43627, 52361, 62851, 75431, 90523, 108631,
        130363, 156437, 187751, 225307, 270371, 324449, 389357, 467237, 560689, 672827, 807403,
        968897, 1162687, 1395263, 1674319, 2009191, 2411033, 2893249, 3471899, 4166287, 4999559,
        5999471, 7199369,
    ];
    if let Some(p) = PRIMES.iter().find(|p| **p >= min) {
        return *p;
    }
    let mut p = min | 1;
    loop {
        let mut factor = 3;
        let mut is_prime = true;
        while factor <= p / factor {
            if p.is_multiple_of(factor) {
                is_prime = false;
                break;
            }
            factor += 2;
        }
        if is_prime && !(p - 1).is_multiple_of(101) {
            return p;
        }
        p += 2;
    }
}
