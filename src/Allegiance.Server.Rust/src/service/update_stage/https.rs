// The production HTTPS feed (RS-H67B): `HttpsFeed`, the `FeedSource` the
// staging engine (`super::staging::check_and_stage`) uses against the real feed.
//
// The C# client fetches the same documents with one `HttpClient`
// (`src/Allegiance.Update/UpdateClient.cs`): the base URL is the configured
// `updates.feedUrl`, names are joined as `$"{feed}/{name}"` after trimming the
// base's trailing `'/'` and the name's leading `'/'` (`:37`, `:41`, `:57`, `:94-96`),
// every response is status-checked with `EnsureSuccessStatusCode` (`:42`, `:58`,
// `:97`) and the whole check has a 60 s `HttpClient.Timeout`
// (`src/Allegiance.Server/Server.Update.cs:39`). This module reproduces exactly
// that transport surface and nothing else: the engine keeps the rules
// (version gate, signature, size/hash, staging) and this type only answers
// `fetch_index` / `fetch_manifest` / `fetch_asset` with the typed `Fetch`
// vocabulary.
//
// Native classification: native had no HTTPS feed — the client compared a
// CRC-32 list over anonymous FTP (`clintlib/AutoDownload.cpp:225-282`, `:993+`)
// and the standalone updater drove the same machinery
// (`src/AutoUpdate/AutoUpdate.cpp:325-356`). The transport is a modernised
// replacement (docs/P810_AUTO_UPDATE_DESIGN.md §1), so the authority here is the
// C# port above.
//
// Decisions of this session (Domingo 2026-12-08, RS-H33B pattern):
// * `ureq` 3.x blocking with `rustls` (`ring` provider) and the compile-time
//   Mozilla bundle from `webpki-roots` — no async runtime, no C/cmake toolchain,
//   no OpenSSL;
// * HTTPS only: the production constructor refuses anything that is not
//   `https://`, and the agent additionally sets `https_only` so a redirect cannot
//   downgrade the transport; the plain-HTTP constructor exists only for the
//   loopback tests and refuses non-loopback hosts;
// * redirects are followed by ureq under the same TLS trust and the same
//   end-to-end deadline (`timeout_global`, which spans redirects like
//   `HttpClient.Timeout`), capped small because a release feed only needs the
//   GitHub-Release asset hop;
// * no proxy support: ureq never reads proxy environment variables on its own
//   (`Proxy::try_from_env` is opt-in), so an operator proxy would have to be an
//   explicit setting when RS-H69/H80 wire this fetcher.
//
// `#![forbid(unsafe_code)]` stays: neither this module nor the crate calls
// `unsafe`; the reviewed dependencies own their own unsafe.

use super::feed;
use super::staging::{FeedSource, Fetch};
use std::fmt;
use std::io::{self, Read};
use std::sync::Arc;
use std::time::Duration;
use ureq::Agent;
use ureq::tls::{RootCerts, TlsConfig, TlsProvider};

/// `new HttpClient { Timeout = TimeSpan.FromSeconds(60) }`
/// (`src/Allegiance.Server/Server.Update.cs:39`) — an end-to-end budget, like
/// .NET's, covering DNS, connect, TLS, headers and the whole body.
pub const DEFAULT_TIMEOUT: Duration = Duration::from_secs(60);

/// A release feed needs one redirect hop (GitHub Release assets are served from
/// a different host than the API URL). `HttpClient.MaxAutomaticRedirections` is
/// 50; a small cap keeps a hostile chain from burning the 60 s budget.
pub const MAX_REDIRECTS: u32 = 5;

/// Per-document size caps. The C# client has none (it buffers whatever the
/// server sends), so these are a hardening addition: the index and the manifest
/// are generated JSON, and an asset is one application file. A document over
/// its cap is reported as `Fetch::ShortRead` — the engine then refuses it with
/// the same size/truncation rules it applies to a real short read.
pub const MAX_INDEX_BYTES: u64 = 1 << 20;
pub const MAX_MANIFEST_BYTES: u64 = 16 << 20;
pub const MAX_ASSET_BYTES: u64 = 512 << 20;

/// Reading chunk for the body loop (16 KiB, no per-request allocation growth).
const CHUNK: usize = 16 * 1024;

/// Why a base URL was refused. The staging engine never sees this: a feed that
/// cannot exist is a configuration error at the call site (RS-H69/H80), not a
/// fetch outcome.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum UrlRefusal {
    /// Production construction requires `https://` (`UpdateClient.cs:37`; TLS is
    /// the transport trust, the signature is the integrity root).
    NotHttps,
    /// Plain `http://` is only accepted by the loopback test constructor and
    /// only for a loopback host.
    NotLoopback,
    /// Empty/whitespace, userinfo, empty host, or a query/fragment that would
    /// break the `$"{feed}/{name}"` join.
    Malformed,
    /// The pinned `webpki-roots` bundle carries no trust anchors — a broken
    /// dependency pin, never a runtime condition of a correct build.
    NoTrustRoots,
}

impl fmt::Display for UrlRefusal {
    fn fmt(&self, formatter: &mut fmt::Formatter<'_>) -> fmt::Result {
        formatter.write_str(match self {
            UrlRefusal::NotHttps => "the update feed must be an https:// URL",
            UrlRefusal::NotLoopback => "plain http:// is only allowed for a loopback host (tests)",
            UrlRefusal::Malformed => "the update feed URL is malformed",
            UrlRefusal::NoTrustRoots => "the webpki-roots trust bundle is empty",
        })
    }
}

impl std::error::Error for UrlRefusal {}

/// The production HTTPS feed: one `ureq::Agent` (connection pool + TLS config)
/// and the base URL the names are joined to.
pub struct HttpsFeed {
    base: String,
    agent: Agent,
    https_only: bool,
    timeout: Duration,
    limits: Limits,
    requests: Vec<String>,
}

/// Per-document caps, per feed instance so tests can shrink them if needed.
#[derive(Clone, Copy, Debug)]
struct Limits {
    index: u64,
    manifest: u64,
    asset: u64,
}

impl Default for Limits {
    fn default() -> Self {
        Self {
            index: MAX_INDEX_BYTES,
            manifest: MAX_MANIFEST_BYTES,
            asset: MAX_ASSET_BYTES,
        }
    }
}

impl HttpsFeed {
    /// The production constructor: `https://` only, 60 s end-to-end deadline,
    /// `webpki-roots` trust. `http://` is refused even for a loopback host (the
    /// plain-HTTP path exists only for [`HttpsFeed::loopback`]).
    pub fn new(base_url: &str) -> Result<Self, UrlRefusal> {
        let parsed = parse_base(base_url)?;
        if parsed.scheme != Scheme::Https {
            return Err(UrlRefusal::NotHttps);
        }
        Self::build(base_url, true, DEFAULT_TIMEOUT)
    }

    /// The test-only constructor: plain `http://` on a loopback host, or any
    /// `https://` URL. No other plain-HTTP host is accepted, so a test can never
    /// point the fetcher at a network service.
    pub fn loopback(base_url: &str) -> Result<Self, UrlRefusal> {
        let parsed = parse_base(base_url)?;
        let https_only = match parsed.scheme {
            Scheme::Https => true,
            Scheme::Http if is_loopback_host(parsed.host) => false,
            Scheme::Http => return Err(UrlRefusal::NotLoopback),
        };
        Self::build(base_url, https_only, DEFAULT_TIMEOUT)
    }

    /// Shorten the end-to-end deadline (tests: the stalled-server case); the
    /// production value is `DEFAULT_TIMEOUT` and stays 60 s.
    pub fn with_timeout(mut self, timeout: Duration) -> Result<Self, UrlRefusal> {
        self.timeout = timeout;
        self.agent = agent_for(self.https_only, timeout)?;
        Ok(self)
    }

    /// Every document name requested, in order (the index is `latest.json`), so
    /// a test can prove the delta rule like `DirectoryFeed::requests`.
    pub fn requests(&self) -> &[String] {
        &self.requests
    }

    /// How many times `name` was requested.
    pub fn request_count(&self, name: &str) -> usize {
        let name = name.trim_start_matches('/');
        self.requests
            .iter()
            .filter(|request| request.as_str() == name)
            .count()
    }

    fn build(base_url: &str, https_only: bool, timeout: Duration) -> Result<Self, UrlRefusal> {
        Ok(Self {
            base: base_url.trim().trim_end_matches('/').to_owned(),
            agent: agent_for(https_only, timeout)?,
            https_only,
            timeout,
            limits: Limits::default(),
            requests: Vec::new(),
        })
    }

    /// `$"{feed}/{name}"` with the base's trailing `/` and the name's leading `/`
    /// removed (`UpdateClient.cs:37`, `:41`, `:57`, `:94-96`), plus the escaping
    /// `HttpClient`'s `Uri` applies to spaces and non-ASCII — ureq's URI parser
    /// would reject those raw, and a C# run would send them escaped.
    fn url_for(&self, name: &str) -> String {
        format!(
            "{}/{}",
            self.base,
            encode_path(name.trim_start_matches('/'))
        )
    }

    fn get(&mut self, name: &str, limit: u64) -> Fetch {
        let name = name.trim_start_matches('/');
        self.requests.push(name.to_owned());
        // A hostile manifest reference must not escape the feed root
        // (`DirectoryFeed` applies the same rule before touching the disk).
        let Some(relative) = feed::normalize_feed_document(name) else {
            return Fetch::NotFound;
        };
        let url = self.url_for(&relative);
        let response = match self.agent.get(&url).call() {
            Ok(response) => response,
            Err(error) => return map_call_error(error),
        };
        read_body(response, limit)
    }
}

impl FeedSource for HttpsFeed {
    fn fetch_index(&mut self) -> Fetch {
        self.get(feed::INDEX_FILE, self.limits.index)
    }

    fn fetch_manifest(&mut self, name: &str) -> Fetch {
        self.get(name, self.limits.manifest)
    }

    fn fetch_asset(&mut self, name: &str) -> Fetch {
        self.get(name, self.limits.asset)
    }
}

// ---------------------------------------------------------------------------
// TLS / agent.
// ---------------------------------------------------------------------------

/// One agent: rustls with the `ring` provider (no aws-lc-rs, hence no cmake or C
/// toolchain), the compile-time Mozilla bundle as the only trust roots, the 60 s
/// end-to-end deadline and the redirect cap.
fn agent_for(https_only: bool, timeout: Duration) -> Result<Agent, UrlRefusal> {
    // The bundle is a compiled-in constant; an empty one would trust nobody and
    // turn every feed into `Offline`. Refuse at construction instead.
    if webpki_roots::TLS_SERVER_ROOTS.is_empty() {
        return Err(UrlRefusal::NoTrustRoots);
    }
    // The brief pins the `ring` provider: no cmake/C toolchain in the build.
    // rustls 0.23.48 deprecates this constructor only because ring carries no
    // post-quantum key exchange; TLS 1.3/1.2 with classical groups is what the
    // update transport needs (the manifest signature is the integrity root).
    #[expect(deprecated, reason = "the session pins rustls' ring provider")]
    let provider = Arc::new(rustls::crypto::ring::default_provider());
    Ok(Agent::config_builder()
        .https_only(https_only)
        .timeout_global(Some(timeout))
        .max_redirects(MAX_REDIRECTS)
        .tls_config(
            TlsConfig::builder()
                .provider(TlsProvider::Rustls)
                .unversioned_rustls_crypto_provider(provider)
                .root_certs(RootCerts::WebPki)
                .build(),
        )
        .build()
        .new_agent())
}

// ---------------------------------------------------------------------------
// Outcome mapping (the typed `Fetch` vocabulary of `super::staging`).
// ---------------------------------------------------------------------------

/// Request-phase failures, mapped the way `UpdateClient` sees them:
/// `EnsureSuccessStatusCode` (`UpdateClient.cs:42`, `:58`, `:97`) throws
/// `HttpRequestException` with the status (`Fetch::NotFound` for the feed's "no
/// such name"), and every transport failure without a status is `Offline`
/// (connection refused, DNS, TLS refusal, a redirect chain over the cap).
fn map_call_error(error: ureq::Error) -> Fetch {
    use ureq::Error as E;
    match error {
        E::StatusCode(_) => Fetch::NotFound,
        E::Timeout(_) => Fetch::Timeout,
        E::Io(error) if error.kind() == io::ErrorKind::TimedOut => Fetch::Timeout,
        E::HostNotFound | E::ConnectionFailed | E::Io(_) => Fetch::Offline,
        E::TooManyRedirects => Fetch::Offline,
        E::Tls(_) | E::RequireHttpsOnly(_) => Fetch::Offline,
        E::Protocol(_) | E::Http(_) | E::BadUri(_) => Fetch::Offline,
        _ => Fetch::Offline,
    }
}

fn read_body(mut response: ureq::http::Response<ureq::Body>, limit: u64) -> Fetch {
    // `Content-Length` as declared; the reader errors when the peer closes
    // before the declared length is delivered (ureq's body heuristic), and the
    // final length check below covers a peer that closes cleanly short.
    let expected = response.body().content_length();
    let mut reader = response.body_mut().with_config().limit(limit).reader();
    let mut bytes: Vec<u8> = Vec::new();
    let mut chunk = [0u8; CHUNK];
    loop {
        match reader.read(&mut chunk) {
            Ok(0) => break,
            Ok(read) => bytes.extend_from_slice(&chunk[..read]),
            Err(error) => {
                let error: ureq::Error = error.into();
                return match error {
                    ureq::Error::BodyExceedsLimit(cap) => Fetch::ShortRead {
                        bytes,
                        expected: expected.unwrap_or(cap),
                    },
                    ureq::Error::Timeout(_) => Fetch::Timeout,
                    ureq::Error::Io(error) if error.kind() == io::ErrorKind::TimedOut => {
                        Fetch::Timeout
                    }
                    // Peer disconnected mid-body (the reader also flags a
                    // Content-Length shortfall this way): the bytes read so far
                    // travel with the outcome — the engine's next rule is the
                    // size check on what it received (`UpdateClient.cs:98-100`).
                    ureq::Error::Io(_) => Fetch::ShortRead {
                        bytes,
                        expected: expected.unwrap_or(0),
                    },
                    _ => Fetch::ShortRead {
                        bytes,
                        expected: expected.unwrap_or(0),
                    },
                };
            }
        }
    }
    match expected {
        Some(size) if (bytes.len() as u64) < size => Fetch::ShortRead {
            bytes,
            expected: size,
        },
        _ => Fetch::Data(bytes),
    }
}

// ---------------------------------------------------------------------------
// URL handling.
// ---------------------------------------------------------------------------

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Scheme {
    Https,
    Http,
}

struct Parsed<'a> {
    scheme: Scheme,
    host: &'a str,
}

/// Split `scheme://authority/path` without pulling a URL crate: the feed base is
/// a configured operator string, and only the scheme and host matter here.
fn parse_base(base_url: &str) -> Result<Parsed<'_>, UrlRefusal> {
    let base = base_url.trim();
    if base.is_empty()
        || base.chars().any(char::is_whitespace)
        || base.contains('?')
        || base.contains('#')
    {
        return Err(UrlRefusal::Malformed);
    }
    let (scheme, rest) = if let Some(rest) = base.strip_prefix("https://") {
        (Scheme::Https, rest)
    } else if let Some(rest) = base.strip_prefix("http://") {
        (Scheme::Http, rest)
    } else {
        return Err(UrlRefusal::NotHttps);
    };
    let authority = rest.split('/').next().unwrap_or("");
    // No userinfo: the update feed never needs client credentials (the signature
    // is the integrity root, TLS only protects transport).
    if authority.is_empty() || authority.contains('@') {
        return Err(UrlRefusal::Malformed);
    }
    let host = match authority.strip_prefix('[') {
        Some(inner) => inner.split(']').next().unwrap_or(""),
        None => authority.split(':').next().unwrap_or(""),
    };
    if host.is_empty() {
        return Err(UrlRefusal::Malformed);
    }
    Ok(Parsed { scheme, host })
}

fn is_loopback_host(host: &str) -> bool {
    if host.eq_ignore_ascii_case("localhost") || host == "::1" {
        return true;
    }
    match host.parse::<std::net::Ipv4Addr>() {
        Ok(address) => address.is_loopback(),
        Err(_) => false,
    }
}

/// Percent-encode what `System.Uri` escapes in a relative path, leaving the
/// structural `/` and the unreserved set intact (`UpdateClient.cs:41`, `:57`,
/// `:94-96` pass the raw feed name to `HttpClient`).
fn encode_path(name: &str) -> String {
    let mut encoded = String::with_capacity(name.len());
    for byte in name.bytes() {
        match byte {
            b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'-' | b'.' | b'_' | b'~' | b'/' => {
                encoded.push(byte as char)
            }
            other => {
                encoded.push('%');
                encoded.push(
                    char::from_digit((other >> 4) as u32, 16)
                        .unwrap_or('0')
                        .to_ascii_uppercase(),
                );
                encoded.push(
                    char::from_digit((other & 0x0f) as u32, 16)
                        .unwrap_or('0')
                        .to_ascii_uppercase(),
                );
            }
        }
    }
    encoded
}
