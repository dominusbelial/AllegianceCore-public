#![forbid(unsafe_code)]
//! RS-H67 signed-update staging: the brief's cases at module level — the feed
//! codec (System.Text.Json byte shape), the version gate, signature/size/hash
//! refusals, the staging tree and the pending marker exactly as the C# port
//! writes them, the typed transport outcomes, the cleanup of an interrupted
//! download, and the game-over gate (nothing during a match, exactly one check
//! per game over, no double staging).
//!
//! The C# oracle (`tools/rs-update-oracle/`) is authoritative for the cross-
//! language differential; every key here is generated in process — no key
//! material is committed.
use allegiance_server::service::update_stage::{
    self,
    dirfeed::{self, DirectoryFeed, FeedFaults},
    feed::{self, Manifest, ManifestFile},
    staging::{self, CheckStatus, FeedSource, Fetch, StageOptions},
    state,
    trigger::{GameOverGate, GateSkip, UpdateSettings},
};
use base64::Engine as _;
use p256::FieldBytes;
use p256::ecdsa::{Signature, SigningKey, signature::hazmat::PrehashSigner as _};
use std::collections::BTreeMap;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU32, Ordering};

// ---------------------------------------------------------------------------
// Fixtures: a per-run disposable key, a signed feed, a temp app root.
// ---------------------------------------------------------------------------

static COUNTER: AtomicU32 = AtomicU32::new(0);

/// A disposable P-256 key pair (in-process; the private half never leaves it).
struct TestKey {
    signing: SigningKey,
    public_pem: String,
}

fn test_key(seed: u8) -> TestKey {
    let mut bytes = [0u8; 32];
    for (index, byte) in bytes.iter_mut().enumerate() {
        // Small, non-zero, and well below the curve order.
        *byte = seed.wrapping_add(index as u8).wrapping_mul(3).max(1);
    }
    let signing = SigningKey::from_bytes(&FieldBytes::from(bytes)).expect("valid scalar");
    let point = signing.verifying_key().to_sec1_point(false);
    // SubjectPublicKeyInfo DER for a P-256 key: the fixed AlgorithmIdentifier
    // (id-ecPublicKey, prime256v1) plus the uncompressed point.
    let mut der = vec![
        0x30, 0x59, 0x30, 0x13, 0x06, 0x07, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01, 0x06, 0x08,
        0x2a, 0x86, 0x48, 0xce, 0x3d, 0x03, 0x01, 0x07, 0x03, 0x42, 0x00,
    ];
    der.extend_from_slice(point.as_bytes());
    let public_pem = pem::encode(&pem::Pem::new("PUBLIC KEY".to_string(), der));
    TestKey {
        signing,
        public_pem,
    }
}

impl TestKey {
    fn sign(&self, manifest_bytes: &[u8]) -> String {
        let digest = allegiance_server::service::identity::crypto::sha256(manifest_bytes);
        let signature: Signature = self.signing.sign_prehash(&digest).expect("sign");
        base64::engine::general_purpose::STANDARD.encode(signature.to_bytes())
    }
}

struct TempRoot(PathBuf);

impl TempRoot {
    fn new(name: &str) -> Self {
        let id = COUNTER.fetch_add(1, Ordering::Relaxed);
        let path = std::env::temp_dir().join(format!("rs-h67-{name}-{}-{id}", std::process::id()));
        let _ = std::fs::remove_dir_all(&path);
        std::fs::create_dir_all(&path).expect("temp root");
        Self(path)
    }

    fn path(&self) -> &Path {
        &self.0
    }

    fn app(&self) -> PathBuf {
        let app = self.0.join("app");
        std::fs::create_dir_all(&app).expect("app root");
        app
    }

    fn feed(&self) -> PathBuf {
        self.0.join("feed")
    }
}

impl Drop for TempRoot {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

/// One feed file: its app-tree path, body, Unix mode and optional flat asset
/// name (the GitHub-Release style the C# builder supports).
struct Entry {
    path: &'static str,
    body: Vec<u8>,
    mode: &'static str,
    asset: Option<&'static str>,
}

fn entry(path: &'static str, body: &str) -> Entry {
    Entry {
        path,
        body: body.as_bytes().to_vec(),
        mode: "644",
        asset: None,
    }
}

/// The fixed build timestamp every synthetic manifest carries, so the dump is
/// deterministic (`DateTimeOffset` text in the System.Text.Json form).
const STAMP: &str = "2026-01-02T03:04:05+00:00";

fn manifest_for(version: &str, entries: &[Entry]) -> Manifest {
    Manifest {
        version: version.to_owned(),
        generated_at_utc: STAMP.to_owned(),
        files: entries
            .iter()
            .map(|item| ManifestFile {
                path: item.path.to_owned(),
                size: item.body.len() as u64,
                sha256: feed::sha256_hex(&item.body),
                unix_mode: item.mode.to_owned(),
                asset_name: item.asset.map(str::to_owned),
            })
            .collect(),
    }
}

/// Write a complete signed feed: `latest.json`, the manifest, the assets.
/// Returns the exact manifest bytes (what the signature covers).
fn publish_feed(
    root: &Path,
    key: &TestKey,
    manifest: &Manifest,
    entries: &[Entry],
    manifest_name: &str,
    index_version: Option<&str>,
) -> Vec<u8> {
    let manifest_bytes = feed::serialize_manifest(manifest);
    let signature = key.sign(&manifest_bytes);
    let index = feed::FeedIndex {
        version: index_version.unwrap_or(&manifest.version).to_owned(),
        manifest: manifest_name.to_owned(),
        signature,
    };
    let mut assets = BTreeMap::new();
    for item in entries {
        assets.insert(
            item.asset.unwrap_or(item.path).to_owned(),
            item.body.clone(),
        );
    }
    dirfeed::publish(
        root,
        manifest_name,
        &manifest_bytes,
        &feed::serialize_index(&index),
        &assets,
    )
    .expect("publish feed");
    manifest_bytes
}

fn stage(
    feed: &mut DirectoryFeed,
    app_root: &Path,
    key: &TestKey,
    installed: &str,
) -> (update_stage::UpdateCheckResult, Vec<String>) {
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &key.public_pem,
        app_root,
        installed_version: Some(installed),
    };
    let result = staging::check_and_stage(feed, &options, &mut log);
    (result, log)
}

fn read_tree(root: &Path) -> BTreeMap<String, String> {
    state::hash_local_tree(root)
        .into_iter()
        .filter(|(path, _)| !path.starts_with("autoupdate"))
        .collect()
}

// ---------------------------------------------------------------------------
// 1. The feed codec: System.Text.Json byte shape.
// ---------------------------------------------------------------------------

#[test]
fn manifest_json_is_the_system_text_json_shape() {
    let manifest = Manifest {
        version: "2.0.0".to_owned(),
        generated_at_utc: STAMP.to_owned(),
        files: vec![
            ManifestFile {
                path: "a/b.txt".to_owned(),
                size: 3,
                sha256: "a".repeat(64),
                unix_mode: "644".to_owned(),
                asset_name: None,
            },
            ManifestFile {
                path: "run.sh".to_owned(),
                size: 5,
                sha256: "b".repeat(64),
                unix_mode: "755".to_owned(),
                asset_name: Some("pre-run.sh".to_owned()),
            },
        ],
    };
    let text = String::from_utf8(feed::serialize_manifest(&manifest)).unwrap();
    assert_eq!(
        text,
        concat!(
            "{\"version\":\"2.0.0\",\"generatedAtUtc\":\"2026-01-02T03:04:05+00:00\",",
            "\"files\":[",
            "{\"path\":\"a/b.txt\",\"size\":3,\"sha256\":\"",
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "\",\"unixMode\":\"644\",\"assetName\":null},",
            "{\"path\":\"run.sh\",\"size\":5,\"sha256\":\"",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            "\",\"unixMode\":\"755\",\"assetName\":\"pre-run.sh\"}",
            "]}"
        )
    );
    // Round-trip: parse then re-serialize is byte-stable.
    let parsed = feed::parse_manifest(text.as_bytes()).unwrap();
    assert_eq!(parsed, manifest);
    assert_eq!(feed::serialize_manifest(&parsed), text.as_bytes());
}

#[test]
fn index_and_pending_json_are_the_system_text_json_shape() {
    let index = feed::FeedIndex {
        version: "2.0.0".to_owned(),
        manifest: "manifest-2.0.0.json".to_owned(),
        signature: "c2ln".to_owned(),
    };
    assert_eq!(
        String::from_utf8(feed::serialize_index(&index)).unwrap(),
        "{\"version\":\"2.0.0\",\"manifest\":\"manifest-2.0.0.json\",\"signature\":\"c2ln\"}"
    );
    let pending = feed::PendingUpdate {
        version: "2.0.0".to_owned(),
        files: vec!["a/b.txt".to_owned()],
        obsolete_files: vec!["old.txt".to_owned()],
        attempts: 0,
    };
    assert_eq!(
        String::from_utf8(feed::serialize_pending(&pending)).unwrap(),
        "{\"version\":\"2.0.0\",\"files\":[\"a/b.txt\"],\"obsoleteFiles\":[\"old.txt\"],\"attempts\":0}"
    );
    assert_eq!(
        String::from_utf8(feed::serialize_discard(&state::discard_record("2.0.0"))).unwrap(),
        "{\"version\":\"2.0.0\"}"
    );
}

#[test]
fn timestamps_normalize_like_system_text_json() {
    // Zero fraction, `Z` suffix, a fraction with trailing zeros and an offset.
    assert_eq!(
        feed::canonical_timestamp("2026-01-02T03:04:05Z").as_deref(),
        Some("2026-01-02T03:04:05+00:00")
    );
    assert_eq!(
        feed::canonical_timestamp("2026-01-02T03:04:05.1200000-05:00").as_deref(),
        Some("2026-01-02T03:04:05.12-05:00")
    );
    assert_eq!(
        feed::canonical_timestamp("2026-01-02T03:04:05.1234567+05:30").as_deref(),
        Some("2026-01-02T03:04:05.1234567+05:30")
    );
    assert_eq!(feed::canonical_timestamp("not a date"), None);
    // A manifest without the field keeps `default(DateTimeOffset)`.
    let parsed = feed::parse_manifest(b"{\"version\":\"1.0.0\"}").unwrap();
    assert_eq!(parsed.generated_at_utc, feed::DEFAULT_TIMESTAMP);
    assert!(parsed.files.is_empty());
}

#[test]
fn version_gate_matches_system_version() {
    use feed::parse_release_version as parse;
    // `1.0` compares below `1.0.0` (an undefined build is -1), and `v` prefixes
    // are trimmed only at the start.
    assert!(parse("1.0.0").unwrap() > parse("1.0").unwrap());
    assert_eq!(parse("2.0.0"), parse("V2.0.0"));
    assert_eq!(parse("1.2.3.4").unwrap(), parse("1.2.3.4").unwrap());
    assert!(parse("1.2.3.4").unwrap() > parse("1.2.3").unwrap());
    assert!(parse("1.2").unwrap() < parse("1.10").unwrap());
    assert_eq!(parse("1."), None);
    assert_eq!(parse("1.2.3.4.5"), None);
    assert_eq!(parse(""), None);
    assert_eq!(parse("-1"), None);
}

#[test]
fn path_guard_matches_the_c_sharp_ipath_guard() {
    assert_eq!(
        feed::normalize_feed_path("a/b.txt").as_deref(),
        Some("a/b.txt")
    );
    assert_eq!(feed::normalize_feed_path(" a / b ").as_deref(), Some("a/b"));
    assert_eq!(feed::normalize_feed_path("a\\\\b"), Some("a/b".to_owned()));
    for bad in [
        "",
        " ",
        "/abs",
        "a//../b",
        "../x",
        "a/./b",
        "C:/x",
        "a:b",
        "packs/hd.bmp",
        "HD/x",
        "a/b\u{0}",
        "a/*",
        "a/?",
    ] {
        assert_eq!(
            feed::normalize_feed_path(bad),
            None,
            "{bad:?} must be refused"
        );
    }
    assert!(feed::is_excluded("packs/x"));
    assert!(feed::is_excluded("HD/x"));
    assert!(!feed::is_excluded("hdx/x"));
    assert!(feed::is_state_path("autoupdate/pending.json"));
    assert!(!feed::is_state_path("autoupdater"));
}

// ---------------------------------------------------------------------------
// 2. Valid release staged: the tree and the marker exactly as C# writes them.
// ---------------------------------------------------------------------------

#[test]
fn valid_release_is_staged_with_the_c_sharp_tree() {
    let temp = TempRoot::new("valid");
    let app = temp.app();
    // The installed v1 tree: one file stays identical (the delta), one differs.
    std::fs::create_dir_all(app.join("bin")).unwrap();
    std::fs::write(app.join("keep.txt"), "same bytes").unwrap();
    std::fs::write(app.join("bin/game.dll"), "version-1").unwrap();
    std::fs::create_dir_all(app.join("packs")).unwrap();
    std::fs::write(app.join("packs/hd.bmp"), "huge pack").unwrap();

    let key = test_key(11);
    let mut entries = vec![
        Entry {
            path: "bin/game.dll",
            body: b"version-2-binary".to_vec(),
            mode: "644",
            asset: None,
        },
        entry("keep.txt", "same bytes"),
        Entry {
            path: "launch.sh",
            body: b"#!/bin/sh\nexit 0\n".to_vec(),
            mode: "755",
            asset: None,
        },
    ];
    entries.sort_by(|a, b| a.path.cmp(b.path));
    let manifest = manifest_for("2.0.0", &entries);
    let manifest_bytes = publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );

    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, log) = stage(&mut feed, &app, &key, "1.0.0");

    let expected_bytes = ("version-2-binary".len() + "#!/bin/sh\nexit 0\n".len()) as u64;
    assert_eq!(result.status, CheckStatus::Pending, "{log:?}");
    assert_eq!(result.version_or_source, "2.0.0");
    // Two files changed (game.dll, launch.sh); keep.txt is unchanged.
    assert_eq!(result.changed_files, 2);
    assert_eq!(result.bytes_downloaded, expected_bytes);
    assert_eq!(
        log,
        vec![format!(
            "[update] staged 2.0.0: 2 changed file(s), {expected_bytes} bytes; 0 obsolete file(s) queued for removal"
        )]
    );

    // The delta: the unchanged file was never requested.
    assert_eq!(feed.request_count("keep.txt"), 0);
    assert_eq!(feed.request_count("bin/game.dll"), 1);
    assert_eq!(feed.request_count("launch.sh"), 1);
    // The excluded pack subtree was never part of the delta nor the manifest.
    assert_eq!(feed.request_count("packs/hd.bmp"), 0);

    // Staging tree: bytes and modes.
    let staging = state::staging_root(&app);
    assert_eq!(
        std::fs::read(staging.join("bin/game.dll")).unwrap(),
        b"version-2-binary"
    );
    assert_eq!(
        std::fs::read(staging.join("launch.sh")).unwrap(),
        b"#!/bin/sh\nexit 0\n"
    );
    assert!(!staging.join("keep.txt").exists());
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt as _;
        let mode = std::fs::metadata(staging.join("launch.sh"))
            .unwrap()
            .permissions()
            .mode()
            & 0o777;
        assert_eq!(mode, 0o755);
        let mode = std::fs::metadata(staging.join("bin/game.dll"))
            .unwrap()
            .permissions()
            .mode()
            & 0o777;
        assert_eq!(mode, 0o644);
    }

    // The verified manifest snapshot is byte-identical to the signed bytes.
    assert_eq!(
        std::fs::read(state::staged_manifest_path(&app)).unwrap(),
        manifest_bytes
    );
    // The pending marker: the exact C# JSON, changed paths sorted by manifest
    // order, no obsolete file (nothing was installed by a previous release).
    assert_eq!(
        String::from_utf8(std::fs::read(state::pending_path(&app)).unwrap()).unwrap(),
        concat!(
            "{\"version\":\"2.0.0\",\"files\":[\"bin/game.dll\",\"launch.sh\"],",
            "\"obsoleteFiles\":[],\"attempts\":0}"
        )
    );
    // No temp file survives the atomic writes.
    assert!(
        !state::pending_path(&app)
            .with_extension("json.tmp")
            .exists()
    );
    assert!(
        !state::staged_manifest_path(&app)
            .with_extension("json.tmp")
            .exists()
    );
    // The application tree itself is untouched until the applier runs (RS-H68).
    assert_eq!(
        std::fs::read(app.join("bin/game.dll")).unwrap(),
        b"version-1"
    );
    assert_eq!(std::fs::read(app.join("keep.txt")).unwrap(), b"same bytes");
}

#[test]
fn obsolete_files_come_from_the_installed_manifest_only() {
    let temp = TempRoot::new("obsolete");
    let app = temp.app();
    // The previous release installed installed.json naming old.txt; the player
    // also has a file of their own that no manifest ever named.
    let previous = Manifest {
        version: "1.0.0".to_owned(),
        generated_at_utc: STAMP.to_owned(),
        files: vec![
            ManifestFile {
                path: "old.txt".to_owned(),
                size: 4,
                sha256: "c".repeat(64),
                unix_mode: "644".to_owned(),
                asset_name: None,
            },
            ManifestFile {
                path: "keep.txt".to_owned(),
                size: 4,
                sha256: "d".repeat(64),
                unix_mode: "644".to_owned(),
                asset_name: None,
            },
        ],
    };
    std::fs::create_dir_all(state::state_directory(&app)).unwrap();
    std::fs::write(
        state::installed_path(&app),
        feed::serialize_manifest(&previous),
    )
    .unwrap();
    std::fs::write(app.join("old.txt"), "old!").unwrap();
    std::fs::write(app.join("keep.txt"), "keep").unwrap();
    std::fs::write(app.join("player-notes.txt"), "mine").unwrap();

    let key = test_key(12);
    let entries = vec![entry("keep.txt", "keep")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );

    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Pending);
    let pending = state::read_pending(&app).expect("marker");
    assert_eq!(pending.obsolete_files, vec!["old.txt".to_owned()]);
    assert!(pending.files.is_empty(), "keep.txt did not change");
    // A player file no manifest named is never queued for removal.
    assert!(
        !pending
            .obsolete_files
            .contains(&"player-notes.txt".to_owned())
    );
}

#[test]
fn assets_are_fetched_by_their_flat_asset_name() {
    let temp = TempRoot::new("asset-name");
    let app = temp.app();
    let key = test_key(13);
    let entries = vec![Entry {
        path: "bin/game.dll",
        body: b"v2".to_vec(),
        mode: "644",
        asset: Some("pre-bin_game.dll"),
    }];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Pending);
    assert_eq!(feed.request_count("pre-bin_game.dll"), 1);
    assert_eq!(feed.request_count("bin/game.dll"), 0);
    assert_eq!(
        std::fs::read(state::staging_root(&app).join("bin/game.dll")).unwrap(),
        b"v2"
    );
}

// ---------------------------------------------------------------------------
// 3. Refusals: the same accept/reject decisions as C#, with the same messages.
// ---------------------------------------------------------------------------

#[test]
fn same_or_older_version_is_up_to_date_and_touches_nothing() {
    let temp = TempRoot::new("uptodate");
    let app = temp.app();
    std::fs::write(app.join("game.dll"), "v2").unwrap();
    let key = test_key(14);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );

    for installed in ["2.0.0", "2.0.0.0", "2.1", "3.0.0"] {
        let mut feed = DirectoryFeed::new(temp.feed());
        let (result, log) = stage(&mut feed, &app, &key, installed);
        assert_eq!(result.status, CheckStatus::UpToDate, "{installed}");
        assert_eq!(result.version_or_source, "2.0.0");
        assert_eq!(result.changed_files, 0);
        assert!(result.error.is_none());
        assert_eq!(feed.request_count(feed::INDEX_FILE), 1);
        assert_eq!(
            feed.request_count("manifest-2.0.0.json"),
            0,
            "no manifest fetch"
        );
        assert!(log.is_empty());
        // Nothing on disk changed: no state directory, no marker, no staging.
        assert!(!state::state_directory(&app).exists());
    }

    // `System.Version` treats an absent component as -1, so the installed
    // `2.0` is OLDER than `2.0.0` and the release stages (the C# rule).
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "2.0");
    assert_eq!(result.status, CheckStatus::Pending);
}

#[test]
fn wrong_key_is_refused() {
    let temp = TempRoot::new("wrong-key");
    let app = temp.app();
    let signer = test_key(21);
    let verifier = test_key(22);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &signer,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, log) = stage(&mut feed, &app, &verifier, "1.0.0");
    assert_eq!(result.status, CheckStatus::Failed);
    assert_eq!(
        result.error.as_deref(),
        Some("feed manifest failed its signature verification")
    );
    assert_eq!(
        log,
        vec![
            "[update] check failed, keeping the current build: feed manifest failed its signature verification"
                .to_owned()
        ]
    );
    // Refused before anything was staged: no state directory at all.
    assert!(!state::state_directory(&app).exists());
}

#[test]
fn tampered_signature_and_manifest_are_refused() {
    let temp = TempRoot::new("tampered");
    let app = temp.app();
    let key = test_key(23);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    let manifest_bytes = publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );

    // 1. A manifest whose bytes changed after signing (one flipped byte).
    let mut flipped = manifest_bytes.clone();
    let index_of = flipped.iter().position(|byte| *byte == b'2').unwrap();
    flipped[index_of] = b'3';
    let faults = FeedFaults {
        corrupt: [("manifest-2.0.0.json".to_owned(), flipped)]
            .into_iter()
            .collect(),
        ..FeedFaults::default()
    };
    let mut feed = DirectoryFeed::with_faults(temp.feed(), faults);
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("feed manifest failed its signature verification")
    );

    // 2. A tampered signature (a flipped bit in the base64 payload).
    let index =
        feed::parse_index(&std::fs::read(temp.feed().join(feed::INDEX_FILE)).unwrap()).unwrap();
    let mut raw = base64::engine::general_purpose::STANDARD
        .decode(&index.signature)
        .unwrap();
    raw[10] ^= 1;
    let tampered_signature = base64::engine::general_purpose::STANDARD.encode(raw);
    let tampered_index = feed::FeedIndex {
        signature: tampered_signature,
        ..index
    };
    std::fs::write(
        temp.feed().join(feed::INDEX_FILE),
        feed::serialize_index(&tampered_index),
    )
    .unwrap();
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("feed manifest failed its signature verification")
    );

    // 3. A malformed signature is simply false, never a panic.
    assert!(!staging::verify_signature(
        &manifest_bytes,
        "!!!",
        &key.public_pem
    ));
    assert!(!staging::verify_signature(
        &manifest_bytes,
        "AAAA",
        &key.public_pem
    ));
    assert!(!staging::verify_signature(
        &manifest_bytes,
        "AAAA",
        "not a pem"
    ));
    // The update trust key is not the identity/backend trust: an unrelated key
    // refuses the feed signature.
    let other = test_key(24);
    assert!(!staging::verify_signature(
        &manifest_bytes,
        &key.sign(&manifest_bytes),
        &other.public_pem
    ));
}

#[test]
fn manifest_version_must_match_the_index() {
    // The "wrong target" case: the index names a manifest for another release.
    let temp = TempRoot::new("wrong-target");
    let app = temp.app();
    let key = test_key(25);
    let entries = vec![entry("game.dll", "v3")];
    let manifest = manifest_for("3.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-3.0.0.json",
        Some("2.0.0"),
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Failed);
    assert_eq!(
        result.error.as_deref(),
        Some("feed manifest version '3.0.0' does not match the index '2.0.0'")
    );
    assert!(!state::state_directory(&app).exists());
}

#[test]
fn missing_index_reference_and_unparsable_versions_are_refused() {
    let temp = TempRoot::new("index-rules");
    let app = temp.app();
    let key = test_key(26);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    let manifest_bytes = feed::serialize_manifest(&manifest);
    let good_index = feed::FeedIndex {
        version: "2.0.0".to_owned(),
        manifest: "manifest-2.0.0.json".to_owned(),
        signature: key.sign(&manifest_bytes),
    };
    std::fs::create_dir_all(temp.feed()).unwrap();
    std::fs::write(temp.feed().join("manifest-2.0.0.json"), &manifest_bytes).unwrap();
    std::fs::write(temp.feed().join("game.dll"), b"v2").unwrap();

    // A blank manifest reference or signature.
    for index in [
        feed::FeedIndex {
            manifest: "  ".to_owned(),
            ..good_index.clone()
        },
        feed::FeedIndex {
            signature: "".to_owned(),
            ..good_index.clone()
        },
    ] {
        std::fs::write(
            temp.feed().join(feed::INDEX_FILE),
            feed::serialize_index(&index),
        )
        .unwrap();
        let mut feed = DirectoryFeed::new(temp.feed());
        let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
        assert_eq!(
            result.error.as_deref(),
            Some("feed index is missing the manifest reference or signature")
        );
    }

    // An unparsable feed version (or installed version).
    let bad = feed::FeedIndex {
        version: "banana".to_owned(),
        ..good_index.clone()
    };
    std::fs::write(
        temp.feed().join(feed::INDEX_FILE),
        feed::serialize_index(&bad),
    )
    .unwrap();
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("unparsable version (feed 'banana', local '1.0.0')")
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "banana");
    assert_eq!(result.status, CheckStatus::Failed);

    // Not a JSON document at all.
    std::fs::write(temp.feed().join(feed::INDEX_FILE), b"{not json").unwrap();
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("latest.json is not a valid feed index")
    );
}

#[test]
fn per_file_hash_mismatch_is_refused() {
    let temp = TempRoot::new("hash");
    let app = temp.app();
    let key = test_key(27);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    // Same length, different bytes: only the hash can catch it.
    let faults = FeedFaults {
        corrupt: [("game.dll".to_owned(), b"vX".to_vec())]
            .into_iter()
            .collect(),
        ..FeedFaults::default()
    };
    let mut feed = DirectoryFeed::with_faults(temp.feed(), faults);
    let (result, log) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("game.dll: downloaded bytes failed their SHA-256 verification")
    );
    assert_eq!(
        log,
        vec![
            "[update] check failed, keeping the current build: game.dll: downloaded bytes failed their SHA-256 verification"
                .to_owned()
        ]
    );
    // Nothing was written for the refused file and no marker exists.
    assert!(!state::staging_root(&app).join("game.dll").exists());
    assert!(!state::pending_path(&app).exists());
}

#[test]
fn size_mismatch_and_interrupted_transfer_share_the_size_rule() {
    let temp = TempRoot::new("size");
    let app = temp.app();
    let key = test_key(28);
    let entries = vec![entry("game.dll", "version-2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );

    // A body shorter than the manifest says.
    let faults = FeedFaults {
        corrupt: [("game.dll".to_owned(), b"short".to_vec())]
            .into_iter()
            .collect(),
        ..FeedFaults::default()
    };
    let mut feed = DirectoryFeed::with_faults(temp.feed(), faults);
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("game.dll: downloaded 5 bytes, manifest says 9")
    );

    // An interrupted transfer: the typed ShortRead outcome feeds the same rule,
    // exactly like an HTTP body that ended early.
    let faults = FeedFaults {
        short_read: Some(("game.dll".to_owned(), 4)),
        ..FeedFaults::default()
    };
    let mut feed = DirectoryFeed::with_faults(temp.feed(), faults);
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("game.dll: downloaded 4 bytes, manifest says 9")
    );
}

#[test]
fn interrupted_download_then_a_clean_retry_replaces_the_partial_tree() {
    let temp = TempRoot::new("retry");
    let app = temp.app();
    let key = test_key(29);
    // Two files: the first stages, the second interrupts.
    let entries = vec![entry("a.dll", "alpha-bytes"), entry("b.dll", "beta-bytes")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );

    let faults = FeedFaults {
        short_read: Some(("b.dll".to_owned(), 3)),
        ..FeedFaults::default()
    };
    let mut feed = DirectoryFeed::with_faults(temp.feed(), faults);
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Failed);
    // The partial download left the first staged file and no marker.
    let staging = state::staging_root(&app);
    assert_eq!(
        std::fs::read(staging.join("a.dll")).unwrap(),
        b"alpha-bytes"
    );
    assert!(!staging.join("b.dll").exists());
    assert!(!state::pending_path(&app).exists());
    assert!(!state::staged_manifest_path(&app).exists());

    // A clean retry against the healthy feed: the staging root is rebuilt from
    // scratch (the stale partial set never survives into the new stage) and the
    // marker is written once.
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Pending, "{:?}", result.error);
    let staged = read_tree(&staging);
    assert_eq!(
        staged.keys().cloned().collect::<Vec<_>>(),
        vec!["a.dll".to_owned(), "b.dll".to_owned()]
    );
    assert_eq!(std::fs::read(staging.join("b.dll")).unwrap(), b"beta-bytes");
    let pending = state::read_pending(&app).expect("marker");
    assert_eq!(pending.files, vec!["a.dll".to_owned(), "b.dll".to_owned()]);
    // Both files were re-downloaded by the retry: the staging root was dropped.
    assert_eq!(feed.request_count("a.dll"), 1);
    assert_eq!(feed.request_count("b.dll"), 1);
}

#[test]
fn offline_timeout_and_missing_documents_are_typed_outcomes() {
    let temp = TempRoot::new("transport");
    let app = temp.app();
    let key = test_key(30);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );

    // Offline: the feed root is unreachable (the .NET HttpRequestException
    // without a status).
    let mut feed = DirectoryFeed::with_faults(
        temp.feed(),
        FeedFaults {
            offline: true,
            ..FeedFaults::default()
        },
    );
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Failed);
    assert_eq!(result.error.as_deref(), Some("feed offline"));

    // Timeout: the transfer deadline elapsed (TaskCanceledException).
    let mut feed = DirectoryFeed::with_faults(
        temp.feed(),
        FeedFaults {
            timeout: Some("latest.json".to_owned()),
            ..FeedFaults::default()
        },
    );
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.error.as_deref(), Some("feed check timed out"));

    // NotFound for the index and for an asset.
    let mut feed = DirectoryFeed::with_faults(
        temp.feed(),
        FeedFaults {
            missing: ["latest.json".to_owned()].into_iter().collect(),
            ..FeedFaults::default()
        },
    );
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("feed asset not found: latest.json")
    );
    let mut feed = DirectoryFeed::with_faults(
        temp.feed(),
        FeedFaults {
            missing: ["game.dll".to_owned()].into_iter().collect(),
            ..FeedFaults::default()
        },
    );
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(
        result.error.as_deref(),
        Some("feed asset not found: game.dll")
    );
    // A missing feed root is offline, not a 404.
    let mut feed = DirectoryFeed::new(temp.path().join("no-such-feed"));
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.error.as_deref(), Some("feed offline"));

    // After every refusal the state directory carries no marker.
    assert!(!state::pending_path(&app).exists());
}

#[test]
fn unsafe_and_excluded_manifest_paths_are_refused() {
    let temp = TempRoot::new("unsafe");
    let app = temp.app();
    let key = test_key(31);
    for path in ["../escape.txt", "packs/hd.bmp", "/abs.txt"] {
        let entries = vec![Entry {
            path,
            body: b"x".to_vec(),
            mode: "644",
            asset: None,
        }];
        let manifest = manifest_for("2.0.0", &entries);
        publish_feed(
            &temp.feed(),
            &key,
            &manifest,
            &entries,
            "manifest-2.0.0.json",
            None,
        );
        let mut feed = DirectoryFeed::new(temp.feed());
        let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
        assert_eq!(result.status, CheckStatus::Failed, "{path}");
        assert_eq!(
            result.error.as_deref(),
            Some(format!("manifest names an unsafe path: {path}").as_str())
        );
        assert!(!state::pending_path(&app).exists());
    }
}

#[test]
fn a_discarded_version_is_not_staged_again_until_a_newer_one() {
    let temp = TempRoot::new("discard");
    let app = temp.app();
    let key = test_key(32);
    std::fs::create_dir_all(state::state_directory(&app)).unwrap();
    std::fs::write(state::discard_path(&app), b"{\"version\":\"2.0.0\"}").unwrap();

    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Failed);
    assert_eq!(
        result.error.as_deref(),
        Some(
            "version 2.0.0 was discarded after 3 failed applies; keeping the current build (a newer release will be staged)"
        )
    );
    // The tombstone stays: the same version is still refused.
    assert!(state::discard_path(&app).exists());

    // A newer release stages normally and clears the tombstone.
    let entries = vec![entry("game.dll", "v3")];
    let manifest = manifest_for("3.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-3.0.0.json",
        None,
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Pending);
    assert!(!state::discard_path(&app).exists());
}

#[test]
fn restaging_the_same_version_keeps_its_attempt_count() {
    let temp = TempRoot::new("attempts");
    let app = temp.app();
    let key = test_key(33);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    // A previous failed apply left the same version at 2 attempts.
    std::fs::create_dir_all(state::state_directory(&app)).unwrap();
    std::fs::write(
        state::pending_path(&app),
        b"{\"version\":\"2.0.0\",\"files\":[],\"obsoleteFiles\":[],\"attempts\":2}",
    )
    .unwrap();
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Pending);
    let pending = state::read_pending(&app).expect("marker");
    assert_eq!(pending.attempts, 2);
    // A marker of a different version starts at 0.
    std::fs::write(
        state::pending_path(&app),
        b"{\"version\":\"1.5.0\",\"files\":[],\"obsoleteFiles\":[],\"attempts\":2}",
    )
    .unwrap();
    let mut feed = DirectoryFeed::new(temp.feed());
    let (result, _) = stage(&mut feed, &app, &key, "1.0.0");
    assert_eq!(result.status, CheckStatus::Pending);
    assert_eq!(state::read_pending(&app).unwrap().attempts, 0);
}

#[test]
fn the_installed_version_comes_from_the_installed_manifest() {
    let temp = TempRoot::new("installed");
    let app = temp.app();
    let key = test_key(34);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    // Never updated: `0.0.0`, so the release stages.
    assert_eq!(state::resolve_installed_version(&app), "0.0.0");
    let mut feed = DirectoryFeed::new(temp.feed());
    let options = StageOptions {
        public_key_pem: &key.public_pem,
        app_root: &app,
        installed_version: None,
    };
    let mut log = Vec::new();
    assert_eq!(
        staging::check_and_stage(&mut feed, &options, &mut log).status,
        CheckStatus::Pending
    );

    // An installed release equal to the feed version is up to date.
    let installed = Manifest {
        version: "2.0.0".to_owned(),
        generated_at_utc: STAMP.to_owned(),
        files: Vec::new(),
    };
    std::fs::write(
        state::installed_path(&app),
        feed::serialize_manifest(&installed),
    )
    .unwrap();
    assert_eq!(staging::installed_version(&app).as_deref(), Some("2.0.0"));
    let mut feed = DirectoryFeed::new(temp.feed());
    let mut log = Vec::new();
    assert_eq!(
        staging::check_and_stage(&mut feed, &options, &mut log).status,
        CheckStatus::UpToDate
    );
    // The staged snapshot is readable by the applier's parser.
    assert_eq!(
        staging::staged_manifest(&app).map(|manifest| manifest.version),
        Some("2.0.0".to_owned())
    );
}

// ---------------------------------------------------------------------------
// 4. The game-over gate.
// ---------------------------------------------------------------------------

fn settings(key: &TestKey) -> UpdateSettings {
    UpdateSettings {
        enabled: true,
        feed_url: "feed".to_owned(),
        public_key_pem: key.public_pem.clone(),
    }
}

#[test]
fn nothing_checks_or_stages_during_a_match() {
    let temp = TempRoot::new("inmatch");
    let app = temp.app();
    let key = test_key(41);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let mut gate = GameOverGate::new();
    let mut log = Vec::new();

    // A match runs; the module has one entry point and it refuses.
    gate.begin_match();
    assert!(gate.in_match());
    assert_eq!(
        gate.on_game_over(&settings(&key), &mut feed, &app, &mut log),
        Err(GateSkip::MatchInProgress)
    );
    // A second refusal while still in the match: still nothing on the wire.
    assert_eq!(
        gate.on_game_over(&settings(&key), &mut feed, &app, &mut log),
        Err(GateSkip::MatchInProgress)
    );
    assert!(feed.requests().is_empty(), "nothing fetched during a match");
    assert!(!state::state_directory(&app).exists(), "nothing staged");
    assert!(log.is_empty());
    assert_eq!(gate.staged_version(), None);
}

#[test]
fn a_synthetic_game_over_runs_exactly_one_check_and_repeats_do_not_double_stage() {
    let temp = TempRoot::new("gameover");
    let app = temp.app();
    let key = test_key(42);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let mut gate = GameOverGate::new();
    let mut log = Vec::new();

    gate.begin_match();
    // The match ends (RS-H52's DeclareGameOver teardown), then the synthetic
    // game-over event runs the one check.
    gate.end_match();
    let result = gate
        .on_game_over(&settings(&key), &mut feed, &app, &mut log)
        .expect("one check");
    assert_eq!(result.status, CheckStatus::Pending);
    assert_eq!(gate.staged_version(), Some("2.0.0"));
    assert_eq!(feed.request_count("game.dll"), 1);
    // Both C# log lines: UpdateClient's stage line and Server.Update's status.
    assert_eq!(
        log,
        vec![
            "[update] staged 2.0.0: 1 changed file(s), 2 bytes; 0 obsolete file(s) queued for removal"
                .to_owned(),
            "[update] staged 2.0.0 for the next restart (1 changed file(s), 2 bytes)".to_owned(),
        ]
    );

    // A repeat game over does not even fetch: the staged release is latched.
    let mut log = Vec::new();
    assert_eq!(
        gate.on_game_over(&settings(&key), &mut feed, &app, &mut log),
        Err(GateSkip::AlreadyStaged)
    );
    assert_eq!(feed.request_count("game.dll"), 1);
    assert_eq!(feed.request_count(feed::INDEX_FILE), 1);
    assert_eq!(
        log,
        vec![
            "[update] 2.0.0 is already staged for the next restart; not checking again".to_owned()
        ]
    );

    // After the applier installed it (RS-H68 writes installed.json), the next
    // game over checks again — and finds the server up to date.
    let installed = Manifest {
        version: "2.0.0".to_owned(),
        generated_at_utc: STAMP.to_owned(),
        files: Vec::new(),
    };
    std::fs::write(
        state::installed_path(&app),
        feed::serialize_manifest(&installed),
    )
    .unwrap();
    let mut log = Vec::new();
    let result = gate
        .on_game_over(&settings(&key), &mut feed, &app, &mut log)
        .expect("a fresh check");
    assert_eq!(result.status, CheckStatus::UpToDate);
    assert_eq!(gate.staged_version(), None);
    assert_eq!(
        log,
        vec!["[update] feed 2.0.0: server is up to date".to_owned(),]
    );
}

#[test]
fn a_disabled_or_incomplete_updates_section_never_checks() {
    let temp = TempRoot::new("gate");
    let app = temp.app();
    let key = test_key(43);
    let entries = vec![entry("game.dll", "v2")];
    let manifest = manifest_for("2.0.0", &entries);
    publish_feed(
        &temp.feed(),
        &key,
        &manifest,
        &entries,
        "manifest-2.0.0.json",
        None,
    );
    let mut feed = DirectoryFeed::new(temp.feed());
    let mut gate = GameOverGate::new();

    for incomplete in [
        UpdateSettings::default(), // absent section
        UpdateSettings {
            enabled: true,
            feed_url: " ".to_owned(),
            public_key_pem: key.public_pem.clone(),
        },
        UpdateSettings {
            enabled: true,
            feed_url: "feed".to_owned(),
            public_key_pem: "".to_owned(),
        },
        UpdateSettings {
            enabled: false,
            feed_url: "feed".to_owned(),
            public_key_pem: key.public_pem.clone(),
        },
    ] {
        assert!(!update_stage::is_configured(&incomplete));
        let mut log = Vec::new();
        assert_eq!(
            gate.on_game_over(&incomplete, &mut feed, &app, &mut log),
            Err(GateSkip::NotConfigured)
        );
    }
    assert!(feed.requests().is_empty());
}

// ---------------------------------------------------------------------------
// 5. The transport trait is the only fetch surface.
// ---------------------------------------------------------------------------

#[test]
fn a_scripted_feed_source_drives_every_outcome() {
    // A hand-written FeedSource proves the trait is the whole transport surface:
    // the engine never touches a socket, a clock or the filesystem for fetching.
    struct Scripted(Vec<Fetch>);
    impl FeedSource for Scripted {
        fn fetch_index(&mut self) -> Fetch {
            self.0.remove(0)
        }
        fn fetch_manifest(&mut self, _name: &str) -> Fetch {
            self.0.remove(0)
        }
        fn fetch_asset(&mut self, _name: &str) -> Fetch {
            self.0.remove(0)
        }
    }
    let temp = TempRoot::new("scripted");
    let app = temp.app();
    let key = test_key(44);
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &key.public_pem,
        app_root: &app,
        installed_version: Some("1.0.0"),
    };
    let mut feed = Scripted(vec![Fetch::Offline]);
    let result = staging::check_and_stage(&mut feed, &options, &mut log);
    assert_eq!(result.error.as_deref(), Some("feed offline"));
    let mut feed = Scripted(vec![Fetch::Timeout]);
    let result = staging::check_and_stage(&mut feed, &options, &mut log);
    assert_eq!(result.error.as_deref(), Some("feed check timed out"));
    let mut feed = Scripted(vec![Fetch::NotFound]);
    let result = staging::check_and_stage(&mut feed, &options, &mut log);
    assert_eq!(
        result.error.as_deref(),
        Some("feed asset not found: latest.json")
    );
    let mut feed = Scripted(vec![Fetch::Data(b"{}".to_vec())]);
    let result = staging::check_and_stage(&mut feed, &options, &mut log);
    assert_eq!(
        result.error.as_deref(),
        Some("latest.json is not a valid feed index")
    );
}
