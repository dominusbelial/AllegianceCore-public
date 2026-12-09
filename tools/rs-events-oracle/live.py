#!/usr/bin/env python3
"""H63→H60→H27 real TCP proof using the unchanged shipped transport/codecs.

Two opposite-side clients join, fly and set the actual AllWeapons (0x8000)
button in two SHIP_UPDATE inputs. The existing join_serve pose-script hook
waits for those inputs before offering computed H63 frames. C# independently
computes every event frame from the same frozen script. This is the established
projection/transport harness; no simulation backend/main wiring is enabled.
"""
import fcntl,json,re,struct,subprocess,time
from check import ROOT,HERE,CRATE,CS,RS,SCRATCH,run,env,difference
TAPE=HERE/'scripts/live-session.json';LIVE=SCRATCH/'live'
def messages(hex):
 data=bytes.fromhex(hex);pos=0;out=[]
 while pos<len(data)-4:
  length=int.from_bytes(data[pos:pos+2],'little');assert length>=4 and pos+length<=len(data)-4
  message=data[pos:pos+length];out.append((int.from_bytes(message[2:4],'little'),message.hex()));pos+=length
 assert pos==len(data)-4
 return out

def main():
 LIVE.mkdir(parents=True,exist_ok=True)
 run('dotnet','build',HERE/'rs-events-oracle.csproj','-c','Release','-p:NuGetAudit=false','-v:q')
 run('dotnet','build',ROOT/'tools/rs-join-oracle/rs-join-oracle.csproj','-p:NuGetAudit=false','-v:q')
 run('cargo','build','--manifest-path',CRATE/'Cargo.toml','--locked','--example','join_serve')
 with open('/tmp/allegiance-test-tiers.lock','w')as lock:
  fcntl.flock(lock,fcntl.LOCK_EX)
  cs=run('dotnet',CS,TAPE);rs=run(RS,TAPE);assert not difference(cs,rs)
  expected={};feed=[]
  for line in rs.decode().splitlines():
   cols=line.split('|')
   if cols[1]!='frame':continue
   peer=int(cols[2]);expected.setdefault(peer,[]).extend(messages(cols[5]));feed.append(dict(peer=peer,key=int(cols[3]),guaranteed=cols[4]=='1',hex=cols[5]))
  world=json.loads(run('dotnet',ROOT/'tools/rs-join-oracle/bin/Debug/net10.0/rs-join-oracle.dll','probe'))
  (LIVE/'world.json').write_text(json.dumps(world)+'\n')
  fixture=dict(world='world.json',config=dict(maps=[dict(file='XXV_simple',friendly='25AnniSimple',teams=2),dict(file='xxv_special',friendly='25AnniSpecial',teams=2)],maxPlayersPerTeam=1,mission=dict(cookie=1,over=False,stage=2,password='',maxPlayersPerTeam=1),reservedShipIds=[n['id']for n in world['npcs']]),pose_script=dict(frames=feed))
  path=LIVE/'harness.json';path.write_text(json.dumps(fixture)+'\n')
  with (LIVE/'harness.log').open('w')as log:
   server=subprocess.Popen([str(CRATE/'target/debug/examples/join_serve'),str(path)],cwd=ROOT,stdout=subprocess.PIPE,stderr=log,text=True,env=env())
   try:
    line=server.stdout.readline().strip();assert line.startswith('port='),line;port=line.split('=')[1]
    first=subprocess.Popen(['dotnet',str(CS),'client',port,'0','EventsPilotA'],cwd=ROOT,stdout=subprocess.PIPE,stderr=subprocess.PIPE,env=env())
    time.sleep(.5)
    second=run('dotnet',CS,'client',port,'1','EventsPilotB')
    out,err=first.communicate(timeout=20);assert first.returncode==0,err.decode();seen={1:json.loads(out),2:json.loads(second)}
   finally:server.kill();server.wait(timeout=10)
  for peer,wanted in expected.items():
   actual=[(f['fmid'],f['hex'])for f in seen[peer]];start=actual.index(wanted[0]);assert actual[start:start+len(wanted)]==wanted,f'peer {peer}: event stream differs'
   assert any(f[0]==221 for f in wanted);print(f'peer {peer}: {len(wanted)} ordered event/dependency/status messages byte-equal to production C#')
  actual_inputs={};log=(LIVE/'harness.log').read_text()
  for peer,hex in re.findall(r'pose-input peer=(\d+) hex=([0-9a-f]+)',log):actual_inputs.setdefault(int(peer),[]).append(bytes.fromhex(hex))
  tape=json.loads(TAPE.read_text())
  for peer,frames in expected.items():
   source=next(bytes.fromhex(h)for kind,h in frames if kind==78 and int.from_bytes(bytes.fromhex(h)[8:10],'little',signed=True)==peer)
   wanted=[]
   for index,step in enumerate(tape['steps']):
    change=next(a for a in step['actions']if a['op']=='change'and a['ship']==peer-1);time_ms=1_000_000+index*50
    payload=struct.pack('<I3f',time_ms,*change['pos'])+source[32:40]+source[10:16]+source[40:48]+source[54:55]
    message=struct.pack('<HHIB',48,24,time_ms,0)+payload;assert int.from_bytes(message[33:35],'little')&32768
    wanted.append(message)
   assert actual_inputs.get(peer)==wanted,f'peer {peer}: actual socket flight/fire input differs from C# script'
  assert log.count('pose-feed')==len(feed)
  print(f'PASS real TCP: {len(feed)} frames through H60/H27; 2 unchanged clients, 2 sides; all 4 flight/fire inputs audited')
if __name__=='__main__':main()
