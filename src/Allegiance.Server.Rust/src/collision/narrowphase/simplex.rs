//! Gilbert/Johnson closest-point simplex, native _Utility/HitTest.cpp:1226-1948.
//! Region priority and fallback enumeration follow C# NarrowPhase.cs:295-579.
use super::{dot, support::Shape};
use crate::sim::motion::{Orientation, Vector};
const EPSILON2: f64 = 1.0 / (128.0 * 128.0);
#[allow(clippy::too_many_arguments)]
pub(super) fn gilbert(
    a: Shape<'_, '_>,
    ha: i32,
    start: Vector,
    stop: Vector,
    dv: Vector,
    o: Orientation,
    b: Shape<'_, '_>,
    hb: i32,
    mut p: [Vector; 4],
) -> bool {
    let mut n = 3;
    let mut history = [Vector::ZERO; 100];
    history[..4].copy_from_slice(&p);
    let mut vertex = 3;
    loop {
        n += 1;
        let (count, mut cp, indices) = johnson(n, &p);
        if count == 4 {
            return true;
        }
        let l2 = cp.length_squared() as f64;
        if l2 < EPSILON2 {
            return true;
        }
        cp = cp / (l2.sqrt() as f32);
        let v = a.min(ha, if dot(cp, dv) >= 0.0 { stop } else { start }, o, cp) - b.max(hb, cp);
        if dot(v, cp) > 0.0 {
            return false;
        }
        for i in (0..=vertex).rev() {
            if ((history[i] - v).length_squared() as f64) < EPSILON2 {
                return false;
            }
        }
        vertex += 1;
        if vertex >= 100 {
            return false;
        }
        history[vertex] = v;
        // In-place copy in this order is intentional, as in the oracle.
        for i in 0..count {
            if indices[i] != i {
                p[i] = p[indices[i]];
            }
        }
        n = count;
        p[n] = v;
    }
}
fn vertex(i: usize, p: &[Vector; 4]) -> (usize, Vector, [usize; 3]) {
    (1, p[i], [i, 0, 0])
}
fn edge(e0: f64, e1: f64, i: usize, j: usize, p: &[Vector; 4]) -> (usize, Vector, [usize; 3]) {
    let inv = 1.0 / (e0 + e1);
    let l0 = (e0 * inv) as f32;
    let l1 = (e1 * inv) as f32;
    (2, arithmetic(p[i] * l0 + p[j] * l1), [i, j, 0])
}
fn face(f: [f64; 3], ids: [usize; 3], p: &[Vector; 4]) -> (usize, Vector, [usize; 3]) {
    let inv = 1.0 / (f[0] + f[1] + f[2]);
    let l = f.map(|x| (x * inv) as f32);
    (
        3,
        arithmetic(p[ids[0]] * l[0] + p[ids[1]] * l[1] + p[ids[2]] * l[2]),
        ids,
    )
}
// Subsets are bit masks here; C#'s packed ids are only storage addresses.
pub(super) fn johnson(n: usize, p: &[Vector; 4]) -> (usize, Vector, [usize; 3]) {
    if n == 1 {
        return vertex(0, p);
    }
    if n == 2 {
        let d = p[1] - p[0];
        let l0 = dot(p[0], d) as f64;
        if l0 >= 0.0 {
            return vertex(0, p);
        }
        let l1 = dot(p[1], d) as f64;
        if l1 <= 0.0 {
            return vertex(1, p);
        }
        return (
            2,
            arithmetic(p[0] + d * ((l0 / (l0 - l1)) as f32)),
            [0, 1, 0],
        );
    }
    let mut dp = [[0.0; 4]; 4];
    for i in 0..n {
        for j in i..n {
            let x = p[i].0;
            let y = p[j].0;
            let d =
                x[0] as f64 * y[0] as f64 + x[1] as f64 * y[1] as f64 + x[2] as f64 * y[2] as f64;
            dp[i][j] = d;
            dp[j][i] = d;
        }
    }
    let mut delta = [[0.0; 16]; 4];
    for i in 0..n {
        for j in 0..n {
            if i != j {
                delta[i][(1 << i) | (1 << j)] = dp[j][j] - dp[j][i];
            }
        }
    }
    for i in 0..n {
        for j in 0..n {
            for k in j + 1..n {
                if i != j && i != k {
                    delta[i][(1 << i) | (1 << j) | (1 << k)] = delta[j][(1 << j) | (1 << k)]
                        * (dp[j][j] - dp[j][i])
                        + delta[k][(1 << j) | (1 << k)] * (dp[k][j] - dp[k][i]);
                }
            }
        }
    }
    let full = (1 << n) - 1;
    if n == 4 {
        for i in 0..4 {
            let [j, k, l] = others(i);
            delta[i][15] = delta[j][15 ^ (1 << i)] * (dp[j][j] - dp[j][i])
                + delta[k][15 ^ (1 << i)] * (dp[k][j] - dp[k][i])
                + delta[l][15 ^ (1 << i)] * (dp[l][j] - dp[l][i]);
        }
    }
    if (0..n).all(|i| delta[i][full] > 0.0) {
        return if n == 4 {
            (4, Vector::ZERO, [0; 3])
        } else {
            face(
                [delta[0][full], delta[1][full], delta[2][full]],
                [0, 1, 2],
                p,
            )
        };
    }
    for i in 0..n {
        if (0..n)
            .filter(|&j| j != i)
            .all(|j| delta[i][(1 << i) | (1 << j)] <= 0.0)
        {
            return vertex(i, p);
        }
    }
    for i in 0..n - 1 {
        for j in i + 1..n {
            let s = (1 << i) | (1 << j);
            if delta[i][s] > 0.0
                && delta[j][s] > 0.0
                && (0..n)
                    .filter(|&k| k != i && k != j)
                    .all(|k| delta[k][s | (1 << k)] <= 0.0)
            {
                return edge(delta[i][s], delta[j][s], i, j, p);
            }
        }
    }
    const FACES: [[usize; 4]; 4] = [[0, 1, 2, 3], [0, 1, 3, 2], [0, 2, 3, 1], [1, 2, 3, 0]];
    if n == 4 {
        for [i, j, k, l] in FACES {
            let s = full ^ (1 << l);
            if delta[i][s] > 0.0 && delta[j][s] > 0.0 && delta[k][s] > 0.0 && delta[l][full] <= 0.0
            {
                return face([delta[i][s], delta[j][s], delta[k][s]], [i, j, k], p);
            }
        }
    }
    let mut minimum = f64::MAX;
    let mut v = 0;
    for (i, row) in dp.iter().enumerate().take(n) {
        if row[i] < minimum {
            minimum = row[i];
            v = i;
        }
    }
    let mut result = vertex(v, p);
    for i in 0..n - 1 {
        for j in i + 1..n {
            let s = (1 << i) | (1 << j);
            if delta[i][s] > 0.0 && delta[j][s] > 0.0 {
                let d =
                    (delta[i][s] * dp[i][i] + delta[j][s] * dp[j][i]) / (delta[i][s] + delta[j][s]);
                if d < minimum {
                    minimum = d;
                    result = edge(delta[i][s], delta[j][s], i, j, p);
                }
            }
        }
    }
    for [i, j, k, l] in FACES.into_iter().take(if n == 3 { 1 } else { 4 }) {
        let s = if n == 3 { 7 } else { 15 ^ (1 << l) };
        if delta[i][s] > 0.0 && delta[j][s] > 0.0 && delta[k][s] > 0.0 {
            let d = (delta[i][s] * dp[i][i] + delta[j][s] * dp[j][i] + delta[k][s] * dp[k][i])
                / (delta[i][s] + delta[j][s] + delta[k][s]);
            if d < minimum {
                minimum = d;
                result = face([delta[i][s], delta[j][s], delta[k][s]], [i, j, k], p);
            }
        }
    }
    result
}
fn others(i: usize) -> [usize; 3] {
    match i {
        0 => [1, 2, 3],
        1 => [0, 2, 3],
        2 => [0, 1, 3],
        _ => [0, 1, 2],
    }
}

// Scalar SSE arithmetic quiets signaling NaNs. H35's reusable vector helper
// retains input payloads; quiet only computed simplex points here. The vertex
// and count-one paths above are raw copies and must preserve signaling bits.
fn arithmetic(v: Vector) -> Vector {
    Vector(v.0.map(|x| {
        if x.is_nan() {
            f32::from_bits(x.to_bits() | 0x0040_0000)
        } else {
            x
        }
    }))
}
