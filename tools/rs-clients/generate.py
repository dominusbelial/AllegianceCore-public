#!/usr/bin/env python3
"""Generate V3/V4 wrappers without executing a consumer or connecting to a server."""
from pathlib import Path

HERE = Path(__file__).resolve().parent
SCRIPTS = {
    'hud-classic.py': ('hud', 'Classic', 'Capture the external endpoint through the unchanged Classic HUD receive/model/render pipeline.'),
    'hud-modern.py': ('hud', 'Modern', 'Capture the external endpoint through the unchanged Modern HUD receive/model/render pipeline.'),
    'browser-host.py': ('browser', None, 'Probe the external browser transport companion; real Chromium/lobby acceptance awaits the RS-H69 WS/directory endpoint.'),
    'ws-proof.py': ('ws', None, 'Log on and join through the external WebSocket route with shipped transport and wire codecs.'),
    'reconnect-fault.py': ('reconnect', None, 'Drop the external TCP connection and require the unchanged client to resume the same seat.'),
    'mcp-driver.py': ('mcp', None, 'Translate --server-endpoint to the unchanged persistent MCP bot driver positional host and port.'),
}


def main():
    for name, (kind, style, purpose) in SCRIPTS.items():
        path = HERE / 'v3v4' / name
        path.write_text(f'#!/usr/bin/env python3\n"""{purpose}"""\nfrom run import main\n\nif __name__ == "__main__":\n    raise SystemExit(main({kind!r}, {style!r}))\n')
        path.chmod(0o755)
    print(f'GENERATED {len(SCRIPTS)} V3/V4 scripts; no consumers executed')


if __name__ == '__main__':
    main()
