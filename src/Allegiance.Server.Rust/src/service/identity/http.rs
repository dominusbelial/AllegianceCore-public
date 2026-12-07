// The tiny HTTP transport seam for the identity plane: the scripted oracle
// drives `Transport`, and `HttpTransport` is the plaintext loopback/LAN
// implementation the genuine-lobby proof uses. The shape mirrors
// `service::directory`'s transport (RS-H32) but lives here because the
// directory module is frozen for this lane and the callsign cache needs a GET
// the directory trait does not carry.

use std::io::{Read, Write};
use std::net::{TcpStream, ToSocketAddrs};
use std::time::Duration;

/// A tiny HTTP transport (loopback/LAN plaintext) or a scripted one.
pub trait Transport {
    /// POST a JSON body; the C# `PostAsJsonAsync` sets
    /// `application/json; charset=utf-8`.
    fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, TransportError>;
    /// GET a path with no body (`RegisteredCallsignCache`'s fetch).
    fn get(&mut self, path: &str) -> Result<Response, TransportError>;
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Response {
    pub status: i32,
    pub body: Vec<u8>,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub enum TransportError {
    Network(String),
    Timeout(String),
}

/// Plaintext HTTP/1.1 transport for the genuine-lobby proof. One connection
/// per call, short timeouts, `Content-Length` and chunked bodies.
#[derive(Clone, Debug)]
pub struct HttpTransport {
    host: String,
    port: u16,
    timeout: Duration,
}

impl HttpTransport {
    pub fn new(url: &str, timeout: Duration) -> Result<Self, TransportError> {
        let rest = url.strip_prefix("http://").ok_or_else(|| {
            TransportError::Network("lobby url must be http://host[:port]/".into())
        })?;
        let (authority, _prefix) = match rest.find('/') {
            Some(index) => (&rest[..index], &rest[index..]),
            None => (rest, "/"),
        };
        let (host, port) = match authority.rsplit_once(':') {
            Some((host, port)) => (
                host.to_owned(),
                port.parse().map_err(|_| {
                    TransportError::Network("lobby url port is not a number".into())
                })?,
            ),
            None => (authority.to_owned(), 80),
        };
        Ok(Self {
            host,
            port,
            timeout,
        })
    }

    fn exchange(
        &self,
        method: &str,
        path: &str,
        content_type: Option<&str>,
        body: &[u8],
    ) -> Result<Response, TransportError> {
        let address = (self.host.as_str(), self.port)
            .to_socket_addrs()
            .map_err(|error| TransportError::Network(error.to_string()))?
            .next()
            .ok_or_else(|| TransportError::Network("lobby address did not resolve".into()))?;
        let mut stream = TcpStream::connect_timeout(&address, self.timeout)
            .map_err(|error| map_io(error, "connect"))?;
        stream
            .set_read_timeout(Some(self.timeout))
            .map_err(|error| map_io(error, "read timeout"))?;
        stream
            .set_write_timeout(Some(self.timeout))
            .map_err(|error| map_io(error, "write timeout"))?;
        let mut request = format!(
            "{method} {path} HTTP/1.1\r\nHost: {}:{}\r\nConnection: close\r\nContent-Length: {}\r\n",
            self.host,
            self.port,
            body.len()
        );
        if let Some(content_type) = content_type {
            request.push_str(&format!("Content-Type: {content_type}\r\n"));
        }
        request.push_str("\r\n");
        stream
            .write_all(request.as_bytes())
            .map_err(|error| map_io(error, "write"))?;
        if !body.is_empty() {
            stream
                .write_all(body)
                .map_err(|error| map_io(error, "write"))?;
        }
        stream.flush().map_err(|error| map_io(error, "flush"))?;

        let mut raw = Vec::new();
        let mut chunk = [0u8; 4096];
        let mut header_end = None;
        let mut expected: Option<usize> = None;
        let mut chunked = false;
        loop {
            let read = match stream.read(&mut chunk) {
                Ok(read) => read,
                Err(error) => return Err(map_io(error, "read")),
            };
            if read == 0 {
                break;
            }
            raw.extend_from_slice(&chunk[..read]);
            if header_end.is_none() {
                header_end = find_header_end(&raw);
                if let Some(end) = header_end {
                    let head = String::from_utf8_lossy(&raw[..end]).to_lowercase();
                    expected = content_length(&head);
                    chunked = head.contains("transfer-encoding: chunked");
                }
            }
            if let (Some(end), Some(length)) = (header_end, expected)
                && raw.len() >= end + 4 + length
            {
                break;
            }
        }
        let end = header_end.ok_or_else(|| TransportError::Network("no HTTP header".into()))?;
        let status = status_code(&raw[..end])
            .ok_or_else(|| TransportError::Network("bad HTTP status line".into()))?;
        let mut payload = raw[end + 4..].to_vec();
        if chunked {
            payload = decode_chunked(&payload);
        }
        Ok(Response {
            status,
            body: payload,
        })
    }
}

impl Transport for HttpTransport {
    fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, TransportError> {
        self.exchange("POST", path, Some("application/json; charset=utf-8"), body)
    }

    fn get(&mut self, path: &str) -> Result<Response, TransportError> {
        self.exchange("GET", path, None, &[])
    }
}

fn map_io(error: std::io::Error, what: &str) -> TransportError {
    match error.kind() {
        std::io::ErrorKind::WouldBlock | std::io::ErrorKind::TimedOut => {
            TransportError::Timeout(format!("The request timed out ({what})"))
        }
        _ => TransportError::Network(format!("{what}: {error}")),
    }
}

fn find_header_end(bytes: &[u8]) -> Option<usize> {
    bytes.windows(4).position(|window| window == b"\r\n\r\n")
}

fn status_code(head: &[u8]) -> Option<i32> {
    let text = std::str::from_utf8(head).ok()?;
    let line = text.lines().next()?;
    let mut parts = line.split(' ');
    parts
        .next()?
        .starts_with("HTTP/")
        .then(|| parts.next()?.parse().ok())?
}

fn content_length(head: &str) -> Option<usize> {
    head.lines()
        .find_map(|line| line.strip_prefix("content-length:"))
        .and_then(|value| value.trim().parse().ok())
}

fn decode_chunked(bytes: &[u8]) -> Vec<u8> {
    let mut out = Vec::new();
    let mut rest = bytes;
    while let Some(end) = rest.windows(2).position(|window| window == b"\r\n") {
        let size_text = String::from_utf8_lossy(&rest[..end]);
        let size = usize::from_str_radix(size_text.split(';').next().unwrap_or("0").trim(), 16)
            .unwrap_or(0);
        rest = &rest[end + 2..];
        if size == 0 || rest.len() < size {
            break;
        }
        out.extend_from_slice(&rest[..size]);
        rest = rest.get(size + 2..).unwrap_or(&[]);
    }
    out
}
