#!/usr/bin/env python3
"""Check the original C# browser host and its real directory, without running Chromium/V3/V4."""
import argparse
import fcntl
import json
import os
from pathlib import Path
import socket
import subprocess
import time

from launch import ROOT


def free_port():
    with socket.socket() as port:
        port.bind(('127.0.0.1', 0))
        return port.getsockname()[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--assets', required=True, type=Path, help='Published browser wwwroot, including its artwork manifest')
    parser.add_argument('--artwork', required=True, type=Path)
    parser.add_argument('--out', type=Path, default=ROOT / '.scratch/rs-h70/browser-directory')
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    # The existing host requires ports above 1023 and a published browser bundle.
    https, lobby = free_port(), free_port()
    while lobby == https:
        lobby = free_port()
    host = ROOT / 'tools/p1051-browser-host/bin/Debug/net10.0/p1051-browser-host.dll'
    with open('/tmp/allegiance-test-tiers.lock', 'w') as lock, (args.out / 'host.log').open('w') as log:
        fcntl.flock(lock, fcntl.LOCK_EX)
        process = subprocess.Popen(['dotnet', str(host), str(args.artwork.resolve()), str(args.assets.resolve()), str(args.out.resolve()),
                                    '--bots', '0', '--guests', '1', '--seconds', '60',
                                    '--https-port', str(https), '--lobby-port', str(lobby)], cwd=ROOT, stdout=log, stderr=log)
        try:
            deadline = time.monotonic() + 30
            state_path = args.out / 'state.json'
            while not state_path.exists():
                if process.poll() is not None:
                    raise RuntimeError('default browser host exited before real listing')
                if time.monotonic() > deadline:
                    raise TimeoutError('default browser host readiness')
                time.sleep(.05)
            state = json.loads(state_path.read_text())
            listing = state['listing']
            assert listing['verified'] and listing['webSocketUrl'], 'actual verified listing absent'
            for name in ['desktop-join', 'keeper-join']:
                (args.out / name).touch()
            while True:
                state = json.loads(state_path.read_text())
                if state['desktop']['joined'] and state['keeper']['MyShipId'] is not None and state['oldVersionRefusal']:
                    break
                if time.monotonic() > deadline:
                    raise TimeoutError('original desktop/keeper join or minimum-version refusal')
                time.sleep(.05)
            uri = f'tcp://{listing["address"]}:{listing["port"]}'
            argv = ['dotnet', str(host), '--server-endpoint', uri, '--lobby-url', f'http://127.0.0.1:{lobby}',
                    '--logon-only', '--name', 'H70Guest', '--client-version', '2.0.0', '--password', 'p1061-proof-password',
                    '--out', str(args.out / 'external.json')]
            result = subprocess.run(argv, cwd=ROOT, capture_output=True, timeout=20)
            assert result.returncode == 0, (result.stdout + result.stderr).decode(errors='replace')[-1000:]
            assert b'EXTERNAL_DIRECTORY_MATCH' in result.stdout
            argv[argv.index('--server-endpoint') + 1] = 'tcp://127.0.0.1:1'
            refused = subprocess.run(argv, cwd=ROOT, capture_output=True, timeout=20)
            assert refused.returncode != 0 and b'does not list the selected endpoint' in refused.stderr
            summary = {'defaultHost': True, 'verifiedListing': True, 'desktopAndKeeperJoined': True,
                       'oldVersionRefused': True, 'externalDirectoryAndLogon': True, 'missingListingRefused': True,
                       'chromiumRun': False}
            (args.out / 'receipt.json').write_text(json.dumps(summary, indent=2) + '\n')
            print('BROWSER_DEFAULT_PASS real verified directory; desktop + keeper joined; minimum-version refusal; external directory/logon; missing listing refused')
        finally:
            (args.out / 'stop').touch()
            try:
                process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill(); process.wait(timeout=5)
            assert process.returncode == 0, f'default host exit={process.returncode}'


if __name__ == '__main__':
    main()
