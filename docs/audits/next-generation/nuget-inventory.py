import json,os,sys,xml.etree.ElementTree as ET
from pathlib import Path
source=Path(sys.argv[1])
data=json.loads(source.read_text(encoding='utf-8-sig'))
cache=Path(os.environ.get('NUGET_PACKAGES',str(Path.home()/'.nuget'/'packages')))
rows={}
for project in data['projects']:
 for framework in project['frameworks']:
  for item in framework.get('topLevelPackages',[])+framework.get('transitivePackages',[]):
   name,version=item['id'],item['resolvedVersion']
   key=(name.lower(),version.lower())
   if key not in rows:
    folder=cache/key[0]/key[1]
    nuspec=folder/(key[0]+'.nuspec')
    fields={}
    if nuspec.exists():
     root=ET.parse(nuspec).getroot()
     for el in root.iter():
      tag=el.tag.split('}')[-1]
      if tag in ('license','licenseUrl','authors','repository'):
       fields[tag]={'text':el.text,'attributes':dict(el.attrib)}
    sha=folder/(key[0]+'.'+key[1]+'.nupkg.sha512')
    rows[key]={'id':name,'version':version,'nuspec':fields,'package_sha512_base64':sha.read_text().strip() if sha.exists() else None,'projects':[]}
   rows[key]['projects'].append({'project':Path(project['path']).name,'framework':framework['framework']})
out={'scope':'Resolved NuGet packages only. Bundled scripts, native binaries, assets and their dependencies require separate review. License expressions are publisher metadata, not legal approval.','packages':list(rows.values())}
Path('docs/audits/next-generation/nuget-inventory.json').write_text(json.dumps(out,indent=2)+'\n',encoding='utf-8')
print('NuGet package versions:',len(rows),'missing license metadata:',sum(not r['nuspec'].get('license') for r in rows.values()))

