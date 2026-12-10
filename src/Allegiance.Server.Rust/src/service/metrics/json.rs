//! Ordered JSON receipts with the existing System.Text.Json string escaper.
use crate::service::directory::json::write_string;
use std::io::Write as _;

/// An ordered value tree is used instead of serde_json::Map (key-sorted).
/// Array order and property order are part of the telemetry byte contract.
#[derive(Clone, Debug)]
pub enum Value {
    Null,
    Bool(bool),
    Int(i64),
    UInt(u64),
    Float(f64),
    Single(f32),
    String(String),
    Array(Vec<Value>),
    Object(Vec<(String, Value)>),
}
impl Value {
    pub fn write(&self, out: &mut Vec<u8>) {
        match self {
            Self::Null => out.extend_from_slice(b"null"),
            Self::Bool(v) => out.extend_from_slice(if *v { b"true" } else { b"false" }),
            Self::Int(v) => write!(out, "{v}").expect("vec"),
            Self::UInt(v) => write!(out, "{v}").expect("vec"),
            Self::Float(v) => out.extend_from_slice(float(*v).as_bytes()),
            Self::Single(v) => out.extend_from_slice(single(*v).as_bytes()),
            Self::String(v) => write_string(out, v),
            Self::Array(values) => {
                out.push(b'[');
                for (i, v) in values.iter().enumerate() {
                    if i > 0 {
                        out.push(b',');
                    }
                    v.write(out);
                }
                out.push(b']');
            }
            Self::Object(values) => {
                out.push(b'{');
                for (i, (k, v)) in values.iter().enumerate() {
                    if i > 0 {
                        out.push(b',');
                    }
                    write_string(out, k);
                    out.push(b':');
                    v.write(out);
                }
                out.push(b'}');
            }
        }
    }
    pub fn text(&self) -> String {
        let mut bytes = Vec::new();
        self.write(&mut bytes);
        String::from_utf8(bytes).expect("json utf8")
    }
}
impl From<&str> for Value {
    fn from(v: &str) -> Self {
        Self::String(v.into())
    }
}
impl From<i16> for Value {
    fn from(v: i16) -> Self {
        Self::Int(v as i64)
    }
}
impl From<i64> for Value {
    fn from(v: i64) -> Self {
        Self::Int(v)
    }
}
impl From<f64> for Value {
    fn from(v: f64) -> Self {
        Self::Float(v)
    }
}

fn exponent(text: String) -> String {
    if let Some((mantissa, exp)) = text.split_once('e') {
        let e: i32 = exp.parse().expect("exponent");
        format!("{mantissa}E{:+03}", e)
    } else {
        text
    }
}
/// Default STJ uses round-trip significant digits, uppercase E and a signed
/// two-digit exponent. JSON cannot represent NaN/Infinity (same refusal).
pub fn float(value: f64) -> String {
    assert!(value.is_finite(), "non-finite JSON number");
    if value == 0. {
        return if value.is_sign_negative() { "-0" } else { "0" }.into();
    }
    let text = if value.abs() < 1e-4 || value.abs() >= 1e17 {
        format!("{value:e}")
    } else {
        value.to_string()
    };
    exponent(text)
}
pub fn single(value: f32) -> String {
    assert!(value.is_finite(), "non-finite JSON number");
    if value == 0. {
        return if value.is_sign_negative() { "-0" } else { "0" }.into();
    }
    exponent(if value.abs() < 1e-4 || value.abs() >= 1e9 {
        format!("{value:e}")
    } else {
        value.to_string()
    })
}

/// DateTimeOffset UTC JSON token with all seven 100ns digits available. Dates
/// are written directly by STJ, so their '+' is not string-escaped as \u002B.
pub fn utc_ticks(ticks: i64) -> String {
    let seconds = ticks.div_euclid(10_000_000);
    let fraction = ticks.rem_euclid(10_000_000);
    let mut bytes = Vec::new();
    crate::service::results::playlog::Time {
        millis: seconds * 1000,
    }
    .write_json(&mut bytes);
    let mut text = String::from_utf8(bytes).expect("date");
    if fraction != 0 {
        let mut digits = format!("{fraction:07}");
        while digits.ends_with('0') {
            digits.pop();
        }
        let at = text.len() - 7;
        text.insert_str(at, &format!(".{digits}"));
    }
    text
}
