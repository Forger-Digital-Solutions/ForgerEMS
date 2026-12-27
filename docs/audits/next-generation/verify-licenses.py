import subprocess,json,base64,hashlib,datetime
from pathlib import Path
targets={
 'microsoft/diskspd':['LICENSE'],
 'LibreHardwareMonitor/LibreHardwareMonitor':['LICENSE','THIRD-PARTY-LICENSES'],
 'libarchive/libarchive':['COPYING'],
 'facebook/zstd':['LICENSE','COPYING'],
 'curl/curl':['COPYING'],
 'rclone/rclone':['COPYING'],
 'theupdateframework/python-tuf':['LICENSE'],
 'sigstore/cosign':['LICENSE'],
 'WoeUSB/WoeUSB-ng':['LICENSE'],
 'hiyohiyo/CrystalDiskInfo':['LICENSE.txt'],
}
def get(path):
 p=subprocess.run(['gh','api',path],capture_output=True,text=True,encoding='utf-8')
 return json.loads(p.stdout) if p.returncode==0 else None
rows=[]
for repo,files in targets.items():
 meta=get('repos/'+repo) or {}
 for name in files:
  d=get('repos/'+repo+'/contents/'+name)
  if not d or d.get('encoding')!='base64':
   rows.append({'repo':repo,'path':name,'status':'not found; inspect upstream before use'})
   continue
  raw=base64.b64decode(d['content'])
  rows.append({'repo':repo,'path':name,'url':d['html_url'],'git_blob':d['sha'],'sha256':hashlib.sha256(raw).hexdigest(),'first_lines':raw.decode('utf-8',errors='replace').splitlines()[:5]})
Path('docs/audits/next-generation/license-files.json').write_text(json.dumps({'checked_utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'files':rows},indent=2)+'\n',encoding='utf-8')
print('License files found',sum('sha256' in r for r in rows),'of',len(rows))
