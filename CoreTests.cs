using System;
using System.Drawing;
using System.IO;
class CoreTests {
 static void Need(bool yes,string text){if(!yes)throw new Exception(text);Console.WriteLine("PASS "+text);}
 [STAThread] static void Main(string[] args){
   if(args.Length==3&&args[0]=="--writer"){RunWriter(args[1],args[2]);return;}
   Need(CaptureCore.Desktop(new[]{new Rectangle(-100,0,100,80),new Rectangle(0,-40,70,100)})==new Rectangle(-100,-40,170,120),"virtual bounds include negative origins");
   var poly=new[]{new Point(-20,-20),new Point(30,-20),new Point(-20,30)};
   Need(CaptureCore.PathBounds(poly)==new Rectangle(-20,-20,51,51),"polygon inclusive pixel bounds");
   Need(CaptureCore.PathBounds(new[]{new Point(0,0),new Point(6,6)}).IsEmpty,"degenerate lasso");
   using(var b=new Bitmap(51,51)){using(var g=Graphics.FromImage(b))g.Clear(Color.Lime); using(var q=CaptureCore.Mask(b,new Rectangle(-20,-20,51,51),poly)){Need(q.GetPixel(5,5).G==255&&q.GetPixel(45,45).A==0,"transparent exterior and original interior");}}
   string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"core-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
   try {
     var s=new Prefs{Mode=Mode.Window,Delay=3,AutoSave=true,AutoCopy=false,Theme=Theme.Light,Border=true};
     var p=Path.Combine(root,"settings.txt");s.Save(p);s.Save(p);var q=Prefs.Read(p);
     Need(q.Mode==Mode.Window&&q.Delay==3&&q.AutoSave&&!q.AutoCopy&&q.Theme==Theme.Light&&q.Border,"preferences durable and replaceable");
     Need(!q.AutoCopyEdits&&!q.ConfirmClose&&!q.MultipleWindows&&q.SaveFolder==""&&q.BorderArgb==Color.MediumPurple.ToArgb()&&q.BorderWidth==3,"parity preferences have safe defaults");
     File.WriteAllText(p,"Mode=Freeform\nDelay=5\nTheme=Dark\nAutoSave=True\nAutoCopy=True\nBorder=True\n");q=Prefs.Read(p);
     Need(q.Mode==Mode.Freeform&&q.Delay==5&&q.Theme==Theme.Dark&&q.AutoSave&&q.AutoCopy&&q.Border&&!q.AutoCopyEdits&&q.SaveFolder=="","legacy preferences preserve initial capture copy independently");
     Need(!q.HdrCorrection,"legacy settings leave HDR correction off");
     s.HdrCorrection=true;s.Save(p);Need(Prefs.Read(p).HdrCorrection,"HDR correction persists on");
     s.HdrCorrection=false;s.Save(p);Need(!Prefs.Read(p).HdrCorrection,"HDR correction persists off");
     s.AutoCopyEdits=true;s.ConfirmClose=true;s.MultipleWindows=true;
     s.SaveFolder=Path.Combine(root,"not created 保存=a");s.BorderArgb=Color.FromArgb(17,21,37,89).ToArgb();s.BorderWidth=20;
     s.Save(p);q=Prefs.Read(p);
     Need(q.AutoCopy&&q.AutoCopyEdits&&q.ConfirmClose&&q.MultipleWindows&&q.SaveFolder==s.SaveFolder&&q.BorderArgb==s.BorderArgb&&q.BorderWidth==20,"parity preferences replace and reload together");
     Need(!Directory.Exists(s.SaveFolder)&&Directory.GetFileSystemEntries(root).Length==1,"preference writes neither create the save folder nor leave staging files");
     File.WriteAllText(p,"Mode=47\nDelay=33333\nTheme=xxx\n");q=Prefs.Read(p);
     Need(q.Mode==Mode.Rectangle&&q.Delay==0&&q.Theme==Theme.System,"invalid values default safely");
     File.WriteAllText(p,"bad line\nMode=Freeform,Window\nTheme=Light,Dark\nAutoCopy=True\nAutoCopy=wrong\nAutoCopyEdits=True\nAutoCopyEdits=wrong\nConfirmClose=wrong\nMultipleWindows=wrong\nSaveFolder=relative\\folder\nBorderArgb=2147483648\nBorderWidth=21\n");q=Prefs.Read(p);
     Need(q.Mode==Mode.Rectangle&&q.Theme==Theme.System&&q.AutoCopy&&q.AutoCopyEdits&&!q.ConfirmClose&&!q.MultipleWindows&&q.SaveFolder==""&&q.BorderArgb==Color.MediumPurple.ToArgb()&&q.BorderWidth==3,"malformed lines do not override defaults or prior valid entries");
     foreach(var invalid in new[]{"C:drive-relative",@"\rooted",@"\\server\share",@"\\?\C:\device",@"C:\folder:stream",@"C:\folder\..\elsewhere",@"C:\NUL.txt",@"C:\path\trailing.",@"C:\space ","C:\\bad\0name","C:\\bad?name"}){
      File.WriteAllText(p,"SaveFolder="+invalid+"\nBorderWidth=1\nBorderWidth=0\n");q=Prefs.Read(p);
      if(q.SaveFolder!=""||q.BorderWidth!=1)throw new Exception("invalid folder or width accepted: "+invalid);
     }
     Need(true,"non-local or malformed folders are ignored and minimum border width survives");
     s.SaveFolder=@"C:\";s.BorderWidth=1;s.Save(p);q=Prefs.Read(p);
     Need(q.SaveFolder==s.SaveFolder&&q.BorderWidth==1,"local root and minimum border width round-trip without folder access");
     string previous=File.ReadAllText(p);
     s.SaveFolder="C:\\bad\nConfirmClose=False";
     bool refused=false;try{s.Save(p);}catch(ArgumentException){refused=true;}
     Need(refused&&File.ReadAllText(p)==previous&&Directory.GetFileSystemEntries(root).Length==1,"line injection is refused without replacing preferences");
     s.SaveFolder="";s.BorderWidth=21;
     refused=false;try{s.Save(p);}catch(ArgumentException){refused=true;}
     Need(refused&&File.ReadAllText(p)==previous,"invalid border width is refused without replacing preferences");
     s.BorderWidth=3;s.Save(p);q=Prefs.Read(p);
     Need(q.SaveFolder==""&&q.BorderWidth==3,"clearing the custom folder restores the default destination sentinel");
     using(var old=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
     using(var reader=new StreamReader(old)){
      s.BorderWidth=7;s.Save(p);
      Need(reader.ReadToEnd().Contains("BorderWidth=3\n")&&Prefs.Read(p).BorderWidth==7,"replacement leaves open readers on the complete prior snapshot");
     }
     previous=File.ReadAllText(p);
     refused=false;
     using(var locked=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read)){
      s.BorderWidth=8;try{s.Save(p);}catch(IOException){refused=true;}
     }
     Need(refused&&File.ReadAllText(p)==previous&&Directory.GetFileSystemEntries(root).Length==1,"failed replacement preserves prior settings and cleans staging");
     using(var b=new Bitmap(5,4)){var a=CaptureCore.SavePng(b,root);var d=CaptureCore.SavePng(b,root);using(var loaded=new Bitmap(a))Need(a!=d&&File.Exists(d)&&loaded.Size==b.Size,"PNG publishes separate readable new files");}
     CheckSaveFormats(root);CheckConcurrentSettings(root);CheckFolderSelection(root);
   } finally {Directory.Delete(root,true);}
 }
 static void RunWriter(string path,string field){
  var values=Prefs.Read(path); // both subprocesses must load the same baseline
  using(var ready=System.Threading.EventWaitHandle.OpenExisting("ScreenshotTest."+Path.GetFileName(path)+field))
  using(var go=System.Threading.EventWaitHandle.OpenExisting("ScreenshotTest."+Path.GetFileName(path))){
   ready.Set();if(!go.WaitOne(10000))throw new TimeoutException();
  }
  if(field=="mode")values.Mode=Mode.Fullscreen;else values.Delay=10;
  values.Save(path);
 }
 static System.Diagnostics.Process StartWriter(string path,string field){
  var start=new System.Diagnostics.ProcessStartInfo(typeof(CoreTests).Assembly.Location,"--writer \""+path+"\" "+field){UseShellExecute=false,CreateNoWindow=true};
  return System.Diagnostics.Process.Start(start);
 }
 static void CheckConcurrentSettings(string root){
  string name=Guid.NewGuid().ToString("N"),path=Path.Combine(root,name),prefix="ScreenshotTest."+name;
  using(var go=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,prefix))
  using(var ready1=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,prefix+"mode"))
  using(var ready2=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,prefix+"delay"))
  using(var w1=StartWriter(path,"mode"))using(var w2=StartWriter(path,"delay")){
   bool ready=ready1.WaitOne(10000)&&ready2.WaitOne(10000);go.Set();
   Need(w1.WaitForExit(10000)&&w2.WaitForExit(10000)&&w1.ExitCode==0&&w2.ExitCode==0&&ready,"two writer processes released from the same settings baseline");
  }
  var disk=Prefs.Read(path);Need(disk.Mode==Mode.Fullscreen&&disk.Delay==10,"concurrent changes survive first publication");
  using(var a=PreferenceSession.Open(path))using(var b=PreferenceSession.Open(path)){
   int updates=0;var peer=b.Values;peer.PreferencesChanged+=()=>updates++;
   var external=Prefs.Read(path);external.Theme=Theme.Dark;external.Mode=Mode.Window;external.Delay=5;external.Save(path);
   a.Values.Border=true;
   using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))a.Values.PersistSession(path);
   Need(!Prefs.Read(path).Border&&peer.Border&&peer.SettingsNotice!=null&&updates==1,"failed publication leaves disk unchanged, broadcasts session change and warning");
   peer.AutoSave=true;peer.PersistSession(path);disk=Prefs.Read(path);
   Need(updates==2&&a.Values.SettingsNotice==null&&a.Values.Theme==Theme.Dark&&a.Values.Mode==Mode.Window&&a.Values.Delay==5&&disk.Theme==Theme.Dark&&disk.Border&&disk.AutoSave,"peer retry merges pending fields with external settings, publishes actual values and clears warning");
  }
  using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
  using(var fallback=PreferenceSession.Open(path)){
   fallback.Values.Mode=Mode.Freeform;fallback.Values.PersistSession(path);
   Need(fallback.Values.LoadedWithFallback&&fallback.Values.SettingsNotice!=null,"unreadable startup enters session-only mode");
  }
  Need(Prefs.Read(path).Mode==Mode.Window,"read failure does not overwrite stored settings");
 }
 static void CheckFolderSelection(string root){
  Need(CaptureCore.ExistingCaptureFolder(root)==Path.GetFullPath(root),"existing local capture destination accepted");
  string missing=Path.Combine(root,"missing"),file=Path.Combine(root,"settings.txt");
  foreach(var path in new[]{Path.Combine(missing,"nested"),file,@"C:relative",@"\\server\share"}){
   bool refused=false;try{CaptureCore.ExistingCaptureFolder(path);}catch(IOException){refused=true;}
   if(!refused)throw new Exception("Invalid selected folder accepted");
  }
  string target=Directory.CreateDirectory(Path.Combine(root,"target")).FullName,link=Path.Combine(root,"junction");
  var info=new System.Diagnostics.ProcessStartInfo("cmd.exe","/d /c mklink /j \""+link+"\" \""+target+"\""){UseShellExecute=false,CreateNoWindow=true};
  using(var make=System.Diagnostics.Process.Start(info)){make.WaitForExit();if(make.ExitCode!=0)throw new Exception("Could not create test junction");}
  try{
   bool refused=false;try{CaptureCore.ExistingCaptureFolder(Path.Combine(link,"child"));}catch(IOException){refused=true;}
   Need(refused&&!Directory.Exists(Path.Combine(target,"child")),"selected junction ancestor is rejected without creating its descendant");
   refused=false;try{CaptureCore.ExistingCaptureFolder(link);}catch(IOException){refused=true;}
   Need(refused,"existing junction itself is not a valid selection");
  }finally{Directory.Delete(link);}
  Need(!Directory.Exists(missing),"folder selection refuses missing, file, drive-relative and UNC paths without creating folders");
 }
 static void CheckSaveFormats(string root){
  using(var source=new Bitmap(80,60,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
   using(var g=Graphics.FromImage(source)){g.Clear(Color.Transparent);g.FillRectangle(Brushes.Crimson,20,15,40,30);}
   string gif=Path.Combine(root,"transparent.gif"),jpeg=Path.Combine(root,"copy.jpeg");
   CaptureCore.SaveAs(source,gif);CaptureCore.SaveAs(source,jpeg);
   using(var decoded=new Bitmap(gif))Need(decoded.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.Gif.Guid&&decoded.Size==source.Size&&decoded.GetPixel(0,0).A==0&&decoded.GetPixel(40,30).A==255,"GIF save preserves unselected transparent pixels and the opaque selection");
   using(var decoded=new Bitmap(jpeg)){var p=decoded.GetPixel(40,30);Need(decoded.RawFormat.Guid==System.Drawing.Imaging.ImageFormat.Jpeg.Guid&&decoded.Size==source.Size&&p.A==255&&p.R>190&&p.G<45&&p.B<85,"JPEG save uses the requested format and keeps the opaque source region");}
  }
 }
}
