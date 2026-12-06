//! Explicit-seed System.Random compatibility, .NET 10 CompatSeedImpl/CompatPrng.
//! Source-derived MIT code; copyright .NET Foundation and Contributors.
//! See ../../THIRD_PARTY_NOTICES.md for the upstream notice.
//! dotnet/runtime v10.0.0, System/Random.CompatImpl.cs:17-51,256-400.
//! Earlier runtimes called this Net5CompatSeedImpl. This is a port-only RNG
//! contract, not native Allegiance's CRT rand(). State is inline, allocation-free.
use std::fmt;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RandomError {
    NegativeMaximum(i32),
    ReversedRange,
}
impl RandomError {
    pub fn class(self) -> &'static str {
        "System.ArgumentOutOfRangeException"
    }
    pub fn message(self) -> String {
        match self {
            Self::NegativeMaximum(v) => format!(
                "maxValue ('{v}') must be a non-negative value. (Parameter 'maxValue')\nActual value was {v}."
            ),
            Self::ReversedRange => {
                "'minValue' cannot be greater than maxValue. (Parameter 'minValue')".into()
            }
        }
    }
}
impl fmt::Display for RandomError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.message())
    }
}
impl std::error::Error for RandomError {}

#[derive(Debug, Clone)]
pub struct NetRandom {
    seed_array: [i32; 56],
    inext: usize,
    inextp: usize,
}
impl NetRandom {
    pub fn new(seed: i32) -> Self {
        let subtraction = seed.checked_abs().unwrap_or(i32::MAX);
        let mut mj = 161_803_398 - subtraction;
        let mut seed_array = [0i32; 56];
        seed_array[55] = mj;
        let mut mk = 1;
        let mut ii = 0;
        for _ in 1..55 {
            ii += 21;
            if ii >= 55 {
                ii -= 55;
            }
            seed_array[ii] = mk;
            mk = mj.wrapping_sub(mk);
            if mk < 0 {
                mk = mk.wrapping_add(i32::MAX);
            }
            mj = seed_array[ii];
        }
        for _ in 1..5 {
            for i in 1..56 {
                let mut n = i + 30;
                if n >= 55 {
                    n -= 55;
                }
                seed_array[i] = seed_array[i].wrapping_sub(seed_array[1 + n]);
                if seed_array[i] < 0 {
                    seed_array[i] = seed_array[i].wrapping_add(i32::MAX);
                }
            }
        }
        Self {
            seed_array,
            inext: 0,
            inextp: 21,
        }
    }
    /// Next(): one subtractive sample in [0, Int32.MaxValue).
    pub fn next_i32(&mut self) -> i32 {
        self.inext += 1;
        if self.inext >= 56 {
            self.inext = 1;
        }
        self.inextp += 1;
        if self.inextp >= 56 {
            self.inextp = 1;
        }
        let mut value = self.seed_array[self.inext].wrapping_sub(self.seed_array[self.inextp]);
        if value == i32::MAX {
            value -= 1;
        }
        if value < 0 {
            value = value.wrapping_add(i32::MAX);
        }
        self.seed_array[self.inext] = value;
        value
    }
    pub fn next_double(&mut self) -> f64 {
        self.next_i32() as f64 * (1.0 / i32::MAX as f64)
    }
    /// Next(maxValue). Zero consumes a sample, as does an equal-endpoint range.
    pub fn next_max(&mut self, max: i32) -> Result<i32, RandomError> {
        if max < 0 {
            return Err(RandomError::NegativeMaximum(max));
        }
        Ok((self.next_double() * max as f64) as i32)
    }
    pub fn next_range(&mut self, min: i32, max: i32) -> Result<i32, RandomError> {
        if min > max {
            return Err(RandomError::ReversedRange);
        }
        let range = i64::from(max) - i64::from(min);
        if range <= i64::from(i32::MAX) {
            Ok((self.next_double() * range as f64) as i32 + min)
        } else {
            let mut value = self.next_i32();
            if self.next_i32() % 2 == 0 {
                value = -value;
            }
            let mut sample = value as f64;
            sample += (i32::MAX - 1) as f64;
            sample /= (2u32 * i32::MAX as u32 - 1) as f64;
            Ok(((sample * range as f64) as i64 + i64::from(min)) as i32)
        }
    }
}
