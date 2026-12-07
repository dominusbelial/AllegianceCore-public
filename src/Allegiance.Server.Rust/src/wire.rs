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
//! [`export`] is `FM_S_EXPORT` (26, RS-H11): the envelope and its eight object
//! subtypes (`OT_ship`/`OT_station`/`OT_mine`/`OT_probe`/`OT_asteroid`/`OT_warp`/
//! `OT_buildingEffect`/`OT_cluster`) with the C# clients' `objecttype` dispatch.
//! [`messages_001_035`] is the RS-H10 sheet (ids 1–35 except 26) and
//! [`messages_036_069`] the RS-H12 sheet (ids 36–69), [`messages_070_112`]
//! the RS-H13 sheet (ids 70–112). [`messages_113_166`]
//! is the RS-H14 sheet (ids 113–166, incl. the MISSIONPARAMS typed view of
//! the MISSIONDEF embedded block). [`messages_167_200`] is the RS-H15 sheet
//! (ids 167–200; HEAVY_SHIPS_UPDATE (176) is the RS-H09 [`compact`]
//! declaration, reused). [`extensions`] is the RS-H16 sheet: the 21 port-only
//! extension ids (204–208, 211, 213–218, 220, 221, 853, 991–996). Later
//! sessions add the remaining per-ID declarations.

pub mod compact;
pub mod export;
pub mod extensions;
pub mod frame;
pub mod messages;
pub mod messages_001_035;
pub mod messages_036_069;
pub mod messages_070_112;
pub mod messages_113_166;
pub mod messages_167_200;
pub mod schema;
