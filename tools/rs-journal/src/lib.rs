#![forbid(unsafe_code)]

//! Zero-copy ALJ1 header and record framing, without interpreting game payloads.
//! Port-only diagnostic format: tools/rs-oracle/journal/README.md, “File layout”;
//! C# reference: journal-replay/Replay.cs:65-96,195-201. No native game rule.

use std::fmt;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct FormatError {
    pub offset: usize,
    pub reason: &'static str,
}

impl fmt::Display for FormatError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "format error at byte {}: {}", self.offset, self.reason)
    }
}

impl std::error::Error for FormatError {}

fn take<'a>(
    input: &mut &'a [u8],
    count: usize,
    offset: &mut usize,
) -> Result<&'a [u8], FormatError> {
    let (value, rest) = input.split_at_checked(count).ok_or(FormatError {
        offset: *offset,
        reason: "truncated input",
    })?;
    *input = rest;
    *offset += count;
    Ok(value)
}

fn u16_le(bytes: &[u8]) -> u16 {
    u16::from_le_bytes([bytes[0], bytes[1]])
}

fn u32_le(bytes: &[u8]) -> u32 {
    u32::from_le_bytes([bytes[0], bytes[1], bytes[2], bytes[3]])
}

#[derive(Debug, PartialEq, Eq)]
pub struct Header<'a> {
    pub version: u16,
    pub flags: u16,
    pub oracle_sha: &'a [u8],
    pub config_digest: &'a [u8],
}

#[derive(Debug, PartialEq, Eq)]
pub struct Record<'a> {
    pub kind: u16,
    pub payload: &'a [u8],
}

pub struct Journal<'a> {
    pub header: Header<'a>,
    remaining: &'a [u8],
    offset: usize,
}

impl<'a> Journal<'a> {
    pub fn parse(mut bytes: &'a [u8]) -> Result<Self, FormatError> {
        let mut offset = 0;
        if take(&mut bytes, 4, &mut offset)? != b"ALJ1" {
            return Err(FormatError {
                offset: 0,
                reason: "not an ALJ1 tape",
            });
        }
        let version = u16_le(take(&mut bytes, 2, &mut offset)?);
        if !matches!(version, 1 | 2) {
            return Err(FormatError {
                offset: 4,
                reason: "unsupported format version",
            });
        }
        let flags = u16_le(take(&mut bytes, 2, &mut offset)?);
        let sha_len = usize::from(take(&mut bytes, 1, &mut offset)?[0]);
        let oracle_sha = take(&mut bytes, sha_len, &mut offset)?;
        let digest_offset = offset;
        let digest_len = u32_le(take(&mut bytes, 4, &mut offset)?);
        if digest_len != 32 {
            return Err(FormatError {
                offset: digest_offset,
                reason: "config digest must be 32 bytes",
            });
        }
        let config_digest = take(&mut bytes, 32, &mut offset)?;
        Ok(Self {
            header: Header {
                version,
                flags,
                oracle_sha,
                config_digest,
            },
            remaining: bytes,
            offset,
        })
    }
}

impl<'a> Iterator for Journal<'a> {
    type Item = Result<Record<'a>, FormatError>;

    fn next(&mut self) -> Option<Self::Item> {
        if self.remaining.is_empty() {
            return None;
        }
        let result = (|| {
            let length_offset = self.offset;
            let length = u32_le(take(&mut self.remaining, 4, &mut self.offset)?);
            let kind = u16_le(take(&mut self.remaining, 2, &mut self.offset)?);
            let length = usize::try_from(length).map_err(|_| FormatError {
                offset: length_offset,
                reason: "record length exceeds address space",
            })?;
            let payload = take(&mut self.remaining, length, &mut self.offset)?;
            // Stop is the recorder budget marker; C# ignores all subsequent bytes.
            if kind == 0x00ff {
                if payload.len() != 8 {
                    return Err(FormatError {
                        offset: length_offset,
                        reason: "Stop payload must be 8 bytes",
                    });
                }
                self.remaining = &[];
            }
            Ok(Record { kind, payload })
        })();
        if result.is_err() {
            self.remaining = &[];
        }
        Some(result)
    }
}
