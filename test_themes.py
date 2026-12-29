import sys, tempfile, pathlib, tomllib
sys.path.insert(0,'themes/scripts')
import themes as t
with tempfile.TemporaryDirectory() as temp:
    t.STORE=pathlib.Path(temp)/"test"
    t.CONFIG=pathlib.Path(temp)/"config.toml"
    t.CONFIG.write_text("[desktop]\nother = 42\n[desktop.appearanceDarkChromeTheme.fonts]\nui='My Font'\n")
    for k,p in t.CAT.items():
        t.validate(p)
        assert k in t.apply(k)['active']
        assert t.current()['other']==42
        assert t.current()['appearanceDarkChromeTheme']['fonts']['ui']=='My Font'
        t.apply(None)
        assert t.current().get('appearanceTheme') is None
    print(len(t.CAT),'apply/undo passes')
    t.create("test",{**t.CAT['nord'],'accent':'#ffaa55'})
    assert 'test' in t.apply('test')['active']
    t.CONFIG.write_text(t.CONFIG.read_text().replace('#ffaa55','#eeeeee'))
    try:t.apply(None)
    except ValueError:pass
    else:raise AssertionError
    print("custom and conflict passed")
