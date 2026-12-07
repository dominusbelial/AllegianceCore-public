//! RS-H37: exact C# swept bounds and ordered candidate vectors.
//!
//! Native bounds: _Utility/HitTest.cpp:14-110; native spatial intent:
//! _Utility/KDroot.cpp:166-205, KDnode.cpp:238-331. The widest-axis sweep,
//! three-quarter dense switch, category encoding and registration-index order
//! are C# port policies (Collision/BroadPhase.cs:37-216). No SIMD/FMA.
mod collider;
mod formation;
pub use collider::*;
pub use formation::*;
use std::cmp::Ordering;

pub type Pair = (usize, usize);

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Algorithm {
    #[default]
    Empty,
    Sparse,
    Dense,
}

#[derive(Clone, Copy, Debug)]
struct Endpoint {
    index: usize,
    min: f32,
    max: f32,
}

/// Sector-owned high-water scratch. Growth is allowed at a new population/pair
/// peak; clear and repeated calls retain all capacity. No candidate is dropped.
#[derive(Default)]
pub struct Broadphase {
    sweep: Vec<Endpoint>,
    active: Vec<Endpoint>,
    pairs: Vec<Pair>,
    pub algorithm: Algorithm,
    pub axis: usize,
    pub covering: usize,
}

impl Broadphase {
    pub fn new(collider_capacity: usize, pair_capacity: usize) -> Self {
        Self {
            sweep: Vec::with_capacity(collider_capacity),
            active: Vec::with_capacity(collider_capacity),
            pairs: Vec::with_capacity(pair_capacity),
            ..Self::default()
        }
    }

    pub fn pairs(&self) -> &[Pair] {
        &self.pairs
    }

    pub fn generate(&mut self, colliders: &[Collider<'_>], filter: Filter) -> &[Pair] {
        self.generate_with(colliders, |a, b| filter.accepts(a, b))
    }

    /// The predicate is called in registration order even when sweep order is
    /// reversed; this also supports the C# API's asymmetric pure predicates.
    pub fn generate_with(
        &mut self,
        c: &[Collider<'_>],
        filter: impl Fn(&Collider<'_>, &Collider<'_>) -> bool,
    ) -> &[Pair] {
        self.pairs.clear();
        self.sweep.clear();
        self.active.clear();
        self.algorithm = Algorithm::Empty;
        self.axis = 0;
        self.covering = 0;
        let n = c.len();
        if n < 2 {
            return &self.pairs;
        }
        let axis = widest_axis(c);
        self.axis = axis;
        self.sweep
            .extend(c.iter().enumerate().map(|(index, c)| Endpoint {
                index,
                min: c.bounds_min[axis],
                max: c.bounds_max[axis],
            }));
        // .NET Single.CompareTo: NaNs first, all NaNs equal, ±0 equal.
        // The ordinal tie-break makes the comparator total without stable-sort
        // scratch allocation. Rust total_cmp would be incorrect here.
        self.sweep.sort_unstable_by(|a, b| {
            compare_float(a.min, b.min).then_with(|| a.index.cmp(&b.index))
        });
        let probe = self.sweep[n * 3 / 4].min;
        self.covering = self
            .sweep
            .iter()
            .filter(|e| e.min <= probe && e.max > probe)
            .count();
        if self.covering >= 2.max((n * 3).div_ceil(4)) {
            self.algorithm = Algorithm::Dense;
            for i in 0..n {
                for j in i + 1..n {
                    if filter(&c[i], &c[j]) && overlap(&c[i], &c[j]) {
                        self.pairs.push((i, j));
                    }
                }
            }
            return &self.pairs;
        }
        self.algorithm = Algorithm::Sparse;
        for e in &self.sweep {
            // Preserve the *negated* removal predicate, including NaNs.
            self.active.retain(|a| {
                !matches!(
                    a.max.partial_cmp(&e.min),
                    Some(Ordering::Less | Ordering::Equal)
                )
            });
            for a in &self.active {
                if overlap_remaining(&c[e.index], &c[a.index], axis) {
                    let (i, j) = if e.index < a.index {
                        (e.index, a.index)
                    } else {
                        (a.index, e.index)
                    };
                    if filter(&c[i], &c[j]) {
                        self.pairs.push((i, j));
                    }
                }
            }
            self.active.push(*e);
        }
        // Equivalent to C#'s first-ordinal buckets and sorted second ordinals;
        // allocation-free in-place comparison sort, no hash enumeration order.
        self.pairs.sort_unstable();
        &self.pairs
    }
}

fn compare_float(a: f32, b: f32) -> Ordering {
    if a < b {
        Ordering::Less
    } else if a > b {
        Ordering::Greater
    } else if a == b {
        Ordering::Equal
    } else if a.is_nan() {
        if b.is_nan() {
            Ordering::Equal
        } else {
            Ordering::Less
        }
    } else {
        Ordering::Greater
    }
}

fn widest_axis(c: &[Collider<'_>]) -> usize {
    let mut min = [f32::MAX; 3];
    let mut max = [f32::MIN; 3];
    for c in c {
        for k in 0..3 {
            if c.bounds_min[k] < min[k] {
                min[k] = c.bounds_min[k];
            }
            if c.bounds_max[k] > max[k] {
                max[k] = c.bounds_max[k];
            }
        }
    }
    let spread = std::array::from_fn::<_, 3, _>(|k| max[k] - min[k]);
    if spread[0] >= spread[1] && spread[0] >= spread[2] {
        0
    } else if spread[1] >= spread[2] {
        1
    } else {
        2
    }
}

/// Independent full three-axis predicate used by the quadratic proof.
/// Strict comparisons exclude external tangency. Native intent: HitTest.cpp:78-106;
/// exact strict gate is C# BroadPhase.cs:200-204 (port policy).
pub fn overlap(a: &Collider<'_>, b: &Collider<'_>) -> bool {
    a.bounds_max[0] > b.bounds_min[0]
        && a.bounds_min[0] < b.bounds_max[0]
        && a.bounds_max[1] > b.bounds_min[1]
        && a.bounds_min[1] < b.bounds_max[1]
        && a.bounds_max[2] > b.bounds_min[2]
        && a.bounds_min[2] < b.bounds_max[2]
}
fn overlap_remaining(a: &Collider<'_>, b: &Collider<'_>, axis: usize) -> bool {
    match axis {
        0 => {
            a.bounds_max[1] > b.bounds_min[1]
                && a.bounds_min[1] < b.bounds_max[1]
                && a.bounds_max[2] > b.bounds_min[2]
                && a.bounds_min[2] < b.bounds_max[2]
        }
        1 => {
            a.bounds_max[0] > b.bounds_min[0]
                && a.bounds_min[0] < b.bounds_max[0]
                && a.bounds_max[2] > b.bounds_min[2]
                && a.bounds_min[2] < b.bounds_max[2]
        }
        _ => {
            a.bounds_max[0] > b.bounds_min[0]
                && a.bounds_min[0] < b.bounds_max[0]
                && a.bounds_max[1] > b.bounds_min[1]
                && a.bounds_min[1] < b.bounds_max[1]
        }
    }
}
