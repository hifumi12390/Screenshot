"""Check the candidate's live overlay lifetime without moving the cursor or capturing images."""
import hashlib, json, shutil, sys, tempfile, time
from pathlib import Path
from ctypes import wintypes as w
if not __debug__:
 raise SystemExit('Run without Python -O; native_win requires assertions.')
import native_win as n

project=Path(__file__).resolve().parent
if len(sys.argv)!=2:
 raise SystemExit('Usage: python3 -B native_phase3_overlay.py <built Screenshot.exe>')
source=Path(sys.argv[1]).resolve(strict=True)
if source.name!='Screenshot.exe' or not source.is_file():
 raise SystemExit('Specify a built Screenshot.exe; the input file is not modified.')
output=project/'bin'
output.mkdir(exist_ok=True)
if output.resolve()!=output or output.is_junction() or output.is_symlink():
 raise SystemExit('The project bin directory must not be a link.')
base=Path(tempfile.mkdtemp(prefix='phase3-overlay-',dir=output))
shutil.copy2(source,base/'Screenshot.exe')
n.R=base
is_window=n.api('IsWindow',w.BOOL,w.HWND)
results=base/'phase3-overlay.jsonl'
log=results.open('x',encoding='utf-8')
n.log=log
exe=base/'Screenshot.exe'
n.rec('start',sha256=hashlib.sha256(exe.read_bytes()).hexdigest(),displays=n.displays)
start_clip=n.clip(); start_files=n.files(); n.p=None
proc=None

def require(status, reason):
 if not status:raise RuntimeError(reason)

def send(target,code,arg,valid):
 require(proc is not None and proc.poll() is None and valid(target),'candidate target changed before input')
 require(is_window(target) and n.pid(target)==proc.pid,'refusing input to a foreign or stale window')
 require(n.post(target,code,arg,1 if code==0x100 else 0),'PostMessage failed')

def sample(stage):
 p=n.subprocess.run([str(n.P),'-NoProfile','-NonInteractive','-File',str(project/'gpu.ps1'),'-TargetPid',str(proc.pid if proc else 0)],capture_output=True,check=True,timeout=15,creationflags=n.subprocess.CREATE_NO_WINDOW)
 g=json.loads(p.stdout.decode('utf-8-sig'))
 n.validate_gpu(g,proc.pid if proc else 0)
 n.rec('gpu',stage=stage,pid=proc.pid if proc else None,**g); print(stage,g['nvidia'],len(g['process']),flush=True)

try:
 sample('before-launch')
 for mode in ('Rectangle','Freeform','Window'):
  (base/'settings.txt').write_text('Mode='+mode+'\nDelay=0\nAutoCopy=False\nAutoSave=False\n',encoding='utf-8')
  proc=n.subprocess.Popen([str(exe)],cwd=base);n.p=proc
  h=n.wait(lambda:next(iter(n.owned('Screenshot')),None),'main window')
  [(button,_)] = [(k,v) for k,v in n.child_text(h) if v=='＋ 新規']
  for i in range(10):
   send(button,0xf5,0,lambda v:n.vis(h) and n.pid(h)==proc.pid and n.ancestor(v,2)==h)
   def ready():
    overlays=n.owned('Screenshot Selection')
    return overlays if (len(overlays)==len(n.displays) and not n.vis(h) and sorted(map(n.rect,overlays))==sorted(n.displays)) else None
   windows=n.wait(ready,'all selection windows shown and physically placed')
   foreground=n.fg()
   overlay=foreground if foreground in windows else windows[-1]
   send(overlay,0x100,0x1b,lambda v:v in windows and v in n.owned('Screenshot Selection'))
   n.wait(lambda:n.vis(h) and not n.owned('Screenshot Selection',True),'all overlays destroyed')
   require(n.clip()==start_clip and n.files()==start_files,'selection cancellation changed clipboard or files')
   n.rec('escape',mode=mode,number=i+1,windows=len(windows))
  sample('after-'+mode);n.close(h);proc=None;n.p=None
 time.sleep(12);sample('exit-12s');n.rec('pass',scope='overlay-cancel',gpu_samples='valid',gpu_leak_verdict='not_evaluated')
 print(results,flush=True)
except Exception as exc:
 n.rec('failure',error=str(exc));raise
finally:
 if proc and proc.poll() is None:
  main=n.owned('Screenshot',True)
  if main:send(main[0],0x10,0,lambda v:v in n.owned('Screenshot',True))
  try:proc.wait(timeout=4)
  except n.subprocess.TimeoutExpired:proc.terminate();proc.wait(timeout=4)
 log.close()
