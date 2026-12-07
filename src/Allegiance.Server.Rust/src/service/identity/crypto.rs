// The trust primitives RS-H33 needs, on reviewed crates (RS-H33b).
//
// RS-H33 implemented SHA-256, HMAC, P-256 field/point arithmetic and ECDSA
// verification by hand because its brief wrongly forbade dependencies.
// Domingo (2026-12-07) made replacing them with reviewed crates a promotion
// blocker: unreviewed hand-written crypto must not gate authentication.
// This module now delegates every cryptographic primitive to the crates
// reviewed in `docs/plans/rust-server/DEPENDENCIES.md` (RS-H33b section) and
// `docs/reports/RS_H33B_CRYPTO_CRATES.md`:
//
// * SHA-256 — the `sha2` crate (RustCrypto), the `ES256` JWT hash
//   (`JoinTokens.cs:160-162`),
// * ECDSA P-256 verification — the `p256` crate (RustCrypto) in the exact
//   shape .NET's `ECDsa.VerifyData` uses on Linux (OpenSSL: `r`,`s` in
//   `[1, n-1]`, `v = x(u1*G + u2*Q) mod n == r`, malleable `s` accepted, no
//   low-s normalization),
// * PEM framing — the `pem` crate (a `-----BEGIN PUBLIC KEY-----` block),
// * SPKI structure and curve-OID classification — the `der` crate's ASN.1
//   reader (the acceptance rules `Server.Identity.cs:99-101` relies on:
//   P-256 public key, compressed points decompressed like OpenSSL, anything
//   else refused with the .NET exception class),
// * the P-256 point itself (decompression, on-curve check) — the `p256`
//   crate's SEC1 decoding,
// * base64/base64url — the `base64` crate (BurntSushi), configured to the
//   `JoinTokens.FromBase64Url` / `Convert.FromBase64String` acceptance
//   (`JoinTokens.cs:176-183`): the URL alphabet is refused outside its
//   character set first, then standard decode with right-padding and the
//   .NET tolerance for non-zero trailing bits in the last quantum.
//
// The server verifies; it never signs. The former proof-side RFC 6979 signer
// is gone: the tests and the bench example sign with the `p256` crate's own
// deterministic RFC 6979 signing (`ecdsa` crate), and every key they use is
// generated in-process and never committed.
//
// `#![forbid(unsafe_code)]` holds crate-wide; this file uses no unsafe.

use base64::Engine as _;
use base64::alphabet;
use base64::engine::general_purpose::{GeneralPurpose, GeneralPurposeConfig};
use der::Decode as _;
use der::asn1::{AnyRef, BitStringRef, ObjectIdentifier};
use der::{SliceReader, Tag, Tagged as _};
use p256::ecdsa::{Signature, VerifyingKey};
use sha2::Digest as _;

/// `id-ecPublicKey` (ANSI X9.62, `Server.Identity.cs` EC algorithm check).
const EC_PUBLIC_KEY_OID: &[u8] = &[0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01];
/// prime256v1 / secp256r1 — the only curve ES256 accepts.
const PRIME256V1_OID: &[u8] = &[0x2a, 0x86, 0x48, 0xce, 0x3d, 0x03, 0x01, 0x07];
/// secp384r1 (.NET `KeySize` 384).
const SECP384R1_OID: &[u8] = &[0x2b, 0x81, 0x04, 0x00, 0x22];
/// secp521r1 (.NET `KeySize` 521).
const SECP521R1_OID: &[u8] = &[0x2b, 0x81, 0x04, 0x00, 0x23];
/// secp256k1 (.NET `KeySize` 256, but the wrong curve for ES256).
const SECP256K1_OID: &[u8] = &[0x2b, 0x81, 0x04, 0x00, 0x0a];

/// An ASN.1 OID with room for every curve identifier above (the longest is
/// 8 content bytes; const-oid's own default is 39).
type Oid = ObjectIdentifier<39>;

/// SHA-256 of `data` — the `ES256` hash of the ASCII signing input
/// (`JoinTokens.cs:160-162`), via the `sha2` crate.
pub fn sha256(data: &[u8]) -> [u8; 32] {
    sha2::Sha256::digest(data).into()
}
/// ECDSA verification against the P-256 public key `point`, OpenSSL
/// semantics (what .NET's `ECDsa.VerifyData` does on Linux): the fixed-field
/// 64-byte `r‖s` signature must decode with `r`,`s` in `[1, n-1]` (the
/// `p256` crate's `Signature::from_bytes` refuses zero and `>= n`), and
/// `x(u1*G + u2*Q) mod n == r`. A malleable high `s` verifies exactly like
/// .NET/OpenSSL (no low-s normalization on either side). The point at
/// infinity cannot be represented as a `VerifyingKey`, matching the C#
/// point-at-infinity rejection (OpenSSL refuses to verify against an invalid
/// projective point; the loader refuses it earlier).
pub fn ecdsa_verify(point: &VerifyingKey, digest: &[u8; 32], signature: &[u8; 64]) -> bool {
    use p256::ecdsa::signature::hazmat::PrehashVerifier as _;
    let signature = match Signature::from_slice(signature) {
        Ok(signature) => signature,
        Err(_) => return false,
    };
    point.verify_prehash(digest, &signature).is_ok()
}

// ---------------------------------------------------------------------------
// Key loading: PEM framing (`pem` crate), SPKI structure and curve OID
// classification (`der` crate), P-256 point decoding (`p256` crate).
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

/// A loaded public key. Only `Curve::P256` carries a verifying key: C#
/// imports the other curves' keys and ES256 verification then always fails
/// (the 64-byte signature never matches the curve arithmetic), so the port
/// refuses them at the same point with the same verdict.
#[derive(Clone, Debug)]
pub struct PublicPoint {
    /// The .NET `KeySize` the curve reports.
    pub curve: Curve,
    /// The P-256 verifying key (`None` for every other curve).
    pub key: Option<VerifyingKey>,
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
///
/// The `der` crate walks the SPKI structure and classifies the curve OID;
/// the `p256` crate decodes and validates the P-256 point (SEC1
/// decompression, on-curve check, coordinates `< p`). The classification is
/// deliberately done here rather than by a full `spki`/`pkcs8` decode: C#
/// accepts the P-384/P-521/secp256k1 shapes (and reports their `KeySize`),
/// which a P-256-only SPKI decoder would refuse, and the two .NET exception
/// classes above must stay distinguishable.
pub fn load_public_key(pem: &str) -> Result<PublicPoint, KeyLoadError> {
    let block = pem::parse(pem).map_err(|_| KeyLoadError::Format)?;
    if block.tag() != "PUBLIC KEY" {
        return Err(KeyLoadError::Format);
    }
    let mut reader = SliceReader::new(block.contents()).map_err(|_| KeyLoadError::Format)?;
    let spki = AnyRef::decode(&mut reader).map_err(|_| KeyLoadError::Format)?;
    if spki.tag() != Tag::Sequence {
        return Err(KeyLoadError::Format);
    }
    let mut outer = SliceReader::new(spki.value()).map_err(|_| KeyLoadError::Format)?;
    let algorithm = AnyRef::decode(&mut outer).map_err(|_| KeyLoadError::Format)?;
    if algorithm.tag() != Tag::Sequence {
        return Err(KeyLoadError::Format);
    }
    let mut algorithm = SliceReader::new(algorithm.value()).map_err(|_| KeyLoadError::Format)?;
    let algorithm_oid: Oid =
        ObjectIdentifier::decode(&mut algorithm).map_err(|_| KeyLoadError::Format)?;
    if algorithm_oid.as_bytes() != EC_PUBLIC_KEY_OID {
        return Err(KeyLoadError::Format); // not ecPublicKey
    }
    let curve_oid: Oid =
        ObjectIdentifier::decode(&mut algorithm).map_err(|_| KeyLoadError::Format)?;
    let bit_string = BitStringRef::decode(&mut outer).map_err(|_| KeyLoadError::Format)?;
    let curve = if curve_oid.as_bytes() == PRIME256V1_OID {
        Curve::P256
    } else if curve_oid.as_bytes() == SECP384R1_OID {
        Curve::Other(384)
    } else if curve_oid.as_bytes() == SECP521R1_OID {
        Curve::Other(521)
    } else if curve_oid.as_bytes() == SECP256K1_OID {
        Curve::Other(256) // secp256k1: KeySize 256, but wrong curve
    } else {
        return Err(KeyLoadError::Format);
    };
    if curve != Curve::P256 {
        // .NET imports these keys; ES256 verification then always fails
        // (the 64-byte signature never matches the curve arithmetic). The
        // point is not needed and not validated.
        return Ok(PublicPoint { curve, key: None });
    }
    if bit_string.unused_bits() != 0 {
        return Err(KeyLoadError::Format);
    }
    // An empty BIT STRING has no point octets at all (the C# path refuses it
    // at the DER level, before any curve sees it).
    let point = match bit_string.as_bytes() {
        Some(bytes) if !bytes.is_empty() => bytes,
        _ => return Err(KeyLoadError::Format),
    };
    // The `p256` crate: SEC1 decoding (uncompressed and, like OpenSSL,
    // compressed points), the on-curve check and the coordinate range — the
    // whole curve-level acceptance lives in the reviewed crate.
    let key = VerifyingKey::from_sec1_bytes(point).map_err(|_| KeyLoadError::Point)?;
    Ok(PublicPoint {
        curve,
        key: Some(key),
    })
}

// ---------------------------------------------------------------------------
// Base64 and base64url (JoinTokens.cs:176-183).
// ---------------------------------------------------------------------------

/// `Convert.FromBase64String` acceptance for the base64 alphabet: whitespace
/// is skipped (the callers pre-filter it), the length must not be
/// `≡ 1 (mod 4)` (the padding step below turns that into three `=` in the
/// last quantum, which the decoder refuses), every character must be in the
/// alphabet, and the trailing bits of the last quantum are ignored — the one
/// place .NET is laxer than a strict decoder, so the engine is configured to
/// allow trailing bits (`with_decode_allow_trailing_bits`).
const NET_DECODER: GeneralPurpose = GeneralPurpose::new(
    &alphabet::STANDARD,
    GeneralPurposeConfig::new().with_decode_allow_trailing_bits(true),
);

/// `JoinTokens.Base64Url`: standard base64 without padding, `-`/`_` alphabet.
pub fn base64url_encode(value: &[u8]) -> String {
    base64::engine::general_purpose::URL_SAFE_NO_PAD.encode(value)
}

/// Standard base64 (with padding), matching `Convert.ToBase64String`.
pub fn base64_encode(value: &[u8]) -> String {
    base64::engine::general_purpose::STANDARD.encode(value)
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
    NET_DECODER.decode(&standard).ok()
}
