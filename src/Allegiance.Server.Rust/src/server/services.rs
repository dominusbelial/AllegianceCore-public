//! Blocking services have cold workers, never the simulation thread.
//! C# Program.cs:17-48, Server.Lifecycle.cs:320-377, Server.Update.cs:31-56.
use super::{
    bootstrap::{Bootstrap, Settings, flag, number, text},
    io::Network,
};
use crate::service::{
    directory::client::{Client, Payload, Settings as DirectorySettings},
    metrics::console::Console,
    update_stage::trigger::{GameOverGate, UpdateSettings},
};
use std::{
    io::{self, Write},
    sync::{
        Arc, Mutex,
        mpsc::{self, Receiver, SyncSender},
    },
    thread::{self, JoinHandle},
    time::Duration,
};

#[derive(Clone)]
pub struct Log {
    queue: Arc<Mutex<Console>>,
}
pub struct Logging {
    pub log: Log,
    stop: SyncSender<()>,
    done: Receiver<()>,
}
impl Logging {
    pub fn start(verbose: bool) -> io::Result<Self> {
        let log = Log {
            queue: Arc::new(Mutex::new(Console::new(verbose))),
        };
        let worker = log.clone();
        let (stop, rx) = mpsc::sync_channel(1);
        let (tx, done) = mpsc::sync_channel(1);
        thread::Builder::new()
            .name("server-console".into())
            .spawn(move || {
                loop {
                    let stopping = rx.recv_timeout(Duration::from_millis(5)).is_ok();
                    let mut text = String::new();
                    worker
                        .queue
                        .lock()
                        .unwrap_or_else(|e| e.into_inner())
                        .drain(&mut text);
                    if !text.is_empty() {
                        let _ = io::stdout().write_all(text.as_bytes());
                        let _ = io::stdout().flush();
                    }
                    if stopping {
                        let _ = tx.send(());
                        break;
                    }
                }
            })?;
        Ok(Self { log, stop, done })
    }
    pub fn finish(&self) {
        let _ = self.stop.try_send(());
        let _ = self.done.recv_timeout(Duration::from_secs(5));
    }
}
impl Log {
    pub fn line(&self, line: impl Into<String>) {
        self.queue
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .enqueue(line.into());
    }
}

enum DirectoryCommand {
    Tick(i64, i32, [i32; 6], bool),
    Stop,
}
pub struct Directory {
    tx: SyncSender<DirectoryCommand>,
    thread: Option<JoinHandle<Client<super::lobby::Http>>>,
    claimed: Receiver<crate::service::results::ClaimedGame>,
    completed: mpsc::Sender<crate::service::results::ReadyRequest>,
    listings: mpsc::Sender<(super::listing::Listing, Option<String>, i64)>,
}
impl Directory {
    pub fn start(boot: &Bootstrap, network: &Network, log: Log) -> Result<Option<Self>, String> {
        let settings = &boot.settings;
        let v = &settings.values;
        if text(v, "lobby.url", "").trim().is_empty() {
            return Ok(None);
        }
        let url = text(v, "lobby.url", "");
        let transport = super::lobby::Http::new(&url)?;
        let mut provisioning = super::lobby::Provisioning::new(
            transport.clone(),
            &text(v, "lobby.displayName", "Allegiance Server"),
            &text(v, "lobby.enrollmentFile", ""),
        )?;
        let mut callsigns = if !v["identity"].is_null() {
            Some(crate::service::identity::callsign::CallsignCache::new(
                super::lobby::Http::new(&url)?,
            ))
        } else {
            None
        };
        let mut listing = super::listing::Listing::new(boot)?;
        let sync_to_client = boot.sync_to_client;
        let mut client = Client::new(
            DirectorySettings {
                url,
                display_name: text(v, "lobby.displayName", "Allegiance Server"),
                public_address: text(v, "lobby.publicAddress", "127.0.0.1"),
                heartbeat_interval_seconds: number(v, "lobby.heartbeatIntervalSeconds", 25.) as i32,
                publish_player_names: flag(v, "lobby.publishPlayerNames", false),
                minimum_client_version: settings
                    .effective
                    .get("minimumClientVersion")
                    .and_then(serde_json::Value::as_str)
                    .map(str::to_owned),
                location: text(v, "lobby.location", ""),
            },
            Payload {
                port: i32::from(network.tcp_port),
                udp_port: network.udp_port.map(i32::from),
                web_socket_url: at_string(v, "webSocket.publicUrl"),
                core_file: text(v, "staticCore", ""),
                version: boot.join.world.core_version.to_string(),
                accepts_guests: flag(v, "identity.allowAnonymous", true),
                max_games: number(v, "maxGames", 99.) as i32,
                ..Default::default()
            },
            transport,
        );
        listing.update(&mut client.payload, 0, [0; 6]);
        let (tx, rx) = mpsc::sync_channel(1);
        let (claims_tx, claimed) = mpsc::channel();
        let (completed, completed_rx) = mpsc::channel::<crate::service::results::ReadyRequest>();
        let (listings, listings_rx) =
            mpsc::channel::<(super::listing::Listing, Option<String>, i64)>();
        let thread = thread::Builder::new()
            .name("server-directory".into())
            .spawn(move || {
                let mut client = client;
                // C# LobbyHeartbeat.RunAsync registers independently of the
                // first simulation pass (LobbyHeartbeat.cs:202-224). A fixture
                // clock hold must not hold readiness/enrollment hostage.
                if sync_to_client {
                    client.tick(0, true);
                    for line in client.log.drain(..) {
                        log.line(line);
                    }
                }
                while let Ok(command) = rx.recv() {
                    match command {
                        DirectoryCommand::Stop => break,
                        DirectoryCommand::Tick(now, players, per_side, capacity) => {
                            for (value, version, dirty) in listings_rx.try_iter() {
                                listing = value;
                                if let Some(version) = version {
                                    client.payload.version = version;
                                }
                                client.set_dirty(Some(dirty));
                            }
                            let (enrollment, force) = provisioning.enroll(now);
                            if let Some(enrollment) = enrollment {
                                client.payload.identity_server_id = Some(enrollment.server_id);
                                client.payload.identity_server_secret =
                                    Some(enrollment.server_secret);
                            }
                            for ready in completed_rx.try_iter() {
                                provisioning.complete(ready.id, ready.cookie);
                            }
                            if let Some(claim) = provisioning.pump(now, &client.state(), capacity) {
                                let _ = claims_tx.send(claim);
                            }
                            for line in provisioning.log.drain(..) {
                                log.line(line);
                            }
                            listing.update(&mut client.payload, players, per_side);
                            client.set_players(players);
                            client.tick(now, !force);
                            for line in client.log.drain(..) {
                                log.line(line);
                            }
                            if let Some(cache) = &mut callsigns {
                                cache.pump(now);
                                for line in cache.log.drain(..) {
                                    log.line(line);
                                }
                            }
                        }
                    }
                }
                client
            })
            .map_err(|e| e.to_string())?;
        Ok(Some(Self {
            tx,
            thread: Some(thread),
            claimed,
            completed,
            listings,
        }))
    }
    pub fn tick(&self, now: i64, players: i32, per_side: [i32; 6], capacity: bool) {
        let _ = self
            .tx
            .try_send(DirectoryCommand::Tick(now, players, per_side, capacity));
    }
    pub fn take_claimed(&self) -> Option<crate::service::results::ClaimedGame> {
        self.claimed.try_recv().ok()
    }
    pub fn publish_missions(&self, boot: &Bootstrap, dirty: i64) -> Result<(), String> {
        let listing = super::listing::Listing::new(boot)?;
        self.listings
            .send((
                listing,
                boot.core.as_ref().map(|core| core.version.to_string()),
                dirty,
            ))
            .map_err(|e| e.to_string())
    }
    pub fn complete(&self, id: String, cookie: Option<u32>) {
        let _ = self
            .completed
            .send(crate::service::results::ReadyRequest { id, cookie });
    }
    pub fn finish(mut self) -> Option<Client<super::lobby::Http>> {
        let _ = self.tx.send(DirectoryCommand::Stop);
        self.thread.take()?.join().ok()
    }
}
fn at_string(v: &serde_json::Value, path: &str) -> Option<String> {
    super::bootstrap::at(v, path)
        .as_str()
        .filter(|s| !s.is_empty())
        .map(str::to_owned)
}

/// Match output consumer. H52 emits this permission after GAME_OVER and its
/// rotation hand-off. The process starts network fetching on this worker only.
/// The owning matcher passes the actual H52 output, not an inferred timer.
pub struct Updates {
    tx: SyncSender<()>,
    completed: std::sync::Arc<std::sync::atomic::AtomicU64>,
    thread: Option<JoinHandle<()>>,
}
impl Updates {
    pub fn start(settings: &Settings, log: Log) -> io::Result<Self> {
        let settings_update = UpdateSettings {
            enabled: flag(&settings.values, "updates.enabled", false),
            feed_url: text(&settings.values, "updates.feedUrl", ""),
            public_key_pem: text(&settings.values, "updates.publicKeyPem", ""),
        };
        let app_root = settings.app_root.clone();
        let (tx, rx) = mpsc::sync_channel(1);
        let completed = std::sync::Arc::new(std::sync::atomic::AtomicU64::new(0));
        let observed = completed.clone();
        let thread = thread::Builder::new()
            .name("server-update".into())
            .spawn(move || {
                let mut gate = GameOverGate::new();
                while rx.recv().is_ok() {
                    gate.end_match();
                    let mut lines = Vec::new();
                    #[cfg(feature = "update-https")]
                    if let Ok(mut feed) = crate::service::update_stage::https::HttpsFeed::new(
                        &settings_update.feed_url,
                    ) {
                        let _ =
                            gate.on_game_over(&settings_update, &mut feed, &app_root, &mut lines);
                    }
                    #[cfg(not(feature = "update-https"))]
                    {
                        // Disabled settings still pass the real H67 gate without IO.
                        let mut feed =
                            crate::service::update_stage::dirfeed::DirectoryFeed::new(&app_root);
                        let _ =
                            gate.on_game_over(&settings_update, &mut feed, &app_root, &mut lines);
                    }
                    for line in lines {
                        log.line(line);
                    }
                    observed.fetch_add(1, std::sync::atomic::Ordering::Release);
                }
            })?;
        Ok(Self {
            tx,
            completed,
            thread: Some(thread),
        })
    }
    pub fn completed(&self) -> u64 {
        self.completed.load(std::sync::atomic::Ordering::Acquire)
    }
    /// Permission is queued once by the committed match transition. A full
    /// worker queue is a reported failure, never a silently dropped match end.
    pub fn on_game_over(&self) -> Result<(), super::StartupError> {
        self.tx
            .try_send(())
            .map_err(|e| super::StartupError(format!("game-over update permission: {e}")))
    }
    pub fn on_output(&self, output: &crate::rules::matchplay::Output<'_>) {
        if matches!(output, crate::rules::matchplay::Output::UpdateCheckMayStart) {
            let _ = self.tx.try_send(());
        }
    }
    pub fn finish(self) {
        let _ = self.finish_counted();
    }
    pub fn finish_counted(self) -> u64 {
        drop(self.tx);
        if let Some(thread) = self.thread {
            let _ = thread.join();
        }
        self.completed.load(std::sync::atomic::Ordering::Acquire)
    }
}

/// Finished-match composition, consuming H52's real ordered output. The caller
/// supplies H52B's rotation hand-off. Game-over bytes reach H60's sink before
/// rotation and the H67 worker permission, as Server.Update.cs:31-56 requires.
/// Automatic victory detection against the live process world remains a
/// separate composition boundary; this handler never invents a winning side.
pub struct MatchEnd<'a> {
    pub publisher: &'a crate::broadcast::publisher::Publisher,
    pub updates: &'a Updates,
    pub tick: i64,
}
impl MatchEnd<'_> {
    /// The live countdown owner supplies the decision and final score inputs.
    /// Publication is complete before the successor world is installed.
    pub fn countdown(
        &self,
        game: &mut crate::rules::matchplay::Match,
        now: f64,
        mut rotate: impl FnMut(),
    ) -> bool {
        use crate::{broadcast::publisher::Category, rules::matchplay::Output, wire::frame};
        if !game.countdown(now, false).expired {
            return false;
        }
        let mut builder = Some(
            self.publisher
                .begin(self.tick)
                .expect("countdown result boundary"),
        );
        let peers: Vec<_> = game
            .players
            .iter()
            .filter(|p| p.connected && p.in_scope)
            .map(|p| p.connection)
            .collect();
        let mut stage_packet = None;
        game.resolve_countdown(now, false, &mut |output: Output<'_>| match output {
            Output::StageChanged(stage) => {
                let bytes = crate::rules::rotation::migrate::mission_stage(stage as i32);
                let mut packet = vec![0; bytes.len() + 4];
                frame::pack_into(&[&bytes], &mut packet).expect("stage packet");
                // StageChanged is the rule's immediate state observation,
                // not C#'s send point: DeclareGameOver sends the frozen result
                // before rotation announces Over (Lobby.cs:602-614,650-659;
                // native fsmission.cpp:3427-3429,3490).
                stage_packet = Some(packet);
            }
            Output::Publish { connection, packet } => {
                builder
                    .as_mut()
                    .expect("result before rotation")
                    .queue_frozen(connection, packet, 0, true, Category::Other);
            }
            Output::RotationMayStart => {
                if let Some(packet) = stage_packet.take() {
                    for &peer in &peers {
                        builder.as_mut().expect("result before reset").queue_frozen(
                            peer,
                            &packet,
                            0,
                            true,
                            Category::Other,
                        );
                    }
                }
                builder.take().expect("one result").complete();
                self.publisher.flush();
                rotate();
            }
            Output::UpdateCheckMayStart => self.updates.on_output(&Output::UpdateCheckMayStart),
            _ => {}
        });
        if let Some(builder) = builder {
            builder.complete();
        }
        true
    }
    pub fn declare(
        &self,
        game: &mut crate::rules::matchplay::Match,
        now: f64,
        winner: Option<i16>,
        reason: &str,
        mut rotate: impl FnMut(),
    ) -> bool {
        use crate::{broadcast::publisher::Category, rules::matchplay::Output};
        let mut builder = Some(
            self.publisher
                .begin(self.tick)
                .expect("match-end publication boundary"),
        );
        let declared = game.declare(
            now,
            winner,
            reason,
            &mut |output: Output<'_>| match output {
                Output::Publish { connection, packet } => {
                    builder
                        .as_mut()
                        .expect("game-over precedes rotation")
                        .queue_frozen(connection, packet, 0, true, Category::Other);
                }
                Output::RotationMayStart => {
                    builder
                        .take()
                        .expect("one finished-match publication")
                        .complete();
                    self.publisher.flush();
                    rotate();
                }
                Output::UpdateCheckMayStart => self.updates.on_output(&Output::UpdateCheckMayStart),
                _ => {}
            },
        );
        if let Some(builder) = builder {
            builder.complete();
        }
        declared
    }
}
