# Browser proof host

The original invocation is `p1051-browser-host ARTWORK PUBLISHED_WWWROOT SCRATCH`
with the options in `BattleOptions.cs`; it owns the C# server, actual lobby,
identity and local HTTPS proxy. The external opt-in transport companion and
optional real directory check (`--lobby-url`) are documented in
[the shared endpoint contract](../rs-clients/README.md). It does not claim a
Chromium run or create a listing for an endpoint that has not registered.
