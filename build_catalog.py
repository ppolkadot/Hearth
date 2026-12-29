from pathlib import Path
import json,zipfile,re
z=zipfile.ZipFile('reference.zip')
out=Path('themes/assets')
catalog={}
for path in z.namelist():
    parts=path.split('/')
    if len(parts)!=5 or parts[1]!='plugins': continue
    family=parts[2]
    if parts[3]=='LICENSES' and parts[4].endswith('.txt'):
        dest=out/'licenses'/family/parts[4]
        dest.parent.mkdir(parents=True,exist_ok=True)
        dest.write_bytes(z.read(path))
    if parts[3]!='themes' or not path.endswith('.json') or path.endswith('-ansi.json'): continue
    data=json.loads(z.read(path))
    def rgb(key):
        values=list(map(int,re.findall(r'\d+',data['overrides'][key])))
        return '#%02x%02x%02x'%tuple(values)
    code={'catppuccin-accents':'catppuccin','one-dark':'one','monokai-pro':'monokai','base16':'codex'}.get(family,family)
    catalog[Path(path).stem]=dict(name=data['name'],mode=data['base'],code=code,surface=rgb('inverseText'),ink=rgb('text'),accent=rgb('promptBorder'),added=rgb('success'),removed=rgb('error'),skill=rgb('skill'),contrast=55)
for i,key in enumerate(['christmas-hearth','alpine-dusk','yukimi']):
    d=json.loads(Path(f'palette{i}.txt').read_text().split(':',1)[1])
    p=d['theme']
    catalog[key]=dict(name=key.replace('-',' ').title(),mode='dark',code=d['codeThemeId'],surface=p['surface'],ink=p['ink'],accent=p['accent'],added=p['semanticColors']['diffAdded'].lower(),removed=p['semanticColors']['diffRemoved'].lower(),skill=p['semanticColors']['skill'].lower(),contrast=p['contrast'])
(out/'catalog.json').write_text(json.dumps(catalog,indent=2)+'\n')
(out/'SOURCE.md').write_text('Palette values adapted from https://github.com/matcra587/claude-themes/tree/'+z.comment.decode()+'/plugins\n\nRGB variants only. Mapped inverseText, text, promptBorder, success, error and skill to native Codex slots. See licenses by family. Christmas Hearth, Alpine Dusk and Yukimi are local originals.\n')
print(len(catalog),list(catalog)[-22:])
