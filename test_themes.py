import json
import pathlib
import sys
import tempfile
import tomllib

sys.path.insert(0,'themes/scripts')
import themes as t
original_renderer_path=t.renderer_path


def setup(text):
    temp=tempfile.TemporaryDirectory()
    root=pathlib.Path(temp.name)
    t.STORE=root/'hearth-themes'
    t.CONFIG=root/'config.toml'
    t.CONFIG.write_text(text,encoding='utf-8')
    return temp


def recover():
    with t.lock():t.recover_pending()


def crash_at(point):
    temp=setup("[desktop]\nother = 42\n[desktop.appearanceDarkChromeTheme.fonts]\nui='My Font'\n")
    real_write=t.write
    pending=t.STORE/'pending.json'
    history=t.STORE/'history.json'
    def injected(file,data,original=None):
        file=pathlib.Path(file)
        target='pending' if file==pending else 'config' if file==t.CONFIG else 'history' if file==history else None
        if target and point=='before_'+target:raise OSError('injected before '+target)
        real_write(file,data,original)
        if target and point=='after_'+target:raise OSError('injected after '+target)
    t.write=injected
    try:
        try:t.apply_palette('nord')
        except OSError as ex:assert 'injected' in str(ex)
        else:raise AssertionError('fault injection did not fire: '+point)
    finally:t.write=real_write
    return temp,pending


temp=setup("[desktop]\nother = 42\n[desktop.appearanceDarkChromeTheme.fonts]\nui='My Font'\n")
for key,p in t.CAT.items():
    t.validate(p)
    assert key in t.apply(key)['active']
    assert t.current()['other']==42
    assert t.current()['appearanceDarkChromeTheme']['fonts']['ui']=='My Font'
    t.apply(None)
    assert t.current().get('appearanceTheme') is None
print(len(t.CAT),'apply/undo passes')

t.create('test',{**t.CAT['nord'],'accent':'#ffaa55'})
assert 'test' in t.apply('test')['active']
t.CONFIG.write_text(t.CONFIG.read_text().replace('#ffaa55','#eeeeee'),encoding='utf-8')
try:t.apply(None)
except ValueError:pass
else:raise AssertionError('conflicting manual settings must block undo')
print('custom and conflict passed')

for point in ('before_pending','after_pending','before_config','after_config','before_history','after_history'):
    temp,pending=crash_at(point)
    if point=='before_pending':
        assert not pending.exists()
        assert t.read('history',[])==[]
        assert 'nord' not in t.status()['active']
        continue
    assert pending.exists(),point
    recover()
    assert not pending.exists(),point
    after=point in ('after_config','before_history','after_history')
    assert bool(t.read('history',[]))==after,point
    assert ('nord' in t.status()['active'])==after,point
print('pending/config/history replacement crash points passed')

temp,pending=crash_at('after_pending')
assert pending.exists()
t.apply_palette('nord')
assert not pending.exists()
assert [item['id'] for item in t.read('history',[])]==['nord']
assert 'nord' in t.status()['active']
print('pending recovery runs before next write')

temp,pending=crash_at('after_config')
journal=json.loads(pending.read_text(encoding='utf-8'))
pending.write_text(json.dumps({'previous':journal['previous'],'next':journal['next']}),encoding='utf-8')
recover()
assert 'nord' in t.status()['active'] and t.read('history',[])
print('legacy apply journal recovery passed')

temp,pending=crash_at('before_config')
journal=json.loads(pending.read_text(encoding='utf-8'))
pending.write_text(json.dumps({'previous':journal['previous'],'next':journal['next']}),encoding='utf-8')
recover()
assert not t.read('history',[]) and 'nord' not in t.status()['active']
print('legacy pre-config recovery passed')

temp=setup("model='gpt-test'\n")
assert 'nord' in t.apply('nord')['active']
assert tomllib.loads(t.CONFIG.read_text())['model']=='gpt-test'
t.apply(None)
doc=tomllib.loads(t.CONFIG.read_text())
assert doc=={'model':'gpt-test'},doc
print('fresh config and exact table cleanup passed')

temp=setup("[desktop]\nother=42\n[desktop.appearanceDarkChromeTheme.fonts]\nui='Keep Me'\n")
t.apply('nord')
t.apply(None)
doc=tomllib.loads(t.CONFIG.read_text())
assert doc['desktop']['appearanceDarkChromeTheme']['fonts']['ui']=='Keep Me'
assert 'semanticColors' not in doc['desktop']['appearanceDarkChromeTheme']
print('pre-existing table and keys preserved')

temp=setup("[desktop]\nmodel='gpt-test'\n")
missing=pathlib.Path(temp.name)/'missing'/'Hearth.exe'
t.renderer_path=lambda:missing
before=t.CONFIG.read_bytes()
try:t.apply('yukimi-live')
except ValueError as ex:assert 'renderer missing' in str(ex)
else:raise AssertionError('missing renderer must fail before palette write')
assert t.CONFIG.read_bytes()==before and t.read('history',[])==[]
print('missing renderer preflight passed')

temp=setup("[desktop]\nmodel='gpt-test'\n")
exe=pathlib.Path(temp.name)/'Hearth.exe'
exe.touch()
t.renderer_path=lambda:exe
t.live=lambda:False
real_control=t.control
def timeout(*args,**kwargs):raise ValueError('Hearth controller unavailable')
t.control=timeout
try:
    try:t.apply('yukimi-live')
    except ValueError as ex:
        assert 'Palette was applied' in str(ex) and 'python themes.py undo' in str(ex)
    else:raise AssertionError('animation startup timeout must report partial palette change')
finally:t.control=real_control
assert 'yukimi' in t.status()['active']
print('renderer timeout and explicit undo guidance passed')
history=t.read('history',[])
t.control=timeout
try:
    try:t.apply('yukimi-live')
    except ValueError as ex:assert 'Palette unchanged' in str(ex) and 'undo' not in str(ex)
    else:raise AssertionError('timeout on an unchanged palette must report failure')
finally:t.control=real_control
assert t.read('history',[])==history
print('repeat timeout preserves previous undo record and gives no misleading undo guidance')

temp=setup("[desktop]\nmodel='gpt-test'\n")
t.renderer_path=lambda:pathlib.Path(temp.name)/'missing'/'Hearth.exe'
t.live=lambda:False
t.apply('nord')
t.live=lambda:True
try:t.apply('gruvbox-dark')
except ValueError as ex:
    assert 'Palette was applied' in str(ex) and 'existing animation may still be running' in str(ex)
    assert 'python themes.py undo' in str(ex)
else:raise AssertionError('failed animation stop must explain the applied palette')
finally:t.live=lambda:False
assert 'gruvbox-dark' in t.status()['active']
print('failed animation stop reports applied palette and undo guidance')

temp,pending=crash_at('after_config')
before_history=t.read('history',[])
doc=t.tomlkit.parse(t.CONFIG.read_text())
doc['desktop']['appearanceDarkChromeTheme']['accent']='#010203'
t.CONFIG.write_text(t.tomlkit.dumps(doc),encoding='utf-8')
conflicting=t.CONFIG.read_bytes()
try:recover()
except ValueError as ex:assert 'conflicts' in str(ex)
else:raise AssertionError('journal recovery must preserve conflicting edits')
assert pending.exists() and t.CONFIG.read_bytes()==conflicting and t.read('history',[])==before_history
print('journal conflict preservation passed')

temp=setup("[desktop]\nother=42\n[desktop.appearanceDarkChromeTheme.fonts]\nui='Keep Me'\n")
t.apply('nord')
real_write=t.write
pending=t.STORE/'pending.json'
def fail_undo_config(file,data,original=None):
    file=pathlib.Path(file)
    if file==t.CONFIG:
        real_write(file,data,original)
        raise OSError('injected after undo config replacement')
    real_write(file,data,original)
t.write=fail_undo_config
try:
    try:t.apply(None)
    except OSError:pass
    else:raise AssertionError('undo fault injection did not fire')
finally:t.write=real_write
journal=json.loads(pending.read_text(encoding='utf-8'))
pending.write_text(json.dumps({'previous':journal['previous'],'next':journal['next']}),encoding='utf-8')
recover()
assert t.read('history',[])==[]
assert t.current()['appearanceDarkChromeTheme']['fonts']['ui']=='Keep Me'
assert 'semanticColors' not in t.current()['appearanceDarkChromeTheme']
print('legacy undo journal recovery passed')


temp=setup("[desktop]\nmodel='gpt-test'\n")
t.renderer_path=lambda:pathlib.Path(__file__)
t.create('yamada',dict(t.CAT['nord'],name='Yamada',accent='#AFAFFF'))
state={}
def simulate(start=False,**options):
    state.update(options)
    state['enabled']=options.get('action')=='on'
    return state
t.control=simulate
t.live=lambda:state.get('enabled') and state['scene']+'-live'
for slug,base in t.LIVE.items():
    if slug not in t.library():continue
    result=t.apply(slug)
    assert slug in result['active'] and base not in result['active']
    assert state['scene']==base and state['enabled']
    assert base in t.apply(None)['active'] and not state['enabled']
    t.apply(None)
    assert t.current().get('appearanceTheme') is None
print('live scene selection, overlay undo and palette undo passed')

with tempfile.TemporaryDirectory() as tmp:
    root=pathlib.Path(tmp)
    (root/'.codex-plugin').mkdir()
    (root/'.codex-plugin/plugin.json').write_text('{}')
    t.renderer_path=original_renderer_path
    original=t.HERE
    t.HERE=root/'skills/themes/scripts'
    assert t.renderer_path()==root/'release/Hearth.exe'
    t.HERE=original
print('plugin renderer location passed')
