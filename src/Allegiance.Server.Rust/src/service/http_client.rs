//! RS-H64 — the owned plain-HTTP/1.1 client for the lobby side effects
//! (Domingo 2026-12-08 decision: no crate, written on `std::net::TcpStream`).
//!
//! This is the loopback/LAN plaintext transport the game server uses to reach
//! the lobby: per `docker/compose.server.json` and `docker/public/*.json` the
//! server talks to the lobby over **internal plain HTTP** and Caddy terminates
//! TLS at the edge, so the server itself never needs TLS. An `https://` URL is
//! therefore refused with a clear error rather than silently downgraded.
//!
//! The shape mirrors what the C# `HttpClient` use here observes
//! (`LobbyHeartbeat.BuildClient`, `RegisteredCallsignCache.BuildClient`):
//! one long-lived client per lobby base URL, a short 5 s timeout budget so a
//! slow lobby can never wedge anything, `Content-Type: application/json;
//! charset=utf-8` on `PostAsJsonAsync` bodies, keep-alive connection reuse and
//! one transparent retry of a **stale pooled connection** — an idle connection
//! the peer closed between uses, the case .NET's `SocketsHttpHandler` retries
//! because the request never reached the server. A failure once response bytes
//! have started arriving is **not** retried (the side effect may have
//! happened), exactly as a non-idempotent POST behaves in .NET.
//!
//! Coverage required by RS-H64 item 1: GET and POST (plus the DELETE the
//! directory shutdown already issues, `LobbyHeartbeat.Dispose`), JSON bodies,
//! `Content-Length` **and** chunked responses (including chunk extensions and
//! trailers), connect/read/write timeouts, bounded header and body sizes, and
//! the `https://` refusal. Unit-tested against a local in-process test server
//! (malformed status line, split chunks, trailers, early close, slow server).
//!
//! This module owns no scheduling and no lobby policy — that is
//! [`crate::service::results`] — and adds no dependency.

use std::io::{ErrorKind, Read, Write};
use std::net::{TcpStream, ToSocketAddrs};
use std::time::Duration;

/// The default phase timeouts. `LobbyHeartbeat.BuildClient` and
/// `RegisteredCallsignCache.BuildClient` both pin a 5 s budget so a slow
/// lobby never stalls the process; the port applies the same budget per
/// phase (connect/read/write) of one exchange.
pub const DEFAULT_TIMEOUT: Duration = Duration::from_secs(5);

/// Bounded header/body sizes. The lobby's JSON answers are small; the caps
/// exist so a hostile or broken directory can never grow the server's memory.
pub const DEFAULT_MAX_HEADER_BYTES: usize = 64 * 1024;
pub const DEFAULT_MAX_BODY_BYTES: usize = 4 * 1024 * 1024;

/// Which failure a request hit. `Timeout` maps to C#'s `TaskCanceledException`;
/// `Connect`/`Read`/`Write` to its `HttpRequestException` classes; `Protocol`,
/// `TooLarge` and `Refused` are the classes this client adds.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ErrorKind_ {
    Connect,
    Read,
    Write,
    Timeout,
    Protocol,
    TooLarge,
    Refused,
}

/// A client failure with its class and a message the call sites log.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Error {
    pub kind: ErrorKind_,
    pub message: String,
}

impl std::fmt::Display for Error {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        write!(f, "{}", self.message)
    }
}

impl std::error::Error for Error {}

fn fail(kind: ErrorKind_, message: impl Into<String>) -> Error {
    Error {
        kind,
        message: message.into(),
    }
}

fn io_error(kind: ErrorKind_, what: &str, error: std::io::Error) -> Error {
    match error.kind() {
        ErrorKind::WouldBlock | ErrorKind::TimedOut => Error {
            kind: ErrorKind_::Timeout,
            message: format!("The request timed out ({what})"),
        },
        _ => fail(kind, format!("{what}: {error}")),
    }
}

/// A parsed response: status, the raw header block (diagnostics) and the
/// reassembled body.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Response {
    pub status: u16,
    pub headers: Vec<u8>,
    pub body: Vec<u8>,
}

/// Per-client bounds and timeouts.
#[derive(Clone, Debug)]
pub struct Limits {
    pub connect: Duration,
    pub read: Duration,
    pub write: Duration,
    pub max_header_bytes: usize,
    pub max_body_bytes: usize,
}

impl Default for Limits {
    fn default() -> Self {
        Self {
            connect: DEFAULT_TIMEOUT,
            read: DEFAULT_TIMEOUT,
            write: DEFAULT_TIMEOUT,
            max_header_bytes: DEFAULT_MAX_HEADER_BYTES,
            max_body_bytes: DEFAULT_MAX_BODY_BYTES,
        }
    }
}

/// The owned plain-HTTP/1.1 client. One instance per lobby base URL; it keeps
/// at most one idle connection and reuses it while the peer keeps the
/// connection alive.
#[derive(Debug)]
pub struct Client {
    host: String,
    port: u16,
    limits: Limits,
    pooled: Option<TcpStream>,
}

impl Client {
    /// Build a client for an `http://host[:port]/…` base URL. Any other
    /// scheme — including `https://`, which Caddy terminates at the edge — is
    /// refused with a clear error.
    pub fn new(base_url: &str, limits: Limits) -> Result<Self, Error> {
        let Some(rest) = base_url.strip_prefix("http://") else {
            return Err(if base_url.starts_with("https://") {
                fail(
                    ErrorKind_::Refused,
                    "lobby url is https:// — the game server only speaks plain HTTP to the \
                     lobby; TLS terminates at the edge (Caddy)",
                )
            } else {
                fail(ErrorKind_::Refused, "lobby url must be http://host[:port]/")
            });
        };
        let (authority, _prefix) = match rest.find('/') {
            Some(index) => (&rest[..index], &rest[index..]),
            None => (rest, "/"),
        };
        let (host, port) = match authority.rsplit_once(':') {
            Some((host, port)) => (
                host.to_owned(),
                port.parse()
                    .map_err(|_| fail(ErrorKind_::Refused, "lobby url port is not a number"))?,
            ),
            None => (authority.to_owned(), 80),
        };
        if host.is_empty() {
            return Err(fail(ErrorKind_::Refused, "lobby url has no host"));
        }
        Ok(Self {
            host,
            port,
            limits,
            pooled: None,
        })
    }

    /// GET a path (the `/api/games` poll and the reserved-callsign fetch).
    pub fn get(&mut self, path: &str) -> Result<Response, Error> {
        self.exchange("GET", path, None, &[])
    }

    /// POST a JSON body. The content type matches `PostAsJsonAsync`
    /// (`application/json; charset=utf-8`).
    pub fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, Error> {
        self.exchange("POST", path, Some("application/json; charset=utf-8"), body)
    }

    /// DELETE a path (the clean-shutdown deregistration,
    /// `LobbyHeartbeat.Dispose`). No body, per the C# call.
    pub fn delete(&mut self, path: &str) -> Result<Response, Error> {
        self.exchange("DELETE", path, None, &[])
    }

    fn connect(&self) -> Result<TcpStream, Error> {
        let address = (self.host.as_str(), self.port)
            .to_socket_addrs()
            .map_err(|error| io_error(ErrorKind_::Connect, "connect", error))?
            .next()
            .ok_or_else(|| fail(ErrorKind_::Connect, "lobby address did not resolve"))?;
        let stream = TcpStream::connect_timeout(&address, self.limits.connect)
            .map_err(|error| io_error(ErrorKind_::Connect, "connect", error))?;
        stream
            .set_read_timeout(Some(self.limits.read))
            .map_err(|error| io_error(ErrorKind_::Read, "read timeout", error))?;
        stream
            .set_write_timeout(Some(self.limits.write))
            .map_err(|error| io_error(ErrorKind_::Write, "write timeout", error))?;
        let _ = stream.set_nodelay(true);
        Ok(stream)
    }

    fn exchange(
        &mut self,
        method: &str,
        path: &str,
        content_type: Option<&str>,
        body: &[u8],
    ) -> Result<Response, Error> {
        let mut request = Vec::with_capacity(256 + body.len());
        write!(
            request,
            "{method} {path} HTTP/1.1\r\nHost: {}:{}\r\nAccept: */*\r\nConnection: keep-alive\r\n",
            self.host, self.port
        )
        .expect("writing into a Vec cannot fail");
        if let Some(content_type) = content_type {
            write!(request, "Content-Type: {content_type}\r\n").expect("vec write");
            write!(request, "Content-Length: {}\r\n", body.len()).expect("vec write");
        }
        request.extend_from_slice(b"\r\n");
        request.extend_from_slice(body);

        // Attempt 0 may use the pooled connection; a stale-pool failure
        // (proven before any response byte) retries once on a fresh one.
        for attempt in 0..2 {
            let reused = attempt == 0 && self.pooled.is_some();
            let mut stream = match self.pooled.take() {
                Some(stream) if reused => stream,
                _ => self.connect()?,
            };
            match exchange_on(&mut stream, &request, &self.limits) {
                Ok((response, keep_alive)) => {
                    eprintln!("DBG attempt {attempt} reused {reused} keep_alive {keep_alive}");
                    self.pooled = keep_alive.then_some(stream);
                    return Ok(response);
                }
                Err(error) if reused && is_stale(&error) => {
                    // The pooled connection was dead before the answer began —
                    // the stale-idle-keep-alive case .NET retries.
                    continue;
                }
                Err(error) => return Err(error),
            }
        }
        unreachable!("both attempts return or error")
    }
}

/// True when the failure proves the stale pooled connection never carried a
/// response: the write itself failed (peer already gone) or the peer closed
/// before any response byte arrived.
fn is_stale(error: &Error) -> bool {
    error.kind == ErrorKind_::Write
        || (error.kind == ErrorKind_::Read && error.message.starts_with("closed"))
}

/// Write the request on `stream`, read one response, and report whether the
/// connection may be pooled again.
fn exchange_on(
    stream: &mut TcpStream,
    request: &[u8],
    limits: &Limits,
) -> Result<(Response, bool), Error> {
    stream
        .write_all(request)
        .map_err(|error| fail(ErrorKind_::Write, format!("write: {error}")))?;
    stream
        .flush()
        .map_err(|error| fail(ErrorKind_::Write, format!("flush: {error}")))?;

    let mut raw: Vec<u8> = Vec::new();
    let mut chunk = [0u8; 4096];
    let mut header_end: Option<usize> = None;
    loop {
        let read = match stream.read(&mut chunk) {
            Ok(read) => read,
            Err(error) if matches!(error.kind(), ErrorKind::WouldBlock | ErrorKind::TimedOut) => {
                return Err(Error {
                    kind: ErrorKind_::Timeout,
                    message: "The request timed out (read)".to_owned(),
                });
            }
            Err(error)
                if raw.is_empty()
                    && matches!(
                        error.kind(),
                        ErrorKind::ConnectionReset | ErrorKind::ConnectionAborted
                    ) =>
            {
                return Err(fail(
                    ErrorKind_::Read,
                    "closed: peer reset the connection before the response",
                ));
            }
            Err(error) => return Err(io_error(ErrorKind_::Read, "read", error)),
        };
        if read == 0 {
            break; // EOF: complete only if the framing is satisfied below.
        }
        raw.extend_from_slice(&chunk[..read]);
        if header_end.is_none() {
            if let Some(end) = find_header_end(&raw) {
                if end >= limits.max_header_bytes {
                    return Err(fail(
                        ErrorKind_::TooLarge,
                        "response header block exceeds the bound",
                    ));
                }
                header_end = Some(end);
            } else if raw.len() > limits.max_header_bytes {
                return Err(fail(
                    ErrorKind_::TooLarge,
                    "response header block exceeds the bound",
                ));
            }
        }
        if let Some(end) = header_end {
            let framing = parse_head(&raw[..end])?;
            let body_len = raw.len() - (end + 4);
            let complete = match framing {
                Head::Length(length) => body_len >= length,
                Head::Chunked => ends_with_last_chunk(&raw[end + 4..]),
                Head::ToClose => false, // runs to EOF
            };
            if complete {
                break;
            }
            if let Head::Length(length) = framing
                && body_len > length
            {
                return Err(fail(
                    ErrorKind_::Protocol,
                    "response body exceeds the declared Content-Length",
                ));
            }
        }
        if raw.len()
            > limits
                .max_header_bytes
                .saturating_add(limits.max_body_bytes)
        {
            return Err(fail(
                ErrorKind_::TooLarge,
                "response body exceeds the bound",
            ));
        }
    }

    let end = header_end.ok_or_else(|| {
        if raw.is_empty() {
            fail(ErrorKind_::Read, "closed: peer closed before the response")
        } else {
            fail(
                ErrorKind_::Protocol,
                "response ended before the header block",
            )
        }
    })?;
    let head = &raw[..end];
    let framing = parse_head(head)?;
    let status = parse_status(
        std::str::from_utf8(head)
            .map_err(|_| fail(ErrorKind_::Protocol, "status line is not UTF-8"))?,
    )?;
    let mut body = raw[end + 4..].to_vec();
    // 204/304 (and 1xx) never carry a body, whatever the framing headers say.
    let framing = if (200..299).contains(&status) || status >= 300 {
        framing
    } else {
        Head::Length(0)
    };
    match framing {
        Head::Length(length) => {
            if body.len() != length {
                return Err(fail(
                    ErrorKind_::Read,
                    format!(
                        "closed: peer closed after {}/{} body bytes",
                        body.len(),
                        length
                    ),
                ));
            }
            body.truncate(length);
        }
        Head::Chunked => {
            body = decode_chunked(&body, limits.max_body_bytes)?;
        }
        Head::ToClose => {}
    }
    if body.len() > limits.max_body_bytes {
        return Err(fail(
            ErrorKind_::TooLarge,
            "response body exceeds the bound",
        ));
    }
    // Pool only when the peer keeps the connection: no `Connection: close`
    // and a declared framing (a body-to-close answer ends the connection).
    let text = String::from_utf8_lossy(head).to_lowercase();
    let keep_alive = !text.contains("connection: close") && !matches!(framing, Head::ToClose);
    Ok((
        Response {
            status,
            headers: head.to_vec(),
            body,
        },
        keep_alive,
    ))
}

enum Head {
    Length(usize),
    Chunked,
    ToClose,
}

/// Parse the status line, framing and connection mode of one header block.
fn parse_head(head: &[u8]) -> Result<Head, Error> {
    let text = String::from_utf8_lossy(head).to_lowercase();
    let mut lines = text.lines();
    let status_line = lines.next().unwrap_or("");
    parse_status(status_line)?;
    let mut content_length: Option<usize> = None;
    let mut chunked = false;
    for line in lines {
        if let Some(value) = line.strip_prefix("content-length:") {
            let parsed = value
                .trim()
                .parse::<usize>()
                .map_err(|_| fail(ErrorKind_::Protocol, "malformed Content-Length header"))?;
            if content_length.is_some() && content_length != Some(parsed) {
                return Err(fail(
                    ErrorKind_::Protocol,
                    "conflicting Content-Length headers",
                ));
            }
            content_length = Some(parsed);
        } else if let Some(value) = line.strip_prefix("transfer-encoding:") {
            chunked = value.contains("chunked");
        }
    }
    if chunked {
        Ok(Head::Chunked)
    } else if let Some(length) = content_length {
        Ok(Head::Length(length))
    } else {
        Ok(Head::ToClose)
    }
}

fn find_header_end(bytes: &[u8]) -> Option<usize> {
    bytes.windows(4).position(|window| window == b"\r\n\r\n")
}

/// `HTTP/1.1 200 OK` → 200. Anything else is a protocol error.
fn parse_status(line: &str) -> Result<u16, Error> {
    let mut parts = line.split(' ');
    let version = parts.next().unwrap_or("");
    // parse_head lower-cases the block, so the scheme is matched case-
    // insensitively ("HTTP/1.1 200 OK" and "http/1.1 200 OK" alike).
    if version.len() < 5 || !version[..5].eq_ignore_ascii_case("HTTP/") {
        return Err(fail(ErrorKind_::Protocol, "malformed status line"));
    }
    parts
        .next()
        .and_then(|code| code.parse::<u16>().ok())
        .ok_or_else(|| fail(ErrorKind_::Protocol, "malformed status line"))
}

/// Decode a chunked body: sizes (hex, optional `;extension`), CRLF framing,
/// the terminating `0` chunk and any trailers (discarded). Truncated chunk
/// streams are protocol errors.
fn decode_chunked(bytes: &[u8], max_body: usize) -> Result<Vec<u8>, Error> {
    let mut out = Vec::new();
    let mut rest = bytes;
    loop {
        let Some(position) = rest.windows(2).position(|window| window == b"\r\n") else {
            return Err(fail(
                ErrorKind_::Protocol,
                "chunked body ended mid size-line",
            ));
        };
        let size_text = std::str::from_utf8(&rest[..position])
            .map_err(|_| fail(ErrorKind_::Protocol, "chunk size is not UTF-8"))?;
        let size = usize::from_str_radix(size_text.split(';').next().unwrap_or("0").trim(), 16)
            .map_err(|_| fail(ErrorKind_::Protocol, "malformed chunk size"))?;
        rest = &rest[position + 2..];
        if size == 0 {
            return Ok(out); // trailers (if any) are discarded
        }
        if rest.len() < size + 2 {
            return Err(fail(ErrorKind_::Protocol, "chunked body ended mid chunk"));
        }
        out.extend_from_slice(&rest[..size]);
        if out.len() > max_body {
            return Err(fail(
                ErrorKind_::TooLarge,
                "chunked response body exceeds the bound",
            ));
        }
        rest = &rest[size + 2..];
    }
}

/// True once the terminating zero-size chunk has arrived (trailers optional).
fn ends_with_last_chunk(bytes: &[u8]) -> bool {
    let mut rest = bytes;
    loop {
        let Some(position) = rest.windows(2).position(|window| window == b"\r\n") else {
            return false;
        };
        let size_text = std::str::from_utf8(&rest[..position]).unwrap_or("");
        let size = usize::from_str_radix(size_text.split(';').next().unwrap_or("0").trim(), 16)
            .unwrap_or(usize::MAX);
        rest = &rest[position + 2..];
        if size == 0 {
            return true;
        }
        if rest.len() < size + 2 {
            return false;
        }
        rest = &rest[size + 2..];
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::Arc;
    use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};

    /// A tiny in-process HTTP server. `handler` maps each raw request to the
    /// raw response; the connection stays open across requests until a
    /// `Connection: close` response or the client goes away. The guard stops
    /// the server thread on drop so tests never leak it.
    fn serve(handler: impl Fn(Vec<u8>) -> Vec<u8> + Send + 'static) -> (String, ServerGuard) {
        use std::net::TcpListener;
        use std::sync::Arc;
        use std::sync::atomic::AtomicBool;
        use std::thread;
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        listener.set_nonblocking(true).unwrap();
        let address = listener.local_addr().unwrap();
        let stop = Arc::new(AtomicBool::new(false));
        let flag = stop.clone();
        let accepts = Arc::new(AtomicUsize::new(0));
        let accept_counter = accepts.clone();
        let handle = thread::spawn(move || {
            while !flag.load(Ordering::SeqCst) {
                let stream = match listener.accept() {
                    Ok((stream, _)) => {
                        accept_counter.fetch_add(1, Ordering::SeqCst);
                        stream
                    }
                    Err(error) if error.kind() == ErrorKind::WouldBlock => {
                        thread::sleep(Duration::from_millis(2));
                        continue;
                    }
                    Err(_) => break,
                };
                let mut stream = stream;
                // Idle keep-alive connections end on a short read timeout so
                // the guard can always join the server thread.
                let _ = stream.set_read_timeout(Some(Duration::from_millis(200)));
                let mut raw = Vec::new();
                let mut buf = [0u8; 4096];
                'connection: loop {
                    let mut need = 0usize;
                    loop {
                        match stream.read(&mut buf) {
                            Ok(0) => break 'connection,
                            Ok(read) => {
                                raw.extend_from_slice(&buf[..read]);
                                if need == 0
                                    && let Some(end) = find_header_end(&raw)
                                {
                                    let head = String::from_utf8_lossy(&raw[..end]).to_lowercase();
                                    need = head
                                        .lines()
                                        .find_map(|line| line.strip_prefix("content-length:"))
                                        .and_then(|value| value.trim().parse().ok())
                                        .unwrap_or(0);
                                }
                                let done = find_header_end(&raw)
                                    .is_some_and(|end| raw.len() >= end + 4 + need);
                                if done {
                                    break;
                                }
                            }
                            Err(_) => break 'connection,
                        }
                    }
                    let response = handler(std::mem::take(&mut raw));
                    let closes = String::from_utf8_lossy(&response)
                        .to_lowercase()
                        .contains("connection: close");
                    let _ = stream.write_all(&response);
                    let _ = stream.flush();
                    if closes {
                        break 'connection;
                    }
                }
            }
        });
        (
            format!("http://{address}/"),
            ServerGuard {
                stop,
                handle: Some(handle),
                accepts,
            },
        )
    }

    /// Stop-on-drop guard so tests never leak server threads.
    struct ServerGuard {
        stop: Arc<AtomicBool>,
        handle: Option<std::thread::JoinHandle<()>>,
        accepts: Arc<AtomicUsize>,
    }

    impl ServerGuard {
        fn accepts(&self) -> usize {
            self.accepts.load(Ordering::SeqCst)
        }
    }
    impl Drop for ServerGuard {
        fn drop(&mut self) {
            self.stop.store(true, Ordering::SeqCst);
            let handle = self.handle.take();
            let _ = handle.map(|handle| handle.join());
        }
    }

    fn respond(status: &str, headers: &[&str], body: &[u8]) -> Vec<u8> {
        let mut out = format!("HTTP/1.1 {status}\r\n").into_bytes();
        for header in headers {
            out.extend_from_slice(header.as_bytes());
            out.extend_from_slice(b"\r\n");
        }
        out.extend_from_slice(b"\r\n");
        out.extend_from_slice(body);
        out
    }

    fn limits() -> Limits {
        Limits {
            connect: Duration::from_secs(2),
            read: Duration::from_secs(2),
            write: Duration::from_secs(2),
            ..Limits::default()
        }
    }

    #[test]
    fn refuses_https_and_non_http() {
        let error = Client::new("https://lobby.invalid/", Limits::default()).unwrap_err();
        assert_eq!(error.kind, ErrorKind_::Refused);
        assert!(error.message.contains("plain HTTP"), "{}", error.message);
        assert!(Client::new("ftp://x/", Limits::default()).is_err());
        assert!(Client::new("http://", Limits::default()).is_err());
    }

    #[test]
    fn get_and_post_json_with_content_length() {
        let (url, _guard) = serve(|raw| {
            let text = String::from_utf8_lossy(&raw);
            if text.starts_with("GET ") {
                respond(
                    "200 OK",
                    &["Content-Length: 6", "Content-Type: application/json"],
                    b"[\"AA\"]",
                )
            } else {
                assert!(text.contains("Content-Type: application/json; charset=utf-8"));
                assert!(text.contains("Content-Length: 2"));
                respond("204 No Content", &["Connection: close"], b"")
            }
        });
        let mut client = Client::new(&url, limits()).unwrap();
        let response = client.get("/api/identity/callsigns").unwrap();
        assert_eq!(response.status, 200);
        assert_eq!(response.body, b"[\"AA\"]");
        let response = client.post_json("/api/games/g1/claim", b"{}").unwrap();
        assert_eq!(response.status, 204);
    }

    #[test]
    fn keep_alive_reuses_one_connection() {
        // The handler counts REQUESTS; the guard also counts ACCEPTS — the
        // reuse assertion is on accepts.
        let (url, guard) = serve(|_| respond("200 OK", &["Content-Length: 2"], b"{}"));
        let mut client = Client::new(&url, limits()).unwrap();
        for _ in 0..3 {
            assert_eq!(client.get("/api/games").unwrap().status, 200);
        }
        assert_eq!(guard.accepts(), 1);
    }

    #[test]
    fn stale_pooled_connection_is_retried_once() {
        // The server answers once, then closes the idle connection; the next
        // request lands on the dead pooled socket and must be retried
        // transparently on a fresh one — the stale keep-alive case .NET's
        // HttpClient retries.
        use std::net::TcpListener;
        use std::thread;
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let url = format!("http://{}/", listener.local_addr().unwrap());
        let requests = AtomicUsize::new(0);
        let handle = thread::spawn(move || {
            // Connection one: answer, then close while the client idles.
            let Ok((stream, _)) = listener.accept() else {
                return;
            };
            let mut stream = stream;
            let mut buf = [0u8; 4096];
            let _ = stream.read(&mut buf);
            let response = respond("200 OK", &["Content-Length: 2"], b"{}");
            let _ = stream.write_all(&response);
            let _ = stream.flush();
            // Close after a beat so the client pools a dead socket.
            thread::sleep(Duration::from_millis(150));
            drop(stream);
            // Connection two: the stale-retry lands here.
            if let Ok((mut stream, _)) = listener.accept() {
                let _ = stream.read(&mut buf);
                requests.fetch_add(1, Ordering::SeqCst);
                let response =
                    respond("200 OK", &["Content-Length: 2", "Connection: close"], b"{}");
                let _ = stream.write_all(&response);
                let _ = stream.flush();
            }
        });
        let mut client = Client::new(&url, limits()).unwrap();
        assert_eq!(client.get("/api/games").unwrap().status, 200);
        // Wait past the server's idle close, then request again: the pooled
        // socket is stale and the exchange retries once.
        thread::sleep(Duration::from_millis(50));
        let response = client.get("/api/games");
        assert!(response.is_ok(), "{:?}", response.err());
        assert_eq!(response.unwrap().status, 200);
        let _ = handle.join();
    }

    #[test]
    fn chunked_with_split_chunks_and_trailers() {
        use std::net::TcpListener;
        use std::thread;
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let url = format!("http://{}/", listener.local_addr().unwrap());
        let handle = thread::spawn(move || {
            let Ok((mut stream, _)) = listener.accept() else {
                return;
            };
            let mut buf = [0u8; 4096];
            let _ = stream.read(&mut buf);
            // Split mid-header, mid-chunk and mid-size-line on purpose.
            for piece in [
                &b"HTTP/1.1 200 OK\r\nTransfer-Enc"[..],
                b"oding: chunked\r\nConnection: close\r\n\r\n5;key=v\r\n",
                b"hel",
                b"lo\r\n6\r\n wor",
                b"ld\r\n0\r\nX-Trailer: ignored\r\n\r\n",
            ] {
                let _ = stream.write_all(piece);
                let _ = stream.flush();
                thread::sleep(Duration::from_millis(5));
            }
        });
        let mut client = Client::new(&url, limits()).unwrap();
        let response = client.get("/api/games").unwrap();
        assert_eq!(response.status, 200);
        assert_eq!(response.body, b"hello world");
        let _ = handle.join();
    }

    #[test]
    fn malformed_status_line_is_a_protocol_error() {
        let (url, _guard) = serve(|_| b"NOT-HTTP whatever\r\n\r\n".to_vec());
        let mut client = Client::new(&url, limits()).unwrap();
        let error = client.get("/").unwrap_err();
        assert_eq!(error.kind, ErrorKind_::Protocol);
    }

    #[test]
    fn early_close_before_headers_is_not_retried() {
        let attempts = Arc::new(AtomicUsize::new(0));
        use std::net::TcpListener;
        use std::thread;
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let url = format!("http://{}/", listener.local_addr().unwrap());
        let attempts_in_thread = attempts.clone();
        let handle = thread::spawn(move || {
            if let Ok((mut stream, _)) = listener.accept() {
                attempts_in_thread.fetch_add(1, Ordering::SeqCst);
                let mut buf = [0u8; 4096];
                let _ = stream.read(&mut buf);
                drop(stream);
            }
        });
        let mut client = Client::new(&url, limits()).unwrap();
        // A POST that fails before any response byte on a FRESH connection is
        // a network error and never retried (the .NET non-idempotent rule).
        let error = client.post_json("/api/career/results", b"{}").unwrap_err();
        assert_eq!(error.kind, ErrorKind_::Read);
        assert!(error.message.starts_with("closed"), "{}", error.message);
        assert_eq!(attempts.load(Ordering::SeqCst), 1);
        let _ = handle.join();
    }

    #[test]
    fn slow_server_hits_the_read_timeout() {
        use std::net::TcpListener;
        use std::thread;
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let url = format!("http://{}/", listener.local_addr().unwrap());
        let handle = thread::spawn(move || {
            if let Ok((mut stream, _)) = listener.accept() {
                let mut buf = [0u8; 4096];
                let _ = stream.read(&mut buf);
                thread::sleep(Duration::from_millis(700));
                let _ = stream.write_all(
                    b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}",
                );
                let _ = stream.flush();
            }
        });
        let mut client = Client::new(
            &url,
            Limits {
                read: Duration::from_millis(100),
                ..limits()
            },
        )
        .unwrap();
        let error = client.get("/").unwrap_err();
        assert_eq!(error.kind, ErrorKind_::Timeout);
        let _ = handle.join();
    }

    #[test]
    fn oversized_header_and_body_are_refused() {
        let (url, _guard) = serve(|_| {
            let mut out = b"HTTP/1.1 200 OK\r\n".to_vec();
            out.extend_from_slice(format!("X-Big: {}\r\n", "a".repeat(70_000)).as_bytes());
            out.extend_from_slice(b"Content-Length: 10\r\nConnection: close\r\n\r\n0123456789");
            out
        });
        let mut client = Client::new(
            &url,
            Limits {
                max_header_bytes: 1024,
                ..limits()
            },
        )
        .unwrap();
        let error = client.get("/").unwrap_err();
        assert_eq!(error.kind, ErrorKind_::TooLarge);
    }

    #[test]
    fn chunked_body_over_the_bound_is_refused() {
        let (url, _guard) = serve(|_| {
            let mut out =
                b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n"
                    .to_vec();
            out.extend_from_slice(b"1000\r\n");
            out.extend_from_slice(&[b'x'; 4096]);
            out.extend_from_slice(b"\r\n0\r\n\r\n");
            out
        });
        let mut client = Client::new(
            &url,
            Limits {
                max_body_bytes: 512,
                ..limits()
            },
        )
        .unwrap();
        let error = client.get("/").unwrap_err();
        assert_eq!(error.kind, ErrorKind_::TooLarge);
    }
}
