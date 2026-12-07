// The trust primitives RS-H33 needs, in std only. The workspace admits no
// crypto crate (`docs/plans/rust-server/DEPENDENCIES.md`: serde_json/serde_core
// only, and the RS-H33 brief allows only additive `[[test]]`/`[[example]]`
// blocks in `Cargo.toml`), so this module implements exactly what the C#
// identity path needs and nothing more:
//
// * SHA-256 and HMAC-SHA256 — the `ES256` JWT hash (`JoinTokens.cs:161`) and
//   the RFC 6979 DRBG of the proof-side signer,
// * P-256 field arithmetic (Montgomery form, cross-checked against the naive
//   shift-subtract reducer in the unit tests),
// * P-256 point arithmetic (Jacobian) and scalar multiplication,
// * ECDSA verification in the exact shape .NET's `ECDsa.VerifyData` uses on
//   Linux (OpenSSL: `r`,`s` in `[1, n-1]`, `v = x(u1*G + u2*Q) mod n == r`),
// * RFC 6979 deterministic signing — proof-side only. The server verifies, it
//   never signs; the signer exists so the Rust tests can round-trip a token
//   without committing any key material,
// * PEM/SPKI loading with the acceptance rules `Server.Identity.cs:99-101`
//   relies on (P-256 public key, compressed points decompressed like OpenSSL,
//   anything else refused), and
// * the base64/base64url codecs matching `JoinTokens.FromBase64Url`
//   (`JoinTokens.cs:176-183`).
//
// `#![forbid(unsafe_code)]` holds crate-wide; this file uses no unsafe.

/// SHA-256 initial hash values.
const H0: [u32; 8] = [
    0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
];

/// SHA-256 round constants.
const K: [u32; 64] = [
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
];

/// SHA-256 of `data` — the `ES256` hash of the ASCII signing input
/// (`JoinTokens.cs:160-162`).
pub fn sha256(data: &[u8]) -> [u8; 32] {
    let mut state = H0;
    let mut padded = data.to_vec();
    let bit_len = (data.len() as u64).wrapping_mul(8);
    padded.push(0x80);
    while padded.len() % 64 != 56 {
        padded.push(0);
    }
    padded.extend_from_slice(&bit_len.to_be_bytes());
    for block in padded.chunks_exact(64) {
        let array: &[u8; 64] = block.try_into().expect("chunked to 64");
        let mut w = [0u32; 64];
        for (index, slot) in w.iter_mut().enumerate().take(16) {
            *slot = u32::from_be_bytes([
                array[index * 4],
                array[index * 4 + 1],
                array[index * 4 + 2],
                array[index * 4 + 3],
            ]);
        }
        for index in 16..64 {
            let s0 = w[index - 15].rotate_right(7)
                ^ w[index - 15].rotate_right(18)
                ^ (w[index - 15] >> 3);
            let s1 = w[index - 2].rotate_right(17)
                ^ w[index - 2].rotate_right(19)
                ^ (w[index - 2] >> 10);
            w[index] = w[index - 16]
                .wrapping_add(s0)
                .wrapping_add(w[index - 7])
                .wrapping_add(s1);
        }
        let mut h = state;
        for index in 0..64 {
            // Σ1 operates on e (the fifth word), Ch on e,f,g.
            let s1 = h[4].rotate_right(6) ^ h[4].rotate_right(11) ^ h[4].rotate_right(25);
            let ch = (h[4] & h[5]) ^ (!h[4] & h[6]);
            let temp1 = h[7]
                .wrapping_add(s1)
                .wrapping_add(ch)
                .wrapping_add(K[index])
                .wrapping_add(w[index]);
            let s0 = h[0].rotate_right(2) ^ h[0].rotate_right(13) ^ h[0].rotate_right(22);
            let maj = (h[0] & h[1]) ^ (h[0] & h[2]) ^ (h[1] & h[2]);
            let temp2 = s0.wrapping_add(maj);
            h[7] = h[6];
            h[6] = h[5];
            h[5] = h[4];
            h[4] = h[3].wrapping_add(temp1);
            h[3] = h[2];
            h[2] = h[1];
            h[1] = h[0];
            h[0] = temp1.wrapping_add(temp2);
        }
        for (slot, value) in state.iter_mut().zip(h) {
            *slot = slot.wrapping_add(value);
        }
    }
    let mut out = [0u8; 32];
    for (index, value) in state.iter().enumerate() {
        out[index * 4..index * 4 + 4].copy_from_slice(&value.to_be_bytes());
    }
    out
}

/// HMAC-SHA256 (RFC 2104) — the RFC 6979 PRF.
pub fn hmac_sha256(key: &[u8], data: &[u8]) -> [u8; 32] {
    let mut block = [0u8; 64];
    if key.len() > 64 {
        block[..32].copy_from_slice(&sha256(key));
    } else {
        block[..key.len()].copy_from_slice(key);
    }
    let mut inner = Vec::with_capacity(64 + data.len());
    for byte in block {
        inner.push(byte ^ 0x36);
    }
    inner.extend_from_slice(data);
    let inner_digest = sha256(&inner);
    let mut outer = Vec::with_capacity(96);
    for byte in block {
        outer.push(byte ^ 0x5c);
    }
    outer.extend_from_slice(&inner_digest);
    sha256(&outer)
}

// ---------------------------------------------------------------------------
// 256-bit integers. Little-endian u64 limbs.
// ---------------------------------------------------------------------------

/// A 256-bit unsigned integer, little-endian limbs.
pub type U256 = [u64; 4];

/// `p = 2^256 - 2^224 + 2^192 + 2^96 - 1` — the secp256r1 field prime.
pub const P: U256 = [
    0xffffffff_ffffffff,
    0x00000000_ffffffff,
    0x00000000_00000000,
    0xffffffff_00000001,
];

/// `n` — the secp256r1 group order.
pub const N: U256 = [
    0xf3b9cac2_fc632551,
    0xbce6faad_a7179e84,
    0xffffffff_ffffffff,
    0xffffffff_00000000,
];

/// `n - 2` (the Fermat exponent for inverses mod n; n is prime).
pub const N_MINUS_2: U256 = [
    0xf3b9_cac2_fc63_254f,
    0xbce6_faad_a717_9e84,
    0xffff_ffff_ffff_ffff,
    0xffff_ffff_0000_0000,
];

/// `n - 1` (Fermat: `a^(n-1) ≡ 1`).
pub const N_MINUS_1: U256 = [
    0xf3b9cac2_fc632550,
    0xbce6faad_a7179e84,
    0xffffffff_ffffffff,
    0xffffffff_00000000,
];

/// `p - 2` (the Fermat exponent for field inverses; p is prime).
const P_MINUS_2: U256 = [
    0xffffffff_fffffffd,
    0x00000000_ffffffff,
    0x00000000_00000000,
    0xffffffff_00000001,
];

/// `2^256 mod p` = `2^224 - 2^192 - 2^96 + 1` (folds the accumulator's ninth
/// word back into four limbs inside the Montgomery reducer).
const TWO_256_MOD_P: U256 = [
    0x00000000_00000001,
    0xffffffff_00000000,
    0xffffffff_ffffffff,
    0x00000000_fffffffe,
];

/// `2^256 mod n` (folds a carry out of the scalar-order addition).
const TWO_256_MOD_N: U256 = [
    0x0c46353d_039cdaaf,
    0x43190552_58e8617b,
    0x00000000_00000000,
    0x00000000_ffffffff,
];

/// The curve `b` coefficient (`y² = x³ - 3x + b`), for the on-curve check.
const B: U256 = [
    0x3bce3c3e_27d2604b,
    0x651d06b0_cc53b0f6,
    0xb3ebbd55_769886bc,
    0x5ac635d8_aa3a93e7,
];

/// The generator x coordinate.
pub const GX: U256 = [
    0xf4a13945_d898c296,
    0x77037d81_2deb33a0,
    0xf8bce6e5_63a440f2,
    0x6b17d1f2_e12c4247,
];

/// The generator y coordinate.
pub const GY: U256 = [
    0xcbb64068_37bf51f5,
    0x2bce3357_6b315ece,
    0x8ee7eb4a_7c0f9e16,
    0x4fe342e2_fe1a7f9b,
];

/// Interpret big-endian bytes as little-endian limbs.
pub fn from_be(bytes: &[u8; 32]) -> U256 {
    let mut out = [0u64; 4];
    for index in 0..4 {
        let mut word = [0u8; 8];
        word.copy_from_slice(&bytes[index * 8..index * 8 + 8]);
        out[3 - index] = u64::from_be_bytes(word);
    }
    out
}

/// Write little-endian limbs as big-endian bytes.
pub fn to_be(value: &U256) -> [u8; 32] {
    let mut out = [0u8; 32];
    for index in 0..4 {
        out[index * 8..index * 8 + 8].copy_from_slice(&value[3 - index].to_be_bytes());
    }
    out
}

/// `a >= b`.
pub fn ge(a: &U256, b: &U256) -> bool {
    for index in (0..4).rev() {
        if a[index] != b[index] {
            return a[index] > b[index];
        }
    }
    true
}

/// `a - b` assuming `a >= b`.
pub fn sub(a: &U256, b: &U256) -> U256 {
    let mut out = [0u64; 4];
    let mut borrow = 0u64;
    for index in 0..4 {
        let (diff, borrow1) = a[index].overflowing_sub(b[index]);
        let (diff2, borrow2) = diff.overflowing_sub(borrow);
        out[index] = diff2;
        borrow = borrow1 as u64 + borrow2 as u64;
    }
    out
}

/// `a + b` with the carry out.
fn add_carry(a: &U256, b: &U256) -> (U256, u64) {
    let mut out = [0u64; 4];
    let mut carry = 0u64;
    for index in 0..4 {
        let (sum, carry1) = a[index].overflowing_add(b[index]);
        let (sum2, carry2) = sum.overflowing_add(carry);
        out[index] = sum2;
        carry = carry1 as u64 + carry2 as u64;
    }
    (out, carry)
}

/// `a + b (mod p)` for values below p (canonical-field addition).
pub fn add_mod(a: &U256, b: &U256) -> U256 {
    let (sum, carry) = add_carry(a, b);
    if carry != 0 || ge(&sum, &P) {
        sub(&sum, &P)
    } else {
        sum
    }
}

/// Schoolbook 4x4 -> 8 limb product.
fn mul_wide(a: &U256, b: &U256) -> [u64; 8] {
    let mut out = [0u64; 8];
    for i in 0..4 {
        let mut carry = 0u128;
        for j in 0..4 {
            let current = (a[i] as u128) * (b[j] as u128) + (out[i + j] as u128) + carry;
            out[i + j] = current as u64;
            carry = current >> 64;
        }
        let mut index = i + 4;
        while carry != 0 {
            let current = (out[index] as u128) + carry;
            out[index] = current as u64;
            carry = current >> 64;
            index += 1;
        }
    }
    out
}

/// Naive modular product (shift-subtract reduction). Correct, slow — used for
/// the scalar-order arithmetic, the one-time constant derivations and as the
/// Montgomery cross-check in the tests.
pub fn mul_mod(a: &U256, b: &U256, modulus: &U256) -> U256 {
    let mut product = mul_wide(a, b);
    for bit in (0..=255).rev() {
        let (limb, offset) = (bit / 64, bit % 64);
        // shifted = modulus << bit, laid out over the eight product words.
        let mut shifted = [0u64; 8];
        let mut carry = 0u64;
        for (index, modulus_word) in modulus.iter().enumerate() {
            let target = limb + index;
            if target >= 8 {
                break;
            }
            shifted[target] = if offset == 0 {
                *modulus_word
            } else {
                (modulus_word << offset) | carry
            };
            carry = if offset == 0 {
                0
            } else {
                modulus_word >> (64 - offset)
            };
        }
        // The top carry lands in the word above the four (limb <= 3 keeps
        // limb + 4 <= 7; a carry past word 7 would exceed any product).
        if carry != 0 && limb + 4 < 8 {
            shifted[limb + 4] = carry;
        }
        // product >= shifted?
        let mut at_least = true;
        for index in (0..8).rev() {
            if product[index] != shifted[index] {
                at_least = product[index] > shifted[index];
                break;
            }
        }
        if at_least {
            let mut borrow = 0u64;
            for index in 0..8 {
                let (diff, borrow1) = product[index].overflowing_sub(shifted[index]);
                let (diff2, borrow2) = diff.overflowing_sub(borrow);
                product[index] = diff2;
                borrow = borrow1 as u64 + borrow2 as u64;
            }
        }
    }
    [product[0], product[1], product[2], product[3]]
}

/// Modular exponentiation with the naive reducer (LSB-first square-and-
/// multiply).
pub fn pow_mod(base: &U256, exponent: &U256, modulus: &U256) -> U256 {
    let mut result = [0u64; 4];
    result[0] = 1;
    let mut base = *base;
    for limb in exponent.iter() {
        for bit in 0..64 {
            if (limb >> bit) & 1 == 1 {
                result = mul_mod(&result, &base, modulus);
            }
            base = mul_mod(&base, &base, modulus);
        }
    }
    result
}

// ---------------------------------------------------------------------------
// Montgomery form for the field prime (the hot path).
// ---------------------------------------------------------------------------

/// Montgomery constant for p: the true `p ≡ -1 (mod 2^64)` (its low limb is
/// all ones), so `p·1 ≡ -1` and n' = 1.
const MONT_NPR: u64 = 1;

/// `R² mod p`, derived once from the naive reducer.
fn r_squared() -> U256 {
    let mut base = [0u64; 4];
    base[0] = 2;
    let mut result = [0u64; 4];
    result[0] = 1;
    for bit in (0..10).rev() {
        result = mul_mod(&result, &result, &P);
        if (512u32 >> bit) & 1 == 1 {
            result = mul_mod(&result, &base, &P);
        }
        base = mul_mod(&base, &base, &P);
    }
    result
}

fn r_squared_cached() -> &'static U256 {
    use std::sync::OnceLock;
    static CACHE: OnceLock<U256> = OnceLock::new();
    CACHE.get_or_init(r_squared)
}

/// Montgomery reduction: `(t + Σ mᵢ·N·2⁶⁴ⁱ) / 2²⁵⁶` for `t < N·R`, for any
/// odd 256-bit `N` with its Montgomery constant `npr` (N·npr ≡ -1 mod 2⁶⁴).
///
/// The accumulator gets one extra word: `t < N·R` bounds the accumulator
/// below `2N·R`, so the quotient sits below `2N`; the ninth word folds with
/// `2^256 mod N` and one conditional subtraction canonicalises.
fn montgomery_reduce(t: &[u64; 8], modulus: &U256, npr: u64, two256: &U256) -> U256 {
    let mut acc = [0u64; 9];
    acc[..8].copy_from_slice(t);
    for index in 0..4 {
        let m = acc[index].wrapping_mul(npr);
        if m == 0 {
            continue;
        }
        let mut carry = 0u128;
        for (inner, modulus_word) in modulus.iter().enumerate() {
            let target = index + inner;
            let sum = (acc[target] as u128) + (m as u128) * (*modulus_word as u128) + carry;
            acc[target] = sum as u64;
            carry = sum >> 64;
        }
        let mut top = index + 4;
        while carry != 0 {
            let sum = (acc[top] as u128) + carry;
            acc[top] = sum as u64;
            carry = sum >> 64;
            top += 1;
        }
        debug_assert!(carry == 0, "accumulator overflow");
    }
    let mut out = [acc[4], acc[5], acc[6], acc[7]];
    if acc[8] != 0 {
        out = add_carry(&out, two256).0;
    } else if ge(&out, modulus) {
        out = sub(&out, modulus);
    }
    out
}

/// The field-prime specialization.
fn reduce_p(t: &[u64; 8]) -> U256 {
    montgomery_reduce(t, &P, MONT_NPR, &TWO_256_MOD_P)
}

/// One Montgomery multiplication of two field elements in Montgomery form.
pub fn mont_mul(a: &U256, b: &U256) -> U256 {
    let wide = mul_wide(a, b);
    reduce_p(&wide)
}

/// Montgomery squaring.
pub fn mont_sqr(a: &U256) -> U256 {
    mont_mul(a, a)
}

/// Montgomery addition of two field elements in Montgomery form (both < p).
pub fn mont_add(a: &U256, b: &U256) -> U256 {
    let (sum, carry) = add_carry(a, b);
    if carry != 0 || ge(&sum, &P) {
        sub(&sum, &P)
    } else {
        sum
    }
}

/// Montgomery subtraction (both operands < p).
pub fn mont_sub(a: &U256, b: &U256) -> U256 {
    let (diff, borrow) = sub_carry(a, b);
    if borrow != 0 {
        add_carry(&diff, &P).0
    } else {
        diff
    }
}

fn sub_carry(a: &U256, b: &U256) -> (U256, u64) {
    let mut out = [0u64; 4];
    let mut borrow = 0u64;
    for index in 0..4 {
        let (diff, borrow1) = a[index].overflowing_sub(b[index]);
        let (diff2, borrow2) = diff.overflowing_sub(borrow);
        out[index] = diff2;
        borrow = borrow1 as u64 + borrow2 as u64;
    }
    (out, borrow)
}

/// Canonical addition of a small scalar (group-law identity support).
pub fn add_mod_small(a: &U256, value: u64) -> U256 {
    add_mod(a, &[value, 0, 0, 0])
}

/// `2a mod p`.
pub fn mont_dbl(a: &U256) -> U256 {
    mont_add(a, a)
}

/// `3a mod p`.
pub fn mont_triple(a: &U256) -> U256 {
    mont_add(&mont_dbl(a), a)
}

/// `8a mod p`.
fn mont_eight(a: &U256) -> U256 {
    let mut out = *a;
    for _ in 0..3 {
        out = mont_dbl(&out);
    }
    out
}

/// Enter the Montgomery domain.
pub fn to_mont(x: &U256) -> U256 {
    let wide = mul_wide(x, r_squared_cached());
    reduce_p(&wide)
}

/// Leave the Montgomery domain.
pub fn from_mont(x: &U256) -> U256 {
    let mut buffer = [0u64; 8];
    buffer[..4].copy_from_slice(x);
    reduce_p(&buffer)
}

/// The Montgomery form of 1.
pub fn mont_one() -> U256 {
    to_mont(&[1, 0, 0, 0])
}

/// Square-and-multiply entirely in the Montgomery domain, most-significant
/// bit first: square the accumulator every step, multiply by the (constant)
/// base at each set bit. `r2` is `R² mod modulus`, used only to seed the
/// accumulator with 1.
fn pow_mont(
    base: &U256,
    exponent: &U256,
    modulus: &U256,
    npr: u64,
    two256: &U256,
    r2: &U256,
) -> U256 {
    let seed = mul_wide(&[1, 0, 0, 0], r2);
    let mut result = montgomery_reduce(&seed, modulus, npr, two256);
    for limb in exponent.iter().rev() {
        for bit in (0..64).rev() {
            let wide = mul_wide(&result, &result);
            result = montgomery_reduce(&wide, modulus, npr, two256);
            if (limb >> bit) & 1 == 1 {
                let wide = mul_wide(&result, base);
                result = montgomery_reduce(&wide, modulus, npr, two256);
            }
        }
    }
    result
}

/// Field inverse in Montgomery form (Fermat: `x^(p-2)`, Montgomery domain).
pub fn mont_inv(x: &U256) -> U256 {
    pow_mont(
        x,
        &P_MINUS_2,
        &P,
        MONT_NPR,
        &TWO_256_MOD_P,
        r_squared_cached(),
    )
}

/// The order-modulus Montgomery constants: `n·N_NPR ≡ -1 (mod 2^64)`,
/// `R² mod n` and `2^256 mod n`.
const N_NPR: u64 = 0xccd1_c8aa_ee00_bc4f;
const N_R2: U256 = [
    0x8324_4c95_be79_eea2,
    0x4699_799c_49bd_6fa6,
    0x2845_b239_2b6b_ec59,
    0x66e1_2d94_f3d9_5620,
];

/// Enter the order-Montgomery domain.
fn to_mont_n(x: &U256) -> U256 {
    let wide = mul_wide(x, &N_R2);
    montgomery_reduce(&wide, &N, N_NPR, &TWO_256_MOD_N)
}

/// Leave the order-Montgomery domain.
fn from_mont_n(x: &U256) -> U256 {
    let mut buffer = [0u64; 8];
    buffer[..4].copy_from_slice(x);
    montgomery_reduce(&buffer, &N, N_NPR, &TWO_256_MOD_N)
}

// ---------------------------------------------------------------------------
// Curve points: Jacobian coordinates, Montgomery-domain limbs. `None` is the
// point at infinity (z = 0 encodes it, matching the C# point-at-infinity
// rejection: OpenSSL refuses to verify against an invalid projective point).
// ---------------------------------------------------------------------------

/// A P-256 point in Jacobian coordinates (affine `(x/z², y/z³)`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Point {
    pub x: U256,
    pub y: U256,
    pub z: U256,
}

impl Point {
    fn is_identity(&self) -> bool {
        self.z == [0; 4]
    }

    /// Point doubling on `y² = x³ - 3x + b` (Hankerson's Jacobian formulas).
    fn double(&self) -> Point {
        if self.is_identity() {
            return *self;
        }
        let xx = mont_sqr(&self.x);
        let yy = mont_sqr(&self.y);
        let yyyy = mont_sqr(&yy);
        let zz = mont_sqr(&self.z);
        // S = 4XY² = 2((X+Y²)² − X² − Y⁴).
        let x_plus_yy = mont_add(&self.x, &yy);
        let mut s = mont_sub(&mont_sqr(&x_plus_yy), &xx);
        s = mont_sub(&s, &yyyy);
        s = mont_dbl(&s);
        // M = 3X² + aZ⁴ with a = -3.
        let z4 = mont_sqr(&zz);
        let m = mont_sub(&mont_triple(&xx), &mont_triple(&z4));
        // X₃ = M² − 2S, Y₃ = M(S − X₃) − 8Y⁴, Z₃ = (Y+Z)² − Y² − Z² = 2YZ.
        let x3 = mont_sub(&mont_sqr(&m), &mont_dbl(&s));
        let y3 = mont_sub(&mont_mul(&mont_sub(&s, &x3), &m), &mont_eight(&yyyy));
        let y_plus_z = mont_add(&self.y, &self.z);
        let z3 = mont_sub(&mont_sub(&mont_sqr(&y_plus_z), &yy), &zz);
        Point {
            x: x3,
            y: y3,
            z: z3,
        }
    }

    /// Public wrapper for the tests' group-law identity.
    pub fn add_pub(&self, other: &Point) -> Point {
        self.add(other)
    }

    /// Jacobian + Jacobian addition (add-2007-bl, safe for a = -3).
    fn add(&self, other: &Point) -> Point {
        if self.is_identity() {
            return *other;
        }
        if other.is_identity() {
            return *self;
        }
        let z1z1 = mont_sqr(&self.z);
        let z2z2 = mont_sqr(&other.z);
        let u1 = mont_mul(&self.x, &z2z2);
        let u2 = mont_mul(&other.x, &z1z1);
        let s1 = mont_mul(&mont_mul(&self.y, &other.z), &z2z2);
        let s2 = mont_mul(&mont_mul(&other.y, &self.z), &z1z1);
        let h = mont_sub(&u2, &u1);
        if h == [0; 4] {
            let r = mont_sub(&s2, &s1);
            return if r == [0; 4] {
                self.double()
            } else {
                Point {
                    x: [0; 4],
                    y: [0; 4],
                    z: [0; 4],
                }
            };
        }
        // add-2007-bl with the EFD scaling: r = 2(S₂−S₁), i = (2H)²,
        // j = H·i, v = U₁·i; X₃ = r²−j−2v, Y₃ = r(v−X₃)−2S₁j, Z₃ = ((Z₁+Z₂)²
        // −Z₁²−Z₂²)·H.
        let r = mont_dbl(&mont_sub(&s2, &s1));
        let i = mont_sqr(&mont_dbl(&h));
        let j = mont_mul(&h, &i);
        let v = mont_mul(&u1, &i);
        let rr = mont_sqr(&r);
        let x3 = mont_sub(&mont_sub(&rr, &j), &mont_dbl(&v));
        let y3 = mont_sub(
            &mont_mul(&r, &mont_sub(&v, &x3)),
            &mont_dbl(&mont_mul(&s1, &j)),
        );
        let z_plus = mont_add(&self.z, &other.z);
        let z3 = mont_mul(&mont_sub(&mont_sub(&mont_sqr(&z_plus), &z1z1), &z2z2), &h);
        Point {
            x: x3,
            y: y3,
            z: z3,
        }
    }
}

/// The generator, in Montgomery form.
pub fn generator() -> Point {
    Point {
        x: to_mont(&GX),
        y: to_mont(&GY),
        z: mont_one(),
    }
}

/// `k·P` by double-and-add, most-significant bit first: double the
/// accumulator every step, add the base at each set bit.
pub fn scalar_mul(k: &U256, point: &Point) -> Point {
    let mut result = Point {
        x: [0; 4],
        y: [0; 4],
        z: [0; 4],
    };
    for limb in k.iter().rev() {
        for bit in (0..64).rev() {
            result = result.double();
            if (limb >> bit) & 1 == 1 {
                result = result.add(point);
            }
        }
    }
    result
}

/// Affine coordinates, or `None` for the point at infinity.
pub fn to_affine(point: &Point) -> Option<(U256, U256)> {
    if point.z == [0; 4] {
        return None;
    }
    let z_inv = mont_inv(&point.z);
    let z_inv2 = mont_sqr(&z_inv);
    let x = mont_mul(&point.x, &z_inv2);
    let z_inv3 = mont_mul(&z_inv2, &z_inv);
    let y = mont_mul(&point.y, &z_inv3);
    Some((x, y))
}

/// Is the affine point (in Montgomery limbs) on the curve?
pub fn on_curve(x: &U256, y: &U256) -> bool {
    // y² = x³ - 3x + b, all in the Montgomery domain.
    let lhs = mont_sqr(y);
    let x2 = mont_sqr(x);
    let x3 = mont_mul(&x2, x);
    let three_x = mont_triple(x);
    let rhs = mont_add(&mont_sub(&x3, &three_x), &to_mont(&B));
    lhs == rhs
}

// ---------------------------------------------------------------------------
// ECDSA (P-256, SHA-256, fixed-field 64-byte signatures).
// ---------------------------------------------------------------------------

/// Reduce a 256-bit value mod n (n ≈ 2^256; one conditional subtraction).
fn reduce_n(value: &U256) -> U256 {
    if ge(value, &N) {
        sub(value, &N)
    } else {
        *value
    }
}

/// Inverse mod n (Fermat: `a^(n-2)`, Montgomery domain).
fn inv_n(value: &U256) -> U256 {
    from_mont_n(&pow_mont(
        &to_mont_n(value),
        &N_MINUS_2,
        &N,
        N_NPR,
        &TWO_256_MOD_N,
        &N_R2,
    ))
}

/// ECDSA verify against the public point `q`, OpenSSL semantics:
/// `1 ≤ r,s < n`, `u1·G + u2·Q ≠ ∞`, `x(u1·G + u2·Q) mod n == r`.
pub fn ecdsa_verify(q: &Point, digest: &[u8; 32], signature: &[u8; 64]) -> bool {
    let r = from_be(signature[..32].try_into().expect("64-byte signature"));
    let s = from_be(signature[32..].try_into().expect("64-byte signature"));
    if r == [0; 4] || s == [0; 4] || ge(&r, &N) || ge(&s, &N) {
        return false;
    }
    let e = reduce_n(&from_be(digest));
    let w = inv_n(&s);
    let u1 = mul_mod(&e, &w, &N);
    let u2 = mul_mod(&r, &w, &N);
    let sum = scalar_mul(&u1, &generator()).add(&scalar_mul(&u2, q));
    let (x, _) = match to_affine(&sum) {
        Some(affine) => affine,
        None => return false,
    };
    let v = reduce_n(&from_mont(&x));
    v == r
}

/// RFC 6979 deterministic ECDSA sign (proof-side only; the server verifies).
/// Returns the fixed-field 64-byte `r‖s` form .NET's
/// `DSASignatureFormat.IeeeP1363FixedFieldConcatenation` uses.
pub fn rfc6979_sign(private: &U256, digest: &[u8; 32]) -> [u8; 64] {
    let e = reduce_n(&from_be(digest));
    // RFC 6979 §3.2: seed K and V, then draw T candidates until one lands in
    // [1, n-1]; a candidate that yields r = 0 or s = 0 re-keys with V‖0x01.
    let mut v = [1u8; 32];
    let mut k = [0u8; 32];
    let mut seed = Vec::with_capacity(97);
    seed.extend_from_slice(&v);
    seed.push(0);
    seed.extend_from_slice(&to_be(private));
    seed.extend_from_slice(digest);
    k = hmac_sha256(&k, &seed);
    v = hmac_sha256(&v, &[]);
    seed.clear();
    seed.extend_from_slice(&v);
    seed.push(1);
    seed.extend_from_slice(&to_be(private));
    seed.extend_from_slice(digest);
    k = hmac_sha256(&k, &seed);
    v = hmac_sha256(&v, &[]);
    let zero = [0u64; 4];
    loop {
        // Step h: T = HMAC_K(V) until T is a valid nonce.
        let nonce = loop {
            v = hmac_sha256(&k, &v);
            let candidate = from_be(&v);
            if candidate != zero && !ge(&candidate, &N) {
                break candidate;
            }
            let mut retry = Vec::with_capacity(33);
            retry.extend_from_slice(&v);
            retry.push(0);
            k = hmac_sha256(&k, &retry);
            v = hmac_sha256(&v, &[]);
        };
        let point = scalar_mul(&nonce, &generator());
        let (x, _) = to_affine(&point).expect("k·G is never the identity");
        let r = reduce_n(&from_mont(&x));
        if r != zero {
            let rd = mul_mod(&r, private, &N);
            let (sum, carry) = add_carry(&e, &rd);
            // e + rd < 2n: fold a carry with 2^256 mod n, else one subtraction.
            let sum = if carry != 0 {
                add_carry(&sum, &TWO_256_MOD_N).0
            } else if ge(&sum, &N) {
                sub(&sum, &N)
            } else {
                sum
            };
            let s = mul_mod(&sum, &inv_n(&nonce), &N);
            if s != zero {
                let mut out = [0u8; 64];
                out[..32].copy_from_slice(&to_be(&r));
                out[32..].copy_from_slice(&to_be(&s));
                return out;
            }
        }
        // Step h retry: K = HMAC_K(V‖0x01), V = HMAC_K(V).
        let mut retry = Vec::with_capacity(33);
        retry.extend_from_slice(&v);
        retry.push(1);
        k = hmac_sha256(&k, &retry);
        v = hmac_sha256(&v, &[]);
    }
}

// ---------------------------------------------------------------------------
// PEM / SPKI public-key loading (`ECDsa.ImportFromPem`, Server.Identity.cs).
// ---------------------------------------------------------------------------

/// What the loaded public key is: the curve bit size .NET would report as
/// `KeySize`, or an unknown curve OID.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Curve {
    /// prime256v1 / secp256r1 — the only curve ES256 accepts.
    P256,
    /// A curve .NET knows but ES256 refuses (signature length mismatch).
    Other(u16),
}

/// A loaded P-256-family public key.
#[derive(Clone, Copy, Debug)]
pub struct PublicPoint {
    /// The .NET `KeySize` the curve reports.
    pub curve: Curve,
    /// The affine point in Montgomery form (only meaningful for `P256`).
    pub point: Point,
}

/// A key-load failure, by the .NET exception class the C# path reports:
/// PEM/DER/OID-level refusals are `ArgumentException` ("No supported key
/// formats were found"), a point the curve rejects is
/// `OpenSslCryptographicException`.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum KeyLoadError {
    /// The PEM/SPKI structure, algorithm or encoding was not recognisable.
    Format,
    /// A well-formed EC key whose point the curve refuses.
    Point,
}

/// Parse a PEM public key the way `ECDsa.ImportFromPem` accepts one: a
/// `-----BEGIN PUBLIC KEY-----` block holding an SPKI DER structure with an
/// `ecPublicKey` algorithm identifier. Uncompressed and (like OpenSSL)
/// compressed points are accepted; the point must be on its curve.
pub fn load_public_key(pem: &str) -> Result<PublicPoint, KeyLoadError> {
    let der = pem_spki_der(pem).ok_or(KeyLoadError::Format)?;
    let mut cursor = DerReader::new(&der);
    let mut outer = cursor.sequence().ok_or(KeyLoadError::Format)?;
    let mut algorithm = outer.sequence().ok_or(KeyLoadError::Format)?;
    let algorithm_oid = algorithm.object_identifier().ok_or(KeyLoadError::Format)?;
    if algorithm_oid != [0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01].as_slice() {
        return Err(KeyLoadError::Format); // not ecPublicKey
    }
    let curve_oid = algorithm.object_identifier().ok_or(KeyLoadError::Format)?;
    let bit_string = outer.bit_string().ok_or(KeyLoadError::Format)?;
    let curve = match curve_oid {
        [0x2a, 0x86, 0x48, 0xce, 0x3d, 0x03, 0x01, 0x07] => Curve::P256,
        [0x2b, 0x81, 0x04, 0x00, 0x22] => Curve::Other(384),
        [0x2b, 0x81, 0x04, 0x00, 0x23] => Curve::Other(521),
        [0x2a, 0x86, 0x48, 0xce, 0x38, 0x01, 0x01] => Curve::Other(256), // secp256k1: KeySize 256, but wrong curve
        _ => return Err(KeyLoadError::Format),
    };
    if curve != Curve::P256 {
        // .NET imports these keys; ES256 verification then always fails (the
        // 64-byte signature never matches the curve arithmetic). The point is
        // not needed.
        return Ok(PublicPoint {
            curve,
            point: Point {
                x: [0; 4],
                y: [0; 4],
                z: mont_one(),
            },
        });
    }
    if bit_string.first() != Some(&0) {
        return Err(KeyLoadError::Format);
    }
    let point_bytes = &bit_string[1..];
    let (x, y) = decode_point(point_bytes)?;
    let xm = to_mont(&x);
    let ym = to_mont(&y);
    if !on_curve(&xm, &ym) {
        return Err(KeyLoadError::Point);
    }
    Ok(PublicPoint {
        curve,
        point: Point {
            x: xm,
            y: ym,
            z: mont_one(),
        },
    })
}

/// Extract the SPKI DER body from a PEM public-key block.
fn pem_spki_der(pem: &str) -> Option<Vec<u8>> {
    let begin = "-----BEGIN PUBLIC KEY-----";
    let end = "-----END PUBLIC KEY-----";
    let start = pem.find(begin)? + begin.len();
    let stop = pem[start..].find(end)? + start;
    let body: String = pem[start..stop]
        .chars()
        .filter(|c| !c.is_whitespace())
        .collect();
    base64_decode(&body).map(|bytes| bytes.to_vec())
}

/// Decode an uncompressed (0x04‖X‖Y) or compressed (0x02/0x03‖X) point,
/// recovering y from the curve equation when compressed (p ≡ 3 mod 4, so the
/// square root is `v^((p+1)/4)` and the parity bit picks the root).
fn decode_point(bytes: &[u8]) -> Result<(U256, U256), KeyLoadError> {
    match bytes {
        [0x04, rest @ ..] if rest.len() == 64 => {
            let x = from_be(&rest[..32].try_into().expect("32 bytes"));
            let y = from_be(&rest[32..].try_into().expect("32 bytes"));
            if ge(&x, &P) || ge(&y, &P) {
                return Err(KeyLoadError::Point);
            }
            Ok((x, y))
        }
        [prefix @ (0x02 | 0x03), rest @ ..] if rest.len() == 32 => {
            let x = from_be(rest.try_into().expect("32 bytes"));
            if ge(&x, &P) {
                return Err(KeyLoadError::Point);
            }
            let xm = to_mont(&x);
            let x2 = mont_sqr(&xm);
            let x3 = mont_mul(&x2, &xm);
            let three_x = mont_triple(&xm);
            let v = mont_add(&mont_sub(&x3, &three_x), &to_mont(&B));
            // p ≡ 3 (mod 4), so y = v^((p+1)/4); (p+1)/4 = 2^254 - 2^222 +
            // 2^190 + 2^94.
            let p_plus_1_over_4: U256 = [
                0x0000_0000_0000_0000,
                0x0000_0000_4000_0000,
                0x4000_0000_0000_0000,
                0x3fff_ffff_c000_0000,
            ];
            let y_root = pow_mod(&from_mont(&v), &p_plus_1_over_4, &P);
            let odd = (y_root[0] & 1) == 1;
            let want_odd = *prefix == 0x03;
            let y = if odd == want_odd {
                y_root
            } else {
                sub(&P, &y_root)
            };
            if !on_curve(&xm, &to_mont(&y)) {
                return Err(KeyLoadError::Point);
            }
            Ok((x, y))
        }
        _ => Err(KeyLoadError::Point),
    }
}

/// A minimal DER walker for the SPKI shapes .NET accepts.
struct DerReader<'a> {
    data: &'a [u8],
}

impl<'a> DerReader<'a> {
    fn new(data: &'a [u8]) -> Self {
        Self { data }
    }

    fn read_tlv(&mut self) -> Option<(u8, &'a [u8])> {
        if self.data.is_empty() {
            return None;
        }
        let tag = self.data[0];
        let mut cursor = 1;
        if cursor >= self.data.len() {
            return None;
        }
        let first = self.data[cursor];
        cursor += 1;
        let length = if first < 0x80 {
            first as usize
        } else {
            let count = (first & 0x7f) as usize;
            if count == 0 || count > 4 || cursor + count > self.data.len() {
                return None;
            }
            let mut value = 0usize;
            for _ in 0..count {
                value = (value << 8) | self.data[cursor] as usize;
                cursor += 1;
            }
            value
        };
        if cursor + length > self.data.len() {
            return None;
        }
        let value = &self.data[cursor..cursor + length];
        self.data = &self.data[cursor + length..];
        Some((tag, value))
    }

    fn sequence(&mut self) -> Option<DerReader<'a>> {
        let (tag, value) = self.read_tlv()?;
        if tag != 0x30 {
            return None;
        }
        Some(DerReader::new(value))
    }

    fn object_identifier(&mut self) -> Option<&'a [u8]> {
        let (tag, value) = self.read_tlv()?;
        if tag != 0x06 || value.is_empty() {
            return None;
        }
        Some(value)
    }

    fn bit_string(&mut self) -> Option<&'a [u8]> {
        let (tag, value) = self.read_tlv()?;
        if tag != 0x03 {
            return None;
        }
        Some(value)
    }
}

// ---------------------------------------------------------------------------
// Base64 and base64url (JoinTokens.cs:176-183).
// ---------------------------------------------------------------------------

/// `JoinTokens.Base64Url`: standard base64 without padding, `-`/`_` alphabet.
pub fn base64url_encode(value: &[u8]) -> String {
    let standard = base64_encode(value);
    standard
        .trim_end_matches('=')
        .replace('+', "-")
        .replace('/', "_")
}

/// Standard base64 (with padding), matching `Convert.ToBase64String`.
pub fn base64_encode(value: &[u8]) -> String {
    const ALPHABET: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::with_capacity(value.len().div_ceil(3) * 4);
    for chunk in value.chunks(3) {
        let b0 = chunk[0] as u32;
        let b1 = *chunk.get(1).unwrap_or(&0) as u32;
        let b2 = *chunk.get(2).unwrap_or(&0) as u32;
        let group = (b0 << 16) | (b1 << 8) | b2;
        out.push(ALPHABET[(group >> 18) as usize & 63] as char);
        out.push(ALPHABET[(group >> 12) as usize & 63] as char);
        if chunk.len() > 1 {
            out.push(ALPHABET[(group >> 6) as usize & 63] as char);
        } else {
            out.push('=');
        }
        if chunk.len() > 2 {
            out.push(ALPHABET[group as usize & 63] as char);
        } else {
            out.push('=');
        }
    }
    out
}

/// `Convert.FromBase64String` semantics: whitespace is skipped, the length
/// must not be `≡ 1 (mod 4)`, every character must be in the alphabet, and
/// trailing bits in the last quantum are ignored (not validated).
fn base64_decode(value: &str) -> Option<Vec<u8>> {
    fn digit(byte: u8) -> Option<u32> {
        match byte {
            b'A'..=b'Z' => Some((byte - b'A') as u32),
            b'a'..=b'z' => Some((byte - b'a') as u32 + 26),
            b'0'..=b'9' => Some((byte - b'0') as u32 + 52),
            b'+' => Some(62),
            b'/' => Some(63),
            _ => None,
        }
    }
    let filtered: Vec<u8> = value
        .bytes()
        .filter(|byte| !byte.is_ascii_whitespace())
        .collect();
    if filtered.len() % 4 == 1 {
        return None;
    }
    let mut out = Vec::with_capacity(filtered.len() / 4 * 3);
    for chunk in filtered.chunks(4) {
        let mut quantum = [0u32; 4];
        let mut used = 0;
        let mut padded = false;
        for (index, byte) in chunk.iter().enumerate() {
            if *byte == b'=' {
                // Nothing but '=' may follow the first one ("AB=C" is refused).
                if index < 2 || chunk[index + 1..].iter().any(|b| *b != b'=') {
                    return None;
                }
                padded = true;
                break;
            }
            quantum[index] = digit(*byte)?;
            used += 1;
        }
        let _ = padded;
        if used == 0 {
            return None;
        }
        let group = (quantum[0] << 18) | (quantum[1] << 12) | (quantum[2] << 6) | quantum[3];
        out.push((group >> 16) as u8);
        if used > 2 {
            out.push((group >> 8) as u8);
        }
        if used > 3 {
            out.push(group as u8);
        }
    }
    Some(out)
}

/// `JoinTokens.FromBase64Url`: refuse anything outside the URL alphabet, then
/// standard decode with right-padding.
pub fn from_base64url(value: &str) -> Option<Vec<u8>> {
    if value
        .chars()
        .any(|c| !c.is_ascii_alphanumeric() && c != '-' && c != '_')
    {
        return None;
    }
    let mut standard = value.replace('-', "+").replace('_', "/");
    while !standard.len().is_multiple_of(4) {
        standard.push('=');
    }
    base64_decode(&standard)
}
