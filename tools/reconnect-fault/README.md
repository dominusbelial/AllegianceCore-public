# Reconnect fault proof

The original invocation is `reconnect-fault --bots 12 --grace 5 --rounds 2`; it
owns a C# showcase and kills the clients' proxied sockets. The additive
`--server-endpoint tcp://HOST:PORT` mode applies the same-seat fault check to an
external server; see [the shared endpoint contract](../rs-clients/README.md).
