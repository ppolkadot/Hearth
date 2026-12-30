import atexit
import hashlib
import io
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import tomllib
from contextlib import redirect_stdout

_BOOT_TMP=tempfile.TemporaryDirectory(prefix='hearth_themes_boot_')
atexit.register(_BOOT_TMP.cleanup)
_BOOT_PATH=pathlib.Path(_BOOT_TMP.name)
os.environ['HEARTH_TEST_ROOT']=str(_BOOT_PATH)
os.environ['CODEX_HOME']=str(_BOOT_PATH/'ignored-codex-home')
os.environ['LOCALAPPDATA']=str(_BOOT_PATH/'localappdata')

WORKTREE=pathlib.Path(__file__).resolve().parent
SCRIPT=WORKTREE/'themes/scripts/themes.py'
sys.path.insert(0,str(WORKTREE/'themes/scripts'))
import themes as t
original_renderer_path=t.renderer_path
original_live=t.live
original_control=t.control

_TEMPS=[]
atexit.register(lambda:[d.cleanup() for d in _TEMPS])


def make_temp():
    d=tempfile.TemporaryDirectory(prefix='hearth_themes_case_')
    _TEMPS.append(d)
    return d


def setup(text):
    temp=make_temp()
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
t.CONFIG.write_text(t.CONFIG.read_text(encoding='utf-8').replace('#ffaa55','#eeeeee'),encoding='utf-8')
try:t.apply(None)
except ValueError as ex:
    ConflictMsg=str(ex)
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
assert tomllib.loads(t.CONFIG.read_text(encoding='utf-8'))['model']=='gpt-test'
t.apply(None)
doc=tomllib.loads(t.CONFIG.read_text(encoding='utf-8'))
assert doc=={'model':'gpt-test'},doc
print('fresh config and exact table cleanup passed')

temp=setup("[desktop]\nother=42\n[desktop.appearanceDarkChromeTheme.fonts]\nui='Keep Me'\n")
t.apply('nord')
t.apply(None)
doc=tomllib.loads(t.CONFIG.read_text(encoding='utf-8'))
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
t.control=timeout
try:t.apply('gruvbox-dark')
except ValueError as ex:
    assert 'Palette was applied' in str(ex) and 'existing animation may still be running' in str(ex)
    assert 'python themes.py undo' in str(ex)
else:raise AssertionError('failed animation stop must explain the applied palette')
finally:
    t.live=lambda:False
    t.control=real_control
assert 'gruvbox-dark' in t.status()['active']
print('failed animation stop reports applied palette and undo guidance')

temp,pending=crash_at('after_config')
before_history=t.read('history',[])
doc=t.tomlkit.parse(t.CONFIG.read_text(encoding='utf-8'))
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
t.create('noel',dict(t.CAT['nord'],name='Noel',accent='#AFAFFF'))
t.create('autumn',dict(t.CAT['nord'],name='Autumn',accent='#AFAFFF'))
had=t.DATA;t.DATA=pathlib.Path(temp.name)/'artwork'
assert not {'yamada-live','noel-live','autumn-live'}&set(t.library())
for picture in ('Yamada/portrait.jpg','Noel/room.png','Autumn/courtyard.jpg'):
    (t.DATA/picture).parent.mkdir(parents=True);(t.DATA/picture).touch()
assert {'yamada-live','noel-live','autumn-live'}<=set(t.library())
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
t.control=original_control
t.live=original_live
t.renderer_path=original_renderer_path
t.DATA=had
print('live scene selection, overlay undo and palette undo passed')

with tempfile.TemporaryDirectory() as tmp:
    root=pathlib.Path(tmp)
    (root/'.codex-plugin').mkdir()
    (root/'.codex-plugin/plugin.json').write_text('{}',encoding='utf-8')
    t.renderer_path=original_renderer_path
    original=t.HERE
    t.HERE=root/'skills/themes/scripts'
    assert t.renderer_path()==root/'release/Hearth.exe'
    t.HERE=original
print('plugin renderer location passed')


# --- Maintenance reliability & safety checks ---

def reset_stubs():
    t.renderer_path=original_renderer_path
    t.live=lambda:False
    t.control=lambda *a,**kw:None


def check_isolation_seam():
    expected='.'+hashlib.sha256(str(_BOOT_PATH).encode('utf-8')).hexdigest()[:12]
    assert getattr(t,'SUFFIX',None)==expected,f'expected suffix {expected}, got {getattr(t,"SUFFIX",None)}'
    assert t.HOME==_BOOT_PATH/'codex',f'HEARTH_TEST_ROOT must override CODEX_HOME to <root>\\codex, got {t.HOME}'
    assert getattr(t,'DATA',None)==_BOOT_PATH
    for attr in ('PIPE','SHOW_EVENT','OP_MUTEX'):
        assert getattr(t,attr,'').endswith(expected),f'{attr} missing suffix'


def check_missing_config_and_missing_home():
    reset_stubs()
    d=make_temp()
    root=pathlib.Path(d.name)
    missing_home=root/'no-such-codex-home'
    t.CONFIG=missing_home/'config.toml'
    t.STORE=missing_home/'hearth-themes'
    st=t.status()
    assert st['active']==[] and st['undo']==0 and st['mode']=='system'
    try:t.apply('nord')
    except ValueError as ex:
        assert not missing_home.exists()
        assert 'Codex' in str(ex) or 'directory' in str(ex) or 'home' in str(ex).lower()
    else:raise AssertionError('apply must refuse when HOME is missing')

    existing_home=root/'codex-home'
    existing_home.mkdir()
    t.CONFIG=existing_home/'config.toml'
    t.STORE=existing_home/'hearth-themes'
    assert not t.CONFIG.exists()
    res=t.apply('nord')
    assert 'nord' in res['active'] and t.CONFIG.is_file()
    t.apply(None)
    assert t.CONFIG.is_file() and t.CONFIG.read_bytes()==b''


def check_no_overwrite_concurrent_create():
    reset_stubs()
    d=make_temp()
    home=pathlib.Path(d.name)/'codex'
    home.mkdir()
    t.CONFIG=home/'config.toml'
    t.STORE=home/'hearth-themes'
    real_rename=os.rename
    def race_rename(src,dst):
        if pathlib.Path(dst)==t.CONFIG and not t.CONFIG.exists():
            t.CONFIG.write_text("model='created-by-codex'\n",encoding='utf-8')
        return real_rename(src,dst)
    os.rename=race_rename
    try:
        try:t.apply('nord')
        except ValueError as ex:assert 'concurrently' in str(ex).lower()
        else:raise AssertionError('concurrent file creation must not be overwritten')
    finally:
        os.rename=real_rename
    assert t.CONFIG.read_text(encoding='utf-8')=="model='created-by-codex'\n"


def check_symlink_write_through():
    reset_stubs()
    d=make_temp()
    root=pathlib.Path(d.name)
    real_dir=root/'dotfiles'
    real_dir.mkdir()
    real_cfg=real_dir/'real_config.toml'
    real_cfg.write_text("model='from-dotfiles'\n",encoding='utf-8')
    home=root/'codex'
    home.mkdir()
    link_cfg=home/'config.toml'
    try:link_cfg.symlink_to(real_cfg)
    except OSError as ex:
        if getattr(ex,'winerror',None)!=1314:raise
        print('Skipped: symlinks need Developer Mode or an administrator.')
        return
    t.CONFIG=link_cfg
    t.STORE=home/'hearth-themes'
    t.apply('nord')
    assert link_cfg.is_symlink(),'symlink must be preserved on apply'
    assert 'nord' in real_cfg.read_text(encoding='utf-8')
    t.apply(None)
    assert link_cfg.is_symlink(),'symlink must be preserved on undo'
    assert tomllib.loads(real_cfg.read_text(encoding='utf-8'))=={'model':'from-dotfiles'}


def check_windows_line_endings():
    reset_stubs()
    d=make_temp()
    home=pathlib.Path(d.name)/'codex'
    home.mkdir()
    t.CONFIG=home/'config.toml'
    t.STORE=home/'hearth-themes'
    original=b'# heading\r\nmodel = "gpt"\r\nnote = """a\r\nb"""\r\n\r\n[desktop]\r\nother = 42\r\n'
    t.CONFIG.write_bytes(original)
    t.apply('nord')
    changed=t.CONFIG.read_bytes()
    assert changed.count(b'\n')==changed.count(b'\r\n'),'apply must not mix line endings'
    t.apply(None)
    assert t.CONFIG.read_bytes().rstrip()==original.rstrip()


def check_hex_case_insensitive():
    reset_stubs()
    setup("model='gpt'\n")
    t.apply('nord')
    raw=t.CONFIG.read_text(encoding='utf-8')
    for k in t.COLORS:
        val=t.CAT['nord'][k]
        raw=raw.replace(val,val.upper())
    t.CONFIG.write_text(raw,encoding='utf-8')
    assert 'nord' in t.status()['active'],'uppercase hex must still match active theme'
    t.apply(None)
    assert t.current().get('appearanceTheme') is None


def check_malformed_and_tomlkit_errors():
    reset_stubs()
    for bad in ("[desktop\na = 1\n","[a]\nb.c = 1\n[a.b]\nd = 2\n","a = 1\na = 2\n"):
        setup(bad)
        try:t.apply('nord')
        except ValueError as ex:
            assert '\n' not in str(ex),f'expected one-line error, got: {ex!r}'
        else:raise AssertionError(f'malformed TOML must raise ValueError: {bad!r}')


def check_dotted_and_scattered_refusal():
    reset_stubs()
    for dotted in ("desktop.other = 1\nmodel = 'gpt-5'\n","[desktop]\nappearanceDarkChromeTheme.fonts.ui = 'Segoe UI'\n"):
        setup(dotted)
        before=t.CONFIG.read_bytes()
        try:t.apply('nord')
        except ValueError as ex:
            msg=str(ex).lower()
            assert 'unrelated config changes' not in msg,f'cryptic message still used: {ex}'
            assert ('dotted' in msg or 'table' in msg or 'layout' in msg),f'unexpected refusal: {ex}'
        else:raise AssertionError(f'dotted layout must be refused cleanly: {dotted!r}')
        assert t.CONFIG.read_bytes()==before


def check_stop_and_undo_need_no_exe_and_palette_only():
    reset_stubs()
    temp=setup("model='gpt'\n")
    t.renderer_path=lambda:pathlib.Path(temp.name)/'missing'/'Hearth.exe'
    stopped=[]
    t.live=lambda:False
    t.apply('nord')
    active={'on':True}
    t.live=lambda:('yukimi-live' if active['on'] else False)
    def fake_stop(start=False,**kw):
        if kw.get('action')=='off':active['on']=False;stopped.append(True)
        return {'enabled':active['on'],'scene':'yukimi','protocol':2}
    t.control=fake_stop
    # Static apply and overlay undo must NOT require Hearth.exe on disk
    res=t.apply('gruvbox-dark')
    assert stopped and 'gruvbox-dark' in res['active']
    active['on']=True
    t.apply(None)
    assert not active['on'] and 'gruvbox-dark' in t.status()['active']

    # Now when stopping fails, undo --palette restores colors while leaving overlay alone
    active['on']=True
    def broken_stop(*a,**kw):raise ValueError('Hearth controller unavailable')
    t.control=broken_stop
    try:t.apply('dracula')
    except ValueError as ex:
        assert '--palette' in str(ex)
    else:raise AssertionError('expected stop failure on static apply')
    assert 'dracula' in t.current().get('appearanceDarkCodeThemeId','')
    # Plain undo fails with guidance naming --palette
    try:t.apply(None)
    except ValueError as ex:
        assert '--palette' in str(ex)
    else:raise AssertionError('plain undo with failing overlay stop must guide to --palette')
    # Palette-only undo succeeds without calling control() and leaves overlay active
    res=t.apply(None,palette_only=True)
    assert t.current().get('appearanceDarkCodeThemeId')=='gruvbox'
    assert active['on'] is True


def check_live_apply_probes_running_renderer_before_write():
    reset_stubs()
    d=make_temp()
    root=pathlib.Path(d.name)
    old_env=os.environ.get('HEARTH_TEST_ROOT')
    os.environ['HEARTH_TEST_ROOT']=str(root)
    try:
        t.init_paths()
        t.HOME.mkdir(parents=True,exist_ok=True)
        t.CONFIG.write_text("model='gpt'\n",encoding='utf-8')
        before=t.CONFIG.read_bytes()
        exe=root/'Hearth.exe'
        exe.touch()
        t.renderer_path=lambda:exe
        def hung_probe(start=False,**kw):
            raise ValueError('Older or unresponsive Hearth renderer is running.')
        t.control=hung_probe
        try:t.apply('yukimi-live')
        except ValueError as ex:
            assert 'unresponsive' in str(ex) or 'Older' in str(ex)
        else:raise AssertionError('live apply must fail probe before palette write')
        assert t.CONFIG.read_bytes()==before and t.read('history',[])==[]
    finally:
        if old_env is not None:os.environ['HEARTH_TEST_ROOT']=old_env
        t.init_paths()


def check_undo_skip_conflicts_color_group():
    reset_stubs()
    # 1. Plain undo conflict names --skip-conflicts
    setup("[desktop]\nappearanceTheme='dark'\n")
    t.apply('nord')
    t.CONFIG.write_text(t.CONFIG.read_text(encoding='utf-8').replace('#88c0d0','#123456'),encoding='utf-8')
    try:t.apply(None)
    except ValueError as ex:
        assert '--skip-conflicts' in str(ex)
    else:raise AssertionError('plain undo must block conflict')

    # 2. Color-group rule: one chrome color changed -> whole chrome color group kept, code theme & mode restored
    setup("[desktop]\nappearanceTheme='light'\nappearanceDarkCodeThemeId='monokai'\n")
    t.apply('nord')
    t.CONFIG.write_text(t.CONFIG.read_text(encoding='utf-8').replace('#88c0d0','#123456'),encoding='utf-8')
    t.apply(None,skip_conflicts=True)
    d=t.current()
    assert d['appearanceTheme']=='light'
    assert d['appearanceDarkCodeThemeId']=='monokai'
    chrome=d['appearanceDarkChromeTheme']
    assert chrome['accent']=='#123456'
    assert chrome['surface']==t.CAT['nord']['surface']
    assert chrome['ink']==t.CAT['nord']['ink']
    assert chrome['semanticColors']['diffAdded']==t.CAT['nord']['added']
    assert t.read('history',[])==[]

    # 3. Non-color key changed (codeThemeId) -> untouched chrome color group fully restored and pruned
    setup("model='gpt'\n")
    t.apply('nord')
    t.CONFIG.write_text(t.CONFIG.read_text(encoding='utf-8').replace('appearanceDarkCodeThemeId = "nord"','appearanceDarkCodeThemeId = "dracula"'),encoding='utf-8')
    t.apply(None,skip_conflicts=True)
    d=t.current()
    assert d['appearanceDarkCodeThemeId']=='dracula'
    assert 'appearanceDarkChromeTheme' not in d
    assert d.get('appearanceTheme') is None
    assert t.read('history',[])==[]

    # 4. --skip-conflicts with no conflict = normal undo
    setup("model='gpt'\n")
    t.apply('nord')
    t.apply(None,skip_conflicts=True)
    assert tomllib.loads(t.CONFIG.read_text(encoding='utf-8'))=={'model':'gpt'}


def check_create_solarized_base_and_unknown_id():
    reset_stubs()
    setup("model='gpt'\n")
    p={**t.CAT['solarized-light'],'name':'Solarized Custom','accent':'#cb4b16'}
    t.create('solarized-custom',p,base='solarized-light')
    assert 'solarized-custom' in t.library()
    bad={**t.CAT['solarized-light'],'name':'Low Ink','ink':'#778899'}
    try:t.create('low-ink',bad,base='solarized-light')
    except ValueError as ex:assert '4.5:1' in str(ex)
    else:raise AssertionError('modified low-contrast ink must still be rejected')

    try:t.apply('definitely-no-such-theme')
    except ValueError as ex:assert 'Unknown theme' in str(ex) or 'unknown theme' in str(ex).lower()
    else:raise AssertionError('unknown theme must raise readable ValueError')


def check_status_recovers_pending_only_when_present():
    reset_stubs()
    temp,pending=crash_at('after_config')
    assert pending.exists()
    st=t.status()
    assert not pending.exists()
    assert st['undo']==1 and 'nord' in st['active']


def check_cli_scene_flags_and_old_protocol_note():
    d=make_temp()
    root=pathlib.Path(d.name)
    env={**os.environ,'HEARTH_TEST_ROOT':str(root)}
    # Mutually exclusive --fps and --preset
    p=subprocess.run([sys.executable,'-B',str(SCRIPT),'scene','--fps','30','--preset','efficiency'],
                     cwd=str(WORKTREE),env=env,capture_output=True,text=True,timeout=10)
    assert p.returncode!=0 and ('preset' in p.stderr.lower() and 'fps' in p.stderr.lower()),p.stderr

    # Test in-process main() dispatch for scene --preset / --motion and old renderer note
    calls=[]
    old_env=os.environ.get('HEARTH_TEST_ROOT')
    os.environ['HEARTH_TEST_ROOT']=str(root)
    try:
        t.init_paths()
        t.HOME.mkdir(parents=True,exist_ok=True)
        def fake_ctrl(start=False,**kw):
            calls.append((start,kw))
            return {'scene':'yukimi','enabled':True,'visible':True,'controllerVisible':False,'opacity':27,'fps':kw.get('fps',60)}
        t.control=fake_ctrl
        old_argv=sys.argv
        try:
            for argv in (['themes.py','scene','--preset','efficiency','--motion','always'],
                         ['themes.py','scene','--preset','full']):
                sys.argv=argv
                buf=io.StringIO()
                with redirect_stdout(buf):t.main()
                out=json.loads(buf.getvalue())
            assert calls[0][0] is True and calls[0][1]['fps']==60 and calls[0][1]['motion']=='always'
            assert calls[1][1]['fps']==120

            # status adds note when old renderer omits protocol
            t.control=lambda *a,**kw:t.add_renderer_note({'scene':'yukimi','enabled':True,'opacity':27,'fps':120})
            sys.argv=['themes.py','status']
            buf=io.StringIO()
            with redirect_stdout(buf):t.main()
            st=json.loads(buf.getvalue())
            assert st['renderer']['note']=='Older Hearth renderer. Restart Hearth for full status.'
        finally:
            sys.argv=old_argv
    finally:
        if old_env is not None:os.environ['HEARTH_TEST_ROOT']=old_env
        t.init_paths()
        reset_stubs()


NEW_CHECKS=[
    ('isolation_seam',check_isolation_seam),
    ('missing_config_and_missing_home',check_missing_config_and_missing_home),
    ('no_overwrite_concurrent_create',check_no_overwrite_concurrent_create),
    ('symlink_write_through',check_symlink_write_through),
    ('windows_line_endings',check_windows_line_endings),
    ('hex_case_insensitive',check_hex_case_insensitive),
    ('malformed_and_tomlkit_errors',check_malformed_and_tomlkit_errors),
    ('dotted_and_scattered_refusal',check_dotted_and_scattered_refusal),
    ('stop_and_undo_need_no_exe_and_palette_only',check_stop_and_undo_need_no_exe_and_palette_only),
    ('live_apply_probes_running_renderer_before_write',check_live_apply_probes_running_renderer_before_write),
    ('undo_skip_conflicts_color_group',check_undo_skip_conflicts_color_group),
    ('create_solarized_base_and_unknown_id',check_create_solarized_base_and_unknown_id),
    ('status_recovers_pending_only_when_present',check_status_recovers_pending_only_when_present),
    ('cli_scene_flags_and_old_protocol_note',check_cli_scene_flags_and_old_protocol_note),
]

failures=[]
for name,fn in NEW_CHECKS:
    try:
        fn()
        print('PASS',name)
    except Exception as ex:
        failures.append((name,ex))
        print(f'FAIL {name}: {type(ex).__name__}: {ex}')

print(f'new checks: {len(NEW_CHECKS)-len(failures)}/{len(NEW_CHECKS)} passed, {len(failures)} failed')
if failures:
    sys.exit(1)
