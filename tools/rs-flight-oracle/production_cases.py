"""Fail closed if a named H56B case ceases to exercise its intended branch."""
import struct

def validate(script,trace):
 rows={}
 for line in trace.decode().splitlines():
  c=line.split('|');rows.setdefault(int(c[0]),[]).append(c)
 expected={
  'valid-buy':'ack','successor-hull-refund':'ack','incompatible-part':'ack',
  'insufficient-funds':'refuse','unknown-hull':'noack','buy-before-start':'ack',
  'swap-before-start':'not-started','drop-before-start':'not-started',
  'swap-docked':'not-flying','drop-docked':'not-flying','buy-flying':'refuse',
  'unknown-hull-flying':'noack','swap-exchange-ignores-other-ship-id':'swapped',
  'swap-move':'swapped','swap-empty-noop':'noop','swap-same-mount-echo':'swapped',
  'drop-echo-ignores-other-ship-id':'dropped','drop-empty-noop':'noop','drop-badreq':'badreq',
  'swap-boarded':'boarded','drop-boarded':'boarded','swap-no-sector':'not-flying',
  'drop-no-sector':'not-flying','swap-dead':'not-flying','drop-dead':'not-flying',
  'swap-invalid-side':'not-flying','drop-invalid-side':'not-flying',
  'swap-no-ship':'no-ship','drop-no-ship':'no-ship','buy-no-ship':'no-ship',
  'buy-ghost':'refuse','buy-boarded':'refuse','buy-no-mission':'not-started',
  'buy-negative-amount':'refuse','buy-empty-pack':'ack','drop-empty-consumable':'dropped',
  'buy-flying-launch-refused':'refuse','refill-before-budget':'ack',
 }
 by_case={step['case']:k for k,step in enumerate(script['steps'])if 'case'in step}
 for case,value in expected.items():
  k=by_case[case];out=[r[3]for r in rows[k]if r[1]=='routing-result'];assert out==[value],(case,k,out,value)
 def packets(case):return [(int(r[2]),bytes.fromhex(r[3]))for r in rows[by_case[case]]if r[1]=='packet']
 refund=packets('successor-hull-refund')
 assert [p for p,b in refund]==[900,901,903,900],'money side audience before ACK'
 assert struct.unpack_from('<i',refund[0][1],4)[0]>0,'successor buy must refund'
 assert struct.unpack_from('<h',refund[-1][1],9)[0]==601,'successor must upgrade 600 to 601'
 assert packets('incompatible-part')[-1][1][8]&1==0,'incompatible part must not be bought'
 for case in ['swap-exchange-ignores-other-ship-id','swap-move','swap-same-mount-echo','drop-echo-ignores-other-ship-id']:
  ps=packets(case);echo=[(p,b)for p,b in ps if struct.unpack_from('<H',b,2)[0]in [33,34]]
  assert [p for p,b in echo]==[900,901,902],(case,'sector audience including docked peer')
  assert all(struct.unpack_from('<h',b,4)[0]==900 for p,b in echo),(case,'authenticated ship')
 for case in ['swap-exchange-ignores-other-ship-id','swap-move','swap-same-mount-echo','drop-echo-ignores-other-ship-id']:
  untouched=[r for r in rows[by_case[case]]if r[1:4]==['part','900','104']]
  assert len(untouched)==1 and untouched[0][-2:]==[struct.pack('>f',.37234).hex(),struct.pack('>d',17).hex()],(case,'untouched mount must retain raw readiness and loaded time')
 assert [r[3]for r in rows[by_case['swap-budget-0']]if r[1]=='routing-result']==['swapped']
 assert [r[3]for r in rows[by_case['swap-budget-54']]if r[1]=='routing-result']==['refused']
 return dict(cases=len(by_case),commands=len(by_case),refund=struct.unpack_from('<i',refund[0][1],4)[0])
