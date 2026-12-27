import argparse, json, os, xml.etree.ElementTree as ET
from pathlib import Path

parser = argparse.ArgumentParser(description='Generate resolved NuGet package inventory with nuspec metadata and SHA-512 digests.')
parser.add_argument('sources', nargs='+', type=Path, help='One or more JSON outputs from dotnet list package --include-transitive --format json')
parser.add_argument('--output', type=Path, default=Path('docs/audits/next-generation/nuget-inventory.json'))
args = parser.parse_args()

cache = Path(os.environ.get('NUGET_PACKAGES', str(Path.home() / '.nuget' / 'packages')))
rows = {}
for source in args.sources:
    data = json.loads(source.read_text(encoding='utf-8-sig'))
    for project in data['projects']:
        for framework in project['frameworks']:
            for item in framework.get('topLevelPackages', []) + framework.get('transitivePackages', []):
                name, version = item['id'], item['resolvedVersion']
                key = (name.lower(), version.lower())
                if key not in rows:
                    folder = cache / key[0] / key[1]
                    nuspec = folder / (key[0] + '.nuspec')
                    fields = {}
                    if nuspec.exists():
                        root = ET.parse(nuspec).getroot()
                        for el in root.iter():
                            tag = el.tag.split('}')[-1]
                            if tag in ('license', 'licenseUrl', 'authors', 'repository'):
                                fields[tag] = {'text': el.text, 'attributes': dict(el.attrib)}
                    sha = folder / (key[0] + '.' + key[1] + '.nupkg.sha512')
                    rows[key] = {
                        'id': name,
                        'version': version,
                        'nuspec': fields,
                        'package_sha512_base64': sha.read_text().strip() if sha.exists() else None,
                        'projects': [],
                    }
                entry = {'project': Path(project['path']).name, 'framework': framework['framework']}
                if entry not in rows[key]['projects']:
                    rows[key]['projects'].append(entry)

out = {
    'scope': 'Resolved NuGet packages only. Bundled scripts, native binaries, assets and their dependencies require separate review. License expressions are publisher metadata, not legal approval.',
    'packages': sorted(rows.values(), key=lambda r: (r['id'].lower(), r['version'].lower())),
}
args.output.write_text(json.dumps(out, indent=2) + '\n', encoding='utf-8')
print('NuGet package versions:', len(rows), 'missing license metadata:', sum(not r['nuspec'].get('license') for r in rows.values()))

