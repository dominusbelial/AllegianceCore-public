//! Minimal JSON writer/reader matching `System.Text.Json`'s wire bytes.
//!
//! The directory payloads are byte contracts (the lobby binds them, and the
//! RS-H32 differential compares them byte for byte), so every string is escaped
//! exactly as `JavaScriptEncoder.Default` escapes it: `"` `\` `&` `'` `+` `<`
//! `>` and `` ` `` become `\uXXXX`, the five short control escapes are `\b`
//! `\t` `\n` `\f` `\r`, other control characters and everything from U+007F up
//! become uppercase `\uXXXX` (surrogate pairs above U+FFFF). The writable
//! surface takes a reused `&mut Vec<u8>`: the reply path never allocates.
//!
//! The reader is a strict, allocation-free scanner for the one small request
//! object the UDP responder accepts (see `discovery::parse_request`).

/// Escape one code point the way the C# default JSON encoder does.
pub fn escape_char(out: &mut Vec<u8>, ch: char) {
    match ch {
        '"' => out.extend_from_slice(b"\\u0022"),
        '\\' => out.extend_from_slice(b"\\\\"),
        '&' => out.extend_from_slice(b"\\u0026"),
        '\'' => out.extend_from_slice(b"\\u0027"),
        '+' => out.extend_from_slice(b"\\u002B"),
        '<' => out.extend_from_slice(b"\\u003C"),
        '>' => out.extend_from_slice(b"\\u003E"),
        '`' => out.extend_from_slice(b"\\u0060"),
        '\u{8}' => out.extend_from_slice(b"\\b"),
        '\t' => out.extend_from_slice(b"\\t"),
        '\n' => out.extend_from_slice(b"\\n"),
        '\u{c}' => out.extend_from_slice(b"\\f"),
        '\r' => out.extend_from_slice(b"\\r"),
        _ => match ch as u32 {
            code @ 0x00..=0x1F => escape_code_point(out, code),
            0x7F..=0xFFFF => escape_code_point(out, ch as u32),
            code @ 0x1_0000.. => {
                let offset = code - 0x1_0000;
                escape_code_point(out, 0xD800 + (offset >> 10));
                escape_code_point(out, 0xDC00 + (offset & 0x3FF));
            }
            _ => {
                let mut buffer = [0u8; 4];
                out.extend_from_slice(ch.encode_utf8(&mut buffer).as_bytes());
            }
        },
    }
}

fn escape_code_point(out: &mut Vec<u8>, code: u32) {
    const HEX: &[u8; 16] = b"0123456789ABCDEF";
    out.extend_from_slice(b"\\u");
    for shift in [12, 8, 4, 0] {
        out.push(HEX[((code >> shift) & 0xF) as usize]);
    }
}

/// Write a complete JSON string member value (`"..."`, escaped).
pub fn write_string(out: &mut Vec<u8>, value: &str) {
    out.push(b'"');
    for ch in value.chars() {
        escape_char(out, ch);
    }
    out.push(b'"');
}

/// Write the content of a JSON string that was itself escaped by the C# encoder
/// (the echoed nonce), decoding escapes and re-escaping each code point.
pub fn write_reencoded_string(out: &mut Vec<u8>, raw: &[u8]) {
    out.push(b'"');
    let mut i = 0;
    while i < raw.len() {
        let byte = raw[i];
        if byte != b'\\' {
            let start = i;
            while i < raw.len() && raw[i] != b'\\' {
                i += 1;
            }
            for ch in String::from_utf8_lossy(&raw[start..i]).chars() {
                escape_char(out, ch);
            }
            continue;
        }
        i += 1;
        let Some(&escape) = raw.get(i) else { break };
        i += 1;
        let ch = match escape {
            b'"' => '"',
            b'\\' => '\\',
            b'/' => '/',
            b'b' => '\u{8}',
            b'f' => '\u{c}',
            b'n' => '\n',
            b'r' => '\r',
            b't' => '\t',
            b'u' => {
                let Some((first, used)) = read_hex4(&raw[i..]) else {
                    return;
                };
                i += used;
                let code = if (0xD800..0xDC00).contains(&first) {
                    // A high surrogate: consume the low surrogate that must follow.
                    if raw.get(i) == Some(&b'\\') && raw.get(i + 1) == Some(&b'u') {
                        let Some((second, used2)) = read_hex4(&raw[i + 2..]) else {
                            return;
                        };
                        i += 2 + used2;
                        0x1_0000 + ((first - 0xD800) << 10) + (second.wrapping_sub(0xDC00) & 0x3FF)
                    } else {
                        0xFFFD
                    }
                } else {
                    first
                };
                char::from_u32(code).unwrap_or('\u{FFFD}')
            }
            _ => '\u{FFFD}',
        };
        escape_char(out, ch);
    }
    out.push(b'"');
}

/// Decode the raw content of a JSON string token into a plain value.
pub fn decode_string(raw: &[u8]) -> String {
    let mut out = String::with_capacity(raw.len());
    let mut i = 0;
    while i < raw.len() {
        if raw[i] != b'\\' {
            let start = i;
            while i < raw.len() && raw[i] != b'\\' {
                i += 1;
            }
            out.push_str(&String::from_utf8_lossy(&raw[start..i]));
            continue;
        }
        i += 1;
        let Some(&escape) = raw.get(i) else { break };
        i += 1;
        let ch = match escape {
            b'"' => '"',
            b'\\' => '\\',
            b'/' => '/',
            b'b' => '\u{8}',
            b'f' => '\u{c}',
            b'n' => '\n',
            b'r' => '\r',
            b't' => '\t',
            b'u' => {
                let Some((first, used)) = read_hex4(&raw[i..]) else {
                    break;
                };
                i += used;
                let code = if (0xD800..0xDC00).contains(&first)
                    && raw.get(i) == Some(&b'\\')
                    && raw.get(i + 1) == Some(&b'u')
                {
                    let Some((second, used2)) = read_hex4(&raw[i + 2..]) else {
                        break;
                    };
                    i += 2 + used2;
                    0x1_0000 + ((first - 0xD800) << 10) + (second.wrapping_sub(0xDC00) & 0x3FF)
                } else {
                    first
                };
                char::from_u32(code).unwrap_or('\u{FFFD}')
            }
            _ => '\u{FFFD}',
        };
        out.push(ch);
    }
    out
}

/// Read four hex digits; returns the value and the digits consumed.
fn read_hex4(bytes: &[u8]) -> Option<(u32, usize)> {
    let mut value = 0u32;
    for (index, &byte) in bytes.iter().take(4).enumerate() {
        let digit = match byte {
            b'0'..=b'9' => (byte - b'0') as u32,
            b'a'..=b'f' => (byte - b'a' + 10) as u32,
            b'A'..=b'F' => (byte - b'A' + 10) as u32,
            _ => return None,
        };
        value = (value << 4) | digit;
        if index == 3 {
            return Some((value, 4));
        }
    }
    None
}

/// Write a signed integer without allocating (the reply path is allocation-free).
pub fn write_i64(out: &mut Vec<u8>, value: i64) {
    if value == 0 {
        out.push(b'0');
        return;
    }
    if value < 0 {
        out.push(b'-');
    }
    write_u64(out, value.unsigned_abs());
}

pub fn write_u64(out: &mut Vec<u8>, value: u64) {
    let mut buffer = [0u8; 20];
    let mut length = 0;
    let mut rest = value;
    if rest == 0 {
        out.push(b'0');
        return;
    }
    while rest > 0 {
        buffer[length] = b'0' + (rest % 10) as u8;
        rest /= 10;
        length += 1;
    }
    for index in (0..length).rev() {
        out.push(buffer[index]);
    }
}

pub fn write_bool(out: &mut Vec<u8>, value: bool) {
    out.extend_from_slice(if value { b"true" } else { b"false" });
}

pub fn write_null(out: &mut Vec<u8>) {
    out.extend_from_slice(b"null");
}

/// Write a member key (`"key":`).
pub fn write_key(out: &mut Vec<u8>, key: &str) {
    write_string(out, key);
    out.push(b':');
}

/// Write a member key and open a string value (`"key":"value"`).
pub fn write_field(out: &mut Vec<u8>, key: &str, value: &str) {
    write_key(out, key);
    write_string(out, value);
}

/// Write a member key with an optional string (`null` when absent).
pub fn write_opt_string(out: &mut Vec<u8>, key: &str, value: Option<&str>) {
    write_key(out, key);
    match value {
        Some(text) => write_string(out, text),
        None => write_null(out),
    }
}

/// A strict allocation-free JSON scanner over a UTF-8 request datagram.
pub struct Scanner<'a> {
    bytes: &'a [u8],
    pos: usize,
}

impl<'a> Scanner<'a> {
    pub fn new(bytes: &'a [u8]) -> Self {
        Self { bytes, pos: 0 }
    }

    fn peek(&mut self) -> Option<u8> {
        let byte = *self.bytes.get(self.pos)?;
        self.pos += 1;
        Some(byte)
    }

    fn skip_whitespace(&mut self) {
        while matches!(self.bytes.get(self.pos), Some(b' ' | b'\t' | b'\n' | b'\r')) {
            self.pos += 1;
        }
    }

    /// Open the root object.
    pub fn begin_object(&mut self) -> Option<()> {
        self.skip_whitespace();
        if self.peek()? != b'{' {
            return None;
        }
        Some(())
    }

    /// Read the next member name (or `None` at the closing brace).
    pub fn next_member(&mut self) -> Option<Option<Member>> {
        self.skip_whitespace();
        match self.bytes.get(self.pos)? {
            b'}' => {
                self.pos += 1;
                Some(None)
            }
            b'"' => {
                let span = self.string_span()?;
                self.skip_whitespace();
                if self.peek()? != b':' {
                    return None;
                }
                Some(Some(Member { span }))
            }
            _ => None,
        }
    }

    /// Consume the comma after a member value; `false` means end of object.
    pub fn end_member(&mut self) -> Option<bool> {
        self.skip_whitespace();
        match self.bytes.get(self.pos)? {
            b',' => {
                self.pos += 1;
                Some(true)
            }
            b'}' => {
                self.pos += 1;
                Some(false)
            }
            _ => None,
        }
    }

    /// Validate that nothing but whitespace follows the root value.
    pub fn end_document(&mut self) -> Option<()> {
        self.skip_whitespace();
        if self.pos == self.bytes.len() {
            Some(())
        } else {
            None
        }
    }

    /// Read a JSON string token and return the span of its raw content.
    pub fn string_span(&mut self) -> Option<(usize, usize)> {
        if self.peek()? != b'"' {
            return None;
        }
        let start = self.pos;
        loop {
            match self.peek()? {
                b'"' => return Some((start, self.pos - 1)),
                b'\\' => {
                    let escape = self.peek()?;
                    match escape {
                        b'"' | b'\\' | b'/' | b'b' | b'f' | b'n' | b'r' | b't' => {}
                        b'u' => {
                            let (_, used) = read_hex4(&self.bytes[self.pos..])?;
                            self.pos += used;
                        }
                        _ => return None,
                    }
                }
                0x00..=0x1F => return None,
                _ => {}
            }
        }
    }

    /// Require the next value to be a string; returns its raw content span.
    pub fn expect_string(&mut self) -> Option<(usize, usize)> {
        self.skip_whitespace();
        self.string_span()
    }

    /// Require the next value to be an integer and return it.
    pub fn expect_i64(&mut self) -> Option<i64> {
        self.skip_whitespace();
        let start = self.pos;
        if self.bytes.get(self.pos) == Some(&b'-') {
            self.pos += 1;
        }
        let digits_start = self.pos;
        while matches!(self.bytes.get(self.pos), Some(b'0'..=b'9')) {
            self.pos += 1;
        }
        if self.pos == digits_start || self.pos - start > 19 {
            return None;
        }
        let text = std::str::from_utf8(&self.bytes[start..self.pos]).ok()?;
        text.parse::<i64>().ok()
    }

    /// Skip one complete JSON value (used for members this model does not bind).
    pub fn skip_value(&mut self) -> Option<()> {
        self.skip_whitespace();
        match self.bytes.get(self.pos)? {
            b'"' => {
                self.string_span()?;
                Some(())
            }
            b'{' => {
                self.pos += 1;
                self.skip_whitespace();
                if self.bytes.get(self.pos) == Some(&b'}') {
                    self.pos += 1;
                    return Some(());
                }
                loop {
                    self.next_member()?.map(|_| ())?;
                    self.skip_value()?;
                    if !self.end_member()? {
                        return Some(());
                    }
                }
            }
            b'[' => {
                self.pos += 1;
                self.skip_whitespace();
                if self.bytes.get(self.pos) == Some(&b']') {
                    self.pos += 1;
                    return Some(());
                }
                loop {
                    self.skip_value()?;
                    self.skip_whitespace();
                    match self.bytes.get(self.pos)? {
                        b',' => self.pos += 1,
                        b']' => {
                            self.pos += 1;
                            return Some(());
                        }
                        _ => return None,
                    }
                }
            }
            b't' => self.literal(b"true"),
            b'f' => self.literal(b"false"),
            b'n' => self.literal(b"null"),
            _ => self.expect_i64().map(|_| ()),
        }
    }

    fn literal(&mut self, text: &[u8]) -> Option<()> {
        if self.bytes.len() - self.pos >= text.len()
            && &self.bytes[self.pos..self.pos + text.len()] == text
        {
            self.pos += text.len();
            Some(())
        } else {
            None
        }
    }
}

pub struct Member {
    pub span: (usize, usize),
}

impl Member {
    /// Does this member name equal `name`, case-insensitively (the C# contract
    /// is `PropertyNameCaseInsensitive = true`)?
    pub fn is(&self, bytes: &[u8], name: &str) -> bool {
        let raw = &bytes[self.span.0..self.span.1];
        if raw.len() != name.len() || raw.contains(&b'\\') {
            return false;
        }
        raw.eq_ignore_ascii_case(name.as_bytes())
    }
}
