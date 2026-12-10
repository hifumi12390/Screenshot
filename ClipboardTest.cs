using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
class ClipboardTest {
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateWindowStation(string name,uint flags,uint access,IntPtr attrs);
 [DllImport("user32.dll",SetLastError=true)] static extern bool SetProcessWindowStation(IntPtr station);
 [DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
 [DllImport("user32.dll",SetLastError=true)] static extern bool CloseWindowStation(IntPtr station);
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint access,IntPtr attrs);
 [DllImport("user32.dll",SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desktop);
 [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint id);
 [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
 [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
 static void Need(bool b,string stage){if(!b)throw new InvalidOperationException(stage+": "+Marshal.GetLastWin32Error());}
 [STAThread] static void Main(){
  var prior=GetProcessWindowStation();var initial=GetThreadDesktop(GetCurrentThreadId());
  var station=CreateWindowStation("ScreenshotTest_"+Guid.NewGuid().ToString("N"),0,0x10000000,IntPtr.Zero);Need(station!=IntPtr.Zero&&station!=prior,"create isolated station");
  try{Need(SetProcessWindowStation(station)&&GetProcessWindowStation()==station,"switch child process station");
   var desktop=CreateDesktop("ScreenshotTest",IntPtr.Zero,IntPtr.Zero,0,0x10000000,IntPtr.Zero);Need(desktop!=IntPtr.Zero,"create isolated desktop");
   try {Need(SetThreadDesktop(desktop),"switch child test thread desktop");
    using(var b=new Bitmap(5,4)){b.SetPixel(2,2,Color.Green);ClipWriter.Copy(b);}
    var o=Clipboard.GetDataObject();Need(o!=null&&o.GetDataPresent(DataFormats.Bitmap)&&o.GetDataPresent("PNG"),"clipboard formats present");
    using(var stream=(Stream)o.GetData("PNG"))using(var b=new Bitmap(stream))Need(b.Width==5&&b.Height==4&&b.GetPixel(2,2).G==128,"clipboard PNG pixel readback");
    Console.WriteLine("PASS isolated clipboard: Bitmap and PNG with original size and pixel");
   } finally { SetThreadDesktop(initial);CloseDesktop(desktop); }
  } finally {SetProcessWindowStation(prior);CloseWindowStation(station);}
 }
}
