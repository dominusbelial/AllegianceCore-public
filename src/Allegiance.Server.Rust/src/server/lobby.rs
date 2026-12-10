//! The process worker's lobby connection and lifecycle glue. All IO uses H64's
//! bounded persistent HTTP client; enrollment uses H33's state machine. Native
//! lobby/client.cpp:390-465 is the mission-creation shape; HTTP/device grants
//! and ready acknowledgements are C# port policy (LobbyHeartbeat.cs:202-224,
//! 348-399,418-446). No network call runs on the simulation thread.
use crate::service::{
    directory::{
        client::{self, State},
        json,
    },
    http_client::{self, Client},
    identity::{
        enroll::{self, Enroller, ServerEnrollment},
        http,
    },
    results::{
        ClaimedGame, ReadyRequest,
        effects::{CLAIM_POLL_MS, read_games},
    },
};
use std::{
    collections::VecDeque,
    sync::{Arc, Mutex},
};

/// The same connection pool services registration, enrollment and provisioning,
/// as LobbyHeartbeat._http does. A worker owns the calls; the Arc only permits
/// handing the directory client to H65 after the worker has joined.
#[derive(Clone)]
pub struct Http(pub Arc<Mutex<Client>>);
impl Http {
    pub fn new(url: &str) -> Result<Self, String> {
        Client::new(url, http_client::Limits::default())
            .map(|c| Self(Arc::new(Mutex::new(c))))
            .map_err(|e| e.to_string())
    }
    fn request(
        &self,
        path: &str,
        body: Option<&[u8]>,
    ) -> Result<http_client::Response, http_client::Error> {
        let mut client = self.0.lock().unwrap_or_else(|e| e.into_inner());
        match body {
            Some(body) => client.post_json(path, body),
            None => client.get(path),
        }
    }
}
fn identity_result(
    result: Result<http_client::Response, http_client::Error>,
) -> Result<http::Response, http::TransportError> {
    result
        .map(|r| http::Response {
            status: r.status.into(),
            body: r.body,
        })
        .map_err(|e| {
            if e.kind == http_client::ErrorKind_::Timeout {
                http::TransportError::Timeout(e.message)
            } else {
                http::TransportError::Network(e.message)
            }
        })
}
impl http::Transport for Http {
    fn post_json(
        &mut self,
        path: &str,
        body: &[u8],
    ) -> Result<http::Response, http::TransportError> {
        identity_result(self.request(path, Some(body)))
    }
    fn get(&mut self, path: &str) -> Result<http::Response, http::TransportError> {
        identity_result(self.request(path, None))
    }
}
impl client::Transport for Http {
    fn post_json(
        &mut self,
        path: &str,
        body: &[u8],
    ) -> Result<client::Response, client::TransportError> {
        directory_result(self.request(path, Some(body)))
    }
    fn delete(&mut self, path: &str) -> Result<client::Response, client::TransportError> {
        directory_result(
            self.0
                .lock()
                .unwrap_or_else(|e| e.into_inner())
                .delete(path),
        )
    }
}
fn directory_result(
    result: Result<http_client::Response, http_client::Error>,
) -> Result<client::Response, client::TransportError> {
    result
        .map(|r| client::Response {
            status: r.status.into(),
            body: r.body,
        })
        .map_err(|e| {
            if e.kind == http_client::ErrorKind_::Timeout {
                client::TransportError::Timeout(e.message)
            } else {
                client::TransportError::Network(e.message)
            }
        })
}

pub struct Provisioning {
    http: Http,
    pub enroller: Enroller<Http>,
    enrollment_file: String,
    next_poll: i64,
    completed: VecDeque<ReadyRequest>,
    pub log: Vec<String>,
}
impl Provisioning {
    pub fn new(http: Http, name: &str, file: &str) -> Result<Self, String> {
        let enrollment = match enroll::load_enrollment(file).map_err(|e| e.to_string())? {
            enroll::EnrollmentLoad::Absent => None,
            enroll::EnrollmentLoad::Loaded(value) => Some(value),
            enroll::EnrollmentLoad::NullDocument => {
                return Err("Invalid server enrollment file".into());
            }
            enroll::EnrollmentLoad::BadJson => return Err("invalid server enrollment JSON".into()),
        };
        Ok(Self {
            enroller: Enroller::with_enrollment(name, file, enrollment, http.clone()),
            http,
            enrollment_file: file.into(),
            next_poll: 0,
            completed: VecDeque::new(),
            log: Vec::new(),
        })
    }
    /// The enroller itself decides retry/poll deadlines and writes 0600 using
    /// CreateNew. A newly approved proof forces the normal H32 publication gate.
    pub fn enroll(&mut self, now: i64) -> (Option<ServerEnrollment>, bool) {
        let previously_enrolled = self.enroller.state().enrollment.is_some();
        if !self.enrollment_file.is_empty() && !previously_enrolled {
            self.enroller.pump(now);
        }
        self.log.append(&mut self.enroller.log);
        let state = self.enroller.state();
        {
            let newly_enrolled = !previously_enrolled && state.enrollment.is_some();
            (state.enrollment, newly_enrolled)
        }
    }
    pub fn complete(&mut self, id: String, cookie: Option<u32>) {
        self.completed.push_back(ReadyRequest { id, cookie });
    }
    /// Completion FIFO precedes the claim poll; a failing POST retains its head.
    /// The caller samples the native MaxGames/research-showcase capacity on the
    /// tick owner and rechecks it before assembling a claimed mission.
    pub fn pump(&mut self, now: i64, directory: &State, capacity: bool) -> Option<ClaimedGame> {
        let (Some(id), Some(token)) = (&directory.id, &directory.token) else {
            return None;
        };
        let mut body = credentials(id, token);
        while let Some(game) = self.completed.front() {
            body.pop();
            body.extend_from_slice(b",\"cookie\":");
            match game.cookie {
                Some(cookie) => json::write_u64(&mut body, cookie.into()),
                None => json::write_null(&mut body),
            }
            body.push(b'}');
            let path = format!("/api/games/{}/ready", game.id);
            if !self
                .http
                .request(&path, Some(&body))
                .is_ok_and(|r| (200..300).contains(&r.status))
            {
                break;
            }
            self.completed.pop_front();
            body = credentials(id, token);
        }
        if now < self.next_poll {
            return None;
        }
        self.next_poll = now.saturating_add(CLAIM_POLL_MS);
        if !capacity {
            return None;
        }
        let response = match self.http.request("/api/games", None) {
            Ok(response) if (200..300).contains(&response.status) => response,
            Ok(_) => return None,
            Err(error) => {
                self.log
                    .push(format!("[provision] game-request poll failed: {error}"));
                return None;
            }
        };
        let games = read_games(&response.body)?;
        let requested = games
            .into_iter()
            .find(|g| g.state.eq_ignore_ascii_case("Queued") && g.server_id == *id)?;
        let path = format!("/api/games/{}/claim", requested.id);
        let response = match self.http.request(&path, Some(&credentials(id, token))) {
            Ok(response) if (200..300).contains(&response.status) => response,
            Ok(response) => {
                self.log.push(format!(
                    "[provision] claim of {} refused ({})",
                    requested.id, response.status
                ));
                return None;
            }
            Err(error) => {
                self.log
                    .push(format!("[provision] game-request poll failed: {error}"));
                return None;
            }
        };
        let mut wrapped = Vec::with_capacity(response.body.len() + 2);
        wrapped.push(b'[');
        wrapped.extend(response.body);
        wrapped.push(b']');
        Some(
            read_games(&wrapped)
                .and_then(|g| g.into_iter().next())
                .unwrap_or(requested),
        )
    }
}
fn credentials(id: &str, token: &str) -> Vec<u8> {
    let mut body = b"{\"serverId\":".to_vec();
    json::write_string(&mut body, id);
    body.extend_from_slice(b",\"token\":");
    json::write_string(&mut body, token);
    body.push(b'}');
    body
}
