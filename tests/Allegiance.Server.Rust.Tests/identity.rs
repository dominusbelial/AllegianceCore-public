// RS-H33b identity unit tests: the reviewed crates against the published
// acceptance rules. SHA-256 against the FIPS 180-4 vectors, ECDSA
// verification/signing against the range and malleability rules .NET's
// `ECDsa.VerifyData` uses (OpenSSL semantics), the key loader against every
// refusal class the C# path reports, and base64/base64url against the
// `Convert.FromBase64String` / `JoinTokens.FromBase64Url` tolerance.
//
// No key material is committed: every key in this file is generated
// in-process from a fixed xorshift seed and never leaves the test binary.

use allegiance_server::service::identity::crypto::{
    Curve, KeyLoadError, base64_encode, base64url_encode, ecdsa_verify, from_base64url,
    load_public_key, sha256,
};
use allegiance_server::service::identity::token::{
    callsign_skeleton, is_seatable_callsign, valid_callsign,
};
use p256::ecdsa::{SigningKey, VerifyingKey, signature::hazmat::PrehashSigner as _};

/// A deterministic PRNG (xorshift64) — no RNG dependency, reproducible seeds.
struct Rng(u64);

impl Rng {
    fn next_u64(&mut self) -> u64 {
        self.0 ^= self.0 << 13;
        self.0 ^= self.0 >> 7;
        self.0 ^= self.0 << 17;
        self.0
    }
}

/// A throwaway signing key from a fixed seed (top byte masked so the scalar
/// is below the group order); never committed, never reused elsewhere.
fn test_signing_key(seed: u64) -> SigningKey {
    let mut rng = Rng(seed);
    loop {
        let mut scalar = [0u8; 32];
        for byte in scalar.iter_mut() {
            *byte = rng.next_u64() as u8;
        }
        scalar[0] &= 0x7f;
        if let Ok(key) = SigningKey::from_slice(&scalar) {
            return key;
        }
    }
}

/// The secp256r1 group order `n`, big-endian.
const N_BYTES: [u8; 32] = [
    0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff,
    0xbc, 0xe6, 0xfa, 0xad, 0xa7, 0x17, 0x9e, 0x84, 0xf3, 0xb9, 0xca, 0xc2, 0xfc, 0x63, 0x25, 0x51,
];

/// `n - s` for `s` in `[1, n-1]` (the malleable co-factor signature).
fn n_minus_s(s: &[u8; 32]) -> [u8; 32] {
    let mut out = [0u8; 32];
    let mut borrow = 0i32;
    for index in (0..32).rev() {
        let mut difference = N_BYTES[index] as i32 - s[index] as i32 - borrow;
        if difference < 0 {
            difference += 256;
            borrow = 1;
        } else {
            borrow = 0;
        }
        out[index] = difference as u8;
    }
    out
}

/// The uncompressed SEC1 point (`04‖X‖Y`) of a key.
fn sec1_point(key: &VerifyingKey) -> Vec<u8> {
    key.to_sec1_bytes().to_vec()
}

/// The compressed SEC1 point (`02/03‖X`) of an uncompressed point (the
/// parity bit picks the y root; the point is on the curve by construction).
fn compressed_point(uncompressed: &[u8]) -> Vec<u8> {
    let mut out = vec![0x02 | (uncompressed[64] & 1)];
    out.extend_from_slice(&uncompressed[1..33]);
    out
}

/// Minimal DER writers for the test keys.
fn der_length(len: usize) -> Vec<u8> {
    if len < 0x80 {
        return vec![len as u8];
    }
    let mut big_endian = Vec::new();
    let mut value = len;
    while value > 0 {
        big_endian.push((value & 0xff) as u8);
        value >>= 8;
    }
    let mut out = vec![0x80 | big_endian.len() as u8];
    out.extend(big_endian.iter().rev().copied());
    out
}

fn der_tlv(tag: u8, content: &[u8]) -> Vec<u8> {
    let mut out = vec![tag];
    out.extend(der_length(content.len()));
    out.extend_from_slice(content);
    out
}

/// Build a `-----BEGIN PUBLIC KEY-----` block around an arbitrary curve OID
/// and point encoding (the structure rules are the ones the loader checks;
/// the point need not be valid for the wrong-curve cases).
fn spki_pem(tag: &str, curve_oid: &[u8], point: &[u8], unused_bits: u8) -> String {
    let ec_public_key = [0x06, 0x07, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01];
    let mut curve = vec![0x06, curve_oid.len() as u8];
    curve.extend_from_slice(curve_oid);
    let algorithm = der_tlv(0x30, &[&ec_public_key[..], &curve[..]].concat());
    let mut bit_content = vec![unused_bits];
    bit_content.extend_from_slice(point);
    let bit_string = der_tlv(0x03, &bit_content);
    let spki = der_tlv(0x30, &[&algorithm[..], &bit_string[..]].concat());
    let body = base64_encode(&spki);
    let lines: Vec<&str> = body
        .as_bytes()
        .chunks(64)
        .map(|chunk| std::str::from_utf8(chunk).expect("base64 is ASCII"))
        .collect();
    format!(
        "-----BEGIN {tag}-----\n{}\n-----END {tag}-----\n",
        lines.join("\n")
    )
}

/// The load result as just the refusal class (`PublicPoint` carries the
/// crate's `VerifyingKey`, which has no `PartialEq`).
fn load_err(pem: &str) -> Option<KeyLoadError> {
    load_public_key(pem).err()
}

const PRIME256V1: &[u8] = &[0x2a, 0x86, 0x48, 0xce, 0x3d, 0x03, 0x01, 0x07];
const SECP384R1: &[u8] = &[0x2b, 0x81, 0x04, 0x00, 0x22];
const SECP256K1: &[u8] = &[0x2b, 0x81, 0x04, 0x00, 0x0a];

#[test]
fn sha256_matches_fips_180_4_vectors() {
    assert_eq!(
        hex(&sha256(b"abc")),
        "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    );
    assert_eq!(
        hex(&sha256(b"")),
        "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
    );
    assert_eq!(
        hex(&sha256(
            b"abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq"
        )),
        "248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1"
    );
}

#[test]
fn ecdsa_signatures_verify_and_refusals() {
    let key = test_signing_key(0x2545_f491_4f6c_dd1d);
    let point = key.verifying_key();
    let digest = sha256(b"RS-H33b join-token round trip");
    let signature: p256::ecdsa::Signature = key.sign_prehash(&digest).expect("sign");
    let bytes: [u8; 64] = signature.to_bytes().into();
    assert!(
        ecdsa_verify(point, &digest, &bytes),
        "signature must verify"
    );
    // RFC 6979 deterministic signing: the same key and digest give the same
    // signature every time (the proof-side signer used to be hand-written).
    let again: p256::ecdsa::Signature = key.sign_prehash(&digest).expect("sign");
    assert_eq!(bytes, again.to_bytes(), "RFC 6979 is deterministic");
    // One flipped bit must not verify.
    let mut tampered = bytes;
    tampered[10] ^= 1;
    assert!(
        !ecdsa_verify(point, &digest, &tampered),
        "tampered signature must fail"
    );
    // A different digest must not verify.
    let other = sha256(b"another message");
    assert!(
        !ecdsa_verify(point, &other, &bytes),
        "wrong digest must fail"
    );
    // The .NET/OpenSSL range rules: r,s in [1, n-1]; zero and >= n refuse.
    let zero = [0u8; 64];
    assert!(!ecdsa_verify(point, &digest, &zero), "zero r must fail");
    let mut r_equals_n = [0u8; 64];
    r_equals_n[..32].copy_from_slice(&N_BYTES);
    assert!(
        !ecdsa_verify(point, &digest, &r_equals_n),
        "r = n must fail"
    );
    let mut s_equals_zero = bytes;
    s_equals_zero[32..].copy_from_slice(&[0u8; 32]);
    assert!(
        !ecdsa_verify(point, &digest, &s_equals_zero),
        "s = 0 must fail"
    );
    // The malleable co-factor: OpenSSL/.NET accept s' = n - s (no low-s
    // normalization on either side), and so must the port.
    let mut malleable = bytes;
    let s: &[u8; 32] = bytes[32..].try_into().expect("32 bytes");
    malleable[32..].copy_from_slice(&n_minus_s(s));
    assert!(
        ecdsa_verify(point, &digest, &malleable),
        "malleable s must verify (OpenSSL semantics)"
    );
}

#[test]
fn key_loading_matches_the_csharp_acceptance_classes() {
    let key = test_signing_key(0x853c_49e6_748f_ea9b);
    let point = key.verifying_key();
    let uncompressed = sec1_point(point);

    // A valid P-256 SPKI loads and its key verifies a signature.
    let pem = spki_pem("PUBLIC KEY", PRIME256V1, &uncompressed, 0);
    let loaded = load_public_key(&pem).expect("valid key");
    assert_eq!(loaded.curve, Curve::P256);
    let digest = sha256(b"loaded key");
    let signature: p256::ecdsa::Signature = key.sign_prehash(&digest).expect("sign");
    assert!(ecdsa_verify(
        loaded.key.as_ref().expect("P256 key"),
        &digest,
        &signature.to_bytes().into()
    ));

    // Compressed points load like OpenSSL decompresses them, to the same key.
    let compressed_pem = spki_pem(
        "PUBLIC KEY",
        PRIME256V1,
        &compressed_point(&uncompressed),
        0,
    );
    let compressed = load_public_key(&compressed_pem).expect("compressed key");
    assert_eq!(
        compressed.key.as_ref().map(sec1_point),
        loaded.key.as_ref().map(sec1_point),
        "compressed point is the same key"
    );

    // The refusals, by .NET exception class.
    assert_eq!(
        load_err("not a pem at all\n"),
        Some(KeyLoadError::Format),
        "headerless garbage"
    );
    assert_eq!(
        load_err("-----BEGIN PUBLIC KEY-----\n!!!!not base64!!!!\n-----END PUBLIC KEY-----\n"),
        Some(KeyLoadError::Format),
        "garbage body"
    );
    // A valid SPKI envelope whose point bytes the curve refuses.
    let mut bad_point = uncompressed.clone();
    let last = bad_point.len() - 1;
    bad_point[last] ^= 1;
    assert_eq!(
        load_err(&spki_pem("PUBLIC KEY", PRIME256V1, &bad_point, 0)),
        Some(KeyLoadError::Point),
        "off-curve point"
    );
    // The point at infinity.
    assert_eq!(
        load_err(&spki_pem("PUBLIC KEY", PRIME256V1, &[0x04; 65], 0)),
        Some(KeyLoadError::Point),
        "point at infinity"
    );
    // An empty BIT STRING.
    assert_eq!(
        load_err(&spki_pem("PUBLIC KEY", PRIME256V1, &[], 0)),
        Some(KeyLoadError::Format),
        "empty bit string"
    );
    // A non-zero unused-bits count.
    assert_eq!(
        load_err(&spki_pem("PUBLIC KEY", PRIME256V1, &uncompressed, 1)),
        Some(KeyLoadError::Format),
        "unused bits"
    );
    // The wrong PEM tag.
    assert_eq!(
        load_err(&spki_pem("CERTIFICATE", PRIME256V1, &uncompressed, 0)),
        Some(KeyLoadError::Format),
        "wrong tag"
    );
    // A truncated SPKI.
    let good = spki_pem("PUBLIC KEY", PRIME256V1, &uncompressed, 0);
    let truncated = &good[..good.len() - 20];
    assert_eq!(load_err(truncated), Some(KeyLoadError::Format), "truncated");
    // The wrong algorithm OID (RSA).
    let rsa_algorithm = [
        0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01,
    ];
    let mut curve = vec![0x06, PRIME256V1.len() as u8];
    curve.extend_from_slice(PRIME256V1);
    let algorithm = der_tlv(0x30, &[&rsa_algorithm[..], &curve[..]].concat());
    let mut bit_content = vec![0u8];
    bit_content.extend_from_slice(&uncompressed);
    let spki = der_tlv(
        0x30,
        &[&algorithm[..], &der_tlv(0x03, &bit_content)[..]].concat(),
    );
    let body = base64_encode(&spki);
    let rsa_pem = format!(
        "-----BEGIN PUBLIC KEY-----\n{}\n-----END PUBLIC KEY-----\n",
        body
    );
    assert_eq!(
        load_err(&rsa_pem),
        Some(KeyLoadError::Format),
        "not ecPublicKey"
    );
    // An unknown curve OID.
    assert_eq!(
        load_err(&spki_pem(
            "PUBLIC KEY",
            &[0x2a, 0x86, 0x48, 0xce, 0x3d, 0x03, 0x01, 0x08],
            &uncompressed,
            0
        )),
        Some(KeyLoadError::Format),
        "unknown curve"
    );
    // The curves .NET imports but ES256 refuses: they load with their
    // .NET KeySize and carry no verifying key (bind refuses them as token
    // invalid, exactly like the C# verification failure).
    let secp256k1 = load_public_key(&spki_pem("PUBLIC KEY", SECP256K1, &uncompressed, 0))
        .expect("secp256k1 imports");
    assert_eq!(secp256k1.curve, Curve::Other(256));
    assert!(secp256k1.key.is_none());
    let p384 =
        load_public_key(&spki_pem("PUBLIC KEY", SECP384R1, &[0u8; 97], 0)).expect("P-384 imports");
    assert_eq!(p384.curve, Curve::Other(384));
    assert!(p384.key.is_none(), "the wrong-curve point is not validated");
}

#[test]
fn base64url_matches_the_net_acceptance() {
    let value = b"\x00\xff\x10\xc0\xfe>>>";
    let encoded = base64url_encode(value);
    assert!(!encoded.contains('=') && !encoded.contains('+') && !encoded.contains('/'));
    assert_eq!(from_base64url(&encoded).as_deref(), Some(&value[..]));
    // The FromBase64Url refusals: outside the URL alphabet (including
    // whitespace and '=').
    assert!(from_base64url("ab*cd").is_none());
    assert!(from_base64url("AB CD").is_none());
    assert!(from_base64url("AB=C").is_none());
    // Length 1 (mod 4) is a FormatException in Convert.FromBase64String.
    assert!(from_base64url("abcdx").is_none());
    // The .NET tolerance a strict decoder lacks: non-zero trailing bits in
    // the last quantum are ignored, not validated ("AB==" decodes to 0x00
    // in Convert.FromBase64String).
    assert_eq!(from_base64url("AB").as_deref(), Some(&[0u8][..]));
    // One character plus three pads is refused by the decoder (the same
    // FormatException Convert.FromBase64String throws on "A===").
    assert!(from_base64url("A").is_none());
    // The standard codec matches Convert.ToBase64String.
    assert_eq!(base64_encode(b"foo"), "Zm9v");
    assert_eq!(base64_encode(b"\xff\xff\xff"), "////");
    assert_eq!(base64url_encode(b"\xff\xff\xff"), "____");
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
