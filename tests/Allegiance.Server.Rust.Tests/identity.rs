// RS-H33 identity unit tests: the hash primitives against the published
// FIPS 180-4 vectors, the Montgomery field against the naive reducer, the
// curve arithmetic against its group-law identities, and the RFC 6979 signer
// against the verifier (no key material is committed anywhere — the test
// scalars are generated here and never leave the process).

use allegiance_server::service::identity::crypto::{
    self, U256, ecdsa_verify, from_mont, ge, generator, mont_mul, mont_sqr, on_curve, rfc6979_sign,
    to_affine, to_mont,
};
use allegiance_server::service::identity::token::{
    callsign_skeleton, is_seatable_callsign, valid_callsign,
};

/// A deterministic PRNG (xorshift64) — no RNG dependency, reproducible seeds.
struct Rng(u64);

impl Rng {
    fn next_u64(&mut self) -> u64 {
        self.0 ^= self.0 << 13;
        self.0 ^= self.0 >> 7;
        self.0 ^= self.0 << 17;
        self.0
    }

    fn scalar_below_n(&mut self) -> U256 {
        loop {
            let value = [
                self.next_u64(),
                self.next_u64(),
                self.next_u64(),
                self.next_u64(),
            ];
            if value != [0; 4] && !ge(&value, &crypto::N) {
                return value;
            }
        }
    }
}

#[test]
fn sha256_matches_fips_180_4_vectors() {
    assert_eq!(
        hex(&crypto::sha256(b"abc")),
        "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    );
    assert_eq!(
        hex(&crypto::sha256(b"")),
        "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
    );
    assert_eq!(
        hex(&crypto::sha256(
            b"abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq"
        )),
        "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1"
    );
    // HMAC-SHA256, RFC 4231 test case 1.
    assert_eq!(
        hex(&crypto::hmac_sha256(&[0x0b; 20], b"Hi There")),
        "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7"
    );
}

#[test]
fn montgomery_field_matches_the_naive_reducer() {
    let mut rng = Rng(0x9e3779b97f4a7c15);
    for _ in 0..200 {
        let a = rng.scalar_below_n();
        let b = rng.scalar_below_n();
        let fast = from_mont(&mont_mul(&to_mont(&a), &to_mont(&b)));
        let slow = crypto::mul_mod(&a, &b, &crypto::P);
        assert_eq!(fast, slow, "mont_mul mismatch");
        let fast_sqr = from_mont(&mont_sqr(&to_mont(&a)));
        let slow_sqr = crypto::mul_mod(&a, &a, &crypto::P);
        assert_eq!(fast_sqr, slow_sqr, "mont_sqr mismatch");
    }
}

#[test]
fn modular_inverse_round_trips() {
    let mut rng = Rng(0x5bf03635);
    for _ in 0..20 {
        let a = rng.scalar_below_n();
        // Fermat: a^(n-1) = 1, and the inverse is a^(n-2).
        assert_eq!(
            crypto::pow_mod(&a, &crypto::N_MINUS_1, &crypto::N),
            [1, 0, 0, 0],
            "Fermat mod n"
        );
        assert_eq!(
            crypto::mul_mod(
                &a,
                &crypto::pow_mod(&a, &crypto::N_MINUS_2, &crypto::N),
                &crypto::N
            ),
            [1, 0, 0, 0],
            "inverse mod n"
        );
        let am = to_mont(&a);
        let inv = crypto::mont_inv(&am);
        assert_eq!(
            from_mont(&mont_mul(&am, &inv)),
            [1, 0, 0, 0],
            "inverse mod p"
        );
    }
}

#[test]
fn curve_law_identities_hold() {
    let g = generator();
    assert!(on_curve(&g.x, &g.y));
    // n*G is the point at infinity.
    let infinity = crypto::scalar_mul(&crypto::N, &g);
    assert_eq!(infinity.z, [0; 4], "n*G must be the identity");
    // (k+1)*G == k*G + G for a random k, and scalar_mul agrees with add.
    let mut rng = Rng(0x853c49e6748fea9b);
    let k = rng.scalar_below_n();
    let left = crypto::scalar_mul(&crypto::add_mod_small(&k, 1), &g);
    let right = crypto::scalar_mul(&k, &g).add_pub(&g);
    assert_eq!(to_affine(&left), to_affine(&right), "(k+1)*G identity");
}

#[test]
fn rfc6979_signatures_verify() {
    let mut rng = Rng(0x2545f4914f6cdd1d);
    for _ in 0..5 {
        let private = rng.scalar_below_n();
        let digest = crypto::sha256(b"RS-H33 join-token round trip");
        let signature = rfc6979_sign(&private, &digest);
        let q = crypto::scalar_mul(&private, &generator());
        assert!(
            ecdsa_verify(&q, &digest, &signature),
            "RFC 6979 signature must verify"
        );
        // One flipped bit must not.
        let mut tampered = signature;
        tampered[10] ^= 1;
        assert!(
            !ecdsa_verify(&q, &digest, &tampered),
            "tampered signature must fail"
        );
        // r = 0 / s out of range must not.
        let zero_r = [0u8; 64];
        assert!(!ecdsa_verify(&q, &digest, &zero_r), "zero r must fail");
    }
}

#[test]
fn base64url_round_trips_like_join_tokens() {
    let value = b"\x00\xff\x10\xc0\xfe>>>";
    let encoded = crypto::base64url_encode(value);
    assert!(!encoded.contains('=') && !encoded.contains('+') && !encoded.contains('/'));
    assert_eq!(
        crypto::from_base64url(&encoded).as_deref(),
        Some(&value[..])
    );
    // The FromBase64Url refusals: outside the URL alphabet.
    assert!(crypto::from_base64url("ab*cd").is_none());
    // Length 1 (mod 4) is a FormatException in Convert.FromBase64String.
    assert!(crypto::from_base64url("abcdx").is_none());
}

#[test]
fn callsign_rules_match_the_csharp_shapes() {
    assert!(is_seatable_callsign("Wingman"));
    assert!(is_seatable_callsign("A"));
    assert!(!is_seatable_callsign(""));
    assert!(!is_seatable_callsign(&"x".repeat(25)));
    assert!(!is_seatable_callsign(" lead"));
    assert!(!is_seatable_callsign("trail "));
    // A C1 control inside the Latin-1 window is refused.
    assert!(!is_seatable_callsign("ad\u{9}min"));
    // Seatable-but-not-valid: the soft hyphen and the no-break space.
    assert!(is_seatable_callsign("Ad\u{ad}min"));
    assert!(!valid_callsign("Ad\u{ad}min"));
    assert!(!valid_callsign("Admin\u{a0}"));
    assert!(valid_callsign("Admin"));
    // The skeleton: invisibles out, whitespace runs collapsed, case-folded.
    assert_eq!(callsign_skeleton("  Ad\u{ad}min   X"), "ADMIN X");
    assert_eq!(callsign_skeleton(""), "");
    assert_eq!(callsign_skeleton("Admin\u{a0}"), "ADMIN");
    // The shared key blocks the lookalike: the soft-hyphen name and the
    // plain name share one skeleton, so neither can register over the other.
    assert_eq!(callsign_skeleton("Ad\u{ad}min"), callsign_skeleton("Admin"));
    assert_eq!(
        callsign_skeleton("Wing\u{2007}man"),
        callsign_skeleton("Wing man")
    );
    // Upper-case folding is invariant-culture: sharp s folds to SS.
    assert_eq!(callsign_skeleton("stra\u{00df}e"), "STRASSE");
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}
