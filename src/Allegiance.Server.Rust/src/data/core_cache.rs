//! Named core lease ownership. Native Igc/missionigc.cpp:2390-2431,3033-3053;
//! C# StaticCoreCache: case-insensitive names, first load wins until last
//! consumer, identity-only Retain, idempotent disposal, uncached version probes.
use super::{catalog::StaticCore, igc::File};
use std::{
    collections::HashMap,
    path::{Path, PathBuf},
    sync::{Arc, Mutex},
};

#[derive(Debug)]
struct Entry {
    core: Arc<StaticCore>,
    consumers: usize,
}
#[derive(Debug, Default, Clone)]
pub struct CoreCache {
    entries: Arc<Mutex<HashMap<String, Entry>>>,
}
#[derive(Debug)]
pub struct Lease {
    entries: Arc<Mutex<HashMap<String, Entry>>>,
    name: String,
    pub core: Arc<StaticCore>,
    released: bool,
}
// C# OrdinalIgnoreCase uses invariant simple uppercase, never expanding ß to SS.
// Rust's Unicode iterator is only used when it yields a single code point.
fn key(name: &str) -> String {
    name.chars()
        .map(|c| {
            if matches!(c, 'ı' | 'ſ') {
                return c;
            }
            let mut upper = c.to_uppercase();
            let first = upper.next().expect("uppercase");
            if upper.next().is_none() { first } else { c }
        })
        .collect()
}
pub fn binary_path(path: &Path) -> PathBuf {
    if path
        .to_string_lossy()
        .to_ascii_lowercase()
        .ends_with(".igc")
    {
        path.into()
    } else {
        let mut value = path.as_os_str().to_os_string();
        value.push(".igc");
        value.into()
    }
}
pub fn text_directory(path: &Path) -> PathBuf {
    let text = path.to_string_lossy();
    if text.to_ascii_lowercase().ends_with(".igc") {
        PathBuf::from(&text[..text.len() - 4])
    } else {
        path.into()
    }
}
impl CoreCache {
    /// Loader runs once, under the cache lock. Callers may supply a binary/text
    /// importer; a failed load publishes no entry. No global mutable cache.
    pub fn load_with<E>(
        &self,
        name: &str,
        load: impl FnOnce() -> Result<StaticCore, E>,
    ) -> Result<Lease, E> {
        let name = key(name);
        let mut entries = self.entries.lock().expect("core cache poisoned");
        if !entries.contains_key(&name) {
            entries.insert(
                name.clone(),
                Entry {
                    core: Arc::new(load()?),
                    consumers: 0,
                },
            );
        }
        let entry = entries.get_mut(&name).expect("inserted core");
        entry.consumers += 1;
        Ok(Lease {
            entries: Arc::clone(&self.entries),
            name,
            core: Arc::clone(&entry.core),
            released: false,
        })
    }
    pub fn load_binary(
        &self,
        name: &str,
        path: &Path,
        encrypted: bool,
    ) -> Result<Lease, Box<dyn std::error::Error>> {
        self.load_with(name, || {
            let raw = std::fs::read(binary_path(path))?;
            let file = File::parse(&raw, encrypted)?;
            Ok(StaticCore::load(&file)?)
        })
    }
    pub fn retain(&self, core: &Arc<StaticCore>) -> Option<Lease> {
        let mut entries = self.entries.lock().expect("core cache poisoned");
        for (name, entry) in entries.iter_mut() {
            if Arc::ptr_eq(core, &entry.core) {
                entry.consumers += 1;
                return Some(Lease {
                    entries: Arc::clone(&self.entries),
                    name: name.clone(),
                    core: Arc::clone(core),
                    released: false,
                });
            }
        }
        None
    }
    /// Cached versions never touch the path. Misses read only the header (not
    /// the body), never acquire a consumer, and recognize native text version.
    pub const TEXT_VERSION: i32 = 1337;
    pub fn read_version(&self, name: &str, path: &Path) -> std::io::Result<i32> {
        use std::io::Read;
        let entries = self.entries.lock().expect("core cache poisoned");
        if let Some(entry) = entries.get(&key(name)) {
            return Ok(entry.core.version);
        }
        let path = binary_path(path);
        if !path.is_file() {
            return Ok(if text_directory(&path).join("Constants.csv").is_file() {
                Self::TEXT_VERSION
            } else {
                -1
            });
        }
        let mut bytes = [0; 4];
        std::fs::File::open(path)?.read_exact(&mut bytes)?;
        Ok(i32::from_le_bytes(bytes))
    }
}
impl Lease {
    pub fn release(&mut self) {
        if self.released {
            return;
        }
        let mut entries = self.entries.lock().expect("core cache poisoned");
        let entry = entries.get_mut(&self.name).expect("active lease");
        entry.consumers -= 1;
        if entry.consumers == 0 {
            entries.remove(&self.name);
        }
        self.released = true;
    }
}
impl Drop for Lease {
    fn drop(&mut self) {
        self.release();
    }
}
