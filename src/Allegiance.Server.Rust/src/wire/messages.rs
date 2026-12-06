//! The three RS-H08 schema proofs, one per wire shape, declared with
//! [`crate::schema!`]:
//!
//! | message | id | shape |
//! | --- | --- | --- |
//! | [`Ping`] (PING) | 35 | fixed scalars, no padding, no tail |
//! | [`SideAttributeChange`] (SIDE_ATTRIBUTE_CHANGE) | 76 | 2-byte alignment pad + fixed `float[25]` array |
//! | [`SetBriefingText`] (SET_BRIEFING_TEXT) | 9 | `IB`/`CB` variable-length `CB_ZTS` tail |
//!
//! Each declaration cites the C# codec it mirrors and the native message it
//! comes from. The remaining per-ID declarations are RS-H10+.

use crate::schema;

schema! {
    /// `FM_CS_PING` (id 35, `Messages.h:280-284`), C#
    /// `src/Allegiance.Core/Wire/Ping.cs:52-80`. `Time` is a uint32 ms
    /// accumulator and `FMGuaranteed` a plain 4-byte enum
    /// (`messagecore.h:299-303`), so the layout is the header plus three
    /// 4-byte fields, 16 bytes, no padding and no tail.
    pub message Ping as "PING" {
        fmid = 35;
        size = 16;
        fields {
            u32 time_client @ 4,
            u32 time_server @ 8,
            i32 fmg @ 12,
        }
        pads {}
    }
}

schema! {
    /// `FM_S_SIDE_ATTRIBUTE_CHANGE` (id 76, `src/Inc/Messages.h:566-570`), C#
    /// `src/Allegiance.Core/Wire/SideAttributeChange.cs:58-92`.
    /// `SideID` is a short (`igc.h:491,477`) followed by two alignment pad
    /// bytes so the 25-float `GlobalAttributeSet` (`c_gaMax = 25`,
    /// `igc.h:915,948`) starts 4-aligned at offset 8: 4 + 2 + 2 + 100 = 108.
    pub message SideAttributeChange as "SIDE_ATTRIBUTE_CHANGE" {
        fmid = 76;
        size = 108;
        fields {
            i16 side_id @ 4,
            f32x(25) gas_attributes @ 8,
        }
        pads {
            2 @ 6,
        }
    }
}

schema! {
    /// `FM_S_SET_BRIEFING_TEXT` (id 9, `src/Inc/Messages.h`): one `FM_VAR_ITEM`
    /// then a `bool`, packed with no alignment pad (the BuyLoadoutAck P28
    /// convention). C# `src/Allegiance.Core/Wire/SetBriefingText.cs:73-111`
    /// writes the 9-byte fixed region, appends the `CB_ZTS` blob at offset 9
    /// and patches `ibText`/`cbText`; the native builder is `PFedMsgCreate`
    /// (`_Utility/Messages.cpp:358-438`) and the caller is
    /// `FedSrv/fsmission.cpp:722-732`.
    pub message SetBriefingText as "SET_BRIEFING_TEXT" {
        fmid = 9;
        size = 9;
        fields {
            bool f_generate_civ_briefing @ 8,
        }
        pads {}
        var {
            zts text @ 4,
        }
    }
}

impl SideAttributeChange {
    /// `GlobalAttributeSet` element count (`c_gaMax = 25`, `src/Igc/igc.h:915`),
    /// the declared `f32x(25)` array width.
    pub const GAS_COUNT: usize = 25;
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::wire::schema::{Kind, SchemaError, layout_covers};

    schema! {
        /// Engine-only synthetic layout (NOT a wire message): exercises the field
        /// arms the three proofs do not reach — `bytes(N)`, `f64`, `u64`, `i8` and
        /// two pads. 0..4 header, 4..12 u64, 12..20 f64, 20 i8, 21 pad, 22..26
        /// bytes(4), 26 pad = 27 bytes.
        pub message EngineProbe as "ENGINE_PROBE" {
            fmid = 0;
            size = 27;
            fields {
                u64 stamp @ 4,
                f64 fraction @ 12,
                i8 code @ 20,
                bytes(4) tag @ 22,
            }
            pads {
                1 @ 21,
                1 @ 26,
            }
        }
    }

    #[test]
    fn every_proof_layout_covers_its_fixed_region_exactly_once() {
        for (size, fields) in [
            (Ping::FIXED_SIZE, Ping::FIELDS),
            (SideAttributeChange::FIXED_SIZE, SideAttributeChange::FIELDS),
            (SetBriefingText::FIXED_SIZE, SetBriefingText::FIELDS),
            (EngineProbe::FIXED_SIZE, EngineProbe::FIELDS),
        ] {
            layout_covers(size, fields).unwrap();
        }
    }

    #[test]
    fn engine_probe_round_trips_and_declares_its_shapes() {
        assert!(layout_covers(EngineProbe::FIXED_SIZE, EngineProbe::FIELDS).is_ok());
        let probe = EngineProbe {
            stamp: 0x0102_0304_0506_0708,
            fraction: -0.5,
            tag: *b"ABCD",
            code: -3,
        };
        let mut buf = [0xAAu8; EngineProbe::FIXED_SIZE];
        let len = probe.encode(&mut buf).unwrap();
        assert_eq!(len, EngineProbe::FIXED_SIZE);
        assert_eq!(&buf[20..21], &[0xFDu8]); // i8 -3
        assert_eq!(buf[21], 0); // declared pad is zeroed, never left at 0xAA
        assert_eq!(&buf[22..26], b"ABCD");
        assert_eq!(buf[26], 0); // second declared pad
        let back = EngineProbe::decode(&buf).unwrap();
        assert_eq!(back, probe);
        assert_eq!(back.fraction.to_bits(), (-0.5f64).to_bits());
        assert!(!EngineProbe::FIELDS.iter().any(|f| f.kind == Kind::F32Array));
        assert!(EngineProbe::FIELDS.iter().any(|f| f.kind == Kind::Bytes));
        assert!(EngineProbe::FIELDS.iter().any(|f| f.kind == Kind::Pad));
    }

    #[test]
    fn engine_probe_refuses_wrong_id_length_and_short_buffer() {
        let buf = [0u8; EngineProbe::FIXED_SIZE];
        assert_eq!(
            EngineProbe::decode(&buf).unwrap_err().message(),
            "cbmsg=0 != buffer length 27"
        );
        let mut wrong_id = buf;
        wrong_id[2] = 35;
        assert_eq!(
            EngineProbe::decode(&wrong_id).unwrap_err().message(),
            "expected ENGINE_PROBE fmid=0, got 35"
        );
        let mut wrong_count = buf;
        wrong_count[0] = 5;
        assert_eq!(
            EngineProbe::decode(&wrong_count).unwrap_err().message(),
            "cbmsg=5 != buffer length 27"
        );
        let one_short = [0u8; EngineProbe::FIXED_SIZE - 1];
        let error = EngineProbe::decode(&one_short).unwrap_err();
        assert_eq!(error.class(), "System.ArgumentException");
        assert_eq!(error.message(), "ENGINE_PROBE needs >= 27 bytes, got 26");
        let mut tiny = [0u8; 4];
        assert_eq!(
            probe_default().encode(&mut tiny).unwrap_err(),
            SchemaError::BufferTooSmall { need: 27, have: 4 }
        );
    }

    fn probe_default() -> EngineProbe {
        EngineProbe {
            stamp: 0,
            fraction: 0.0,
            tag: [0; 4],
            code: 0,
        }
    }
}
