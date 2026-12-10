"""Interactive native regression; use only a fresh isolated build folder under bin/."""
import ctypes as c
from ctypes import wintypes as w
from pathlib import Path
import json, subprocess, sys, time
import psutil
import native_win as n

stage = Path(sys.argv[1]).resolve()
assert (n.R/'bin').resolve() in stage.parents and not (stage/'settings.txt').exists()
assert not any((p.info['name'] or '').lower()=='screenshot.exe' for p in psutil.process_iter(['name']))
(stage/'settings.txt').write_text('Mode=Rectangle\nDelay=0\nAutoCopy=False\nAutoSave=False\nAutoCopyEdits=False\n')
closed=[]
def launch(exe,title):
    p=subprocess.Popen([str(stage/exe)],cwd=stage); closed.append((p,title)); n.p=p
    return p,n.wait(lambda:next(iter(n.owned(title)),None),title)
def focus(p,h):
    assert n.pid(h)==p.pid; n.activate(h)
    if n.fg()!=h:
        # Existing dual-background fixture's hit-tested, owned caption click.
        pos=w.POINT(); assert n.getpos(c.byref(pos)); left,top,*_=n.rect(h); pt=w.POINT(left+65,top+12)
        z=n.api('SetWindowPos',w.BOOL,w.HWND,w.HWND,c.c_int,c.c_int,c.c_int,c.c_int,w.UINT)
        assert z(h,-1,0,0,0,0,0x13)
        try:
            assert n.position(pt.x,pt.y) and n.ancestor(n.hit(pt),2)==h and n.pid(n.hit(pt))==p.pid
            mouse(2,4)
        finally: z(h,-2,0,0,0,0,0x13); n.position(pos.x,pos.y)
    n.wait(lambda:n.fg()==h,'fixture foreground')
def mouse(*flags):
    a=(n.Input*len(flags))(*(n.Input(0,n.Data(mouse=n.Mouse(0,0,0,f,0,0))) for f in flags)); assert n.send(len(a),a,c.sizeof(n.Input))==len(a)
def send(p,h,events):
    n.p=p; n.inputs(h,*(n.Input(1,n.Data(key=n.Key(k,0,f,0,0))) for k,f in events))
def chord(*keys):return [(k,0) for k in keys]+[(k,2) for k in reversed(keys)]
def counts():
    v=w.WPARAM(); result=[]
    for i in range(2):
        assert n.pid(foreign)==other.pid and n.message(foreign,0x8009,i,0,2,500,c.byref(v)); result.append(v.value)
    return result
def windows(p):
    n.p=p; return n.owned('Screenshot Selection',True)
def ordinary():
    focus(other,foreign); a=counts(); send(other,foreign,chord(27)); n.wait(lambda:counts()==[v+1 for v in a],'ordinary Escape down/up')
def right_click(wins):
    original=w.POINT(); assert n.getpos(c.byref(original))
    try:
        for h in wins:
            l,t,r,b=n.rect(h); pt=w.POINT((l+r)//2,(t+b)//2)
            if n.position(pt.x,pt.y) and n.hit(pt)==h and n.pid(h)==app.pid:break
        else:raise AssertionError('no owned overlay under cursor')
        assert n.pid(n.fg()) in (app.pid,other.pid) and n.hit(pt)==h; mouse(8,16)
    finally:n.position(original.x,original.y)
clip=n.clip(); locked=False; failures=[]
try:
    app,home=launch('Screenshot.exe','Screenshot'); spare,sh=launch('Screenshot.exe','Screenshot'); other,foreign=launch('PasteReceiver.exe','Screenshot Paste Receiver')
    ordinary(); assert n.u.OpenClipboard(None); locked=True
    for label,keys,minimize in [('print',[44],False),('chord',[91,160,83],False),('print-min',[44],True),('chord-min',[91,160,83],True),('right-click',[44],False),('ctrl-n',[17,78],False)]:
        if minimize:n.u.ShowWindow(home,6); assert n.u.IsIconic(home)
        elif n.u.IsIconic(home):n.u.ShowWindow(home,9)
        target=(app,home) if label=='ctrl-n' else (other,foreign); focus(*target)
        assert not any(n.u.GetAsyncKeyState(k)&0x8000 for k in [16,17,18,91,92,44,83,27]); send(*target,chord(*keys))
        wins=n.wait(lambda: (ws if sorted(map(n.rect,ws))==sorted(n.displays) else None) if (ws:=windows(app)) else None,label)
        assert not windows(spare); a=counts()
        if label=='right-click': right_click(wins)
        elif label=='ctrl-n':assert n.fg() in wins; send(app,n.fg(),chord(27))
        else:
            focus(other,foreign);send(other,foreign,[(27,0)])
            try:n.wait(lambda:not windows(app),'cancel on first down',1.5)
            except AssertionError:failures.append(label+':down')
            # Repeat and release after teardown, still addressed to the fixture.
            focus(other,foreign);send(other,foreign,[(27,0),(27,2)]);time.sleep(.2)
        if label in ('right-click','ctrl-n'):n.wait(lambda:not windows(app),'control cancellation')
        remaining=windows(app); b=counts(); print(json.dumps(dict(test=label,app=app.pid,fixture=other.pid,overlays=wins,remaining=remaining,before=a,after=b)),flush=True)
        if remaining or a!=b:failures.append(label)
        if remaining:right_click(remaining)
        n.wait(lambda:not windows(app) and n.vis(home),'complete teardown'); ordinary()
    assert not failures,failures
    # Reopen before releasing the old stroke. Its repeat/up must not cancel the new generation.
    focus(other,foreign); send(other,foreign,chord(44)); n.wait(lambda:len(windows(app))==len(n.displays),'first generation')
    a=counts(); focus(other,foreign); send(other,foreign,[(27,0)]); n.wait(lambda:not windows(app),'held cancellation')
    focus(other,foreign); send(other,foreign,chord(44)); n.wait(lambda:len(windows(app))==len(n.displays),'next generation'); new=windows(app)
    focus(other,foreign); send(other,foreign,[(27,0),(27,2)]); time.sleep(.2)
    assert set(windows(app))==set(new) and counts()==a; send(other,foreign,chord(27)); n.wait(lambda:not windows(app),'fresh Escape'); assert counts()==a; ordinary()
    print('held-stroke reopen preserved new generation; fresh Escape cancelled; idle down/up delivered',flush=True)
finally:
    if locked:assert n.u.CloseClipboard()
    for p,title in reversed(closed):
        n.p=p
        for h in n.owned(title,True):assert n.pid(h)==p.pid and n.post(h,16,0,0)
        try:assert p.wait(timeout=4)==0
        except subprocess.TimeoutExpired:p.terminate();p.wait();raise
    assert n.clip()==clip and not list((stage/'Captures').glob('*'));print('clipboard sequence unchanged:',clip,flush=True)
