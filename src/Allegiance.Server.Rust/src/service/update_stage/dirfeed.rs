// A local directory feed (RS-H67): the `FeedSource` implementation the tests
// and the oracle use, plus scripted faults for the offline, timeout, not-found,
// short-read and tampered-payload outcomes.
//
// The C# client fetches the same feed over HTTP (`HttpClient`); the Rust crate
// has no HTTP or TLS dependency and may not gain one (brief rule: fetching sits
// behind an owned trait). A directory is the crate-side equivalent of a static
// feed root (the C# tests serve one from a local `HttpListener`, and the release
// pipeline publishes the same shape: `latest.json`, the manifest file and the
// application tree, `tools/feedbuild/Program.cs`).
//
// Every request name is recorded, in order, so a test can prove the delta rule
// (an unchanged file is never requested) exactly like the C# request counters.

use super::feed;
use super::staging::Fetch;
use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};

/// Scripted transport faults, consumed by name.
#[derive(Clone, Debug, Default)]
pub struct FeedFaults {
    /// The whole feed root is unreachable (`Fetch::Offline`).
    pub offline: bool,
    /// This name times out instead of being served (`Fetch::Timeout`).
    pub timeout: Option<String>,
    /// This name is served as the first `bytes` bytes only — an interrupted
    /// transfer (`Fetch::ShortRead`).
    pub short_read: Option<(String, usize)>,
    /// The feed does not carry these names (`Fetch::NotFound`).
    pub missing: BTreeSet<String>,
    /// Tampered payloads served under these names (a flipped manifest byte or a
    /// different asset body).
    pub corrupt: BTreeMap<String, Vec<u8>>,
}

/// A read-only directory feed with request accounting and scripted faults.
#[derive(Debug)]
pub struct DirectoryFeed {
    root: PathBuf,
    faults: FeedFaults,
    requests: Vec<String>,
}

impl DirectoryFeed {
    pub fn new(root: impl Into<PathBuf>) -> Self {
        Self {
            root: root.into(),
            faults: FeedFaults::default(),
            requests: Vec::new(),
        }
    }

    pub fn with_faults(root: impl Into<PathBuf>, faults: FeedFaults) -> Self {
        Self {
            root: root.into(),
            faults,
            requests: Vec::new(),
        }
    }

    /// Every request name in order (the index is recorded as `latest.json`).
    pub fn requests(&self) -> &[String] {
        &self.requests
    }

    /// How many times `name` was requested.
    pub fn request_count(&self, name: &str) -> usize {
        self.requests
            .iter()
            .filter(|request| *request == name)
            .count()
    }

    pub fn clear_requests(&mut self) {
        self.requests.clear();
    }

    fn fetch(&mut self, name: &str) -> Fetch {
        self.requests.push(name.to_owned());
        if self.faults.offline || !self.root.is_dir() {
            return Fetch::Offline;
        }
        if self.faults.timeout.as_deref() == Some(name) {
            return Fetch::Timeout;
        }
        if let Some((fault_name, length)) = &self.faults.short_read
            && fault_name == name
        {
            let full = self.read(name);
            let expected = length_of(&full);
            let bytes = full.unwrap_or_default().into_iter().take(*length).collect();
            return Fetch::ShortRead { bytes, expected };
        }
        if let Some(payload) = self.faults.corrupt.get(name) {
            return Fetch::Data(payload.clone());
        }
        if self.faults.missing.contains(name) {
            return Fetch::NotFound;
        }
        match self.read(name) {
            Some(bytes) => Fetch::Data(bytes),
            None => Fetch::NotFound,
        }
    }

    /// Read one feed document; a name that escapes the feed root is not found
    /// (a hostile `manifest` reference must not read outside the feed).
    fn read(&self, name: &str) -> Option<Vec<u8>> {
        let relative = feed::normalize_feed_document(name)?;
        let path = self.root.join(relative);
        std::fs::read(path).ok()
    }
}

fn length_of(bytes: &Option<Vec<u8>>) -> u64 {
    bytes.as_ref().map_or(0, |bytes| bytes.len() as u64)
}

impl super::staging::FeedSource for DirectoryFeed {
    fn fetch_index(&mut self) -> Fetch {
        self.fetch(feed::INDEX_FILE)
    }

    fn fetch_manifest(&mut self, name: &str) -> Fetch {
        self.fetch(name.trim_start_matches('/'))
    }

    fn fetch_asset(&mut self, name: &str) -> Fetch {
        self.fetch(name.trim_start_matches('/'))
    }
}

/// Build a feed in `root` from a manifest already signed for it: the index, the
/// manifest bytes and the asset bodies. Returns the manifest file name.
pub fn publish(
    root: &Path,
    manifest_name: &str,
    manifest_bytes: &[u8],
    index_bytes: &[u8],
    assets: &BTreeMap<String, Vec<u8>>,
) -> std::io::Result<()> {
    std::fs::create_dir_all(root)?;
    std::fs::write(root.join(feed::INDEX_FILE), index_bytes)?;
    match feed::normalize_feed_document(manifest_name) {
        Some(name) => {
            let manifest_path = root.join(name);
            if let Some(parent) = manifest_path.parent() {
                std::fs::create_dir_all(parent)?;
            }
            std::fs::write(manifest_path, manifest_bytes)?;
        }
        // A hostile manifest reference is still published as bytes at a safe
        // name so the *client rule* refuses it, never the fixture writer.
        None => std::fs::write(root.join("manifest.json"), manifest_bytes)?,
    }
    for (name, bytes) in assets {
        let Some(relative) = feed::normalize_feed_document(name) else {
            continue;
        };
        let path = root.join(relative);
        if let Some(parent) = path.parent() {
            std::fs::create_dir_all(parent)?;
        }
        std::fs::write(path, bytes)?;
    }
    Ok(())
}
