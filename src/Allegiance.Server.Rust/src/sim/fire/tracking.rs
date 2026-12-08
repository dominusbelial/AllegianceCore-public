use std::cmp::Ordering;

/// Shared DamageTrackSet phase: one boundary per outer Mission.Update, equality
/// included, never a catch-up loop. Igc/igc.h:4927-4928,5070-5095.
#[derive(Clone, Copy, Debug)]
pub struct DamageClock {
    pub generation: u64,
    pub next: f64,
}
impl DamageClock {
    pub fn new(now: f64) -> Self {
        Self {
            generation: 0,
            next: now + 5.0,
        }
    }
    pub fn update(&mut self, now: f64) {
        if now >= self.next {
            self.next += 5.0;
            self.generation += 1;
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Bucket {
    pub dealer: u64,
    pub total: f32,
    pub slots: [f32; 8],
}
/// Native common.cpp:2570-2665; C# policy: List.Sort descending TotalDamage,
/// lazy mission-clock synchronization; retired buckets are not re-sorted.
#[derive(Debug)]
pub struct DamageTrack {
    buckets: Vec<Bucket>,
    pub slot: usize,
    pub generation: u64,
    pub next: f64,
}
impl DamageTrack {
    pub fn new(now: f64, capacity: usize) -> Self {
        Self {
            buckets: Vec::with_capacity(capacity),
            slot: 0,
            generation: 0,
            next: now + 5.0,
        }
    }
    pub fn buckets(&self) -> &[Bucket] {
        &self.buckets
    }
    pub fn clear(&mut self) {
        self.buckets.clear();
    }
    pub fn synchronize(&mut self, clock: DamageClock) {
        let elapsed = clock.generation - self.generation;
        if elapsed >= 8 {
            self.buckets.clear();
            self.slot = (clock.generation % 8) as usize;
        } else {
            for _ in 0..elapsed {
                self.retire();
            }
        }
        self.generation = clock.generation;
    }
    pub fn update_standalone(&mut self, now: f64) {
        if now >= self.next {
            self.next += 5.0;
            self.retire();
        }
    }
    fn retire(&mut self) {
        self.slot = (self.slot + 1) % 8;
        for b in &mut self.buckets {
            b.total -= b.slots[self.slot];
            b.slots[self.slot] = 0.0;
        }
        self.buckets
            .retain(|b| !matches!(b.total.partial_cmp(&0.5), Some(Ordering::Less)));
    }
    pub fn apply(&mut self, dealer: u64, damage: f32) {
        let i = self
            .buckets
            .iter()
            .position(|b| b.dealer == dealer)
            .unwrap_or_else(|| {
                self.buckets.push(Bucket {
                    dealer,
                    total: 0.0,
                    slots: [0.0; 8],
                });
                self.buckets.len() - 1
            });
        let b = &mut self.buckets[i];
        b.total += damage;
        b.slots[self.slot] += damage;
        // .NET ArraySortHelper introsort, including its observable equal-key
        // permutation for >16 dealers. Rust's unstable sort has different ties.
        let depth = 2 * (self.buckets.len().ilog2() + 1);
        introsort(&mut self.buckets, depth);
    }
}
fn cmp(a: Bucket, b: Bucket) -> Ordering {
    if b.total < a.total {
        Ordering::Less
    } else if b.total > a.total {
        Ordering::Greater
    } else if b.total == a.total {
        Ordering::Equal
    } else if b.total.is_nan() {
        if a.total.is_nan() {
            Ordering::Equal
        } else {
            Ordering::Less
        }
    } else {
        Ordering::Greater
    }
}
fn swap_if(a: &mut [Bucket], i: usize, j: usize) {
    if i != j && cmp(a[i], a[j]).is_gt() {
        a.swap(i, j);
    }
}
fn introsort(mut a: &mut [Bucket], mut depth: u32) {
    while a.len() > 1 {
        let n = a.len();
        if n <= 16 {
            if n == 2 {
                swap_if(a, 0, 1);
            } else if n == 3 {
                swap_if(a, 0, 1);
                swap_if(a, 0, 2);
                swap_if(a, 1, 2);
            } else {
                for i in 0..n - 1 {
                    let t = a[i + 1];
                    let mut j = i + 1;
                    while j > 0 && cmp(t, a[j - 1]).is_lt() {
                        a[j] = a[j - 1];
                        j -= 1;
                    }
                    a[j] = t;
                }
            }
            return;
        }
        if depth == 0 {
            heapsort(a);
            return;
        }
        depth -= 1;
        let hi = n - 1;
        let middle = hi / 2;
        swap_if(a, 0, middle);
        swap_if(a, 0, hi);
        swap_if(a, middle, hi);
        let pivot = a[middle];
        a.swap(middle, hi - 1);
        let mut left = 0;
        let mut right = hi - 1;
        loop {
            left += 1;
            while cmp(a[left], pivot).is_lt() {
                left += 1;
            }
            right -= 1;
            while cmp(pivot, a[right]).is_lt() {
                right -= 1;
            }
            if left >= right {
                break;
            }
            a.swap(left, right);
        }
        if left != hi - 1 {
            a.swap(left, hi - 1);
        }
        let (low, high) = a.split_at_mut(left);
        introsort(&mut high[1..], depth);
        a = low;
    }
}
fn heapsort(a: &mut [Bucket]) {
    fn down(a: &mut [Bucket], mut i: usize, n: usize) {
        let d = a[i - 1];
        while i <= n / 2 {
            let mut child = 2 * i;
            if child < n && cmp(a[child - 1], a[child]).is_lt() {
                child += 1;
            }
            if !cmp(d, a[child - 1]).is_lt() {
                break;
            }
            a[i - 1] = a[child - 1];
            i = child;
        }
        a[i - 1] = d;
    }
    let n = a.len();
    for i in (1..=n / 2).rev() {
        down(a, i, n);
    }
    for i in (2..=n).rev() {
        a.swap(0, i - 1);
        down(a, 1, i - 1);
    }
}
