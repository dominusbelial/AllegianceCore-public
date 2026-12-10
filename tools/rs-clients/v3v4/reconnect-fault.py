#!/usr/bin/env python3
"""Drop the external TCP connection and require the unchanged client to resume the same seat."""
from run import main

if __name__ == "__main__":
    raise SystemExit(main('reconnect', None))
