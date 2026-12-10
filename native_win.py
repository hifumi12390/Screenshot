"""Windows interactive test. Keep desktop free; exact foreground required."""
import ctypes as c
from ctypes import wintypes as w
from datetime import datetime
from pathlib import Path
import hashlib,json,os,subprocess,sys,time,tkinter as tk
from gpu_metrics import validate_gpu
R=Path(__file__).resolve().parent; EXE=R/'Screenshot.exe'
P=Path(os.environ['WINDIR'])/'System32/WindowsPowerShell/v1.0/powershell.exe'
u=c.WinDLL('user32',use_last_error=True)
CB=c.WINFUNCTYPE(w.BOOL,w.HWND,w.LPARAM)
MCB=c.WINFUNCTYPE(w.BOOL,w.HANDLE,w.HDC,c.POINTER(w.RECT),w.LPARAM)
def api(n,r,*a):
 f=getattr(u,n);f.argtypes=a;f.restype=r;return f
fg=api('GetForegroundWindow',w.HWND); activate=api('SetForegroundWindow',w.BOOL,w.HWND)
wpid=api('GetWindowThreadProcessId',w.DWORD,w.HWND,c.POINTER(w.DWORD))
vis=api('IsWindowVisible',w.BOOL,w.HWND); wr=api('GetWindowRect',w.BOOL,w.HWND,c.POINTER(w.RECT))
wt=api('GetWindowTextW',c.c_int,w.HWND,w.LPWSTR,c.c_int)
enum=api('EnumWindows',w.BOOL,CB,w.LPARAM);children=api('EnumChildWindows',w.BOOL,w.HWND,CB,w.LPARAM)
mon=api('EnumDisplayMonitors',w.BOOL,w.HDC,c.POINTER(w.RECT),MCB,w.LPARAM)
clip=api('GetClipboardSequenceNumber',w.DWORD);dpi=api('GetDpiForWindow',w.UINT,w.HWND)
post=api('PostMessageW',w.BOOL,w.HWND,w.UINT,w.WPARAM,w.LPARAM)
message=api('SendMessageTimeoutW',w.LPARAM,w.HWND,w.UINT,w.WPARAM,w.LPARAM,w.UINT,w.UINT,c.POINTER(w.WPARAM))
hit=api('WindowFromPoint',w.HWND,w.POINT);ancestor=api('GetAncestor',w.HWND,w.HWND,w.UINT)
position=api('SetCursorPos',w.BOOL,c.c_int,c.c_int);getpos=api('GetCursorPos',w.BOOL,c.POINTER(w.POINT))
assert api('SetProcessDpiAwarenessContext',w.BOOL,c.c_void_p)(c.c_void_p(-4))
class Mouse(c.Structure): _fields_=[('x',w.LONG),('y',w.LONG),('data',w.DWORD),('flags',w.DWORD),('time',w.DWORD),('extra',w.WPARAM)]
class Key(c.Structure): _fields_=[('vk',w.WORD),('scan',w.WORD),('flags',w.DWORD),('time',w.DWORD),('extra',w.WPARAM)]
class Data(c.Union): _fields_=[('mouse',Mouse),('key',Key)]
class Input(c.Structure): _fields_=[('kind',w.DWORD),('data',Data)]
class Gui(c.Structure): _fields_=[('size',w.DWORD),('flags',w.DWORD)]+[(k,w.HWND) for k in ('active','focus','capture','owner','move','caret')]+[('rect',w.RECT)]
send=api('SendInput',w.UINT,w.UINT,c.POINTER(Input),c.c_int)
gui=api('GetGUIThreadInfo',w.BOOL,w.DWORD,c.POINTER(Gui))
def safe(h): assert fg()==h and pid(h)==p.pid,'unexpected foreground; no input sent'
def inputs(h,*values):
 safe(h);a=(Input*len(values))(*values)
 assert send(len(a),a,c.sizeof(Input))==len(a),'SendInput failed'
def keys(h,*codes):inputs(h,*(Input(1,Data(key=Key(v,0,fl,0,0))) for seq,fl in ((codes,0),(reversed(codes),2)) for v in seq))
def mouse(h,f):inputs(h,Input(0,Data(mouse=Mouse(0,0,0,f,0,0))))
def pid(h):
 v=w.DWORD();wpid(h,c.byref(v));return v.value
def title(h):
 b=c.create_unicode_buffer(256);wt(h,b,len(b));return b.value
def owned(name,masked=False,parent=None):
 out=[]
 @CB
 def visit(h,_):
  if pid(h)==p.pid and title(h)==name and (masked or vis(h)):out.append(h)
  return True
 if parent:children(parent,visit,0)
 else:enum(visit,0)
 return out
def tup(r):return r.left,r.top,r.right,r.bottom
def rect(h):
 r=w.RECT();assert wr(h,c.byref(r));return tup(r)
def wait(f,what,seconds=4):
 end=time.monotonic()+seconds
 while time.monotonic()<end:
  val=f()
  if val:return val
  time.sleep(.025)
 raise AssertionError('timeout: '+what)
def files():
 d=R/'Captures';assert not d.is_symlink() and not d.is_junction()
 return {f.name for f in d.iterdir()} if d.exists() else set()
def shell(script,*args):
 q=subprocess.run([str(P),'-NoProfile','-NonInteractive','-File',str(R/script),*args],capture_output=True,timeout=15,creationflags=subprocess.CREATE_NO_WINDOW)
 if q.returncode:raise RuntimeError(q.stderr.decode(errors='replace') or q.stdout.decode(errors='replace'))
 return q.stdout.decode(errors='replace').strip()
def rec(kind,**data):
 log.write(json.dumps(dict(kind=kind,at=datetime.now().astimezone().isoformat(),**data))+'\n');log.flush()
def sample(stage):
 # Only an explicitly post-exit stage is a no-app baseline. A crashed
 # candidate during a live stage must not silently downgrade the evidence.
 if stage.startswith('exit-'):
  if not p or p.poll()!=0:raise RuntimeError('expected successful process exit before GPU baseline')
  target=0
 else:
  if not p or p.poll() is not None:raise RuntimeError('missing live GPU target')
  target=p.pid
 g=json.loads(shell('gpu.ps1','-TargetPid',str(target)))
 validate_gpu(g,target)
 rec('gpu',stage=stage,pid=target or None,**g);print(stage,g['nvidia'],len(g['process']),flush=True)
displays=[]
@MCB
def monitor(h,dc,r,l):displays.append(tup(r.contents));return True
assert mon(None,None,monitor,0) and displays

def launch():
 global p
 p=subprocess.Popen([str(EXE)],cwd=R)
 h=wait(lambda:next(iter(owned('Screenshot')),None),'main window')
 if fg()!=h:activate(h)
 print('Awaiting foreground for',p.pid,h,flush=True)
 wait(lambda:fg()==h,'exact foreground of Screenshot',45)
 return h

def opens(h,shortcut=False):
 safe(h)
 if shortcut:keys(h,0x12,0x4e)
 else:
  [b]=[child for child,label in child_text(h) if label=='＋ 新規']
  safe(h);assert pid(b)==p.pid
  assert post(b,0xf5,0,0),'BM_CLICK rejected'
 def ready():
  ww=owned('Screenshot Selection');return ww if len(ww)==len(displays) and fg() in ww and not vis(h) and sorted(map(rect,ww))==sorted(displays) else None
 ww=wait(ready,'all overlay windows and exact foreground')
 assert sorted(map(rect,ww))==sorted(displays) and not vis(h),'physical overlay layout differs'
 return ww

def restored(h):return vis(h) and fg()==h and not owned('Screenshot Selection',True)
def close(h):
 assert pid(h)==p.pid and post(h,0x10,0,0)
 assert p.wait(timeout=6)==0
def captured(h):
 g=Gui();g.size=c.sizeof(g)
 return bool(gui(wpid(h,None),c.byref(g)) and g.capture==h)
def cursor():
 q=w.POINT();assert getpos(c.byref(q));return q.x,q.y
def target(xy):return ancestor(hit(w.POINT(*xy)),2)
def child_text(h):
 out=[]
 @CB
 def visit(win,_):
  if pid(win)==p.pid:
   b=c.create_unicode_buffer(256); v=w.WPARAM()
   if message(win,0xD,len(b),c.addressof(b),2,200,c.byref(v)) and b.value:out.append((win,b.value))
  return True
 children(h,visit,0);return out
