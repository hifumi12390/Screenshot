"""Exclusive interactive desktop test; captures only fresh synthetic fixtures."""
import native_win as n
import ctypes as c
from ctypes import wintypes as w
from datetime import datetime
import hashlib, subprocess, sys, time

send=n.message
api=n.api
id_for=api('GetDlgCtrlID',c.c_int,w.HWND)
win=api('GetWindow',w.HWND,w.HWND,w.UINT)
get_top=api('GetTopWindow',w.HWND,w.HWND)

def msg(h, code, a=0,b=0):
    result=w.WPARAM()
    assert send(h,code,a,b,2,250,c.byref(result)), 'target message timed out'
    return c.c_ssize_t(result.value).value

def control(h,label):
    [node]=[k for k,v in n.child_text(h) if v==label]; assert n.pid(node)==n.p.pid;return node

def labels(h):return [v for _,v in n.child_text(h)]
def label_has(h,subset):return any(subset in v for v in labels(h))
def button(h,label):
    n.safe(h); target=control(h,label);assert n.post(target,0xf5,0,0)
def physical_button(h,label):
    n.safe(h); node=control(h,label);x,y,r,b=n.rect(node);xy=((x+r)//2,(y+b)//2)
    assert n.target(xy)==h and n.hit(w.POINT(*xy))==node,'click point is not on approved control'
    old=n.cursor();pointer(h,xy)
    try:
        n.mouse(h,2);n.mouse(h,4)
    finally:
        if n.cursor()==xy:n.position(*old)

def combolist(h):
    ans=[]
    getclass=api('GetClassNameW',c.c_int,w.HWND,w.LPWSTR,c.c_int)
    @n.CB
    def visit(k,_):
        b=c.create_unicode_buffer(100);getclass(k,b,len(b))
        if n.pid(k)==n.p.pid and 'COMBOBOX' in b.value.upper():ans.append(k)
        return True
    n.children(h,visit,0);return ans

def set_combo(h,size,index):
    n.safe(h);[k]=[q for q in combolist(h) if msg(q,0x146)==size]
    assert msg(k,0x14e,index)==index
    parent=api('GetParent',w.HWND,w.HWND)(k)
    assert n.pid(parent)==n.p.pid and n.post(parent,0x111,(1<<16)|(id_for(k)&0xffff),k)
    assert msg(k,0x147)==index

def flags(v):
    try:return (n.R/'settings.txt').read_text(encoding='utf-8-sig').splitlines().count(v)==1
    except PermissionError:return False # atomic replacement may briefly deny a concurrent read

def settings(h):
    button(h,'…')
    dialog=n.wait(lambda:next(iter(n.owned('Screenshot – 設定')),None),'settings dialog')
    n.safe(dialog);control(dialog,'スクリーンショットを自動保存')
    n.keys(dialog,0x1b);n.wait(lambda:n.fg()==h and not n.owned('Screenshot – 設定'),'settings dismissed')
    assert flags('AutoCopy=False')

def expected_fixture(screen):
    found=[];h=get_top(None)
    while h:
        if n.vis(h):
            a=n.rect(h)
            overlap=min(a[2],screen[2])>max(a[0],screen[0]) and min(a[3],screen[3])>max(a[1],screen[1])
            if overlap:
                # Every visible window in front of the cover must itself be a synthetic fixture.
                if n.pid(h)!=fixture.pid:
                    k=c.create_unicode_buffer(100);api('GetClassNameW',c.c_int,w.HWND,w.LPWSTR,c.c_int)(h,k,len(k))
                    if k.value=='ThumbnailDeviceHelperWnd' and a==(0,0,1,1):
                        h=win(h,2);continue # a one-pixel system helper cannot expose user content
                    raise AssertionError('foreign visible surface above synthetic cover; no capture: '+str((k.value,a)))
                found.append(h)
                if n.title(h)=='Screenshot Fixture Screen' and a==screen:return found
        h=win(h,2)
    raise AssertionError('no full synthetic cover')

def preflight():
    for d in n.displays:expected_fixture(d)

def pointer(h,xy):
    n.safe(h);assert n.position(*xy);n.wait(lambda:n.cursor()==xy,'physical pointer destination')

def png(h,name,box,extras):
    expected=n.files();seq=n.clip();mode=name.lower();x,y,r,b=box
    if mode=='fullscreen':
        preflight();n.keys(h,0x12,0x4e)
    else:
        a=(120,240) if mode!='window' else (280,340)
        pointer(h,a)
        for test_p in (a,(440,400),(120,395),(340,240),(440,240)):
            assert n.pid(n.target(test_p))==fixture.pid,'synthetic region is covered by foreign window; no capture'
        assert n.pid(n.target(a))==fixture.pid
        windows=n.opens(h,shortcut=True);active=n.fg();assert active in windows and n.target(a)==active
        n.mouse(active,2);n.wait(lambda:n.captured(active),'native mouse capture')
        if mode=='rectangle':points=[(340,380)]
        elif mode=='freeform':points=[(320,240),(120,400)]
        else:points=[]
        for xy in points:
            pointer(active,xy);time.sleep(.15);assert n.captured(active)
        n.mouse(active,4)
    files=n.wait(lambda:[s for s in n.files()-expected if s.endswith('.png')],'autosaved '+mode,8)
    n.wait(lambda:n.restored(h),'home and overlay cleanup')
    assert len(files)==1 and n.files()-expected==set(files) and n.clip()==seq
    assert label_has(h,str(r-x)+' × '+str(b-y)+' px'),ascii(labels(h))
    result=n.shell('check.ps1','-Name',files[0],'-W',str(r-x),'-H',str(b-y),'-Mode',mode,'-Points',extras)
    assert result.startswith('PASS');n.rec('capture',mode=mode,result=result,file=files[0]);print(result,flush=True)

def cancel(h,name):
    expected=n.files();seq=n.clip()
    windows=n.opens(h,shortcut=True);active=n.fg();assert active in windows
    observed=[(n.rect(v),n.dpi(v)) for v in windows];time.sleep(.12);n.keys(active,0x1b)
    n.wait(lambda:n.restored(h),'Esc destroys every overlay');assert n.files()==expected and n.clip()==seq
    n.rec('cancel',mode=name,displays=observed)

def delay_test(h):
    set_combo(h,4,0);n.wait(lambda:flags('Mode=Rectangle'),'rectangle stored')
    # Two comboboxes both have 4 items; this call is handled by choosing the second by index below.

def choose(h,which,index):
    n.safe(h);raw=combolist(h);raw.sort(key=lambda k:n.rect(k)[0]);assert len(raw)==2
    k=raw[which]; assert msg(k,0x146)==4 and msg(k,0x14e,index)==index
    parent=api('GetParent',w.HWND,w.HWND)(k)
    assert n.pid(parent)==n.p.pid and n.post(parent,0x111,(1<<16)|(id_for(k)&0xffff),k)

n.p=None;fixture=None;h=None
logpath=n.R/('phase2-'+datetime.now().strftime('%Y%m%d-%H%M%S-%f')+'.jsonl')
with logpath.open('x',encoding='utf-8') as n.log:
    n.rec('start',sha256=hashlib.sha256(n.EXE.read_bytes()).hexdigest(),displays=n.displays)
    try:
        prefs=n.R/'settings.txt'
        if not prefs.exists():
            with prefs.open('x',encoding='utf-8') as f:f.write('Mode=Rectangle\nAutoSave=True\nAutoCopy=False\nDelay=0\n')
        assert flags('AutoSave=True') and flags('AutoCopy=False')
        h=n.launch();settings(h);initial_clip=n.clip()
        if '--settings' in sys.argv:
            old=flags('Border=True')
            for expected in (not old,old):
                button(h,'…');d=n.wait(lambda:next(iter(n.owned('Screenshot – 設定')),None),'settings dialog')
                physical_button(d,'各スクリーンショットに境界を追加');physical_button(d,'適用')
                n.wait(lambda:n.fg()==h and flags('Border='+str(expected)),'updated saved Border from actual UI')
            n.close(h);h=None;n.rec('pass',settings_actual_ui=True);sys.exit(0)
        if '--capture-only' not in sys.argv:
            choose(h,0,0);n.wait(lambda:flags('Mode=Rectangle'),'rectangular mode for delay probe')
            choose(h,1,1);n.wait(lambda:flags('Delay=3'),'delay stored')
            n.keys(h,0x12,0x4e);n.wait(lambda:label_has(h,'切り取りまで'),'countdown');n.keys(h,0x1b)
            n.wait(lambda:label_has(h,'中止しました'),'cancel countdown');assert not n.owned('Screenshot Selection')
            t=time.monotonic();n.keys(h,0x12,0x4e);n.wait(lambda:label_has(h,'切り取りまで'),'second countdown')
            def all_shown():
                windows=n.owned('Screenshot Selection');return windows if len(windows)==len(n.displays) else None
            ov=n.wait(all_shown,'delayed overlay',6)
            elapsed=time.monotonic()-t;assert 2.9<elapsed<5.5
            active=n.fg();n.rec('delay',seconds=round(elapsed,3),countdown_cancel=True,overlay_foreground=active in ov)
            if active in ov:n.keys(active,0x1b)
            else:assert n.pid(ov[0])==n.p.pid and n.post(ov[0],0x10,0,0)
            n.wait(lambda:n.vis(h) and not n.owned('Screenshot Selection',True),'delayed cancel')
            n.close(h);h=None;n.rec('pass');sys.exit(0)
        choose(h,1,0);n.wait(lambda:flags('Delay=0'),'no-delay stored')
        old_cursor=n.cursor()
        fixture=subprocess.Popen([str(n.R/'Fixture.exe')],stdout=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW)
        assert fixture.stdout.readline().strip()==b'READY'
        n.sample('before-cycles')
        ds=n.displays;left=min(d[0] for d in ds);top=min(d[1] for d in ds)
        whole=(left,top,max(d[2] for d in ds),max(d[3] for d in ds))
        pixels=';'.join(str((d[0]+d[2])//2-left)+','+str((d[1]+d[3])//2-top) for d in ds)
        for index,(name,box) in enumerate([('Rectangle',(120,240,340,380)),('Freeform',(120,240,321,401)),('Window',(80,180,520,500)),('Fullscreen',whole)]):
            choose(h,0,index);n.wait(lambda:flags('Mode='+name),'selected mode stored')
            if name!='Fullscreen':
                for i in range(5):cancel(h,name)
            for i in range(3):png(h,name,box,pixels)
            n.sample('after-'+name)
        time.sleep(15);n.sample('idle-15s');assert n.clip()==initial_clip
        n.close(h);h=None;time.sleep(10);n.sample('exit-10s')
        assert flags('Mode=Fullscreen') and flags('AutoSave=True') and flags('Delay=0')
        n.rec('pass',scope='capture-cancel',clipboard_unchanged=True,gpu_samples='valid',gpu_leak_verdict='not_evaluated');print('PASS Phase 2 native capture/escape',flush=True)
    except Exception as e:
        n.rec('failure',error=ascii(str(e)));raise
    finally:
        if n.p and n.p.poll() is None:
            hh=n.owned('Screenshot',True)
            if hh:n.post(hh[0],0x10,0,0)
            try:n.p.wait(timeout=4)
            except subprocess.TimeoutExpired:print('Test app remains',n.p.pid,flush=True)
        if fixture and fixture.poll() is None:fixture.terminate();fixture.wait(timeout=5)
        if 'old_cursor' in globals() and n.cursor() in {(120,240),(340,380),(320,240),(120,400),(280,340)}:n.position(*old_cursor)
        print(logpath,flush=True)
