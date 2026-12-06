//! C# IgcReader.cs:26-118; native Igc/missionigc.cpp:94-109,
//! FedSrv/FedSrv.CPP:31-41. Wrapper selection/tail tolerance are C# policy.
use std::{borrow::Cow, fmt};

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Error {
    /// System.IO.InvalidDataException in the C# oracle.
    InvalidData(String),
    /// C# unchecked record-offset addition can overflow before Slice refuses it.
    ArgumentOutOfRange,
    /// System.ArgumentException from minimum-size runtime record decoders.
    Argument(String),
}
impl Error {
    pub fn class(&self) -> &'static str {
        match self {
            Self::Argument(_) => "System.ArgumentException",
            Self::InvalidData(_) => "System.IO.InvalidDataException",
            Self::ArgumentOutOfRange => "System.ArgumentOutOfRangeException",
        }
    }
}
impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Argument(message) => f.write_str(message),
            Self::InvalidData(message) => f.write_str(message),
            Self::ArgumentOutOfRange => {
                f.write_str("Specified argument was out of the range of valid values.")
            }
        }
    }
}
impl std::error::Error for Error {}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Wrapper {
    DataSize,
    VersionAndDataSize,
}
impl Wrapper {
    pub fn name(self) -> &'static str {
        match self {
            Self::DataSize => "DataSize",
            Self::VersionAndDataSize => "VersionAndDataSize",
        }
    }
}

/// Plain files borrow their entire body. Encryption requires one owned body;
/// neither path allocates a record list or copies individual record payloads.
#[derive(Debug)]
pub struct File<'a> {
    pub wrapper: Wrapper,
    pub version: Option<i32>,
    body: Cow<'a, [u8]>,
    bytes_consumed: usize,
}
impl<'a> File<'a> {
    pub fn parse(raw: &'a [u8], encrypted: bool) -> Result<Self, Error> {
        let mut loose = None;
        // Prefer an exact candidate, retaining the first walkable loose one.
        for (wrapper, start) in [(Wrapper::VersionAndDataSize, 8), (Wrapper::DataSize, 4)] {
            if raw.len() < start {
                continue;
            }
            let len = i32::from_le_bytes(raw[start - 4..start].try_into().expect("four bytes"));
            if len <= 0 || len as usize > raw.len() - start {
                continue;
            }
            let source = &raw[start..start + len as usize];
            let body = if encrypted {
                Cow::Owned(decrypt(source))
            } else {
                Cow::Borrowed(source)
            };
            let Some(consumed) = walk(&body)? else {
                continue;
            };
            let file = Self {
                wrapper,
                version: if start == 8 {
                    Some(i32::from_le_bytes(raw[..4].try_into().expect("four bytes")))
                } else {
                    None
                },
                body,
                bytes_consumed: consumed,
            };
            if file.is_exact() {
                return Ok(file);
            }
            if loose.is_none() {
                loose = Some(file);
            }
        }
        loose.ok_or_else(|| {
            Error::InvalidData("No candidate wrapper produced a walkable record stream.".into())
        })
    }
    pub fn bytes_consumed(&self) -> usize {
        self.bytes_consumed
    }
    pub fn body(&self) -> &[u8] {
        &self.body
    }
    pub fn is_exact(&self) -> bool {
        self.bytes_consumed == self.body.len()
    }
    pub fn is_borrowed(&self) -> bool {
        matches!(self.body, Cow::Borrowed(_))
    }
    pub fn records(&self) -> Records<'_> {
        Records {
            remaining: &self.body[..self.bytes_consumed],
            offset: 0,
        }
    }
}

/// Native ObjectType (Igc/igc.h:114-160). Newtype retains unknown signed
/// values because C# framing accepts them before the catalog dispatches them.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(transparent)]
pub struct ObjectType(pub i16);
impl fmt::Display for ObjectType {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        self.0.fmt(f)
    }
}
impl ObjectType {
    pub const SHIP: Self = Self(0);
    pub const STATION: Self = Self(1);
    pub const MINE: Self = Self(3);
    pub const PROBE: Self = Self(4);
    pub const ASTEROID: Self = Self(5);
    pub const WARP: Self = Self(7);
    pub const TREASURE: Self = Self(8);
    pub const BUOY: Self = Self(9);
    pub const BUILDING_EFFECT: Self = Self(11);
    pub const SIDE: Self = Self(12);
    pub const CLUSTER: Self = Self(13);
    pub const BUCKET: Self = Self(14);
    pub const PROJECTILE_TYPE: Self = Self(22);
    pub const MISSILE_TYPE: Self = Self(23);
    pub const MINE_TYPE: Self = Self(24);
    pub const PROBE_TYPE: Self = Self(25);
    pub const CHAFF_TYPE: Self = Self(26);
    pub const CIVILIZATION: Self = Self(27);
    pub const TREASURE_SET: Self = Self(28);
    pub const HULL_TYPE: Self = Self(29);
    pub const PART_TYPE: Self = Self(30);
    pub const STATION_TYPE: Self = Self(31);
    pub const DEVELOPMENT: Self = Self(32);
    pub const DRONE_TYPE: Self = Self(33);
    pub const CONSTANTS: Self = Self(34);
    pub fn name(self) -> Option<&'static str> {
        Some(match self {
            Self::SHIP => "Ship",
            Self::STATION => "Station",
            Self::MINE => "Mine",
            Self::PROBE => "Probe",
            Self::ASTEROID => "Asteroid",
            Self::WARP => "Warp",
            Self::TREASURE => "Treasure",
            Self::BUOY => "Buoy",
            Self::BUILDING_EFFECT => "BuildingEffect",
            Self::SIDE => "Side",
            Self::CLUSTER => "Cluster",
            Self::BUCKET => "Bucket",
            Self::PROJECTILE_TYPE => "ProjectileType",
            Self::MISSILE_TYPE => "MissileType",
            Self::MINE_TYPE => "MineType",
            Self::PROBE_TYPE => "ProbeType",
            Self::CHAFF_TYPE => "ChaffType",
            Self::CIVILIZATION => "Civilization",
            Self::TREASURE_SET => "TreasureSet",
            Self::HULL_TYPE => "HullType",
            Self::PART_TYPE => "PartType",
            Self::STATION_TYPE => "StationType",
            Self::DEVELOPMENT => "Development",
            Self::DRONE_TYPE => "DroneType",
            Self::CONSTANTS => "Constants",
            _ => return None,
        })
    }
}

#[derive(Debug, Clone, Copy)]
pub struct Record<'a> {
    /// Native ObjectType is signed short; unknown values remain frameable.
    pub kind: ObjectType,
    pub payload_offset: usize,
    pub payload: &'a [u8],
}
pub struct Records<'a> {
    remaining: &'a [u8],
    offset: usize,
}
impl<'a> Iterator for Records<'a> {
    type Item = Record<'a>;
    fn next(&mut self) -> Option<Self::Item> {
        if self.remaining.len() < 6 {
            return None;
        }
        let kind = i16::from_le_bytes(self.remaining[..2].try_into().expect("validated header"));
        let len =
            i32::from_le_bytes(self.remaining[2..6].try_into().expect("validated header")) as usize;
        let result = Record {
            kind: ObjectType(kind),
            payload_offset: self.offset + 6,
            payload: &self.remaining[6..6 + len],
        };
        self.remaining = &self.remaining[6 + len..];
        self.offset += 6 + len;
        Some(result)
    }
}
fn walk(body: &[u8]) -> Result<Option<usize>, Error> {
    let mut offset = 0;
    while body.len() - offset >= 6 {
        let len = i32::from_le_bytes(body[offset + 2..offset + 6].try_into().expect("four bytes"));
        // Preserve the oracle refusal class for its unchecked i32 addition,
        // without performing overflowing arithmetic or indexing in Rust.
        if len >= 0 && offset as u64 + 6 + len as u64 > i32::MAX as u64 {
            return Err(Error::ArgumentOutOfRange);
        }
        // Subtract before comparing: no signed/usize addition overflow.
        if len < 0 || len as usize > body.len() - offset - 6 {
            return Ok(None);
        }
        offset += 6 + len as usize;
    }
    if offset as u64 + 6 > i32::MAX as u64 {
        return Err(Error::ArgumentOutOfRange);
    }
    Ok(Some(offset))
}
fn decrypt(source: &[u8]) -> Vec<u8> {
    let mut body = source.to_vec();
    let mut previous = 0u32;
    for chunk in body.chunks_mut(4) {
        let mut decoded = 0;
        for (i, byte) in chunk.iter_mut().enumerate() {
            *byte ^= (previous >> (8 * i)) as u8;
            decoded |= u32::from(*byte) << (8 * i);
        }
        previous = decoded;
    }
    body
}
