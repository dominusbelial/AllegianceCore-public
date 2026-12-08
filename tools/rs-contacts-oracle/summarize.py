#!/usr/bin/env python3
"""Compact actual TRX evidence; retains failures and calibrated timing overruns."""
import json
from pathlib import Path
import xml.etree.ElementTree as E
import check
NS={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
def seconds(value):
    h,m,s=value.split(':');return int(h)*3600+int(m)*60+float(s)
def clean(text):return text.replace(str(check.ROOT),'$REPO').replace(str(Path.home()),'$HOME')
def main():
    root=check.SCRATCH/'verification';out=check.ROOT/'docs/reports/RS_H39_assets'
    rows=[];failures=[];slow=[]
    fast=root/'fast';summary=json.loads((fast/'summary.json').read_text()) if (fast/'summary.json').exists() else None
    # Read the actual calibrated value, not a hard-coded nominal ten seconds.
    import re
    text=(root/'fast.log').read_text() if (root/'fast.log').exists() else ''
    match=re.search(r'Fast limit=([\d.]+)s',text);limit=float(match[1]) if match else None
    for p in sorted(root.rglob('*.trx')):
        doc=E.parse(p);results=doc.findall('.//t:UnitTestResult',NS);counts={}
        for r in results:
            outcome=r.get('outcome');counts[outcome]=counts.get(outcome,0)+1
            if outcome=='Failed':
                message=r.find('.//t:Message',NS);failures.append(dict(file=str(p.relative_to(root)),test=r.get('testName'),outcome=outcome,seconds=seconds(r.get('duration','0:0:0')),message=clean(message.text or '')[:1600] if message is not None else ''))
            if fast in p.parents and limit is not None and seconds(r.get('duration','0:0:0'))>limit:
                slow.append(dict(test=r.get('testName'),outcome=outcome,seconds=seconds(r.get('duration','0:0:0'))))
        rows.append(dict(file=str(p.relative_to(root)),counts=counts,results=len(results)))
    receipt=dict(observedUtc=check.clock(),calibratedFastLimitSeconds=limit,trx=rows,failures=failures,slowFast=sorted(slow,key=lambda r:-r['seconds']))
    (out/'test-details.json').write_text(json.dumps(receipt,indent=2)+'\n');print(json.dumps(receipt,indent=2))
if __name__=='__main__':main()
