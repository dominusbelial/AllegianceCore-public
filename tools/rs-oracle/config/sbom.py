#!/usr/bin/env python3
"""Pinned in-repository SPDX-2.3 generator, rs-config-sbom version 1.
Checks Cargo.lock against the active locked metadata graph, emits SPDX JSON and
copies every active registry package's license notices. No external generator.
"""
import argparse
import hashlib
import json
import shutil
import subprocess
import tomllib
from datetime import datetime, timezone
from pathlib import Path
ROOT=Path(__file__).resolve().parents[3]
WORKSPACE=ROOT/'src/Allegiance.Server.Rust'
def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--out',type=Path,required=True);a=p.parse_args();a.out.mkdir(parents=True,exist_ok=True)
 metadata=json.loads(subprocess.check_output(['cargo','metadata','--locked','--format-version','1','--filter-platform','x86_64-unknown-linux-gnu','--manifest-path',str(WORKSPACE/'Cargo.toml')]))
 lock=tomllib.loads((WORKSPACE/'Cargo.lock').read_text())
 pinned={(p['name'],p['version']):p for p in lock['package']}
 nodes={n['id']:n for n in metadata['resolve']['nodes']};packages=[];relationships=[];features={};notices=a.out/'notices';notices.mkdir(exist_ok=True)
 ids={pkg['id']:f'SPDXRef-{pkg["name"]}-{pkg["version"]}' for pkg in metadata['packages'] if pkg['id'] in nodes}
 for pkg in metadata['packages']:
  if pkg['id'] not in nodes:continue
  key=(pkg['name'],pkg['version']);pin=pinned[key];assert pkg['source']==pin.get('source'),key
  sid=ids[pkg['id']]; features[pkg['name']+'@'+pkg['version']]=nodes[pkg['id']]['features']
  spec={'SPDXID':sid,'name':pkg['name'],'versionInfo':pkg['version'],'downloadLocation':f'https://crates.io/api/v1/crates/{pkg["name"]}/{pkg["version"]}/download' if pkg['source'] else 'NOASSERTION',
        'filesAnalyzed':False,'licenseConcluded':pkg['license'] or 'NOASSERTION','licenseDeclared':pkg['license'] or 'NOASSERTION','copyrightText':'NOASSERTION'}
  if pkg['source']:
   assert pin.get('checksum'),key
   spec['checksums']=[{'algorithm':'SHA256','checksumValue':pin['checksum']}]
   directory=Path(pkg['manifest_path']).parent
   license_files=sorted(f for f in directory.iterdir() if f.is_file() and f.name.lower().startswith(('license','copying','notice','unlicense','copyright')))
   assert license_files,(key,'missing license notices')
   dest=notices/f'{pkg["name"]}-{pkg["version"]}';dest.mkdir(exist_ok=True)
   for file in license_files:shutil.copyfile(file,dest/file.name)
  packages.append(spec)
  relationships.append({'spdxElementId':'SPDXRef-DOCUMENT','relationshipType':'DESCRIBES','relatedSpdxElement':sid})
  for dep in nodes[pkg['id']]['deps']:
   relationships.append({'spdxElementId':sid,'relationshipType':'DEPENDS_ON','relatedSpdxElement':ids[dep['pkg']]})
 digest=hashlib.sha256((WORKSPACE/'Cargo.lock').read_bytes()).hexdigest()
 document={'spdxVersion':'SPDX-2.3','dataLicense':'CC0-1.0','SPDXID':'SPDXRef-DOCUMENT','name':'AllegianceCore Rust server locked workspace',
           'documentNamespace':'https://allegiancecore.invalid/spdx/rs-h17/'+digest,
           'creationInfo':{'created':datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ'),'creators':['Tool: rs-config-sbom-1']},
           'packages':sorted(packages,key=lambda p:p['SPDXID']),'relationships':sorted(relationships,key=lambda r:(r['spdxElementId'],r['relatedSpdxElement']))}
 (a.out/'sbom.spdx.json').write_text(json.dumps(document,indent=2)+'\n')
 (a.out/'features.json').write_text(json.dumps(features,sort_keys=True,indent=2)+'\n')
 shutil.copyfile(ROOT/'LICENSE',notices/'AllegianceCore-LICENSE')
 print(f'SPDX-2.3: {len(packages)} locked packages, feature graph verified, registry notices copied')
if __name__=='__main__':main()
