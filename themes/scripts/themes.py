"""User-scoped Codex desktop themes. Only touch the desktop color settings."""
import ctypes, subprocess, time, argparse, contextlib, json, os, re, sys, tempfile, tomllib
from pathlib import Path
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE/'vendor'))
import tomlkit

HOME=Path(os.getenv('CODEX_HOME') or Path.home()/'.codex')
CONFIG=HOME/'config.toml'
STORE=HOME/'hearth-themes'
CAT=json.loads((HERE.parent/'assets/catalog.json').read_text())
CODES=set('ayu catppuccin codex dracula everforest github gruvbox linear lobster material matrix monokai absolutely night-owl nord notion og oscurange one proof raycast rose-pine sentry solarized temple tokyo-night vercel vscode-plus xcode'.split())
COLORS='surface ink accent added removed skill'.split()

def require(test,msg):
    if not test: raise ValueError(msg)

def validate(p):
    require(isinstance(p,dict) and set(p)==set(COLORS+['code','mode','contrast','name']),'Unexpected or missing theme fields')
    require(isinstance(p['name'],str) and re.fullmatch(r'[\w .()\-]{1,64}',p['name']),'Invalid name')
    require(p['mode'] in ('light','dark') and p['code'] in CODES,'Invalid mode or code theme')
    require(type(p['contrast']) is int and 0<=p['contrast']<=100,'Invalid UI contrast')
    for k in COLORS: require(re.fullmatch('#[0-9a-fA-F]{6}',p[k]),'Expected #RRGGBB for '+k)
    return p

def ratio(p):
    def lum(k):
        a=[v/255 for v in bytes.fromhex(p[k][1:])]
        return sum(w*(v/12.92 if v<=.04045 else ((v+.055)/1.055)**2.4) for w,v in zip([.2126,.7152,.0722],a))
    a,b=sorted([lum('ink'),lum('surface')])
    return (b+.05)/(a+.05)

def library():
    cat={**CAT,**read('custom',{})}
    if 'yukimi' in cat:
        cat['yukimi-live']={**cat['yukimi'],'name':'Yukimi Live'}
    return cat

def live():
    if CONFIG!=HOME/'config.toml':return False
    kernel=ctypes.WinDLL('kernel32')
    kernel.OpenEventW.restype=ctypes.c_void_p
    handle=kernel.OpenEventW(0x100000,0,r'Local\Hearth.Codex.YukimiActive')
    if not handle:return False
    kernel.CloseHandle(ctypes.c_void_p(handle))
    return True

def animate(enabled):
    if not enabled and not live():return
    exe=Path.home()/'Hearth/release/Hearth.exe'
    require(exe.is_file(),'Hearth renderer missing')
    subprocess.Popen([str(exe),'--torii' if enabled else '--off'],cwd=exe.parent,
                     stdin=subprocess.DEVNULL,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    for _ in range(60):
        time.sleep(.1)
        if live()==enabled:return
    raise ValueError('Could not confirm Hearth animation state')

def read(key,default):
    f=STORE/(key+'.json')
    return json.loads(f.read_text('utf8')) if f.exists() else default

def write(file,data,original=None):
    fd,name=tempfile.mkstemp(dir=file.parent)
    try:
        with os.fdopen(fd,'wb') as f:
            f.write(data)
            f.flush()
            os.fsync(f.fileno())
        if original is not None: require(file.read_bytes()==original,'Config changed concurrently. Retry.')
        os.replace(name,file)
    finally:
        Path(name).unlink(missing_ok=True)

def save(key,data):
    write(STORE/(key+'.json'),json.dumps(data,indent=2).encode())

@contextlib.contextmanager
def lock():
    import msvcrt
    STORE.mkdir(parents=True,exist_ok=True)
    with (STORE/'lock').open('a+b') as f:
        f.seek(0)
        msvcrt.locking(f.fileno(),msvcrt.LK_LOCK,1)
        yield

def fields(p):
    stem='appearance'+p['mode'].title()
    chrome=stem+'ChromeTheme.'
    return {'appearanceTheme':p['mode'],stem+'CodeThemeId':p['code'],
            **{chrome+k:p[k] for k in ('surface','ink','accent','contrast')},
            chrome+'accentSource':'custom',
            **{chrome+'semanticColors.'+k:p[v] for k,v in [('diffAdded','added'),('diffRemoved','removed'),('skill','skill')]}}

def lookup(d,k):
    for part in k.split('.'):
        d=d.get(part)
        if d is None: return None
    return d

def change(d,k,value):
    *path,last=k.split('.')
    for part in path:
        if part not in d:
            if value is None:return
            d[part]={}
        d=d[part]
    if value is None:d.pop(last,None)
    else:d[last]=value

def current():
    return tomllib.loads(CONFIG.read_text('utf-8-sig')).get('desktop',{})

def status():
    d=current()
    names=[k for k,p in library().items() if all(lookup(d,key)==v for key,v in fields(p).items())]
    running=live()
    if 'yukimi-live' in names:names.remove('yukimi' if running else 'yukimi-live')
    return dict(animation='yukimi-live' if running else 'off',active=names,mode=d.get('appearanceTheme','system'),dark=d.get('appearanceDarkCodeThemeId'),light=d.get('appearanceLightCodeThemeId'),undo=len(read('history',[])))

def apply(key):
    if key is None and live() and 'yukimi-live' in status()['active']:
        animate(False)
        return status()
    enabled=key=='yukimi-live'
    if enabled:require('yukimi-live' in library(),'Yukimi palette missing')
    result=apply_palette('yukimi' if enabled else key)
    animate(enabled)
    return status()

def apply_palette(key):
    with lock():
        raw=CONFIG.read_bytes()
        text=raw.decode('utf-8-sig')
        doc=tomlkit.parse(text)
        expected=tomllib.loads(text)
        require('desktop' in expected,'No desktop settings found')
        desktop=expected['desktop']
        history=read('history',[])
        if key is None:
            require(history,'No saved changes to undo')
            item=history[-1]
            require(all(lookup(desktop,k)==v for k,v in item['after'].items()),'Appearance changed outside Hearth. Undo stopped to protect newer settings.')
            updates=item['before']
            history.pop()
        else:
            updates=fields(validate(library()[key]))
            before={k:lookup(desktop,k) for k in updates}
            if before==updates:return status()
            history.append(dict(id=key,before=before,after=updates))
        for k,v in updates.items():
            change(desktop,k,v)
            change(doc['desktop'],k,v)
        encoded=tomlkit.dumps(doc)
        require(tomllib.loads(encoded)==expected,'Unrelated config changes detected')
        data=(b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+encoded.encode()
        save('pending',dict(previous=read('history',[]),next=history[-50:]))
        write(CONFIG,data,raw)
        save('history',history[-50:])
        (STORE/'pending.json').unlink()
        result=status()
        require(key is None or key in result['active'] or (key=='yukimi' and 'yukimi-live' in result['active']),'Theme settings were overwritten')
        return result

def create(key,p,replace=False):
    require(re.fullmatch('[a-z][a-z0-9-]{0,63}',key) and key not in CAT and key!='yukimi-live','Use a unique lowercase slug')
    validate(p)
    require(ratio(p)>=4.5,'Text contrast must reach 4.5:1')
    with lock():
        custom=read('custom',{})
        require(key not in custom or replace,'Name exists. Choose another ID or use --replace.')
        custom[key]=p
        save('custom',custom)

def main():
    parser=argparse.ArgumentParser()
    sub=parser.add_subparsers(dest='cmd',required=True)
    sub.add_parser('animation').add_argument('state',choices=['off','on'])
    for k in ['status','undo','picker']:sub.add_parser(k)
    sub.add_parser('list').add_argument('query',nargs='?',default='')
    for k in ['show','apply']:sub.add_parser(k).add_argument('id')
    c=sub.add_parser('create')
    c.add_argument('id')
    c.add_argument('--base',default='tokyo-night')
    for key in COLORS+['name','code','mode','contrast']:c.add_argument('--'+key,type=int if key=='contrast' else str)
    for k in ['apply','replace']:c.add_argument('--'+k,action='store_true')
    a=parser.parse_args()
    cat=library()
    if a.cmd=='picker':
        from picker import run
        return run(library,apply,status)
    if a.cmd=='list':
        for k,p in cat.items():
            if a.query.lower() in (k+' '+p['name']+' '+p['mode']).lower():print(k,p['mode'],p['surface'],p['accent'])
        return
    if a.cmd=='create':
        p={**cat[a.base],'name':a.id.replace('-',' ').title()}
        p.update({k:v for k,v in vars(a).items() if k in p and v is not None})
        create(a.id,p,a.replace)
        result=apply(a.id) if a.apply else p
    elif a.cmd=='animation':
        if a.state=='on':result=apply('yukimi-live')
        else:
            animate(False)
            result=status()
    elif a.cmd=='status':result=status()
    elif a.cmd=='show':result=cat[a.id]
    else:result=apply(a.id if a.cmd=='apply' else None)
    print(json.dumps(result,indent=2))

if __name__=='__main__':
    try:main()
    except (KeyError,ValueError,OSError,TypeError) as e:sys.exit('Theme error: '+str(e))
