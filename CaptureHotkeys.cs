using System;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// One receiver per interactive session, independent of any particular editor HWND.
internal sealed class CaptureHotkeys : NativeWindow, IDisposable {
 const int Print=0x2c, S=0x53, Hotkey=0x312, Fallback=0x8001;
 readonly Mutex lease=new Mutex(false,@"Local\Screenshot.CaptureHotkeys.9078f993");
 readonly System.Windows.Forms.Timer retry=new System.Windows.Forms.Timer{Interval=1000};
 readonly Hook callback;
 bool owner,nativePrint,nativeChord,filterPrint,printDown,sDown;
 volatile bool dispatching;
 int queued;
 IntPtr receiver,hook;
 Thread pump;
 ApplicationContext pumpContext;
 internal CaptureHotkeys(){
  callback=Filter;CreateHandle(new CreateParams{Parent=new IntPtr(-3)});
  receiver=Handle;retry.Tick+=(s,e)=>Acquire();retry.Start();Acquire();
 }
 void Acquire(){
  try{owner=lease.WaitOne(0);}catch(AbandonedMutexException){owner=true;}
  if(!owner)return;retry.Stop();
  nativePrint=RegisterHotKey(Handle,1,0x4000,Print);
  nativeChord=RegisterHotKey(Handle,2,0x400c,S);
  // Windows can accept a PrintScreen registration but honor it only in the foreground.
  filterPrint=!nativePrint||!PrintSnippingExplicitlyOff();
  if(!filterPrint&&nativeChord)return;
  // Expensive capture/OCR/UI work must not block the system's low-level hook chain.
  using(var ready=new ManualResetEvent(false)){
   pump=new Thread(delegate(){using(pumpContext=new ApplicationContext()){
    // Create the thread's message queue before notifying the owner.
    var control=new Control();try{var hwnd=control.Handle;stopPump=()=>control.BeginInvoke((Action)pumpContext.ExitThread);
     hook=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);ready.Set();
     if(hook!=IntPtr.Zero)try{Application.Run(pumpContext);}finally{UnhookWindowsHookEx(hook);}
    }finally{control.Dispose();}
   }});pump.IsBackground=true;pump.Start();ready.WaitOne();
  }
  if(hook==IntPtr.Zero)MessageBox.Show("バックグラウンドの切り取りキーを利用できません。Ctrl+N を使用してください。",App.Name);
 }
 Action stopPump;
 static bool PrintSnippingExplicitlyOff(){
  try{object v=Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Keyboard","PrintScreenKeyForSnippingEnabled",null);return v is int&&(int)v==0;}
  catch(System.Security.SecurityException){return false;}catch(UnauthorizedAccessException){return false;}catch(System.IO.IOException){return false;}
 }
 static bool Held(int vk){return GetAsyncKeyState(vk)<0;}
 // Installed on the UI thread only for the global-hotkey owner's selection.
 // Keep a claimed stroke through repeat/up, even if its session has ended.
 static readonly Hook escapeCallback=FilterEscape;
 static object escapeSession;
 static Action cancelEscape;
 static Control escapeWindow;
 static IntPtr escapeHook;
 static bool claimedEscape;
 internal static void ArmEscape(object session,Control window,Action cancel){
  if(escapeHook==IntPtr.Zero){
   escapeHook=SetWindowsHookEx(13,escapeCallback,GetModuleHandle(null),0);
   if(escapeHook==IntPtr.Zero)throw new InvalidOperationException("Esc キーでの中止を利用できません。");
  }
  escapeSession=session;escapeWindow=window;cancelEscape=cancel;
 }
 internal static void DisarmEscape(object session){
  if(escapeSession!=session)return;
  escapeSession=null;escapeWindow=null;cancelEscape=null;ReleaseIdleEscapeHook();
 }
 static void ReleaseIdleEscapeHook(){
  if(!claimedEscape&&escapeSession==null&&escapeHook!=IntPtr.Zero){UnhookWindowsHookEx(escapeHook);escapeHook=IntPtr.Zero;}
 }
 static IntPtr FilterEscape(int code,IntPtr message,IntPtr data){
  if(code==0&&Marshal.ReadInt32(data)==27){
   bool up=message==(IntPtr)0x101||message==(IntPtr)0x105;
   bool down=message==(IntPtr)0x100||message==(IntPtr)0x104;
   if(claimedEscape&&(down||up)){
    if(up){claimedEscape=false;ReleaseIdleEscapeHook();}return (IntPtr)1;
   }
   if(down&&escapeSession!=null&&!Held(27)){
    claimedEscape=true;
    // Bind the posted cancellation to this session, never to the next overlay.
    try{escapeWindow.BeginInvoke(cancelEscape);}catch(InvalidOperationException){/* dispatcher closing */}return (IntPtr)1;
   }
  }
  return CallNextHookEx(IntPtr.Zero,code,message,data);
 }
 IntPtr Filter(int code,IntPtr message,IntPtr data){
  if(code==0){int vk=Marshal.ReadInt32(data);
   if((vk==Print&&filterPrint)||(vk==S&&!nativeChord)){
    bool up=message==(IntPtr)0x101||message==(IntPtr)0x105;
    bool down=message==(IntPtr)0x100||message==(IntPtr)0x104;
    bool claimed=vk==Print?printDown:sDown;
    if(claimed&&(up||down)){if(up){if(vk==Print)printDown=false;else sDown=false;}return (IntPtr)1;}
    if(down&&!Held(vk)&&!Held(17)&&!Held(18)){
     bool win=Held(91)||Held(92),shift=Held(16);
     bool match=vk==Print?!win&&!shift:win&&shift;
     // GetActiveWindow is thread-local; compare the foreground PID instead.
     uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
     if(match&&!(vk==Print&&nativePrint&&pid==GetCurrentProcessId())){
      if(vk==Print)printDown=true;else sDown=true;
      if(!dispatching&&Interlocked.Exchange(ref queued,1)==0&&!PostMessage(receiver,Fallback,IntPtr.Zero,IntPtr.Zero))Interlocked.Exchange(ref queued,0);
      return (IntPtr)1;
     }
    }
   }
  }
  return CallNextHookEx(IntPtr.Zero,code,message,data);
 }
 protected override void WndProc(ref Message m){
  if(m.Msg==Fallback||(m.Msg==Hotkey&&(m.WParam==(IntPtr)1||m.WParam==(IntPtr)2))){
   if(!dispatching){dispatching=true;try{Home.RequestFromHotkey();}finally{dispatching=false;}}
   if(m.Msg==Fallback)Interlocked.Exchange(ref queued,0);return;
  }base.WndProc(ref m);
 }
 public void Dispose(){retry.Dispose();if(pump!=null){if(hook!=IntPtr.Zero)stopPump();pump.Join();}if(nativePrint)UnregisterHotKey(Handle,1);if(nativeChord)UnregisterHotKey(Handle,2);DestroyHandle();if(owner)lease.ReleaseMutex();lease.Dispose();}
 delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
 [DllImport("user32")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint vk);
 [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
 [DllImport("user32")] static extern IntPtr SetWindowsHookEx(int type,Hook callback,IntPtr module,uint thread);
 [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr hook);
 [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
 [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
 [DllImport("user32")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
 [DllImport("kernel32")] static extern uint GetCurrentProcessId();
 [DllImport("kernel32",CharSet=CharSet.Auto)] static extern IntPtr GetModuleHandle(string module);
 [DllImport("user32")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
}
