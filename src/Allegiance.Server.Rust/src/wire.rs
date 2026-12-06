//! Checked wire framing and schema codecs (RS-H08+).
//!
//! [`frame`] is the packet framing and FedMsg CRC of
//! `src/Allegiance.Core/Wire/FedPacket.cs`, `FedMsgCrc.cs` and
//! `FedMessageHeader.cs` (native `_Utility/Messages.cpp:529-537`, `451-471`,
//! `_Utility/CRC.cpp:162-176`): header layout, per-message `cbmsg`/`fmid`,
//! multi-message packets, bounded iteration, the C# zero-id mapping and every
//! C# refusal shape, with the same exception class and message.
//!
//! [`schema`] is the declarative checked-field engine (`schema!`) and
//! [`messages`] the three proofs (PING 35, SIDE_ATTRIBUTE_CHANGE 76,
//! SET_BRIEFING_TEXT 9). [`compact`] holds the quantized ship-update field
//! kinds (RS-H09) — percentages, controls, turn rates, compact velocity,
//! orientation, viewer-relative time/position deltas and ship fractions — the
//! embedded records they compose and `FM_S_HEAVY_SHIPS_UPDATE` (176).
//! Later sessions add the remaining per-ID declarations.

pub mod compact;
pub mod frame;
pub mod messages;
pub mod messages_001_035;
pub mod schema;
