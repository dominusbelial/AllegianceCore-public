# RS-H29 packet/ACK trace — host to client with loss and reorder

Generated from the independent C# canonical dump; Rust matches every byte.
`deliver packet=N` selects the zero-based successful datagram ordinal.
Packet 1 is initially lost, packet 2 is delivered first and duplicated.
The ACK for packet 2 is lost; the first retry of packet 1 is delayed
until a second retry has been emitted.
Later selective ACKs converge without delivering either frame twice.

| Step | Clock ms | Peer / action | Emitted datagrams | Host flight / RTO ms | Client pending ACKs |
| ---: | ---: | --- | --- | --- | --- |
| 0 | 10000 | host send | — | [] / 300 | [] |
| 1 | 10000 | host tick | #0 host DATA id=1 ACK=[] records=1 | [1] / 300 | [] |
| 2 | 10000 | host send | — | [1] / 300 | [] |
| 3 | 10010 | host tick | #1 host DATA id=2 ACK=[] records=1 | [1, 2] / 300 | [] |
| 4 | 10020 | client deliver packet=1 | — | [1, 2] / 300 | [2] |
| 5 | 10020 | client deliver packet=1 | — | [1, 2] / 300 | [2] |
| 6 | 10040 | client tick | #2 client ACK id=0 ACK=[2] records=0 | [1, 2] / 300 | [] |
| 7 | 10300 | host tick | #3 host DATA id=1 ACK=[] records=1 | [1, 2] / 600 | [] |
| 8 | 10900 | host tick | #4 host DATA id=1 ACK=[] records=1 | [1, 2] / 1200 | [] |
| 9 | 10910 | client deliver packet=3 | — | [1, 2] / 1200 | [1] |
| 10 | 10910 | client deliver packet=4 | — | [1, 2] / 1200 | [1] |
| 11 | 10930 | client tick | #5 client ACK id=0 ACK=[1] records=0 | [1, 2] / 1200 | [] |
| 12 | 10940 | host deliver packet=5 | — | [2] / 1200 | [] |
| 13 | 10940 | host ack packet=9999 | — | [2] / 1200 | [] |
| 14 | 14500 | host tick | #6 host PING id=0 ACK=[] records=0; #7 host DATA id=2 ACK=[] records=1 | [2] / 2400 | [] |
| 15 | 14510 | client deliver packet=7 | — | [2] / 2400 | [2] |
| 16 | 14530 | client tick | #8 client PING id=0 ACK=[2] records=0 | [2] / 2400 | [] |
| 17 | 14540 | host deliver packet=8 | #9 host PONG id=0 ACK=[] records=0 | [] / 2400 | [] |
| 18 | 14541 | client deliver packet=9 | — | [] / 2400 | [] |

Final outstanding flight is empty. Delivered application frames, in order:
`first`, `second`, once each. The complete bytes, receiver state, counter values
and all timer IEEE bits are in `loss-reorder-host.golden.json.gz`.
