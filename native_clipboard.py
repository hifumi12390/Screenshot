"""Opt-in live clipboard test, synthetic pixels only. Overwrites the active clipboard."""
import ctypes as c, hashlib, json, subprocess, sys, time
from pathlib import Path
from ctypes import wintypes as w
import native_win as n

assert len(sys.argv)==3 and sys.argv[1] in ('manual','auto') and sys.argv[2]=='--approved-live-clipboard'
kind=sys.argv[1]; root=n.R; n.R=root/('Clipboard-'+kind+'-run-'+str(time.time_ns())); n.R.mkdir()
n.EXE=n.R/'Screenshot.exe';n.EXE.write_bytes((root/'Screenshot.exe').read_bytes())
# Exercise the settings switch's persisted v1.1.1 flags, not the hidden legacy opt-in.
(n.R/'settings.txt').write_text('Mode=Rectangle\nDelay=0\nAutoSave=False\nAutoCopy=False\nAutoCopyEdits='+str(kind=='auto')+'\n',encoding='utf-8')
old=n.cursor();last=None; fixture=None; receiver=None; source=None
log=n.R/'clipboard.jsonl'

def event(stage,**kwargs):
 with log.open('a',encoding='utf-8') as f:f.write(json.dumps(dict(stage=stage,**kwargs))+'\n')

def kill(proc):
 if proc and proc.poll() is None:proc.terminate();proc.wait(timeout=4)

def texts(hwnd):return [s for _,s in n.child_text(hwnd)]

def wait_fg(h,label):
 print('Waiting for '+label+' foreground',flush=True);n.activate(h);n.wait(lambda:n.fg()==h,label,65)

try:
 event('start',mode=kind,sha256=hashlib.sha256(n.EXE.read_bytes()).hexdigest())
 h=n.launch();base=n.clip()
 fixture=subprocess.Popen([str(root/'Fixture.exe')],stdout=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW)
 assert fixture.stdout.readline().strip()==b'READY'
 a=(120,240);b=(340,380)
 assert n.fg()==h
 for x in (120,230,340):
  for y in (240,310,380):assert n.pid(n.target((x,y)))==fixture.pid,'fixture obscured'
 assert n.position(*a);last=a
 assert n.clip()==base,'clipboard changed before capture'
 windows=n.opens(h,shortcut=True);active=n.fg();assert active in windows and n.target(a)==active
 n.mouse(active,2);n.wait(lambda:n.captured(active),'start mouse capture')
 n.safe(active);assert n.position(*b);last=b;time.sleep(.20)
 assert n.captured(active) and n.cursor()==b
 n.mouse(active,4);n.wait(lambda:n.restored(h),'preview after capture')
 labels=texts(h);event('preview',labels=labels)
 assert any('220 × 140' in t for t in labels),ascii(labels)
 if kind=='manual':
  assert n.clip()==base,'manual capture wrote unexpectedly'
  n.keys(h,0x11,0x43)
  n.wait(lambda:any('クリップボードにコピーしました' in s for s in texts(h)),'manual copy status')
 else:assert any('コピー済み' in t for t in labels),ascii(labels)
 final=n.clip();assert final!=base
 source=n.p;kill(fixture);fixture=None
 assert source is not None
 if n.cursor()==last:n.position(*old);last=None
 # Switch to another app and paste without closing Screenshot or copying manually.
 receiver=subprocess.Popen([str(root/'PasteReceiver.exe')]);n.p=receiver
 r=n.wait(lambda:next(iter(n.owned('Screenshot Paste Receiver')),None),'paste test app')
 wait_fg(r,'PasteReceiver');assert n.clip()==final,'clipboard changed before paste'
 n.keys(r,0x11,0x56)
 value=n.wait(lambda:next((s for s in texts(r) if s.startswith(('PASS','FAIL'))),None),'paste result')
 assert source.poll() is None,'Screenshot exited before paste'
 event('paste',result=value,sequence_changed=True,source_closed=False);print(kind,value,flush=True)
 assert value.startswith('PASS'),value
 n.close(r);n.p=source;n.close(h);event('pass')
except Exception as ex:
 event('failure',error=str(ex));raise
finally:
 if last is not None and n.cursor()==last:n.position(*old)
 kill(fixture);kill(receiver);kill(source)
 kill(getattr(n,'p',None))
 print(log,flush=True)
