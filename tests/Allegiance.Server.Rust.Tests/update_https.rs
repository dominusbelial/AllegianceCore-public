#![cfg(feature = "update-https")]
#![forbid(unsafe_code)]
//! RS-H67B — the production HTTPS feed (`update_stage::https::HttpsFeed`) against
//! a plain-HTTP loopback server: the same release staged through the RS-H67
//! engine must land the same tree as the directory feed, and every typed
//! transport outcome (not found, offline, timeout, short read) plus the redirect
//! rules must match what the C# client sees.
//!
//! No test touches the internet: every request goes to a `TcpListener` on
//! `127.0.0.1:0` started inside the test, and the production constructor is only
//! exercised for URL refusal (it never sends a request).

use allegiance_server::service::update_stage::{
    self,
    dirfeed::{self, DirectoryFeed},
    feed::{self, FeedIndex, Manifest, ManifestFile},
    https::{self, HttpsFeed, UrlRefusal},
    staging::{self, CheckStatus, FeedSource, Fetch, StageOptions},
};
use base64::Engine as _;
use p256::FieldBytes;
use p256::ecdsa::signature::hazmat::PrehashSigner as _;
use p256::ecdsa::{Signature, SigningKey};
use std::collections::BTreeMap;
use std::io::{self, Read, Write};
use std::net::{SocketAddr, TcpListener, TcpStream};
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::thread::{self, JoinHandle};
use std::time::Duration;

// ---------------------------------------------------------------------------
// Fixtures: a per-run disposable key and a signed release.
// ---------------------------------------------------------------------------

static COUNTER: AtomicU32 = AtomicU32::new(0);

struct TestKey {
    signing: SigningKey,
    public_pem: String,
}

fn test_key(seed: u8) -> TestKey {
    let mut bytes = [0u8; 32];
    for (index, byte) in bytes.iter_mut().enumerate() {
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
        let path = std::env::temp_dir().join(format!("rs-h67b-{name}-{}-{id}", std::process::id()));
        let _ = std::fs::remove_dir_all(&path);
        std::fs::create_dir_all(&path).expect("temp root");
        Self(path)
    }

    fn app(&self) -> PathBuf {
        let app = self.0.join("app");
        std::fs::create_dir_all(&app).expect("app root");
        app
    }
}

impl Drop for TempRoot {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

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

/// The same release the directory-feed test publishes: the index and manifest
/// bytes and every asset body, keyed by the feed name the engine requests.
struct Release {
    key: TestKey,
    manifest_name: String,
    manifest_bytes: Vec<u8>,
    index_bytes: Vec<u8>,
    assets: BTreeMap<String, Vec<u8>>,
}

fn release(version: &str, entries: &[Entry], manifest_name: &str) -> Release {
    let key = test_key(7);
    let manifest = manifest_for(version, entries);
    let manifest_bytes = feed::serialize_manifest(&manifest);
    let index = FeedIndex {
        version: version.to_owned(),
        manifest: manifest_name.to_owned(),
        signature: key.sign(&manifest_bytes),
    };
    let mut assets = BTreeMap::new();
    for item in entries {
        assets.insert(
            item.asset.unwrap_or(item.path).to_owned(),
            item.body.clone(),
        );
    }
    Release {
        key,
        manifest_name: manifest_name.to_owned(),
        manifest_bytes,
        index_bytes: feed::serialize_index(&index),
        assets,
    }
}

fn stage_dir(
    release: &Release,
    feed_root: &Path,
    app_root: &Path,
) -> (update_stage::UpdateCheckResult, Vec<String>) {
    dirfeed::publish(
        feed_root,
        &release.manifest_name,
        &release.manifest_bytes,
        &release.index_bytes,
        &release.assets,
    )
    .expect("publish feed");
    let mut feed = DirectoryFeed::new(feed_root);
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &release.key.public_pem,
        app_root,
        installed_version: Some("1.0.0"),
    };
    let result = staging::check_and_stage(&mut feed, &options, &mut log);
    (result, log)
}

fn stage_http(
    feed: &mut HttpsFeed,
    release: &Release,
    app_root: &Path,
) -> (update_stage::UpdateCheckResult, Vec<String>) {
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &release.key.public_pem,
        app_root,
        installed_version: Some("1.0.0"),
    };
    let result = staging::check_and_stage(feed, &options, &mut log);
    (result, log)
}

/// Every staged byte under `autoupdate/` (staging tree, verified manifest
/// snapshot and pending marker), keyed by relative path.
fn staged_snapshot(app_root: &Path) -> BTreeMap<String, Vec<u8>> {
    let state_root = app_root.join(feed::STATE_DIR);
    let mut snapshot = BTreeMap::new();
    walk(&state_root, String::new(), &mut snapshot);
    snapshot
}

fn walk(dir: &Path, prefix: String, out: &mut BTreeMap<String, Vec<u8>>) {
    let Ok(entries) = std::fs::read_dir(dir) else {
        return;
    };
    for entry in entries.flatten() {
        let name = entry.file_name().to_string_lossy().into_owned();
        let relative = if prefix.is_empty() {
            name
        } else {
            format!("{prefix}/{name}")
        };
        let path = entry.path();
        if path.is_dir() {
            walk(&path, relative, out);
        } else if let Ok(bytes) = std::fs::read(&path) {
            out.insert(relative, bytes);
        }
    }
}

fn routes(release: &Release) -> BTreeMap<String, Vec<u8>> {
    let mut routes = BTreeMap::new();
    routes.insert("/latest.json".to_owned(), release.index_bytes.clone());
    routes.insert(
        format!("/{}", release.manifest_name),
        release.manifest_bytes.clone(),
    );
    for (name, body) in &release.assets {
        routes.insert(format!("/{name}"), body.clone());
    }
    routes
}

// ---------------------------------------------------------------------------
// A plain-HTTP loopback server (std only).
// ---------------------------------------------------------------------------

enum Reply {
    Body {
        body: Vec<u8>,
        /// Override `Content-Length` to send a truncated body.
        declared: Option<usize>,
    },
    NotFound,
    Redirect(String),
    /// Read the request and never answer (holds the socket past the deadline).
    Stall,
}

fn body(bytes: &[u8]) -> Reply {
    Reply::Body {
        body: bytes.to_vec(),
        declared: None,
    }
}

fn truncated(bytes: &[u8], declared: usize) -> Reply {
    Reply::Body {
        body: bytes.to_vec(),
        declared: Some(declared),
    }
}

type Router = Arc<dyn Fn(&str) -> Reply + Send + Sync>;

struct LoopServer {
    addr: SocketAddr,
    stop: Arc<AtomicBool>,
    worker: Option<JoinHandle<()>>,
}

impl LoopServer {
    fn start<F>(router: F) -> Self
    where
        F: Fn(&str) -> Reply + Send + Sync + 'static,
    {
        let listener = TcpListener::bind("127.0.0.1:0").expect("bind loopback");
        let addr = listener.local_addr().expect("loopback addr");
        listener.set_nonblocking(true).expect("nonblocking");
        let stop = Arc::new(AtomicBool::new(false));
        let flag = Arc::clone(&stop);
        let router: Router = Arc::new(router);
        let worker = thread::spawn(move || {
            while !flag.load(Ordering::Relaxed) {
                match listener.accept() {
                    Ok((stream, _)) => serve(stream, &router),
                    Err(error) if error.kind() == io::ErrorKind::WouldBlock => {
                        thread::sleep(Duration::from_millis(5));
                    }
                    Err(_) => break,
                }
            }
        });
        Self {
            addr,
            stop,
            worker: Some(worker),
        }
    }

    fn base(&self) -> String {
        format!("http://{}", self.addr)
    }
}

impl Drop for LoopServer {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Relaxed);
        // Wake the accept loop once so it observes the flag promptly.
        let _ = TcpStream::connect(self.addr);
        if let Some(worker) = self.worker.take() {
            let _ = worker.join();
        }
    }
}

fn serve(mut stream: TcpStream, router: &Router) {
    let _ = stream.set_read_timeout(Some(Duration::from_secs(5)));
    let mut request = Vec::new();
    let mut chunk = [0u8; 1024];
    loop {
        match stream.read(&mut chunk) {
            Ok(0) | Err(_) => return,
            Ok(read) => {
                request.extend_from_slice(&chunk[..read]);
                if request.windows(4).any(|window| window == b"\r\n\r\n") {
                    break;
                }
            }
        }
    }
    let text = String::from_utf8_lossy(&request);
    let target = text.split_whitespace().nth(1).unwrap_or("/").to_owned();
    match router(&target) {
        Reply::Body { body, declared } => {
            let length = declared.unwrap_or(body.len());
            let header =
                format!("HTTP/1.1 200 OK\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n");
            let _ = stream.write_all(header.as_bytes());
            let _ = stream.write_all(&body);
            let _ = stream.flush();
        }
        Reply::NotFound => {
            let _ = stream.write_all(
                b"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
            );
        }
        Reply::Redirect(location) => {
            let header = format!(
                "HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
            );
            let _ = stream.write_all(header.as_bytes());
        }
        Reply::Stall => thread::sleep(Duration::from_millis(1500)),
    }
}

// ---------------------------------------------------------------------------
// 1. Valid staging end to end — same staged tree as the directory feed.
// ---------------------------------------------------------------------------

#[test]
fn https_staging_matches_the_directory_feed() {
    let scenario = TempRoot::new("https-e2e");
    let entries = [
        entry("a.txt", "alpha release payload\n"),
        entry("lib/b.txt", "beta\n"),
        entry("run.sh", "#!/bin/sh\nexit 0\n"),
    ];
    let release = release("2.0.0", &entries, "manifest.json");
    let table = routes(&release);
    let server =
        LoopServer::start(move |path| table.get(path).map_or(Reply::NotFound, |bytes| body(bytes)));

    let dir_app = scenario.app().join("dir");
    std::fs::create_dir_all(&dir_app).expect("dir app");
    let (dir_result, _) = stage_dir(&release, &scenario.0.join("dir-feed"), &dir_app);

    let http_app = scenario.app().join("http");
    std::fs::create_dir_all(&http_app).expect("http app");
    let mut https = HttpsFeed::loopback(&server.base()).expect("loopback feed");
    let (http_result, log) = stage_http(&mut https, &release, &http_app);

    assert_eq!(dir_result.status, CheckStatus::Pending);
    assert_eq!(http_result.status, CheckStatus::Pending, "{http_result:?}");
    assert_eq!(http_result.version_or_source, "2.0.0");
    assert_eq!(http_result.changed_files, dir_result.changed_files);
    assert_eq!(http_result.bytes_downloaded, dir_result.bytes_downloaded);
    assert_eq!(staged_snapshot(&http_app), staged_snapshot(&dir_app));

    // The delta rule is the engine's, but the request names prove the HTTPS feed
    // asked for exactly the directory feed's documents, in order.
    let expected: Vec<String> = [
        "latest.json",
        "manifest.json",
        "a.txt",
        "lib/b.txt",
        "run.sh",
    ]
    .iter()
    .map(|name| (*name).to_owned())
    .collect();
    assert_eq!(https.requests(), expected.as_slice());
    assert!(log.iter().any(|line| line.contains("staged 2.0.0")));
}

// ---------------------------------------------------------------------------
// 2. 404 → Fetch::NotFound.
// ---------------------------------------------------------------------------

#[test]
fn missing_document_is_not_found() {
    let server = LoopServer::start(|_| Reply::NotFound);
    let mut https = HttpsFeed::loopback(&server.base()).expect("loopback feed");
    assert_eq!(https.fetch_index(), Fetch::NotFound);

    // Through the engine: the typed outcome becomes the C# transport message.
    let scenario = TempRoot::new("https-404");
    let app = scenario.app();
    let key = test_key(9);
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &key.public_pem,
        app_root: &app,
        installed_version: Some("1.0.0"),
    };
    let result = staging::check_and_stage(&mut https, &options, &mut log);
    assert_eq!(result.status, CheckStatus::Failed);
    assert_eq!(
        result.error.as_deref(),
        Some("feed asset not found: latest.json")
    );
    assert_eq!(https.request_count("latest.json"), 2);
}

// ---------------------------------------------------------------------------
// 3. Connection refused → Fetch::Offline.
// ---------------------------------------------------------------------------

#[test]
fn refused_connection_is_offline() {
    let listener = TcpListener::bind("127.0.0.1:0").expect("bind");
    let closed = listener.local_addr().expect("addr");
    drop(listener); // nothing listens here any more
    let mut https = HttpsFeed::loopback(&format!("http://{closed}")).expect("loopback feed");
    assert_eq!(https.fetch_index(), Fetch::Offline);

    let scenario = TempRoot::new("https-offline");
    let app = scenario.app();
    let key = test_key(11);
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &key.public_pem,
        app_root: &app,
        installed_version: Some("1.0.0"),
    };
    let result = staging::check_and_stage(&mut https, &options, &mut log);
    assert_eq!(result.status, CheckStatus::Failed);
    assert_eq!(result.error.as_deref(), Some("feed offline"));
}

// ---------------------------------------------------------------------------
// 4. A stalled server and a shortened deadline → Fetch::Timeout.
// ---------------------------------------------------------------------------

#[test]
fn stalled_server_hits_the_deadline() {
    let server = LoopServer::start(|_| Reply::Stall);
    let mut https = HttpsFeed::loopback(&server.base())
        .expect("loopback feed")
        .with_timeout(Duration::from_millis(250))
        .expect("short deadline");
    assert_eq!(https.fetch_index(), Fetch::Timeout);

    let scenario = TempRoot::new("https-timeout");
    let app = scenario.app();
    let key = test_key(13);
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &key.public_pem,
        app_root: &app,
        installed_version: Some("1.0.0"),
    };
    let result = staging::check_and_stage(&mut https, &options, &mut log);
    assert_eq!(result.status, CheckStatus::Failed);
    assert_eq!(result.error.as_deref(), Some("feed check timed out"));
}

// ---------------------------------------------------------------------------
// 5. A truncated body → Fetch::ShortRead (and the engine's size rule).
// ---------------------------------------------------------------------------

#[test]
fn truncated_asset_is_a_short_read() {
    let entries = [entry("a.txt", "complete asset body\n")];
    let release = release("2.0.0", &entries, "manifest.json");
    let table = routes(&release);
    let declared = release.assets["a.txt"].len() + 32;
    // Fewer bytes than the manifest names, so the engine's payload-size rule
    // (`UpdateClient.cs:98-100`) refuses the partial document.
    let short = release.assets["a.txt"][..5].to_vec();
    let (served, expected_partial) = (short.clone(), short.clone());
    let server = LoopServer::start(move |path| {
        if path == "/a.txt" {
            return truncated(&served, declared);
        }
        table.get(path).map_or(Reply::NotFound, |bytes| body(bytes))
    });

    let scenario = TempRoot::new("https-short");
    let app = scenario.app();
    let mut https = HttpsFeed::loopback(&server.base()).expect("loopback feed");
    match https.fetch_asset("a.txt") {
        Fetch::ShortRead { bytes, expected } => {
            assert_eq!(bytes, expected_partial);
            assert_eq!(expected, declared as u64);
        }
        other => panic!("expected ShortRead, got {other:?}"),
    }

    // The engine receives the partial bytes and refuses them by the manifest size
    // (the C# rule is the payload-length check, UpdateClient.cs:98-100).
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &release.key.public_pem,
        app_root: &app,
        installed_version: Some("1.0.0"),
    };
    let result = staging::check_and_stage(&mut https, &options, &mut log);
    assert_eq!(result.status, CheckStatus::Failed);
    let error = result.error.as_deref().expect("error");
    assert!(
        error.starts_with("a.txt: downloaded ") && error.contains("bytes, manifest says"),
        "{error}"
    );
}

#[test]
fn truncated_manifest_is_refused() {
    let entries = [entry("a.txt", "body\n")];
    let release = release("2.0.0", &entries, "manifest.json");
    let short = release.manifest_bytes.clone();
    let declared = short.len() + 64;
    let server = LoopServer::start(move |path| {
        if path == "/manifest.json" {
            return truncated(&short, declared);
        }
        if path == "/latest.json" {
            return body(&[]);
        }
        Reply::NotFound
    });
    let mut https = HttpsFeed::loopback(&server.base()).expect("loopback feed");
    match https.fetch_manifest("manifest.json") {
        Fetch::ShortRead { bytes, expected } => {
            assert_eq!(bytes, release.manifest_bytes);
            assert_eq!(expected, declared as u64);
        }
        other => panic!("expected ShortRead, got {other:?}"),
    }
}

// ---------------------------------------------------------------------------
// 6. A redirect chain is followed, including a cross-host hop.
// ---------------------------------------------------------------------------

#[test]
fn redirect_chain_is_followed() {
    let entries = [
        entry("a.txt", "alpha release payload\n"),
        entry("lib/b.txt", "beta\n"),
    ];
    let release = release("3.0.0", &entries, "manifest.json");
    let release_table = routes(&release);
    let feed_table = routes(&release);

    // The release host: manifests and assets.
    let release_host = LoopServer::start(move |path| {
        release_table
            .get(path)
            .map_or(Reply::NotFound, |bytes| body(bytes))
    });

    // The feed host redirects the index twice, the second hop cross-host (a
    // GitHub-Release asset redirect); the manifest and assets are relative to
    // the feed base, so that host serves them too.
    let first = release_host.base();
    let index = release.index_bytes.clone();
    let feed_host = LoopServer::start(move |path| match path {
        "/latest.json" => Reply::Redirect("/indexes/current.json".to_owned()),
        "/indexes/current.json" => Reply::Redirect(format!("{first}/latest.json")),
        other => feed_table
            .get(other)
            .map_or(Reply::NotFound, |bytes| body(bytes)),
    });

    let scenario = TempRoot::new("https-redirect");
    let app = scenario.app();
    let mut https = HttpsFeed::loopback(&feed_host.base()).expect("loopback feed");
    assert_eq!(https.fetch_index(), Fetch::Data(index));
    assert_eq!(https.request_count("latest.json"), 1);

    // And the whole stage succeeds through the redirect chain.
    let mut log = Vec::new();
    let options = StageOptions {
        public_key_pem: &release.key.public_pem,
        app_root: &app,
        installed_version: Some("1.0.0"),
    };
    let result = staging::check_and_stage(&mut https, &options, &mut log);
    assert_eq!(result.status, CheckStatus::Pending, "{result:?}");
    assert_eq!(result.version_or_source, "3.0.0");
}

// ---------------------------------------------------------------------------
// 7. The redirect cap.
// ---------------------------------------------------------------------------

#[test]
fn redirect_cap_is_enforced() {
    // A chain longer than `MAX_REDIRECTS`: every hop points at the next name.
    let server = LoopServer::start(|path| {
        let hop: u32 = path
            .trim_start_matches("/hop")
            .trim_end_matches(".json")
            .parse()
            .unwrap_or(0);
        if path == "/latest.json" {
            Reply::Redirect("/hop0.json".to_owned())
        } else if hop as usize <= https::MAX_REDIRECTS as usize {
            Reply::Redirect(format!("/hop{}.json", hop + 1))
        } else {
            body(b"{}")
        }
    });
    let mut https = HttpsFeed::loopback(&server.base()).expect("loopback feed");
    // A chain over the cap is a transport failure without an HTTP status, so it
    // is the same `Offline` the C# client reports for a failed request.
    assert_eq!(https.fetch_index(), Fetch::Offline);
    // One logical document request: ureq follows the hops inside `call`.
    assert_eq!(https.request_count("latest.json"), 1);
}

// ---------------------------------------------------------------------------
// 8. Per-document size caps.
// ---------------------------------------------------------------------------

#[test]
fn oversized_document_is_truncated() {
    let oversized = vec![b'{'; (https::MAX_INDEX_BYTES + 1) as usize];
    let server = LoopServer::start(move |_| body(&oversized));
    let mut https = HttpsFeed::loopback(&server.base()).expect("loopback feed");
    match https.fetch_index() {
        Fetch::ShortRead { bytes, expected } => {
            assert_eq!(bytes.len() as u64, https::MAX_INDEX_BYTES);
            assert_eq!(expected, https::MAX_INDEX_BYTES + 1);
        }
        other => panic!("expected ShortRead, got {other:?}"),
    }
}

// ---------------------------------------------------------------------------
// 9. The production constructor: HTTPS only, loopback-only plain HTTP.
// ---------------------------------------------------------------------------

#[test]
fn production_constructor_refuses_plain_http() {
    assert_eq!(
        HttpsFeed::new("http://127.0.0.1:8080/feed").err(),
        Some(UrlRefusal::NotHttps)
    );
    assert_eq!(
        HttpsFeed::new("http://localhost:8080").err(),
        Some(UrlRefusal::NotHttps)
    );
    assert_eq!(
        HttpsFeed::new("http://updates.example.com/feed").err(),
        Some(UrlRefusal::NotHttps)
    );
    // The loopback-only constructor still refuses a non-loopback plain host.
    assert_eq!(
        HttpsFeed::loopback("http://updates.example.com/feed").err(),
        Some(UrlRefusal::NotLoopback)
    );
    assert_eq!(
        HttpsFeed::loopback("http://10.0.0.5:9").err(),
        Some(UrlRefusal::NotLoopback)
    );
    assert_eq!(HttpsFeed::loopback("http://localhost:9").err(), None);
    assert_eq!(HttpsFeed::loopback("http://127.0.0.1:9").err(), None);
    assert_eq!(HttpsFeed::loopback("http://[::1]:9").err(), None);
    assert_eq!(
        HttpsFeed::new("https://updates.example.com/feed").err(),
        None
    );
    assert_eq!(
        HttpsFeed::new("ftp://updates.example.com/feed").err(),
        Some(UrlRefusal::NotHttps)
    );
    assert_eq!(
        HttpsFeed::new("https://").err(),
        Some(UrlRefusal::Malformed)
    );
    assert_eq!(
        HttpsFeed::new("https://user:pass@updates.example.com/feed").err(),
        Some(UrlRefusal::Malformed)
    );
    assert_eq!(
        HttpsFeed::new("https://updates.example.com/feed?x=1").err(),
        Some(UrlRefusal::Malformed)
    );
}
