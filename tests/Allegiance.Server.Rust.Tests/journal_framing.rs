#![forbid(unsafe_code)]

use rs_journal::Journal;
use std::collections::BTreeMap;

const TAPE: &[u8] = include_bytes!("fixtures/synthetic.alj");

fn counts(bytes: &[u8]) -> Result<BTreeMap<u16, usize>, rs_journal::FormatError> {
    let mut counts = BTreeMap::new();
    for record in Journal::parse(bytes)? {
        *counts.entry(record?.kind).or_default() += 1;
    }
    Ok(counts)
}

#[test]
fn synthetic_counts_match_csharp_dump() {
    let expected: BTreeMap<_, _> = include_str!("fixtures/counts.txt")
        .lines()
        .map(|line| {
            let (kind, count) = line.split_once(' ').unwrap();
            (
                u16::from_str_radix(kind, 16).unwrap(),
                count.parse::<usize>().unwrap(),
            )
        })
        .collect();
    assert_eq!(counts(TAPE).unwrap(), expected);
    let journal = Journal::parse(TAPE).unwrap();
    assert_eq!(journal.header.version, 2);
    assert_eq!(journal.header.flags, 1);
    assert_eq!(journal.header.config_digest.len(), 32);
    // Header and payload point directly into the original input allocation.
    let start = TAPE.as_ptr() as usize;
    let end = start + TAPE.len();
    assert!((start..end).contains(&(journal.header.oracle_sha.as_ptr() as usize)));
    for record in journal {
        assert!((start..end).contains(&(record.unwrap().payload.as_ptr() as usize)));
    }
}

#[test]
fn every_truncation_returns_a_value_without_panicking() {
    let header_size = 9 + usize::from(TAPE[8]) + 4 + 32;
    let mut boundaries = vec![header_size];
    let mut end = header_size;
    while end < TAPE.len() {
        let len = u32::from_le_bytes(TAPE[end..end + 4].try_into().unwrap()) as usize;
        end += 6 + len;
        boundaries.push(end);
    }
    for cut in 0..TAPE.len() {
        let result = counts(&TAPE[..cut]);
        assert_eq!(result.is_ok(), boundaries.contains(&cut), "cut={cut}");
    }
}

#[test]
fn invalid_header_and_hostile_lengths_are_errors() {
    let mut bytes = TAPE.to_vec();
    bytes[0] = b'X';
    assert!(counts(&bytes).is_err());
    bytes.copy_from_slice(TAPE);
    bytes[4..6].copy_from_slice(&3_u16.to_le_bytes());
    assert!(counts(&bytes).is_err());
    bytes[4..6].copy_from_slice(&1_u16.to_le_bytes());
    assert!(counts(&bytes).is_ok());
    let digest_pos = 9 + usize::from(TAPE[8]);
    bytes[digest_pos..digest_pos + 4].copy_from_slice(&u32::MAX.to_le_bytes());
    assert!(counts(&bytes).is_err());
    bytes.copy_from_slice(TAPE);
    let record_pos = digest_pos + 4 + 32;
    bytes[record_pos..record_pos + 4].copy_from_slice(&u32::MAX.to_le_bytes());
    assert!(counts(&bytes).is_err());
}

#[test]
fn unknown_kinds_are_opaque_and_stop_ignores_trailing_bytes() {
    let header_size = 9 + usize::from(TAPE[8]) + 4 + 32;
    let mut bytes = TAPE[..header_size].to_vec();
    bytes.extend_from_slice(&[0, 0, 0, 0, 0x34, 0x12]);
    bytes.extend_from_slice(&[8, 0, 0, 0, 0xff, 0]);
    bytes.extend_from_slice(&0_u64.to_le_bytes());
    bytes.extend_from_slice(b"ignored after Stop");
    assert_eq!(
        counts(&bytes).unwrap(),
        BTreeMap::from([(0x1234, 1), (0xff, 1)])
    );
    bytes[header_size + 6] = 7;
    assert!(counts(&bytes).is_err());
}
