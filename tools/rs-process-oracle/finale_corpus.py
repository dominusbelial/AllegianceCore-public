#!/usr/bin/env python3
"""Rebuild the public finale core: original session core plus a flag pedestal."""
import struct
from harness import FIXTURES

def core():
    raw=(FIXTURES/'live/session-flight.igc').read_bytes();offset=8;rows=[]
    while offset<len(raw):
        kind,size=struct.unpack_from('<hi',raw,offset);offset+=6
        row=raw[offset:offset+size];offset+=size;rows.append((kind,row))
    assert offset==len(raw)
    pedestal=bytearray(next(row for kind,row in rows if kind==31))
    # DataStationTypeIGC fixed fields (native Igc/igc.h): retain the genuine
    # dock, append final station type 1 with the flag-pedestal capability.
    struct.pack_into('<h',pedestal,446,1)
    struct.pack_into('<h',pedestal,452,struct.unpack_from('<h',pedestal,452)[0]|0x400)
    rows.append((31,pedestal))
    body=b''.join(struct.pack('<hi',kind,len(row))+row for kind,row in rows)
    return struct.pack('<ii',1,len(body))+body

if __name__=='__main__':
    path=FIXTURES/'live/finale.igc';path.write_bytes(core())
    print('FINALE_SYNTHETIC_CORE_PASS deterministic public station-table copy; no external media')
