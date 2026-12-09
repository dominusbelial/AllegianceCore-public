// Path and Unix-mode helpers of the apply transaction (RS-H68).
//
// Source: `src/Allegiance.Update/UpdateApplyJournal.cs` (`UpdateApplyPaths`,
// `:165-252`) and `UpdateApplyWindowsLock` (`:254-290`). C# port policy: every
// journal/marker path is re-resolved against the application root, so a
// hand-edited journal (or a hostile pending marker) can never write outside
// it. Native has no analogue — `MoveFiles` built `szDest` by string
// concatenation (`clintlib/AutoDownload.h:230-278`) and trusted the FTP file
// list.
//
// `resolve` mirrors `Path.GetFullPath(Path.Combine(root, rel.Replace('/', sep)))`
// followed by the prefix check: an absolute entry, a drive/colon form, or any
// `..` that climbs out is refused with the C# message
// `'{relPath}' resolves outside the application root`.

use crate::service::update_stage::feed;
use std::fs;
use std::io;
use std::path::{Path, PathBuf};

/// `UpdateApplyPaths.Comparison` is ordinal on Unix (the only target this port
/// builds); Windows' case-insensitive comparison is not reproduced.
fn inside(root: &Path, path: &Path) -> bool {
    let root_text = root.to_string_lossy();
    let path_text = path.to_string_lossy();
    path_text.starts_with(&format!("{root_text}{}", std::path::MAIN_SEPARATOR))
}

/// Resolve a slash-separated relative path under `root`, refusing anything that
/// normalizes outside it (`UpdateApplyPaths.Resolve`).
pub fn resolve(root: &Path, rel_path: &str) -> io::Result<PathBuf> {
    let escaped = rel_path.replace('\\', "/");
    if escaped.starts_with('/') {
        return Err(invalid_data(format!(
            "'{rel_path}' resolves outside the application root"
        )));
    }
    let mut resolved = root.to_path_buf();
    for part in escaped.split('/') {
        match part {
            "" | "." => {}
            ".." => {
                // `Path.GetFullPath` collapses `..`; climbing above the root
                // then fails the prefix check below.
                if !resolved.pop() {
                    return Err(invalid_data(format!(
                        "'{rel_path}' resolves outside the application root"
                    )));
                }
            }
            other => resolved.push(other),
        }
    }
    if resolved == root || !inside(root, &resolved) {
        return Err(invalid_data(format!(
            "'{rel_path}' resolves outside the application root"
        )));
    }
    Ok(resolved)
}

/// True when `full_path` is inside `root` (`UpdateApplyPaths.IsUnder`).
pub fn is_under(root: &Path, full_path: &Path) -> bool {
    inside(root, full_path)
}

/// Slash-separated path relative to the application root
/// (`UpdateApplyPaths.Relative`). Paths outside the root keep `..` components,
/// exactly as `Path.GetRelativePath` does.
pub fn relative(root: &Path, full_path: &Path) -> String {
    let root_parts: Vec<&std::ffi::OsStr> = root.iter().collect();
    let full_parts: Vec<&std::ffi::OsStr> = full_path.iter().collect();
    let mut common = 0;
    while common < root_parts.len()
        && common < full_parts.len()
        && root_parts[common] == full_parts[common]
    {
        common += 1;
    }
    let mut parts: Vec<String> = Vec::new();
    for _ in common..root_parts.len() {
        parts.push("..".to_owned());
    }
    for part in &full_parts[common..] {
        parts.push(part.to_string_lossy().into_owned());
    }
    parts.join("/")
}

/// The file's current Unix mode as the manifest's octal string (`"644"`);
/// Windows has no exec bits, so it records the plain-file default
/// (`UpdateApplyPaths.CurrentMode`).
pub fn current_mode(path: &Path) -> io::Result<String> {
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt as _;
        let mode = fs::metadata(path)?.permissions().mode() & 0o777;
        Ok(format!("{mode:o}"))
    }
    #[cfg(not(unix))]
    {
        let _ = path;
        Ok("644".to_owned())
    }
}

/// Append the same-directory temp suffix to a path.
pub fn temp_path(target: &Path) -> PathBuf {
    let mut text = target.as_os_str().to_owned();
    text.push(super::journal::TEMP_SUFFIX);
    PathBuf::from(text)
}

/// Copy over a target atomically (same-directory temp + rename), so an
/// interrupted copy can never leave a half-written application file
/// (`UpdateApplyPaths.Replace`).
pub fn replace(source: &Path, target: &Path, octal_mode: &str) -> io::Result<()> {
    if let Some(parent) = target.parent() {
        fs::create_dir_all(parent)?;
    }
    let temp = temp_path(target);
    let result = (|| -> io::Result<()> {
        fs::copy(source, &temp)?;
        feed::apply_mode(&temp, octal_mode)?;
        fs::rename(&temp, target)
    })();
    if result.is_err() {
        delete_if_exists(&temp);
    }
    result
}

/// True when both files exist and hold the same bytes
/// (`UpdateApplyPaths.SameContent`). A missing right-hand file is never "same".
pub fn same_content(left: &Path, right: &Path) -> bool {
    let Ok(left_bytes) = fs::read(left) else {
        return false;
    };
    let Ok(right_bytes) = fs::read(right) else {
        return false;
    };
    left_bytes == right_bytes
}

/// `UpdateApplyPaths.DeleteIfExists`.
pub fn delete_if_exists(path: &Path) {
    if path.exists() {
        let _ = fs::remove_file(path);
    }
}

/// `UpdateApplyPaths.TryDeleteDirectory`: best effort, the result is the same
/// when the directory is already gone.
pub fn try_delete_directory(path: &Path) {
    if path.is_dir() {
        let _ = fs::remove_dir_all(path);
    } else if path.exists() {
        // A file where a directory is expected: the C# `Directory.Delete` would
        // throw and the guard swallows it.
        let _ = fs::remove_file(path);
    }
}

/// `UpdateApplyWindowsLock.IsLockedByRunningProcess`: Windows refuses to
/// replace a mapped module, which surfaces as a pre-verification failure with
/// nothing changed (`UpdateApplyJournal.cs:254-290`). This port targets
/// linux-x64, where a same-directory rename over a mapped file is safe (the
/// running image keeps the old inode), so the check is a documented no-op.
pub fn is_locked_by_running_process(_full_path: &Path) -> bool {
    false
}

fn invalid_data(message: String) -> io::Error {
    io::Error::new(io::ErrorKind::InvalidData, message)
}

/// A resolve that reports the C# `InvalidDataException` text as a plain string.
pub fn resolve_message(root: &Path, rel_path: &str) -> Result<PathBuf, String> {
    resolve(root, rel_path).map_err(|error| error.to_string())
}
