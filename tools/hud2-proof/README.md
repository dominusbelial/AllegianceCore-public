# HUD proof

The original capture/compare/self-test modes are documented by `--help` and
`golden-selftest.sh`. They keep their original synthetic/fixture behavior.
The additive `--server-endpoint` mode captures a received snapshot through the
shipped client model and renderer in Classic or Modern; see
[the shared endpoint contract](../rs-clients/README.md).
