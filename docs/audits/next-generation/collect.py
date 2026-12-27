import json,subprocess,concurrent.futures,datetime
repos=["pbatard/rufus","ventoy/Ventoy","balena-io/etcher","FedoraQt/MediaWriter","raspberrypi/rpi-imager","UNetbootin/UNetbootin","WoeUSB/WoeUSB-ng","WoeUSB/WoeUSB","smartmontools/smartmontools","linux-nvme/nvme-cli","AltraMayor/f3","axboe/fio","microsoft/diskspd","cgsecurity/testdisk","hiyohiyo/CrystalDiskInfo","hiyohiyo/CrystalDiskMark","rescuezilla/rescuezilla","Thomas-Tsai/partclone","LibreHardwareMonitor/LibreHardwareMonitor","libarchive/libarchive","facebook/zstd","ip7z/7zip","storaged-project/udisks","util-linux/util-linux","curl/curl","aria2/aria2","rclone/rclone","dotnet/aspnetcore","AvaloniaUI/Avalonia","microsoft/winget-cli","theupdateframework/python-tuf","sigstore/cosign","google/oss-fuzz","memtest86plus/memtest86plus","microsoft/PowerToys"]
def api(path):
 p=subprocess.run(['gh','api',path],capture_output=True,text=True,encoding='utf-8')
 return json.loads(p.stdout) if p.returncode==0 else None
def inspect(repo):
 d=api('repos/'+repo)
 if not d: return {'requested':repo,'error':'repository unavailable'}
 rel=api('repos/'+repo+'/releases/latest')
 return {'requested':repo,'repository':d['html_url'],'homepage':d.get('homepage'),'license':(d.get('license') or {}).get('spdx_id'),'license_url':(d.get('license') or {}).get('url'),'default_branch':d['default_branch'],'archived':d['archived'],'pushed_at':d['pushed_at'],'latest_release':rel.get('tag_name') if rel else None,'release_url':rel.get('html_url') if rel else None}
with concurrent.futures.ThreadPoolExecutor(max_workers=5) as pool: results=list(pool.map(inspect,repos))
from pathlib import Path
Path('docs/audits/next-generation/repository-evidence.json').write_text(json.dumps({'checked_utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'repositories':results},indent=2)+'\n',encoding='utf-8')
print('Repository records:',len(results),'unavailable:',[r['requested'] for r in results if 'error' in r])
