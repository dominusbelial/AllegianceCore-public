#!/usr/bin/env python3
"""Extract the RS-H10 client→server frames from a recorded inbound journal.

Input: a v3 `.alj` tape from the RS-H05b recorder
(`tools/rs-oracle/runner record`, journal switch `ALLEGIANCE_INBOUND_JOURNAL`).
Output: a small JSON fixture with, for every accepted inbound packet, each
message whose fmid is in 1..35 except 26, plus the provenance (tape header).

Usage: python3 extract_client_frames.py TAPE OUT.json
"""

from __future__ import annotations

import hashlib
import json
import struct
import sys
from pathlib import Path

REC_PACKET = 0x0004
REC_PEER_JOIN = 0x0001


def read_header(blob: bytes) -> tuple[dict, int]:
    assert blob[:4] == b"ALJ1", "not an ALJ tape"
    version, flags = struct.unpack_from("<HH", blob, 4)
    at = 8
    sha_len = blob[at]
    at += 1
    oracle = blob[at:at + sha_len].decode()
    at += sha_len
    (digest_len,) = struct.unpack_from("<I", blob, at)
    at += 4
    digest = blob[at:at + digest_len]
    at += digest_len
    return {
        "magic": "ALJ1",
        "format_version": version,
        "flags": flags,
        "oracle_sha": oracle,
        "config_digest": digest.hex(),
        "header_bytes": at,
    }, at


def records(blob: bytes, at: int):
    while at + 6 <= len(blob):
        (length,) = struct.unpack_from("<I", blob, at)
        (kind,) = struct.unpack_from("<H", blob, at + 4)
        payload = blob[at + 6:at + 6 + length]
        yield kind, payload
        at += 6 + length


def main(tape: str, out: str, config: str = "tools/rs-oracle/runner/v1/tie.json",
         seed: int = 74001, script: str = "tie") -> int:
    blob = Path(tape).read_bytes()
    header, at = read_header(blob)
    frames = []
    peers = {}
    ticks = 0
    seen = set()
    packet_count = 0
    for kind, payload in records(blob, at):
        if kind == REC_PEER_JOIN:
            tick, peer, ordinal, transport = struct.unpack_from("<QIQB", payload)
            name_len = struct.unpack_from("<H", payload, 21)[0]
            source_len_at = 23 + name_len
            source_len = struct.unpack_from("<H", payload, source_len_at)[0]
            name = payload[23:23 + name_len].decode(errors="replace")
            peers[peer] = {"transport": transport, "name": name}
            continue
        if kind != REC_PACKET:
            continue
        packet_count += 1
        tick, peer, ordinal, reservation, charge, body_kind, body_len = struct.unpack_from(
            "<QIQBIBI", payload)
        body = payload[30:30 + body_len]
        assert len(body) == body_len, "short packet body"
        ticks = max(ticks, tick)
        # A framed packet: messages then the 4-byte CRC.
        at_msg = 0
        while at_msg + 4 <= len(body) - 4:
            (cbmsg,) = struct.unpack_from("<H", body, at_msg)
            (fmid,) = struct.unpack_from("<H", body, at_msg + 2)
            if cbmsg == 0 or at_msg + cbmsg > len(body):
                break
            message = body[at_msg:at_msg + cbmsg]
            at_msg += cbmsg
            if 1 <= fmid <= 35 and fmid != 26:
                key = (fmid, message.hex())
                if key in seen:
                    continue
                seen.add(key)
                frames.append({
                    "fmid": fmid,
                    "tick": tick,
                    "peer": peer,
                    "ordinal": ordinal,
                    "length": cbmsg,
                    "hex": message.hex(),
                })
    fixture = {
        "schema": "rs-h10-client-frames/1",
        "source": "rs-h05b-config-boot-inbound-journal",
        "recorder": "tools/rs-oracle/runner record (ALLEGIANCE_INBOUND_JOURNAL)",
        "config": config,
        "seed": seed,
        "script": script,
        "ticks": ticks,
        "packets": packet_count,
        "peers": sorted(peers.values(), key=lambda p: p["name"]),
        "tape": {
            "format_version": header["format_version"],
            "oracle_sha": header["oracle_sha"],
            "config_digest": header["config_digest"],
            "bytes": len(blob),
            "sha256": hashlib.sha256(blob).hexdigest(),
        },
        "frames": sorted(frames, key=lambda f: (f["fmid"], f["hex"])),
    }
    Path(out).write_text(json.dumps(fixture, indent=1) + "\n")
    print(f"{len(frames)} distinct client frames, fmid {sorted({f['fmid'] for f in frames})}")
    return 0


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tape")
    parser.add_argument("out")
    parser.add_argument("--config", default="tools/rs-oracle/runner/v1/tie.json")
    parser.add_argument("--seed", type=int, default=74001)
    parser.add_argument("--script", default="tie")
    args = parser.parse_args()
    sys.exit(main(args.tape, args.out, args.config, args.seed, args.script))
