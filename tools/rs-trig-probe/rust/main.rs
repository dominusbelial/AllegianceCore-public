// RS-F12 — differential eject-direction probe, Rust arm.
//
// Line-for-line transcription of the two production computations, with the
// per-intermediate bit pattern dumped in the same order as the C# arm
// (`tools/rs-trig-probe/Program.cs`, `Pipeline`):
//
//   * `rules/loss.rs::server_random_direction` (Server.cs:1591-1597,
//     native zlib/vector.cpp:37-49) — the f32 pitch/yaw construction.
//   * `rules/loss.rs::eject_survivor` 1656-1720 (Server.Combat.cs:2721-2736,
//     FedSrv.CPP:11944-12006) — dp/length²/blend/normalise/velocity.
//
// Modes:
//   cases <in.txt> <out.bin> [text] [fixed|old]
//       fixed — the post-fix production shape: the normalise multiply is
//               `1.0f32 / sqrt(l2)` then a component multiply (the .NET
//               `Vector3 operator /(Vector3, float)` behaviour, cited at
//               Server.Combat.cs:2736);
//       old   — the pre-fix production shape: `nx / sq` (true division), which
//               is what RS-F10's tapes used.
//   sincos <out.txt> / sincos-dump <chunk> <out.bin>
//       identical to the C# arm (f32::sin / f32::cos over the reachable yaw
//       bit patterns). `prod`/`old` share it: both call the same libm entry.
//
// The production end-to-end equivalence of this transcription is proven by
// `tools/rs-loss-oracle`'s `ejectloot` tape (the real engine's EJECT bytes are
// compared against the production C# server), and by
// `tools/rs-trig-probe/compare.py`.
const FIELD_COUNT: usize = 28;
const MAX_YAW_BITS: u32 = 0x40C9_0FDC;
const CHUNK_BITS: u32 = 20;

fn fields() -> [&'static str; FIELD_COUNT] {
    [
        "sinPitch", "cosPitch", "yaw", "cosYaw", "sinYaw", "fx", "fy", "fz", "dpx", "dpy", "dpz",
        "length2", "scale", "fNewx", "fNewy", "fNewz", "l2", "sq", "inv", "fpx", "fpy", "fpz",
        "fwdx", "fwdy", "fwdz", "vpx", "vpy", "vpz",
    ]
}

#[derive(Clone, Copy, PartialEq)]
enum Mode {
    Fixed,
    Old,
}

fn pipeline(
    pitch_draw: f64,
    yaw_draw: f64,
    p1: (f32, f32, f32),
    look: (f32, f32, f32),
    velocity: (f32, f32, f32),
    no_look: bool,
    mode: Mode,
) -> [f32; FIELD_COUNT] {
    let mut r = [0.0f32; FIELD_COUNT];
    // server_random_direction (Server.cs:1591-1597).
    let sin_pitch = (pitch_draw * 2.0 - 1.0) as f32;
    let cos_pitch = (1.0f32 - sin_pitch * sin_pitch).sqrt();
    let yaw = (yaw_draw * 2.0 * std::f64::consts::PI) as f32;
    let cos_yaw = yaw.cos();
    let sin_yaw = yaw.sin();
    let mut f = (cos_yaw * cos_pitch, sin_yaw * cos_pitch, sin_pitch);
    r[0] = sin_pitch;
    r[1] = cos_pitch;
    r[2] = yaw;
    r[3] = cos_yaw;
    r[4] = sin_yaw;
    r[5] = f.0;
    r[6] = f.1;
    r[7] = f.2;
    // eject_survivor (Server.Combat.cs:2721-2736).
    let mut forward = f;
    let (dx, dy, dz) = (look.0 - p1.0, look.1 - p1.1, look.2 - p1.2);
    let length2 = dx * dx + dy * dy + dz * dz;
    let scale = 8.0f32 / length2.sqrt();
    let nx = f.0 + dx * scale;
    let ny = f.1 + dy * scale;
    let nz = f.2 + dz * scale;
    let l2 = nx * nx + ny * ny + nz * nz;
    let sq = l2.sqrt();
    let inv = 1.0f32 / sq;
    r[8] = dx;
    r[9] = dy;
    r[10] = dz;
    r[11] = length2;
    r[12] = scale;
    r[13] = nx;
    r[14] = ny;
    r[15] = nz;
    r[16] = l2;
    r[17] = sq;
    r[18] = inv;
    if !no_look && length2 >= 1.0 {
        forward = (dx, dy, dz);
        if l2 > 0.01 {
            f = match mode {
                Mode::Fixed => (nx * inv, ny * inv, nz * inv),
                Mode::Old => (nx / sq, ny / sq, nz / sq),
            };
        }
    }
    r[19] = f.0;
    r[20] = f.1;
    r[21] = f.2;
    r[22] = forward.0;
    r[23] = forward.1;
    r[24] = forward.2;
    r[25] = velocity.0 - f.0 * 100.0;
    r[26] = velocity.1 - f.1 * 100.0;
    r[27] = velocity.2 - f.2 * 100.0;
    r
}

fn f32_of(hex: &str) -> f32 {
    f32::from_bits(u32::from_str_radix(hex, 16).unwrap())
}

fn bits_of(v: f32) -> u32 {
    v.to_bits()
}

fn cases(input: &str, output: &str, text: bool, old: bool) {
    let body = std::fs::read_to_string(input).unwrap();
    let mut records: Vec<u8> = Vec::new();
    let mut txt = String::new();
    let mut n = 0usize;
    for line in body.lines() {
        if line.is_empty() || line.starts_with('#') {
            continue;
        }
        let t: Vec<&str> = line.split_whitespace().collect();
        let pitch = f64::from_bits(u64::from_str_radix(t[0], 16).unwrap());
        let yaw = f64::from_bits(u64::from_str_radix(t[1], 16).unwrap());
        let p1 = (f32_of(t[2]), f32_of(t[3]), f32_of(t[4]));
        let look = (f32_of(t[5]), f32_of(t[6]), f32_of(t[7]));
        let velocity = (f32_of(t[8]), f32_of(t[9]), f32_of(t[10]));
        let no_look = t[11] == "1";
        let r = pipeline(
            pitch,
            yaw,
            p1,
            look,
            velocity,
            no_look,
            if old { Mode::Old } else { Mode::Fixed },
        );
        if text {
            txt.push_str(&format!("case {n}"));
            let names = fields();
            for (k, value) in r.iter().enumerate() {
                txt.push_str(&format!(" {}={:08x}", names[k], bits_of(*value)));
            }
            txt.push('\n');
        } else {
            for value in r.iter() {
                records.extend_from_slice(&bits_of(*value).to_le_bytes());
            }
        }
        n += 1;
    }
    if text {
        std::fs::write(output, txt).unwrap();
    } else {
        std::fs::write(output, &records).unwrap();
        println!("cases={} fields={} bytes={}", n, FIELD_COUNT, records.len());
    }
}

fn fnv1a(mut hash: u64, value: u32) -> u64 {
    for k in 0..4 {
        hash ^= u64::from((value >> (8 * k)) as u8);
        hash = hash.wrapping_mul(1_099_511_628_211);
    }
    hash
}

fn sincos(out: &str) {
    let inputs = u64::from(MAX_YAW_BITS) + 1;
    let chunk = 1u64 << CHUNK_BITS;
    let chunks = inputs.div_ceil(chunk);
    // Single-threaded keeps the receipt simple; the domain is ~2^30 inputs.
    let mut lines = format!(
        "# inputs={inputs} chunks={chunks} chunkbits={CHUNK_BITS} maxbits={MAX_YAW_BITS:08x}\n"
    );
    let started = std::time::Instant::now();
    for c in 0..chunks {
        let lo = c * chunk;
        let hi = (lo + chunk).min(inputs);
        let mut hs = 14_695_981_039_346_656_037u64;
        let mut hc = 14_695_981_039_346_656_037u64;
        for i in lo..hi {
            let x = f32::from_bits(i as u32);
            hs = fnv1a(hs, x.sin().to_bits());
            hc = fnv1a(hc, x.cos().to_bits());
        }
        lines.push_str(&format!(
            "{c} {:08x} {:08x} {hs:016x} {hc:016x}\n",
            lo,
            hi - 1
        ));
    }
    std::fs::write(out, lines).unwrap();
    println!(
        "sincos inputs={inputs} chunks={chunks} elapsed={:.1}s",
        started.elapsed().as_secs_f64()
    );
}

fn sincos_dump(chunk: usize, out: &str) {
    let lo = (chunk as u64) << CHUNK_BITS;
    let hi = (lo + (1 << CHUNK_BITS)).min(u64::from(MAX_YAW_BITS) + 1);
    let mut bytes = Vec::with_capacity(((hi - lo) * 8) as usize);
    for i in lo..hi {
        let x = f32::from_bits(i as u32);
        bytes.extend_from_slice(&x.sin().to_bits().to_le_bytes());
        bytes.extend_from_slice(&x.cos().to_bits().to_le_bytes());
    }
    std::fs::write(out, &bytes).unwrap();
    println!("sincos-dump chunk={chunk} inputs={}", hi - lo);
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    match args.get(1).map(String::as_str) {
        Some("cases") => {
            let text = args.iter().any(|a| a == "text");
            let old = args.iter().any(|a| a == "old");
            cases(&args[2], &args[3], text, old);
        }
        Some("sincos") => sincos(&args[2]),
        Some("sincos-dump") => sincos_dump(args[2].parse().unwrap(), &args[3]),
        _ => {
            eprintln!("usage: rs-trig-probe cases|sincos|sincos-dump ...");
            std::process::exit(2);
        }
    }
}
