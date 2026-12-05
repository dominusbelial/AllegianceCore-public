//! Cold CVH assets (RS-H20). C# CvhReader is the acceptance oracle.
//! Native provenance: _Utility/HitTest.cpp:676-807 (grammar/order), :844-860
//! (absent-model fallback). Unlike native, the C# reader retains file coordinates.
//! Tokens and frame names borrow the input; decoded numbers occupy flat slabs.
use std::{error::Error, fmt, ops::Range};

pub mod dump;
mod geometry;
pub use geometry::*;

pub type Vector = [f32; 3];

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ParseError {
    pub message: String,
}
impl fmt::Display for ParseError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.message)
    }
}
impl Error for ParseError {}
fn at(line: usize, message: impl fmt::Display) -> ParseError {
    ParseError {
        message: format!("line {line}: {message}."),
    }
}

#[derive(Clone, Debug)]
pub struct Hull {
    pub center: Vector,
    pub vertices: Range<usize>,
    pub adjacency_count: usize,
}
#[derive(Clone, Debug)]
pub struct Vertex {
    pub position: Vector,
    /// Indices are local to the containing hull, in original order.
    pub adjacencies: Range<usize>,
}
#[derive(Clone, Copy, Debug)]
pub struct Frame<'a> {
    pub name: &'a str,
    pub position: Vector,
    pub forward: Vector,
}
#[derive(Debug)]
pub struct File<'a> {
    pub radius: f32,
    pub ellipse_equation: Vector,
    pub ellipse_radius_multiplier: f32,
    pub hulls: Vec<Hull>,
    pub vertices: Vec<Vertex>,
    pub adjacencies: Vec<i32>,
    pub frames: Vec<Frame<'a>>,
}

/// No copied input/line/token list, no allocation from an untrusted count.
/// CVH is text: numeric decoding necessarily materializes scalars. Frame names
/// remain borrowed; vertices/adjacency are single contiguous buffers plus ranges.
impl<'a> File<'a> {
    pub fn parse(text: &'a str) -> Result<Self, ParseError> {
        // Equivalent to Split('\n') + TrimTail; internal blank lines still count.
        let text = text.trim_end_matches(char::is_whitespace);
        if text.is_empty() {
            return Err(ParseError {
                message: ".cvh file is empty.".into(),
            });
        }
        let mut cur = Cursor {
            lines: text.split('\n'),
            line: 0,
        };
        let head = tokens::<5>(cur.next()?, cur.line, |n| {
            format!("expected 5 floats (radius ee.x ee.y ee.z erm), got {n}")
        })?;
        let radius = float(head[0], cur.line)?;
        let ellipse_equation = vector(&head[1..4], cur.line)?;
        let ellipse_radius_multiplier = float(head[4], cur.line)?;
        let count = tokens::<1>(cur.next()?, cur.line, |n| {
            format!("expected exactly 1 token (nHulls), got {n}")
        })?;
        let hull_count = uint(count[0], cur.line)?;
        let mut file = Self {
            radius,
            ellipse_equation,
            ellipse_radius_multiplier,
            hulls: Vec::new(),
            vertices: Vec::new(),
            adjacencies: Vec::new(),
            frames: Vec::new(),
        };
        for h in 0..hull_count {
            let head = tokens::<5>(cur.next()?, cur.line, |n| {
                format!("hull {h}: expected 5 tokens (nVertices nAdjacencies center), got {n}")
            })?;
            let nv = uint(head[0], cur.line)?;
            let na = uint(head[1], cur.line)?;
            let center = vector(&head[2..5], cur.line)?;
            if nv == 0 || na == 0 {
                return Err(at(
                    cur.line,
                    format_args!("hull {h}: counts must be positive (got {nv}/{na})"),
                ));
            }
            let start = file.vertices.len();
            let mut sum = 0_i32;
            for v in 0..nv {
                let head = tokens::<4>(cur.next()?, cur.line, |n| {
                    format!("hull {h} vertex {v}: expected 4 tokens (x y z n), got {n}")
                })?;
                let position = vector(&head[..3], cur.line)?;
                let want = uint(head[3], cur.line)?;
                if want == 0 {
                    return Err(at(
                        cur.line,
                        format_args!(
                            "hull {h} vertex {v}: adjacency count {want} must be positive"
                        ),
                    ));
                }
                // C#'s unchecked int sum wraps; parsing remains bounded by actual tokens.
                sum = sum.wrapping_add(want);
                let adj_start = file.adjacencies.len();
                let mut got = 0;
                while got < want {
                    for tok in cur.next()?.split_whitespace() {
                        if got == want {
                            return Err(at(
                                cur.line,
                                format_args!(
                                    "hull {h} vertex {v}: extra adjacency index {tok} after the declared {want}"
                                ),
                            ));
                        }
                        let id = uint(tok, cur.line)?;
                        if id >= nv {
                            return Err(at(
                                cur.line,
                                format_args!(
                                    "hull {h} vertex {v}: adjacency index {id} out of range [0,{nv})"
                                ),
                            ));
                        }
                        file.adjacencies.push(id);
                        got += 1;
                    }
                }
                file.vertices.push(Vertex {
                    position,
                    adjacencies: adj_start..file.adjacencies.len(),
                });
            }
            if sum != na {
                return Err(at(
                    cur.line,
                    format_args!("hull {h}: adjacency sum {sum} != declared nAdjacencies {na}"),
                ));
            }
            file.hulls.push(Hull {
                center,
                vertices: start..file.vertices.len(),
                adjacency_count: na as usize,
            });
        }
        while let Some(name) = cur.lines.next() {
            cur.line += 1;
            if name.trim().is_empty() {
                return Err(at(cur.line, "frame name line is empty"));
            }
            let position = cur.read3("frame position")?;
            let forward = cur.read3("frame forward")?;
            file.frames.push(Frame {
                name: name.trim(),
                position,
                forward,
            });
        }
        Ok(file)
    }
    /// Ordinal, case-sensitive, first duplicate wins (C# Find).
    pub fn frame(&self, name: &str) -> Option<&Frame<'a>> {
        self.frames.iter().find(|f| f.name == name)
    }
}
struct Cursor<'a> {
    lines: std::str::Split<'a, char>,
    line: usize,
}
impl<'a> Cursor<'a> {
    fn next(&mut self) -> Result<&'a str, ParseError> {
        match self.lines.next() {
            Some(line) => {
                self.line += 1;
                Ok(line)
            }
            None => Err(at(self.line + 1, "unexpected end of file")),
        }
    }
    fn read3(&mut self, what: &str) -> Result<Vector, ParseError> {
        let t = tokens::<3>(self.next()?, self.line, |n| {
            format!("{what}: expected 3 floats, got {n}")
        })?;
        vector(&t, self.line)
    }
}
fn tokens<const N: usize>(
    line: &str,
    number: usize,
    error: impl FnOnce(usize) -> String,
) -> Result<[&str; N], ParseError> {
    let mut out = [""; N];
    let mut count = 0;
    for tok in line.split_whitespace() {
        if count < N {
            out[count] = tok;
        }
        count += 1;
    }
    if count == N {
        Ok(out)
    } else {
        Err(at(number, error(count)))
    }
}
fn uint(s: &str, line: usize) -> Result<i32, ParseError> {
    // .NET Integer accepts trailing NUL characters; no group separators.
    s.trim_end_matches('\0')
        .parse::<i32>()
        .ok()
        .filter(|v| *v >= 0)
        .ok_or_else(|| {
            at(
                line,
                format_args!("expected a non-negative integer, got '{s}'"),
            )
        })
}
fn float(s: &str, line: usize) -> Result<f32, ParseError> {
    // Invariant .NET Float|AllowThousands. Commas only in the integer mantissa,
    // after its first digit; group widths are intentionally not validated.
    let token = s.trim_end_matches('\0');
    let normalized;
    let token = if token.contains(',') {
        let mut digit = false;
        let mut integer = true;
        let valid = token.chars().all(|c| match c {
            '0'..='9' => {
                digit = true;
                true
            }
            '.' | 'e' | 'E' => {
                integer = false;
                true
            }
            ',' => integer && digit,
            '+' | '-' => true,
            _ => false,
        });
        if !valid {
            return Err(at(line, format_args!("non-finite float token '{s}'")));
        }
        normalized = token.replace(',', "");
        normalized.as_str()
    } else {
        token
    };
    token
        .parse::<f32>()
        .ok()
        .filter(|v| v.is_finite())
        .ok_or_else(|| at(line, format_args!("non-finite float token '{s}'")))
}
fn vector(s: &[&str], line: usize) -> Result<Vector, ParseError> {
    Ok([float(s[0], line)?, float(s[1], line)?, float(s[2], line)?])
}

/// File.ReadAllText's default UTF-8/BOM detection. Ordinary UTF-8 stays borrowed;
/// UTF-16/32 and invalid byte sequences use replacement decoding, as StreamReader
/// does. BOM removal happens once, so an embedded/second BOM remains data.
pub fn decode_text(raw: &[u8]) -> std::borrow::Cow<'_, str> {
    use std::borrow::Cow;
    let (width, little, skip) = if raw.starts_with(&[0xff, 0xfe, 0, 0]) {
        (4, true, 4)
    } else if raw.starts_with(&[0, 0, 0xfe, 0xff]) {
        (4, false, 4)
    } else if raw.starts_with(&[0xff, 0xfe]) {
        (2, true, 2)
    } else if raw.starts_with(&[0xfe, 0xff]) {
        (2, false, 2)
    } else {
        return String::from_utf8_lossy(raw.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(raw));
    };
    let data = &raw[skip..];
    let mut out = String::new();
    if width == 2 {
        let words = data.chunks_exact(2).map(|c| {
            if little {
                u16::from_le_bytes([c[0], c[1]])
            } else {
                u16::from_be_bytes([c[0], c[1]])
            }
        });
        out.extend(char::decode_utf16(words).map(|v| v.unwrap_or(char::REPLACEMENT_CHARACTER)));
    } else {
        for c in data.chunks_exact(4) {
            let word = if little {
                u32::from_le_bytes([c[0], c[1], c[2], c[3]])
            } else {
                u32::from_be_bytes([c[0], c[1], c[2], c[3]])
            };
            out.push(char::from_u32(word).unwrap_or(char::REPLACEMENT_CHARACTER));
        }
    }
    if !data.len().is_multiple_of(width) {
        out.push(char::REPLACEMENT_CHARACTER);
    }
    Cow::Owned(out)
}
