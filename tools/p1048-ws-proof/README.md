# WebSocket proof

The original invocation is `p1048-ws-proof SERVER_BINARY ARTWORK SCRATCH`; it owns
a C# server process and checks canonical authenticated logon, join, ping and
ticket replay refusal. `--embedded ARTWORK` checks embedded startup separately.
The additive `--server-endpoint` mode uses an already running endpoint; see
[the shared endpoint contract](../rs-clients/README.md).
