import subprocess,json,pathlib
p=subprocess.Popen(['codex.exe','app-server'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,text=True,encoding='utf8')
try:
 def send(method,params,i=None):
    msg=dict(method=method,params=params)
    if i is not None:msg['id']=i
    p.stdin.write(json.dumps(msg)+'\n');p.stdin.flush()
    if i is not None:
        for line in p.stdout:
            r=json.loads(line)
            if r.get('id')==i:
                if 'error' in r:raise ValueError(r['error'])
                return r['result']
 send('initialize',dict(clientInfo=dict(name='hearth_check',version='1.0')),1)
 send('initialized',{})
 paths=['C:\\',str(pathlib.Path.home()/'Hearth'),str(pathlib.Path.cwd())]
 r=send('skills/list',dict(cwds=paths,forceReload=True),2)
 for row in r['data']:
    print(row['cwd'],[(s['name'],s.get('enabled'),s.get('path')) for s in row['skills'] if s['name'] in ('themes','hearth:themes')])
finally:
 p.stdin.close()
 p.terminate()
