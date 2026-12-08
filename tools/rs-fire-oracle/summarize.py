#!/usr/bin/env python3
"""Compact actual gate/TRX evidence; raw/private logs remain ignored."""
import collections,hashlib,json,re
from pathlib import Path
import xml.etree.ElementTree as ET
import check
ROOT=check.ROOT
ASSETS=ROOT/'docs/reports/RS_H41_assets'
NS={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
def scrub(s):return s.replace(str(ROOT),'$REPO').replace(str(Path.home()),'$HOME')
def duration(s):
    h,m,x=s.split(':');return int(h)*3600+int(m)*60+float(x)
def main():
    receipt={'observedUtc':check.clock(),'managed':[],'isolated':[],'fast':{}}
    fastroot=check.SCRATCH/'verification-final/fast';summary=fastroot/'summary.json'
    if summary.exists():
        raw=summary.read_bytes();data=json.loads(raw)['tiers']['fast'];fast={'seconds':data['seconds'],'calibration':data['calibration'],'errors':data['errors'],'timingOffenders':data['timingOffenders'],'summarySha256':check.sha(raw),'counts':{},'failures':[],'abortedHosts':[]};counts=collections.Counter()
        for file in fastroot.rglob('*.trx'):
            root=ET.parse(file).getroot()
            for result in root.findall('.//t:UnitTestResult',NS):
                outcome=result.get('outcome');counts[outcome]+=1
                if outcome=='Failed':
                    message=result.find('.//t:Message',NS)
                    fast['failures'].append({'name':result.get('testName'),'duration':result.get('duration'),'message':scrub(message.text or '') if message is not None else '', 'trxSha256':check.sha(file.read_bytes())})
        for file in fastroot.rglob('*.log'):
            lines=file.read_text(errors='replace').splitlines()
            if any('Unhandled exception. System.InvalidOperationException: not connected' in line for line in lines):
                start=next(i for i,line in enumerate(lines) if 'Unhandled exception. System.InvalidOperationException: not connected' in line)
                fast['abortedHosts'].append({'log':str(file.relative_to(ROOT)),'stack':scrub('\n'.join(lines[start:start+9])),'logSha256':check.sha(file.read_bytes())})
        fast['counts']=dict(counts);receipt['fast']=fast
    for folder,key in [('verification','managed'),('verification-final','isolated'),('verification-core-isolates','isolated')]:
        for file in sorted((check.SCRATCH/folder).glob('*.trx')):
            root=ET.parse(file).getroot();results=root.findall('.//t:UnitTestResult',NS)
            receipt[key].append({'name':file.stem,'counts':dict(collections.Counter(r.get('outcome') for r in results)), 'cases':[{'name':r.get('testName'),'outcome':r.get('outcome'),'seconds':duration(r.get('duration','0:0:0'))} for r in results], 'trxSha256':check.sha(file.read_bytes())})
    (ASSETS/'test-details.json').write_text(scrub(json.dumps(receipt,indent=2))+'\n')
    print('TRX evidence: '+json.dumps(receipt.get('fast',{}).get('counts',{})))
if __name__=='__main__':main()
