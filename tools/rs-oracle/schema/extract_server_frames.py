#!/usr/bin/env python3
"""Extract the RS-H12 real-traffic frames (ids 36-69, both directions).

RS-H13/RS-H14: `--lo`/`--hi` select another fmid range (default 36-69, RS-H12
unchanged), `--schema` (alias `--fixture-schema`) tags the fixture, `--also`
merges extra tapes; record the matching outbound packets with the runner's
`--capture-s2c --s2c-range LO-HI`.

Inputs:
  * a v3 `.alj` tape from the RS-H05b recorder
    (`tools/rs-oracle/runner record`, journal switch `ALLEGIANCE_INBOUND_JOURNAL`)
    — the client->server direction;
  * the `.s2c.json` sidecar the same record run writes with `--capture-s2c`
    (the server->client direction, through the existing P603 `_testSendCapture`
    seam) — framed `FedPacket.Pack` packets kept when any message carries an
    fmid in 36..69.

Output: a small JSON fixture with, for every distinct message in 36..69 in
either direction, the frame bytes plus the provenance (tape header, config,
seed, script, ticks).

Usage: python3 extract_server_frames.py TAPE OUT.json [--config C] [--seed N]
       [--script S]
"""

from __future__ import annotations

import hashlib
import json
import struct
import sys
from pathlib import Path

REC_PACKET = 0x0004
LO, HI = 36, 69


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


def split_messages(body: bytes):
    """Yield (fmid, message) for one framed packet (messages + trailing CRC)."""
    at = 0
    limit = len(body) - 4
    while at + 4 <= limit:
        (cbmsg,) = struct.unpack_from("<H", body, at)
        (fmid,) = struct.unpack_from("<H", body, at + 2)
        if cbmsg == 0 or at + cbmsg > limit:
            break
        yield fmid, body[at:at + cbmsg]
        at += cbmsg


def main(tape: str, out: str, config: str = "tools/rs-oracle/runner/v1/rotation.json",
         seed: int = 74004, script: str = "rotation", lo: int = LO, hi: int = HI,
         schema: str = "rs-h12-server-frames/1", also: list[str] | None = None,
         ranges: list[str] | None = None) -> int:
    frames = []
    seen = set()
    packet_count = 0
    s2c_count = 0
    peers = {}
    ticks = 0
    tapes_meta = []

    # RS-H16 — repeatable `--range LO-HI`: when any is given, the extraction
    # keeps every message whose fmid falls in ANY of the ranges (additive:
    # the single --lo/--hi pair stays the default).
    span_list = []
    for spec in ranges or []:
        parts = spec.split("-")
        if len(parts) != 2:
            raise SystemExit(f"--range wants LO-HI, got '{spec}'")
        span_list.append((int(parts[0]), int(parts[1])))
    if not span_list:
        span_list = [(lo, hi)]

    def wanted(fmid: int) -> bool:
        return any(a <= fmid <= b for a, b in span_list)

    def add(direction: str, peer: int, fmid: int, message: bytes) -> None:
        key = (direction, fmid, message.hex())
        if key in seen:
            return
        seen.add(key)
        frames.append({
            "direction": direction,
            "fmid": fmid,
            "peer": peer,
            "length": len(message),
            "hex": message.hex(),
        })

    for tape_path in [tape] + list(also or []):
        blob = Path(tape_path).read_bytes()
        header, at = read_header(blob)
        sidecar = json.loads(Path(tape_path + ".s2c.json").read_text())
        assert sidecar["schema"] == "rs-h12-s2c/1", "unexpected s2c sidecar"
        tapes_meta.append({
            "format_version": header["format_version"],
            "oracle_sha": header["oracle_sha"],
            "config_digest": header["config_digest"],
            "bytes": len(blob),
            "sha256": hashlib.sha256(blob).hexdigest(),
        })

        # ── client->server: the tape's inbound packet records ──────────────
        for kind, payload in records(blob, at):
            if kind != REC_PACKET:
                continue
            packet_count += 1
            tick, peer, _ordinal, _reservation, _charge, _body_kind, body_len = struct.unpack_from(
                "<QIQBIBI", payload)
            body = payload[30:30 + body_len]
            assert len(body) == body_len, "short packet body"
            ticks = max(ticks, tick)
            for fmid, message in split_messages(body):
                if wanted(fmid):
                    add("c2s", peer, fmid, message)

        # ── server->client: the P603 send-capture sidecar ──────────────────
        s2c_count += len(sidecar["packets"])
        for packet in sidecar["packets"]:
            peers.setdefault(packet["peer"], packet["peer"])
            body = bytes.fromhex(packet["hex"])
            for fmid, message in split_messages(body):
                if wanted(fmid):
                    add("s2c", packet["peer"], fmid, message)

    fixture = {
        "schema": schema,
        "source": "rs-h05b-config-boot-record (inbound journal + P603 _testSendCapture)",
        "recorder": "tools/rs-oracle/runner record --capture-s2c (ALLEGIANCE_INBOUND_JOURNAL)",
        "range": [lo, hi],
        "ranges": [list(span) for span in span_list] if ranges else None,
        "config": config,
        "seed": seed,
        "script": script,
        "ticks": ticks,
        "packets": packet_count,
        "s2c_packets": s2c_count,
        "peers": sorted(peers),
        "tape": tapes_meta[0],
        "frames": sorted(frames, key=lambda f: (f["direction"], f["fmid"], f["hex"])),
    }
    if also:
        fixture["tapes"] = tapes_meta
    Path(out).write_text(json.dumps(fixture, indent=1) + "\n")
    ids = sorted({(f["direction"], f["fmid"]) for f in frames})
    print(f"{len(frames)} distinct frames: {ids}")
    return 0


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tape")
    parser.add_argument("out")
    parser.add_argument("--config", default="tools/rs-oracle/runner/v1/rotation.json")
    parser.add_argument("--seed", type=int, default=74004)
    parser.add_argument("--script", default="rotation")
    parser.add_argument("--lo", type=int, default=LO, help="lowest fmid to keep (inclusive)")
    parser.add_argument("--hi", type=int, default=HI, help="highest fmid to keep (inclusive)")
    parser.add_argument("--schema", "--fixture-schema", dest="schema", default="rs-h12-server-frames/1",
                        help="fixture schema tag")
    parser.add_argument("--also", action="append", default=None,
                        help="an extra tape whose frames are merged (repeatable)")
    parser.add_argument("--range", action="append", default=None, metavar="LO-HI",
                        help="an fmid range to keep (repeatable; overrides --lo/--hi when given)")
    args = parser.parse_args()
    sys.exit(main(args.tape, args.out, args.config, args.seed, args.script,
                 args.lo, args.hi, args.schema, args.also, args.range))