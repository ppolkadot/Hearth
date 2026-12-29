from pathlib import Path
import json, shutil, tempfile, zipfile

ROOT=Path(__file__).resolve().parent
def build():
    out=ROOT/'dist'
    out.mkdir(exist_ok=True)
    version=json.loads((ROOT/'plugin/plugin.json').read_text())['version']
    folder=out/('hearth-marketplace-'+version)
    archive=out/(folder.name+'.zip')
    with tempfile.TemporaryDirectory(dir=out) as tmp:
        stage=Path(tmp)
        package=stage/'plugins/hearth'
        skill=package/'skills/themes'
        def copy(src,dest):
            dest.parent.mkdir(parents=True,exist_ok=True)
            shutil.copyfile(ROOT/src,dest)
        copy('plugin/marketplace.json',stage/'.agents/plugins/marketplace.json')
        copy('plugin/plugin.json',package/'.codex-plugin/plugin.json')
        copy('LICENSE',package/'LICENSE')
        (package/'NOTICE.md').write_text((ROOT/'NOTICE.md').read_text(encoding='utf8').replace('](themes/','](skills/themes/'),encoding='utf8')
        for f in ['SKILL.md','agents/openai.yaml','scripts/themes.py','scripts/vendor/LICENSE-tomlkit.txt',
                  'assets/catalog.json','assets/SOURCE.md']:
            copy('themes/'+f,skill/f)
        for f in (ROOT/'themes/scripts/vendor/tomlkit').glob('*.py'):
            copy(f,skill/f.relative_to(ROOT/'themes'))
        for f in (ROOT/'themes/assets/licenses').rglob('*.txt'):
            if f.is_file():copy(f,skill/f.relative_to(ROOT/'themes'))
        for f in ['Hearth.exe','Hearth.dll','HearthSurface.dll','Hearth.deps.json','Hearth.runtimeconfig.json']:
            copy('release/'+f,package/'release'/f)
        files=[f for f in stage.rglob('*') if f.is_file()]
        if any(f.suffix.lower() in {'.pdb','.jpg','.gif','.png','.toml','.pyc'} for f in files):
            raise ValueError('Unexpected private or build file')
        with zipfile.ZipFile(archive,'w',zipfile.ZIP_DEFLATED) as z:
            for f in files:z.write(f,f.relative_to(stage))
        if folder.exists() and set(f.relative_to(folder) for f in folder.rglob('*') if f.is_file())-set(f.relative_to(stage) for f in files):
            raise ValueError('Unexpected files in marketplace output. Use a fresh version.')
        shutil.copytree(stage,folder,dirs_exist_ok=True)
    print(folder,archive,sep='\n')

if __name__=='__main__':build()
