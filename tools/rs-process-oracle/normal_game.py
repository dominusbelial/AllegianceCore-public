#!/usr/bin/env python3
"""Three real transports fly/fire to automatic countdown, result and rotation."""
import argparse
import fcntl
import importlib.util
import json
import math
import struct
import sys
from harness import ROOT, HERE, FIXTURES, CRATE, CS, run, runtime_fixture, endpoint, free_port
from check import difference, crc, normalize
from periodic_compare import KEYS, CLOCKS

WORK=ROOT/'.scratch/rs-h69e/normal-game'

# Reuse RS-F05's exact adjacent-own-pair rule on both backends. Loading by
# path avoids confusing this oracle's check module with the integration one.
_spec=importlib.util.spec_from_file_location('integration_contract',ROOT/'tools/rs-integration-oracle/contract.py')
_contract=importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_contract)


def replay_contract(packets, transport, ship=None):
    for raw in packets:
        packet=bytes.fromhex(raw)
        assert int.from_bytes(packet[-4:],'little')==crc(packet[:-4]), 'migration frame CRC'
    packets=_contract.canonical_own_status_pose(packets,ship)
    if transport!='udp':
        return normalize(dict(transport=transport,ship=0,resumed=False,sameSeat=True,connections=[packets]))['connections'][0]
    lanes={}
    for raw in packets:
        packet=bytearray.fromhex(raw)
        assert int.from_bytes(packet[-4:],'little')==crc(packet[:-4]), 'migration frame CRC'
        offset=0;keys=set()
        while offset<len(packet)-4:
            size,fmid=struct.unpack_from('<HH',packet,offset)
            assert size>=4 and offset+size<=len(packet)-4
            keys.add(KEYS.get(fmid,0))
            if fmid in CLOCKS:
                begin,end=CLOCKS[fmid]
                assert end<=size
                packet[offset+begin:offset+end]=bytes(end-begin)
            offset+=size
        assert offset==len(packet)-4 and len(keys)==1
        struct.pack_into('<I',packet,len(packet)-4,crc(packet[:-4]))
        lanes.setdefault(str(keys.pop()),[]).append(packet.hex())
    assert sum(map(len,lanes.values()))==len(packets)
    # ADU2 sequences lanes independently; keep each complete counted sequence.
    # Unlike the idle join calibration, no multiplicity variation is accepted.
    return lanes


def normalized(value, duration):
    clients={}
    assert len(value['clients'])==3
    for client in value['clients']:
        flight=client['flight']
        assert client['rotated'] and client['stages']==[2,3,0], 'game-over/rotation stages'
        assert len(client['joinedShips'])==2 and client['joinedShips'][0]!=client['joinedShips'][1], 'fresh migrated ship'
        assert flight['moved'] and flight['ownShots']>0 and flight['controls']>0, 'real flight/fire'
        if duration>=150:
            assert flight['fireSeconds']>=120 and flight['ownFireSeconds']>=120, 'two minutes of observed fire'
        results=[]
        assert [struct.unpack_from('<H',bytes.fromhex(x),2)[0] for x in client['results']]==[62,63]
        for raw in client['results']:
            message=bytearray.fromhex(raw)
            size,fmid=struct.unpack_from('<HH',message)
            assert size==len(message)
            if fmid==63:
                begin,width=struct.unpack_from('<HH',message,4)
                assert begin==8 and width==3*60 and begin+width==len(message), 'full three-player result roster'
                for offset in range(begin,begin+width,60):
                    played=struct.unpack_from('<f',message,offset+56)[0]
                    assert math.isfinite(played) and max(0,duration-10)<played<=duration+1, 'time played outside real match'
                    # Players enter on independently scheduled transport ticks.
                    # C# Server.Lobby.cs:1353-1454 adds that connection's play
                    # interval; only this measured clock-origin field varies.
                    message[offset+56:offset+60]=bytes(4)
            results.append(message.hex())
        packets=[]
        for raw in client['resultPackets']:
            packet=bytearray.fromhex(raw)
            assert int.from_bytes(packet[-4:],'little')==crc(packet[:-4]),'result frame CRC'
            offset=0
            while offset<len(packet)-4:
                size,fmid=struct.unpack_from('<HH',packet,offset)
                assert size>=4 and offset+size<=len(packet)-4
                if fmid==63:
                    begin,width=struct.unpack_from('<HH',packet,offset+4)
                    for row in range(offset+begin,offset+begin+width,60):packet[row+56:row+60]=bytes(4)
                offset+=size
            assert offset==len(packet)-4
            struct.pack_into('<I',packet,len(packet)-4,crc(packet[:-4]));packets.append(packet.hex())
        # Capture the complete new MISSIONDEF-through-NotStarted join burst.
        # It is a fixed fresh world, independent of wall-clock flight inputs.
        migration=client['migrationPackets']
        assert migration, 'complete migrated join burst missing'
        migration=replay_contract(migration,flight['transport'],client['joinedShips'][0])
        clients[flight['transport']]=dict(joinedShips=client['joinedShips'],stages=client['stages'],results=results,packets=packets,migration=migration)
    assert set(clients)=={'tcp','ws','udp'}
    return clients


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--write',action='store_true')
    p.add_argument('--development-duration',type=float,help='short diagnosis only; cannot certify or write a golden')
    args=p.parse_args()
    run([sys.executable,HERE/'test_periodic_compare.py'],timeout=30)
    print('NEGATIVE_CONTROL migration-pair caught non-own/non-adjacent/retired-own reorder and repeated-packet controls',flush=True)
    duration=args.development_duration or 150
    assert 10<=duration<=150
    assert not (args.write and args.development_duration), 'development runs cannot refresh acceptance data'
    WORK.mkdir(parents=True,exist_ok=True)
    run(['cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--bin','allegiance-server'],timeout=300)
    run(['dotnet','build',HERE/'rs-process-oracle.csproj','-p:NuGetAudit=false','-v:q'],timeout=300)
    observations={}; contracts={}
    with open('/tmp/allegiance-test-tiers.lock','a') as lock:
        fcntl.flock(lock,fcntl.LOCK_EX)
        probe=runtime_fixture(WORK/'probe',fixture=FIXTURES/'normal-game.json',transport='ws')
        if args.development_duration:
            config=json.loads((probe.parent/'server.json').read_text())
            config['games'][0]['gameLengthSeconds']=duration
            (probe.parent/'server.json').write_text(json.dumps(config)+'\n')
        reference=run(['dotnet',CS,'probe',probe.parent/'server.json'],timeout=30)
        if args.development_duration:(WORK/'development-world.json').write_bytes(reference)
        elif args.write:(FIXTURES/'normal-world.json').write_bytes(reference)
        else:assert (FIXTURES/'normal-world.json').read_bytes()==reference,'public boot projection differs from C#'
        # Two independent C# processes establish the clock-field variance;
        # Rust must match their complete normalized critical event sequences.
        for label,backend in [('csharp-1','csharp'),('csharp-2','csharp'),('rust','rust')]:
            work=WORK/label
            fixture=runtime_fixture(work,fixture=FIXTURES/'normal-game.json',transport='ws')
            value=json.loads(fixture.read_text())
            if args.development_duration:value['world']=str(WORK/'development-world.json')
            value['server']['games'][0]['gameLengthSeconds']=duration
            value['server']['transport'].update(protocol='udp',udpPort=free_port(True))
            fixture.write_text(json.dumps(value)+'\n');(work/'server.json').write_text(json.dumps(value['server'])+'\n')
            with endpoint(backend,fixture,work) as server:
                result=work/'clients.json'
                output=run(['dotnet',CS,'normal-client',server.uri('tcp'),server.uri('ws'),server.uri('udp'),result,str(duration+20)],timeout=duration+40)
                observed=json.loads(result.read_text())
                contracts[label]=normalized(observed,duration)
                observations[label]=observed
                print(label+': '+output.decode().strip()+f' seconds={observed["seconds"]:.3f}',flush=True)
            assert server.process.returncode==0
            lines=[line for line in server.lines if line.startswith('[normal-fixture] ')]
            assert lines and any('rotations=1' in line and 'stage=NotStarted' in line for line in lines), 'real successor world missing'
            if backend=='rust':assert any('updateChecks=1' in line for line in lines), 'H67 on_game_over must complete exactly once'
            for client in observed['clients']:
                f=client['flight']
                print(f'{label} {f["transport"]}: messages={f["messages"]} controls={f["controls"]} ownShots={f["ownShots"]} fireSeconds={f["ownFireSeconds"]:.3f} ships={client["joinedShips"]} stages={client["stages"]}',flush=True)
    assert not difference(contracts['csharp-1'],contracts['csharp-2']), 'C# self comparison differs beyond TimePlayed'
    diff=difference(contracts['csharp-1'],contracts['rust'])
    assert not diff,f'normal-game first_divergence={diff}'
    (WORK/'receipt.json').write_text(json.dumps(observations,indent=2)+'\n')
    if args.development_duration:
        print('PROCESS_NORMAL_GAME_DEVELOPMENT',flush=True)
        return
    encoded=json.dumps(contracts['csharp-1'],sort_keys=True,indent=2)+'\n'
    golden=HERE/'goldens/normal-game.json'
    if args.write:golden.write_text(encoded)
    else:assert golden.read_text()==encoded,'persistent normal-game reference differs'
    print('PROCESS_NORMAL_GAME_PASS duration=150 transports=TCP+WS+UDP C#-self=2 critical-bytes=exact migration-packets=exact clocks=GAME_OVER_PLAYERS.TimePlayed+replay-ticks rotation=1 on_game_over=1 fixture-only',flush=True)


if __name__=='__main__':main()
