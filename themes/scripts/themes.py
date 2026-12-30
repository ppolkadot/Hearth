"""User-scoped Codex desktop themes. Only touch the desktop color settings."""
import _winapi, argparse, contextlib, ctypes, hashlib, json, os, re, subprocess, sys, tempfile, time, tomllib
from pathlib import Path
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE/'vendor'))
import tomlkit

CAT=json.loads((HERE.parent/'assets/catalog.json').read_text('utf-8'))
CODES=set('ayu catppuccin codex dracula everforest github gruvbox linear lobster material matrix monokai absolutely night-owl nord notion og oscurange one proof raycast rose-pine sentry solarized temple tokyo-night vercel vscode-plus xcode'.split())
COLORS='surface ink accent added removed skill'.split()
SCENES={'christmas-hearth':'Hearth','alpine-dusk':'Alpine','yukimi':'Yukimi','yamada':'Yamada','noel':'Noel','autumn':'Autumn'}
# Scenes that need a picture of this PC, and the name of their live theme.
ARTWORK={'yamada':('Yamada/portrait.jpg','Yamada Live'),'noel':('Noel/room.png','Noël Live'),'autumn':('Autumn/courtyard.jpg','Autumn Courtyard Live')}
LIVE={k+'-live':k for k in SCENES}
HEX_RE=re.compile(r'^#[0-9a-fA-F]{6}$')
TIMEOUT_MSG='No reply from Hearth. The request was dropped if it had not started. Run status to check.'
LAYOUT_MSG='Unsupported dotted or scattered [desktop] layout in config.toml. Rewrite [desktop] as standard TOML tables and retry.'

_k32=ctypes.WinDLL('kernel32',use_last_error=True)
_k32.OpenEventW.argtypes=[ctypes.c_uint,ctypes.c_int,ctypes.c_wchar_p]
_k32.OpenEventW.restype=ctypes.c_void_p
_k32.CreateMutexW.argtypes=[ctypes.c_void_p,ctypes.c_int,ctypes.c_wchar_p]
_k32.CreateMutexW.restype=ctypes.c_void_p
_k32.WaitForSingleObject.argtypes=[ctypes.c_void_p,ctypes.c_uint]
_k32.WaitForSingleObject.restype=ctypes.c_uint
_k32.ReleaseMutex.argtypes=[ctypes.c_void_p]
_k32.ReleaseMutex.restype=ctypes.c_int
_k32.CloseHandle.argtypes=[ctypes.c_void_p]
_k32.CloseHandle.restype=ctypes.c_int

def require(test,msg):
    if not test: raise ValueError(msg)

def init_paths():
    global TEST_ROOT,SUFFIX,DATA,HOME,CONFIG,STORE,PIPE,SHOW_EVENT,OP_MUTEX
    raw=os.environ.get('HEARTH_TEST_ROOT')
    if raw:
        require(Path(raw).is_absolute(),'HEARTH_TEST_ROOT must be an absolute path')
        TEST_ROOT=raw
        SUFFIX='.'+hashlib.sha256(raw.encode('utf-8')).hexdigest()[:12]
        DATA=Path(raw)
        HOME=DATA/'codex'
    else:
        TEST_ROOT=None
        SUFFIX=''
        DATA=Path(os.environ.get('LOCALAPPDATA') or Path.home()/'AppData/Local')/'Hearth'
        HOME=Path(os.getenv('CODEX_HOME') or Path.home()/'.codex')
    CONFIG=HOME/'config.toml'
    STORE=HOME/'hearth-themes'
    PIPE=r'\\.\pipe\Hearth.Codex.Controls.v1'+SUFFIX
    SHOW_EVENT=r'Local\Hearth.Codex.Show'+SUFFIX
    OP_MUTEX=r'Local\Hearth.Codex.Operation'+SUFFIX

init_paths()

def norm_val(v):
    return v.lower() if isinstance(v,str) and HEX_RE.match(v) else v

def val_eq(a,b):
    return type(a) is type(b) and norm_val(a)==norm_val(b)

def validate(p):
    require(isinstance(p,dict) and set(p)==set(COLORS+['code','mode','contrast','name']),'Unexpected or missing theme fields')
    require(isinstance(p['name'],str) and re.fullmatch(r'[\w .()\-]{1,64}',p['name']),'Invalid name')
    require(p['mode'] in ('light','dark') and p['code'] in CODES,'Invalid mode or code theme')
    require(type(p['contrast']) is int and 0<=p['contrast']<=100,'Invalid UI contrast')
    for k in COLORS: require(HEX_RE.fullmatch(str(p[k])) and isinstance(p[k],str),'Expected #RRGGBB for '+k)
    return p

def ratio(p):
    def lum(k):
        a=[v/255 for v in bytes.fromhex(p[k][1:])]
        return sum(w*(v/12.92 if v<=.04045 else ((v+.055)/1.055)**2.4) for w,v in zip([.2126,.7152,.0722],a))
    a,b=sorted([lum('ink'),lum('surface')])
    return (b+.05)/(a+.05)

def _event_open(name):
    h=_k32.OpenEventW(0x00100000,0,name)
    if h:
        _k32.CloseHandle(h)
        return True
    return False

def running():
    return False if CONFIG!=HOME/'config.toml' else _event_open(SHOW_EVENT)

def live():
    if CONFIG!=HOME/'config.toml':return False
    for base,marker in SCENES.items():
        if _event_open('Local\\Hearth.Codex.'+marker+'Active'+SUFFIX):
            return base+'-live'
    return False

def renderer_path():
    if HERE.parents[1].name=='skills' and (HERE.parents[2]/'.codex-plugin/plugin.json').is_file():
        return HERE.parents[2]/'release/Hearth.exe'
    local=HERE.parent.parent/'release/Hearth.exe'
    return local if local.is_file() else Path.home()/'Hearth/release/Hearth.exe'

def preflight_renderer():
    exe=renderer_path()
    require(exe.is_file(),'Hearth renderer missing. Install Hearth at '+str(exe.parent.parent)+'.')
    return exe

def launch_renderer(exe):
    return subprocess.Popen([str(exe),'--background'],cwd=exe.parent,stdin=subprocess.DEVNULL,
                            stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)

def add_renderer_note(reply):
    if isinstance(reply,dict) and 'error' not in reply and 'protocol' not in reply and 'copied' not in reply:
        return {**reply,'note':'Older Hearth renderer. Restart Hearth for full status.'}
    return reply

def _wait_ov(ov,err,deadline):
    if err==_winapi.ERROR_IO_PENDING:
        ms=int((deadline-time.monotonic())*1000)
        if ms<=0 or _winapi.WaitForSingleObject(ov.event,ms)!=_winapi.WAIT_OBJECT_0:
            ov.cancel()
            with contextlib.suppress(OSError):ov.GetOverlappedResult(True)
            raise ValueError(TIMEOUT_MSG)
    return ov.GetOverlappedResult(True)[0]

def control(start=False,timeout=6.0,**options):
    require(CONFIG==HOME/'config.toml','Renderer unavailable in isolated tests')
    payload=json.dumps(options).encode('utf-8')+b'\n'
    require(len(payload)<=1024,'Control request exceeds 1023 bytes')
    deadline=time.monotonic()+timeout
    launched=False
    saw_running=False
    proc=None
    while True:
        try:
            handle=_winapi.CreateFile(PIPE,_winapi.GENERIC_READ|_winapi.GENERIC_WRITE,0,0,
                                      _winapi.OPEN_EXISTING,_winapi.FILE_FLAG_OVERLAPPED|0x00110000,0)
            break
        except OSError as e:
            err=getattr(e,'winerror',None)
            if err==5:raise ValueError('Hearth control pipe is owned by another Windows account.') from e
            if err not in (2,231):raise
            if err==2:
                alive=running() or bool(live())
                saw_running=saw_running or alive
                if not alive and not launched:
                    if not start:return None
                    exe=preflight_renderer()
                    proc=launch_renderer(exe)
                    launched=True
                    deadline=max(deadline,time.monotonic()+15.0)
                elif launched and proc is not None and hasattr(proc,'poll') and proc.poll() not in (None,0) and not running():
                    raise ValueError(f'Hearth renderer exited immediately (code {proc.returncode}). Install .NET 10 Desktop Runtime x64.') from e
            if time.monotonic()>=deadline:
                if err==2 and saw_running and not launched:
                    raise ValueError('Older or unresponsive Hearth renderer is running. Close or restart Hearth and retry.') from e
                raise ValueError('Hearth controller unavailable') from e
            time.sleep(0.025)
    try:
        if time.monotonic()>=deadline:raise ValueError('Hearth controller unavailable')
        ov_w,err_w=_winapi.WriteFile(handle,payload,overlapped=True)
        _wait_ov(ov_w,err_w,deadline)
        buf=bytearray()
        while b'\n' not in buf:
            if time.monotonic()>=deadline:raise ValueError(TIMEOUT_MSG)
            try:
                ov_r,err_r=_winapi.ReadFile(handle,4096,overlapped=True)
                n=_wait_ov(ov_r,err_r,deadline)
            except OSError as e:
                if getattr(e,'winerror',None) in (109,232,233):break
                raise
            if n==0:break
            buf.extend(ov_r.getbuffer()[:n])
            require(len(buf)<=65536,'Invalid renderer response')
    finally:
        _winapi.CloseHandle(handle)
    require(b'\n' in buf,TIMEOUT_MSG)
    try:reply=json.loads(bytes(buf.split(b'\n',1)[0]).decode('utf-8'))
    except ValueError as e:raise ValueError('Invalid renderer response') from e
    require(isinstance(reply,dict),'Invalid renderer response')
    require('error' not in reply,reply.get('error','Invalid renderer response'))
    return add_renderer_note(reply)

def library():
    cat={**CAT,**read('custom',{})}
    for base in ('christmas-hearth','alpine-dusk','yukimi'):
        if base in cat:cat[base+'-live']={**cat[base],'name':cat[base]['name']+' Live'}
    for base,(picture,name) in ARTWORK.items():
        if base in cat and (DATA/picture).is_file():cat[base+'-live']={**cat[base],'name':name}
    return cat

def probe_live_renderer():
    if CONFIG!=HOME/'config.toml':
        preflight_renderer()
        return
    if control(start=False,timeout=2.0) is None:
        preflight_renderer()

def animate(enabled):
    if not enabled:
        if not live():return
        control(action='off')
        require(not live(),'Could not stop scene')
        return
    base=LIVE[enabled]
    # Hearth supplies the scene's own opacity and FPS unless the user has adjusted them.
    result=control(True,scene=base,action='on')
    require(result and result.get('enabled') and result.get('scene')==base,'Could not start scene')

def read(key,default):
    f=STORE/(key+'.json')
    return json.loads(f.read_text('utf8')) if f.exists() else default

def write(file,data,original=None):
    p=Path(file)
    target=Path(os.path.realpath(p)) if p.is_symlink() else p
    require(target.parent.is_dir(),f'Codex home directory missing: {target.parent}. Open Codex once first.')
    fd,name=tempfile.mkstemp(dir=target.parent)
    try:
        with os.fdopen(fd,'wb') as f:
            f.write(data)
            f.flush()
            os.fsync(f.fileno())
        if original is False:
            try:os.rename(name,target)
            except FileExistsError as e:raise ValueError('Config changed concurrently. Retry.') from e
        else:
            if original is not None:
                try:cur=target.read_bytes()
                except FileNotFoundError as e:raise ValueError('Config changed concurrently. Retry.') from e
                require(cur==original,'Config changed concurrently. Retry.')
            os.replace(name,target)
    finally:
        Path(name).unlink(missing_ok=True)

def save(key,data):
    write(STORE/(key+'.json'),json.dumps(data,indent=2).encode())

@contextlib.contextmanager
def operation_lock(timeout=20.0):
    h=_k32.CreateMutexW(None,0,OP_MUTEX)
    if not h:raise ctypes.WinError(ctypes.get_last_error())
    acquired=False
    try:
        res=_k32.WaitForSingleObject(h,int(max(0,timeout)*1000))
        if res in (0,0x80):acquired=True
        elif res==0x102:raise ValueError('Another Hearth theme command is in progress. Retry in a moment.')
        else:raise ctypes.WinError(ctypes.get_last_error())
        yield
    finally:
        if acquired:_k32.ReleaseMutex(h)
        _k32.CloseHandle(h)

@contextlib.contextmanager
def lock(timeout=5.0):
    import msvcrt
    require(CONFIG.parent.is_dir(),f'Codex home directory missing: {CONFIG.parent}. Open Codex once first.')
    STORE.mkdir(parents=True,exist_ok=True)
    deadline=time.monotonic()+timeout
    with (STORE/'lock').open('a+b') as f:
        locked=False
        while True:
            try:
                f.seek(0)
                msvcrt.locking(f.fileno(),msvcrt.LK_NBLCK,1)
                locked=True
                break
            except OSError:
                if time.monotonic()>=deadline:
                    raise ValueError('Theme settings file lock is busy. Retry in a moment.')
                time.sleep(0.02)
        try:yield
        finally:
            if locked:
                f.seek(0)
                with contextlib.suppress(OSError):msvcrt.locking(f.fileno(),msvcrt.LK_UNLCK,1)

def fields(p):
    stem='appearance'+p['mode'].title()
    chrome=stem+'ChromeTheme.'
    return {'appearanceTheme':p['mode'],stem+'CodeThemeId':p['code'],
            **{chrome+k:p[k] for k in ('surface','ink','accent','contrast')},
            chrome+'accentSource':'custom',
            **{chrome+'semanticColors.'+k:p[v] for k,v in [('diffAdded','added'),('diffRemoved','removed'),('skill','skill')]}}

def lookup(d,k):
    for part in k.split('.'):
        if not hasattr(d,'get') or part not in d:return None
        d=d[part]
    return d

def change(d,k,value):
    *path,last=k.split('.')
    for part in path:
        if part not in d:
            if value is None:return
            d[part]={}
        d=d[part]
        require(hasattr(d,'get'),'Cannot change a theme field through a non-table setting: '+k)
    if value is None:d.pop(last,None)
    else:d[last]=value

def created_tables(root,keys):
    created=set()
    for key in keys:
        path=('desktop',)
        cursor=root
        if 'desktop' not in cursor:
            created.add(path)
            cursor={}
        else:
            cursor=cursor['desktop']
            require(hasattr(cursor,'get'),'Desktop settings must be a table')
        parts=key.split('.')[:-1]
        for part in parts:
            path+=(part,)
            if path in created:continue
            if not hasattr(cursor,'get') or part not in cursor:
                created.add(path)
                cursor={}
            else:
                cursor=cursor[part]
                require(hasattr(cursor,'get'),'Cannot change a theme field through a non-table setting: '+key)
    return [list(path) for path in sorted(created,key=lambda x:(len(x),x))]

def prune_tables(root,paths):
    for path in sorted(paths,key=len,reverse=True):
        if not path:continue
        parent=root
        for part in path[:-1]:
            if not hasattr(parent,'get') or part not in parent:
                parent=None
                break
            parent=parent[part]
        if parent is None or not hasattr(parent,'get'):continue
        child=parent.get(path[-1])
        if hasattr(child,'__len__') and hasattr(child,'pop') and len(child)==0:
            parent.pop(path[-1],None)

def parse_toml(text):
    try:return tomllib.loads(text)
    except tomllib.TOMLDecodeError as e:
        raise ValueError('Invalid TOML in config.toml: '+' '.join(str(e).splitlines())) from e

def parse_doc(text):
    try:return tomlkit.parse(text)
    except tomlkit.exceptions.TOMLKitError as e:
        raise ValueError('Invalid TOML in config.toml: '+' '.join(str(e).splitlines())) from e

def current():
    if not CONFIG.exists():return {}
    desktop=parse_toml(CONFIG.read_text('utf-8-sig')).get('desktop',{})
    require(isinstance(desktop,dict),'Desktop settings must be a table')
    return desktop

def legacy_transition(previous,next_history):
    if len(next_history)==len(previous)+1 and next_history[:-1]==previous:
        item=next_history[-1]
        return item['before'],item['after']
    if len(next_history)==len(previous) and previous and previous[1:]==next_history[:-1]:
        item=next_history[-1]
        return item['before'],item['after']
    if len(previous)==len(next_history)+1 and previous[:-1]==next_history:
        item=previous[-1]
        return item['after'],item['before']
    raise ValueError('Interrupted theme change has an unknown legacy journal. Keep pending.json and inspect settings before retrying.')

def matches_settings(desktop,values):
    return all(val_eq(lookup(desktop,key),value) for key,value in values.items())

def recover_pending():
    """Recover one journal while the caller holds the settings lock."""
    file=STORE/'pending.json'
    if not file.exists():return
    journal=json.loads(file.read_text('utf8'))
    require(isinstance(journal,dict),'Interrupted theme journal is invalid. Keep pending.json and inspect settings before retrying.')
    previous=journal.get('previous')
    next_history=journal.get('next')
    require(isinstance(previous,list) and isinstance(next_history,list),'Interrupted theme journal is invalid. Keep pending.json and inspect settings before retrying.')
    if 'config_before' in journal and 'config_after' in journal:
        before,after=journal['config_before'],journal['config_after']
    else:
        before,after=legacy_transition(previous,next_history)
    require(isinstance(before,dict) and isinstance(after,dict),'Interrupted theme journal is invalid. Keep pending.json and inspect settings before retrying.')
    desktop=current()
    if matches_settings(desktop,before):
        save('history',previous)
    elif matches_settings(desktop,after):
        save('history',next_history)
    else:
        raise ValueError('Interrupted theme change conflicts with current settings. No settings were changed. Keep pending.json and resolve the conflict before retrying.')
    file.unlink()

def status():
    if (STORE/'pending.json').exists():
        with lock():recover_pending()
    d=current()
    names=[k for k,p in library().items() if all(val_eq(lookup(d,key),v) for key,v in fields(p).items())]
    running_scene=live()
    for base in SCENES:
        if base+'-live' in names:names.remove(base if running_scene==base+'-live' else base+'-live')
    return dict(animation=running_scene or 'off',active=names,mode=d.get('appearanceTheme','system'),dark=d.get('appearanceDarkCodeThemeId'),light=d.get('appearanceLightCodeThemeId'),undo=len(read('history',[])))

def _simulate_undo(encoded,before,created):
    try:
        sim_exp=parse_toml(encoded)
        sim_doc=parse_doc(encoded)
        sim_desk=sim_exp.get('desktop',{})
        sim_doc_desk=sim_doc['desktop']
        for k,v in before.items():
            change(sim_desk,k,v)
            change(sim_doc_desk,k,v)
        prune_tables(sim_exp,created)
        prune_tables(sim_doc,created)
        sim_out=tomlkit.dumps(sim_doc)
    except tomlkit.exceptions.TOMLKitError as e:
        raise ValueError(LAYOUT_MSG) from e
    require(parse_toml(sim_out)==sim_exp,LAYOUT_MSG)

def apply(key,palette_only=False,skip_conflicts=False):
    if key is None:
        if not palette_only and live():
            try:animate(False)
            except (OSError,ValueError) as e:
                raise ValueError('Overlay could not be stopped; palette was not changed. Undo colors only with: python themes.py undo --palette. '+str(e)) from e
            return status()
        apply_palette(None,skip_conflicts=skip_conflicts)
        return status()
    cat=library()
    enabled=key in LIVE
    if enabled:
        require(key in cat,'Missing local palette or portrait for '+key)
        probe_live_renderer()
    else:
        require(key in cat,f'Unknown theme: {key}. Run list to browse available themes.')
    changed=apply_palette(key.removesuffix('-live') if enabled else key)
    try:animate(key if enabled else False)
    except (OSError,ValueError) as e:
        if not changed:
            raise ValueError('Palette unchanged; animation was not updated. Check status with: python themes.py status. '+str(e)) from e
        if enabled:
            raise ValueError('Palette was applied, but animation did not start. Undo the palette with: python themes.py undo --palette. '+str(e)) from e
        raise ValueError('Palette was applied, but the existing animation may still be running. Undo the palette with: python themes.py undo --palette. '+str(e)) from e
    return status()

def apply_palette(key,skip_conflicts=False):
    with lock():
        recover_pending()
        existed=CONFIG.exists()
        raw=CONFIG.read_bytes() if existed else b''
        text=raw.decode('utf-8-sig')
        expected=parse_toml(text)
        doc=parse_doc(text)
        desktop_missing='desktop' not in doc
        desktop=expected.get('desktop',{})
        require(isinstance(desktop,dict),'Desktop settings must be a table')
        if desktop_missing:doc['desktop']=tomlkit.table()
        doc_desktop=doc['desktop']
        require(hasattr(doc_desktop,'get'),'Desktop settings must be a table')
        previous=read('history',[])
        history=list(previous)
        if key is None:
            require(history,'No saved changes to undo')
            item=history[-1]
            mismatched={k for k,v in item['after'].items() if not val_eq(lookup(desktop,k),v)}
            if mismatched and not skip_conflicts:
                raise ValueError('Appearance changed outside Hearth. Undo stopped to protect newer settings. Use --skip-conflicts to restore only unchanged settings.')
            blocked=set(mismatched)
            for k in list(mismatched):
                if 'ChromeTheme.' in k:
                    prefix=k.split('ChromeTheme.',1)[0]+'ChromeTheme.'
                    blocked.update(ak for ak in item['after'] if ak.startswith(prefix))
            updates={k:v for k,v in item['before'].items() if k not in blocked}
            history.pop()
            next_history=history[-50:]
            if not updates:
                save('history',next_history)
                return True
            config_before={k:lookup(desktop,k) for k in updates}
            config_after=updates
            cleanup=item.get('created_tables',[])
        else:
            cat=library()
            require(key in cat,f'Unknown theme: {key}. Run list to browse available themes.')
            updates=fields(validate(cat[key]))
            before={k:lookup(desktop,k) for k in updates}
            if all(val_eq(before[k],updates[k]) for k in updates):return False
            cleanup=[]
            created=created_tables(expected,updates)
            history.append(dict(id=key,before=before,after=updates,created_tables=created))
            config_before=before
            config_after=updates
        try:
            for k,v in updates.items():
                change(desktop,k,v)
                change(doc_desktop,k,v)
            if key is None:
                prune_tables(expected,cleanup)
                prune_tables(doc,cleanup)
            elif desktop_missing:
                expected['desktop']=desktop
            encoded=tomlkit.dumps(doc)
        except tomlkit.exceptions.TOMLKitError as e:
            raise ValueError(LAYOUT_MSG) from e
        require(parse_toml(encoded)==expected,LAYOUT_MSG)
        if key is not None:
            _simulate_undo(encoded,before,created)
        if '\r\n' in text and '\n' not in text.replace('\r\n',''):
            encoded=encoded.replace('\r\n','\n').replace('\n','\r\n')
        data=(b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+encoded.encode('utf-8')
        next_history=history[-50:]
        save('pending',dict(previous=previous,next=next_history,config_before=config_before,config_after=config_after))
        write(CONFIG,data,raw if existed else False)
        save('history',next_history)
        (STORE/'pending.json').unlink()
        result=status()
        require(key is None or key in result['active'] or key+'-live' in result['active'],'Theme settings were overwritten')
        return True

def create(key,p,replace=False,base=None):
    require(re.fullmatch('[a-z][a-z0-9-]{0,63}',key) and key not in CAT and key not in LIVE,'Use a unique lowercase slug')
    validate(p)
    sources=[CAT[base]] if base in CAT else (list(CAT.values()) if base is None else [])
    unchanged_builtin=any(val_eq(p['ink'],b['ink']) and val_eq(p['surface'],b['surface']) for b in sources)
    require(unchanged_builtin or ratio(p)>=4.5,'Text contrast must reach 4.5:1')
    with lock():
        recover_pending()
        custom=read('custom',{})
        require(key not in custom or replace,'Name exists. Choose another ID or use --replace.')
        custom[key]=p
        save('custom',custom)

def main():
    parser=argparse.ArgumentParser()
    sub=parser.add_subparsers(dest='cmd',required=True)
    scene=sub.add_parser('scene')
    scene.add_argument('id',nargs='?',choices=list(SCENES))
    scene.add_argument('--opacity',type=int)
    scene.add_argument('--fps',type=int)
    scene.add_argument('--preset',choices=['efficiency','full'])
    scene.add_argument('--motion',choices=['auto','always'])
    scene.add_argument('--action',choices=['on','off','copy','quit'])
    sub.add_parser('preview').add_argument('id',choices=list(SCENES))
    sub.add_parser('animation').add_argument('state',choices=['off','on'])
    for k in ['status','picker']:sub.add_parser(k)
    undo=sub.add_parser('undo')
    undo.add_argument('--palette',action='store_true')
    undo.add_argument('--skip-conflicts',action='store_true')
    sub.add_parser('list').add_argument('query',nargs='?',default='')
    for k in ['show','apply']:sub.add_parser(k).add_argument('id')
    c=sub.add_parser('create')
    c.add_argument('id')
    c.add_argument('--base',default='tokyo-night')
    for key in COLORS+['name','code','mode','contrast']:c.add_argument('--'+key,type=int if key=='contrast' else str)
    for k in ['apply','replace']:c.add_argument('--'+k,action='store_true')
    a=parser.parse_args()
    cat=library()
    if a.cmd in ('picker','list'):
        if a.cmd=='picker':a.query=''
        for k,p in cat.items():
            if a.query.lower() in (k+' '+p['name']+' '+p['mode']).lower():print(k,p['mode'],p['surface'],p['accent'])
        return
    if a.cmd=='show':
        require(a.id in cat,f'Unknown theme: {a.id}. Run list to browse available themes.')
        print(json.dumps(cat[a.id],indent=2))
        return
    if a.cmd=='preview':
        require(a.id+'-live' in cat,'Scene unavailable')
        exe=preflight_renderer()
        process=subprocess.run([str(exe),'--preview',a.id],cwd=exe.parent,timeout=20)
        path=DATA/'Previews'/(a.id+'.png')
        require(process.returncode==0 and path.is_file(),'Could not render preview')
        print(json.dumps(dict(preview=str(path)),indent=2))
        return
    if a.cmd=='status':
        result=status()
        try:result['renderer']=control(timeout=1.0)
        except (OSError,ValueError) as e:
            result['renderer']={'error':'Hearth is running but does not respond.' if str(e)==TIMEOUT_MSG else str(e)}
        print(json.dumps(result,indent=2))
        return
    with operation_lock():
        cat=library()
        if a.cmd=='create':
            require(a.base in cat,f'Unknown base theme: {a.base}. Run list to browse available themes.')
            p={**cat[a.base],'name':a.id.replace('-',' ').title()}
            p.update({k:v for k,v in vars(a).items() if k in p and v is not None})
            create(a.id,p,a.replace,base=a.base)
            result=apply(a.id) if a.apply else p
        elif a.cmd=='scene':
            require(a.fps is None or a.preset is None,'Use either --fps or --preset, not both')
            fps={'efficiency':60,'full':120}[a.preset] if a.preset else a.fps
            require(a.opacity is None or 2<=a.opacity<=40,'Opacity must be 2 to 40')
            require(fps is None or 0<=fps<=120,'FPS must be 0 to 120')
            require(not a.id or a.id+'-live' in cat,'Scene unavailable')
            action=a.action or ('on' if a.id else None)
            start=action not in ('off','quit') and bool(action in ('on','copy') or a.opacity is not None or fps is not None or a.motion is not None)
            opts=dict(scene=a.id,action=action,opacity=a.opacity,fps=fps)
            if a.motion is not None:opts['motion']=a.motion
            result=control(start,**opts) or {'enabled':False}
        elif a.cmd=='animation':
            if a.state=='on':result=control(True,action='on')
            else:
                animate(False)
                result=status()
        elif a.cmd=='undo':
            result=apply(None,palette_only=a.palette,skip_conflicts=a.skip_conflicts)
        else:
            result=apply(a.id)
    print(json.dumps(result,indent=2))

if __name__=='__main__':
    try:main()
    except (KeyError,ValueError,OSError,TypeError,subprocess.TimeoutExpired,tomlkit.exceptions.TOMLKitError) as e:
        sys.exit('Theme error: '+' '.join(str(e).splitlines()))
