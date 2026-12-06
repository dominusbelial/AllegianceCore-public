//! Standalone maps/ranks catalogs. Native FedSrv/FedSrv.CPP:125-148,211-245;
//! exact safe parsing policy is C# Server.StaticMaps.cs / RankInfo.FromRanksFile.
use super::canonical::{self, Canonical};
use serde_json::Value;
use std::path::Path;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct StaticMapRecord {
    pub file_name: String,
    pub friendly_name: String,
    pub teams: i32,
}
impl Canonical for StaticMapRecord {
    fn canonical(&self) -> Value {
        canonical::object([
            ("FileName", self.file_name.clone().into()),
            ("FriendlyName", self.friendly_name.clone().into()),
            ("Teams", self.teams.into()),
        ])
    }
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct RankRecord {
    pub rank: i16,
    pub name: String,
}
impl Canonical for RankRecord {
    fn canonical(&self) -> Value {
        canonical::object([
            ("RequiredRanking", 0.into()),
            ("Civ", (-1).into()),
            ("Rank", self.rank.into()),
            ("RankName", self.name.clone().into()),
        ])
    }
}
/// ReadLine recognizes CR, LF and CRLF; a final delimiter adds no extra line.
pub(crate) fn lines(text: &str) -> Vec<&str> {
    let mut result = Vec::new();
    let mut start = 0;
    let bytes = text.as_bytes();
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i] == b'\r' || bytes[i] == b'\n' {
            result.push(&text[start..i]);
            if bytes[i] == b'\r' && bytes.get(i + 1) == Some(&b'\n') {
                i += 1;
            }
            i += 1;
            start = i;
        } else {
            i += 1;
        }
    }
    if start < text.len() {
        result.push(&text[start..]);
    }
    result
}
// NumberStyles.Integer whitespace is deliberately narrower than String.Trim.
fn number_space(c: char) -> bool {
    matches!(c, '\t'..='\r' | ' ')
}
pub(crate) fn integer(text: &str) -> Option<i32> {
    let text = text.trim_start_matches(number_space);
    // CLR accepts trailing NUL after any trailing number whitespace.
    let text = text.trim_end_matches('\0').trim_end_matches(number_space);
    if text.is_empty() {
        return None;
    }
    let digits = text.strip_prefix(['+', '-']).unwrap_or(text);
    if digits.is_empty() || !digits.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    text.parse().ok()
}
/// StreamReader/File.ReadAllText BOM detection; malformed code units replace
/// with U+FFFD as in .NET's default non-throwing encodings.
pub(crate) fn read_text(path: &Path) -> std::io::Result<String> {
    let b = std::fs::read(path)?;
    if let Some(bytes) = b.strip_prefix(&[0xef, 0xbb, 0xbf]) {
        return Ok(String::from_utf8_lossy(bytes).into_owned());
    }
    let (bytes, little, width) = if let Some(b) = b.strip_prefix(&[0xff, 0xfe, 0, 0]) {
        (b, true, 4)
    } else if let Some(b) = b.strip_prefix(&[0, 0, 0xfe, 0xff]) {
        (b, false, 4)
    } else if let Some(b) = b.strip_prefix(&[0xff, 0xfe]) {
        (b, true, 2)
    } else if let Some(b) = b.strip_prefix(&[0xfe, 0xff]) {
        (b, false, 2)
    } else {
        return Ok(String::from_utf8_lossy(&b).into_owned());
    };
    let mut out = if width == 2 {
        let units = bytes.chunks_exact(2).map(|b| {
            if little {
                u16::from_le_bytes([b[0], b[1]])
            } else {
                u16::from_be_bytes([b[0], b[1]])
            }
        });
        char::decode_utf16(units)
            .map(|c| c.unwrap_or(char::REPLACEMENT_CHARACTER))
            .collect::<String>()
    } else {
        bytes
            .chunks_exact(4)
            .map(|b| {
                let u = if little {
                    u32::from_le_bytes(b.try_into().expect("chunk"))
                } else {
                    u32::from_be_bytes(b.try_into().expect("chunk"))
                };
                char::from_u32(u).unwrap_or(char::REPLACEMENT_CHARACTER)
            })
            .collect()
    };
    if bytes.len() % width != 0 {
        out.push(char::REPLACEMENT_CHARACTER);
    }
    Ok(out)
}
pub fn parse_maps(text: &str) -> Vec<StaticMapRecord> {
    let lines = lines(text);
    let mut iter = lines.into_iter();
    let Some(count) = iter
        .next()
        .and_then(integer)
        .filter(|&c| (0..=(65535 - 8) / 44).contains(&c))
    else {
        return Vec::new();
    };
    iter.take(count as usize)
        .filter_map(|line| {
            let fields: Vec<_> = line.splitn(3, ',').collect();
            if fields.len() != 3 {
                return None;
            }
            let teams = integer(fields[0])?;
            if fields[1].encode_utf16().count() > 24
                || fields[2].encode_utf16().count() > 12
                || fields[2].contains(['/', '\\'])
            {
                return None;
            }
            Some(StaticMapRecord {
                file_name: fields[2].into(),
                friendly_name: fields[1].into(),
                teams,
            })
        })
        .collect()
}
pub fn load_maps(path: &Path) -> std::io::Result<Vec<StaticMapRecord>> {
    if !path.is_file() {
        return Ok(Vec::new());
    }
    Ok(parse_maps(&read_text(path)?))
}
pub fn parse_ranks(text: &str) -> Vec<RankRecord> {
    let lines = lines(text);
    let mut iter = lines.into_iter();
    let Some(count) = iter
        .next()
        .and_then(|s| integer(s.trim()))
        .filter(|&c| c >= 0)
    else {
        return Vec::new();
    };
    iter.take(count as usize)
        .filter_map(|line| {
            let (rank, name) = line.split_once(',')?;
            Some(RankRecord {
                rank: integer(rank)? as i16,
                name: name.into(),
            })
        })
        .collect()
}
pub fn load_ranks(path: &Path) -> std::io::Result<Vec<RankRecord>> {
    if !path.is_file() {
        return Ok(Vec::new());
    }
    Ok(parse_ranks(&read_text(path)?))
}
pub fn resolve_map(maps: &[StaticMapRecord], selection: &str, teams: i32) -> String {
    maps.iter()
        .find(|m| m.teams == teams && (m.file_name == selection || m.friendly_name == selection))
        .filter(|m| !m.file_name.is_empty())
        .map_or_else(|| selection.into(), |m| extension(&m.file_name))
}
pub fn resolve_claimed_map(
    maps: &[StaticMapRecord],
    selection: &str,
    teams: i32,
) -> Option<String> {
    let m = maps.iter().find(|m| {
        m.teams == teams
            && (m.file_name == selection
                || format!("{}.igc", m.file_name) == selection
                || m.friendly_name == selection)
    })?;
    if m.file_name.is_empty()
        || m.file_name.contains(['/', '\\'])
        || Path::new(&m.file_name).is_absolute()
    {
        return None;
    }
    Some(extension(&m.file_name))
}
fn extension(file: &str) -> String {
    if file.to_ascii_lowercase().ends_with(".igc") {
        file.into()
    } else {
        format!("{file}.igc")
    }
}
