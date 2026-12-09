#!/usr/bin/env python3
"""Two shipped TcpTransport/codec clients join opposite sides and send flight
poses. The opt-in join_serve feed transports the actual Rust H62 output for
that frozen tape, independently compared with production C# bytes. This is a
projection/transport proof, not a production simulation backend.
"""
import json,os,re,struct,subprocess,time
from pathlib import Path
from check import ROOT,HERE,CRATE,CS,RS,run,env,difference
SCRATCH=ROOT/'.scratch/rs-h62/live'
TAPE=HERE/'scripts/live-session.json'
def messages(hex):
 data=bytes.fromhex(hex);pos=0;out=[]
 while pos<len(data)-4:
  length=int.from_bytes(data[pos:pos+2],'little');assert length>=4 and pos+length<=len(data)-4
  message=data[pos:pos+length];out.append((int.from_bytes(message[2:4],'little'),message.hex()));pos+=length
 assert pos==len(data)-4
 return out

def main():
 SCRATCH.mkdir(parents=True,exist_ok=True)
 run('dotnet','build',HERE/'rs-pose-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
 run('dotnet','build',ROOT/'tools/rs-join-oracle/rs-join-oracle.csproj','-p:NuGetAudit=false','-v:q')
 run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','join_serve')
 cs=run('dotnet',CS,TAPE);rs=run(RS,TAPE);assert not difference(cs,rs)
 expected={};feed=[]
 for line in rs.decode().splitlines():
  cols=line.split('|')
  if cols[1]!='frame':continue
  peer=int(cols[2]);expected.setdefault(peer,[]).extend(messages(cols[5]));feed.append(dict(peer=peer,key=int(cols[3]),guaranteed=cols[4]=='1',hex=cols[5]))
 world=json.loads(run('dotnet',ROOT/'tools/rs-join-oracle/bin/Debug/net10.0/rs-join-oracle.dll','probe'))
 (SCRATCH/'world.json').write_text(json.dumps(world)+'\n')
 fixture=dict(world='world.json',config=dict(maps=[dict(file='XXV_simple',friendly='25AnniSimple',teams=2),dict(file='xxv_special',friendly='25AnniSpecial',teams=2)],maxPlayersPerTeam=1,mission=dict(cookie=1,over=False,stage=2,password='',maxPlayersPerTeam=1),reservedShipIds=[n['id']for n in world['npcs']]),pose_script=dict(frames=feed))
 path=SCRATCH/'harness.json';path.write_text(json.dumps(fixture)+'\n')
 with (SCRATCH/'harness.log').open('w')as log:
  server=subprocess.Popen([str(CRATE/'target/debug/examples/join_serve'),str(path)],cwd=ROOT,stdout=subprocess.PIPE,stderr=log,text=True,env=env())
  try:
   line=server.stdout.readline().strip();assert line.startswith('port='),line;port=line.split('=')[1]
   first=subprocess.Popen(['dotnet',str(CS),'client',port,'0','PosePilotA'],cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.PIPE,env=env())
   time.sleep(.5)
   second=run('dotnet',CS,'client',port,'1','PosePilotB')
   out,err=first.communicate(timeout=15);assert first.returncode==0,err.decode()
   seen={1:json.loads(out),2:json.loads(second)}
  finally:server.kill();server.wait(timeout=10)
 for peer,wanted in expected.items():
  actual=[(f['fmid'],f['hex'])for f in seen[peer]if f['fmid']in [78,175,176]]
  assert actual==wanted,f'peer {peer}: pose stream differs'
  assert any(f[0]==78 for f in actual)and any(f[0]==176 for f in actual)
  print(f'peer {peer}: {len(actual)} ordered pose messages byte-equal to production C#; opposite-side join and two SHIP_UPDATE inputs')
 # Audit actual socket input, not just the number of arrivals. Rearrange the
 # independent C# own-pose bytes into the client SHIP_UPDATE layout (H09),
 # substituting the scripted client millisecond clock and initial cookie.
 actual_inputs={}
 log=(SCRATCH/'harness.log').read_text()
 for peer,hex in re.findall(r'pose-input peer=(\d+) hex=([0-9a-f]+)',log):actual_inputs.setdefault(int(peer),[]).append(bytes.fromhex(hex))
 for peer,frames in expected.items():
  wanted_inputs=[]
  for _,hex in [f for f in frames if f[0]==78]:
   own=bytes.fromhex(hex);time_ms=1_000_000+len(wanted_inputs)*50
   payload=struct.pack('<I',time_ms)+own[20:40]+own[10:16]+own[40:48]+own[54:55]
   wanted_inputs.append(struct.pack('<HHIB',48,24,time_ms,0)+payload)
  assert actual_inputs.get(peer)==wanted_inputs,f'peer {peer}: socket flight inputs differ from the C# pose script'
 print('input audit: all 4 actual SHIP_UPDATE messages match the C# script field for field')
 assert log.count('pose-feed')==len(feed)
 print(f'PASS real TCP: {len(feed)} frames through H60/H27, 2 unchanged clients, 2 sides')
if __name__=='__main__':main()
