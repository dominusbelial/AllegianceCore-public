//! RS-H59 — compact JSON emission for the strategy receipts and the core
//! identity fingerprint. System.Text.Json defaults are the oracle: compact,
//! declared property order, `.NET` shortest round-trip numbers, the default
//! JavaScriptEncoder escapes (`'` -> `\u0027`) and camelCase where the receipt
//! context asks for it. Diagnostic-only: no per-tick path builds a document.
use base64::Engine as _;
use std::fmt::Write as _;

/// C# `Convert.ToHexString`-style escape set from the default
/// `JavaScriptEncoder` (same as `data::canonical`).
pub fn escape(value: &str) -> String {
    let mut out = String::with_capacity(value.len() + 2);
    out.push('"');
    for ch in value.chars() {
        match ch {
            '\\' => out.push_str("\\\\"),
            '\u{8}' => out.push_str("\\b"),
            '\t' => out.push_str("\\t"),
            '\n' => out.push_str("\\n"),
            '\u{c}' => out.push_str("\\f"),
            '\r' => out.push_str("\\r"),
            ' '..='~' if !matches!(ch, '"' | '\'' | '&' | '+' | '<' | '>' | '`') => out.push(ch),
            _ => {
                let mut units = [0; 2];
                for unit in ch.encode_utf16(&mut units) {
                    write!(out, "\\u{unit:04X}").expect("String write");
                }
            }
        }
    }
    out.push('"');
    out
}

/// `System.Text.Json` number style: shortest round-trip digits, plain decimal
/// unless the decimal exponent is below -4 or at/above the type's switch
/// (double 17, single 9), then `1.5E+09` / `1E-05` with at least two exponent
/// digits.
fn number(shortest: &str, switch: i32) -> String {
    let (sign, body) = match shortest.strip_prefix('-') {
        Some(rest) => ("-", rest),
        None => ("", shortest),
    };
    let (mantissa, exp) = body.split_once('e').expect("LowerExp form");
    let exp: i32 = exp.parse().expect("LowerExp exponent");
    let digits: String = mantissa.chars().filter(|c| *c != '.').collect();
    let digits = digits.trim_end_matches('0');
    let digits = if digits.is_empty() { "0" } else { digits };
    let mut out = String::with_capacity(24);
    out.push_str(sign);
    if exp < -4 || exp >= switch {
        out.push(digits.chars().next().expect("digits"));
        if digits.len() > 1 {
            out.push('.');
            out.push_str(&digits[1..]);
        }
        out.push('E');
        out.push(if exp < 0 { '-' } else { '+' });
        let magnitude = exp.abs();
        if magnitude < 10 {
            out.push('0');
        }
        write!(out, "{magnitude}").expect("String write");
    } else if exp >= 0 {
        let whole = exp as usize + 1;
        if digits.len() <= whole {
            out.push_str(digits);
            for _ in digits.len()..whole {
                out.push('0');
            }
        } else {
            out.push_str(&digits[..whole]);
            out.push('.');
            out.push_str(&digits[whole..]);
        }
    } else {
        out.push_str("0.");
        for _ in 1..-exp {
            out.push('0');
        }
        out.push_str(digits);
    }
    out
}

pub fn f64_text(v: f64) -> String {
    if v.is_nan() {
        return "NaN".into();
    }
    if v.is_infinite() {
        return if v < 0.0 {
            "-Infinity".into()
        } else {
            "Infinity".into()
        };
    }
    if v == 0.0 {
        return if v.is_sign_negative() {
            "-0".into()
        } else {
            "0".into()
        };
    }
    number(&format!("{v:e}"), 17)
}
pub fn f32_text(v: f32) -> String {
    if v.is_nan() {
        return "NaN".into();
    }
    if v.is_infinite() {
        return if v < 0.0 {
            "-Infinity".into()
        } else {
            "Infinity".into()
        };
    }
    if v == 0.0 {
        return if v.is_sign_negative() {
            "-0".into()
        } else {
            "0".into()
        };
    }
    number(&format!("{v:e}"), 9)
}
pub fn bytes_text(bytes: &[u8]) -> String {
    escape(&base64::engine::general_purpose::STANDARD.encode(bytes))
}

/// `{"a":1,"b":"x"}` from already-serialized field values.
pub fn object(fields: &[(&str, String)]) -> String {
    let mut out = String::with_capacity(32 + fields.len() * 16);
    out.push('{');
    for (i, (name, value)) in fields.iter().enumerate() {
        if i != 0 {
            out.push(',');
        }
        out.push_str(&escape(name));
        out.push(':');
        out.push_str(value);
    }
    out.push('}');
    out
}
pub fn array(values: &[String]) -> String {
    let mut out = String::with_capacity(2 + values.len() * 16);
    out.push('[');
    for (i, value) in values.iter().enumerate() {
        if i != 0 {
            out.push(',');
        }
        out.push_str(value);
    }
    out.push(']');
    out
}
pub fn bool_text(v: bool) -> String {
    if v { "true".into() } else { "false".into() }
}
