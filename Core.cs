using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;

internal enum Mode { Rectangle, Freeform, Window, Fullscreen }
internal enum Theme { System, Light, Dark }
internal sealed class Prefs {
 internal Mode Mode;
 internal Theme Theme;
 internal int PenArgb=Color.Crimson.ToArgb();
 internal int MarkerArgb=Color.Gold.ToArgb();
 internal int PenWidth=4;
 internal int MarkerWidth=18;
 internal int Delay;
 internal bool AutoSave, AutoCopy, Border; // AutoCopy is the legacy capture-only setting.
 internal bool AutoCopyEdits, ConfirmClose, MultipleWindows;
 // The settings switch in v1.1.1 and earlier wrote AutoCopyEdits, not AutoCopy.
 internal bool CopyOnCapture {get{return AutoCopyEdits||AutoCopy;}}
 internal bool LoadedWithFallback { get; private set; }
 string settingsNotice;
 internal event Action SettingsNoticeChanged;
 internal string SettingsNotice {
  get{return settingsNotice;}
  set{if(settingsNotice==value)return;settingsNotice=value;var changed=SettingsNoticeChanged;if(changed!=null)changed();}
 }
 bool hdrCorrection;
 internal event Action HdrCorrectionChanged;
 internal bool HdrCorrection {
  get{return hdrCorrection;}
  set{if(hdrCorrection==value)return;hdrCorrection=value;var changed=HdrCorrectionChanged;if(changed!=null)changed();}
 }
 internal string SaveFolder=""; // Empty leaves the existing Captures destination to the caller.
 internal static readonly int DefaultBorderArgb=Color.MediumPurple.ToArgb();
 internal const int DefaultBorderWidth=3, MinBorderWidth=1, MaxBorderWidth=20;
 internal int BorderArgb=DefaultBorderArgb;
 internal int BorderWidth=DefaultBorderWidth;
 private const int MaxSettingsBytes=16384;
 private static readonly char[] InvalidFolderChars=Path.GetInvalidFileNameChars();
 internal static readonly int[] Delays={0,3,5,10};
 internal static bool IsValidBorderWidth(int width){return width>=MinBorderWidth&&width<=MaxBorderWidth;}
 // Validate only syntax: even a drive-letter path may be mapped or linked.
 internal static bool IsValidSaveFolder(string folder){
  if(folder==null)return false;
  if(folder.Length==0)return true;
  if(folder.Length<3||!((folder[0]>='A'&&folder[0]<='Z')||(folder[0]>='a'&&folder[0]<='z'))||
     folder[1]!=':'||(folder[2]!='\\'&&folder[2]!='/'))return false;
  var parts=folder.Substring(3).Split('\\','/');
  for(int i=0;i<parts.Length;i++){
   string part=parts[i];
   if(part.Length==0){if(i==parts.Length-1)break;return false;}
   if(part.EndsWith(" ",StringComparison.Ordinal)||part.EndsWith(".",StringComparison.Ordinal)||
      part.IndexOfAny(InvalidFolderChars)>=0||part.Any(Char.IsControl))return false;
   int dot=part.IndexOf('.');
   string name=(dot<0?part:part.Substring(0,dot)).TrimEnd(' ').ToUpperInvariant();
   if(name=="CON"||name=="PRN"||name=="AUX"||name=="NUL"||name=="CONIN$"||name=="CONOUT$"||
      (name.Length==4&&(name.StartsWith("COM",StringComparison.Ordinal)||name.StartsWith("LPT",StringComparison.Ordinal))&&
       "123456789\u00b9\u00b2\u00b3".IndexOf(name[3])>=0))return false;
  }
  return true;
 }
 private static bool ParseInt(string value,out int number){
  return Int32.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out number);
 }
 internal static Prefs ReadForSession(string path){
  try{return Read(path);}
  catch(IOException){ }
  catch(UnauthorizedAccessException){ }
  return new Prefs{LoadedWithFallback=true,SettingsNotice="設定を読み込めません。この起動中は設定を保存しません。ファイルが読み込める状態で再起動してください。"};
 }
 internal static Prefs Read(string path){
  var p=new Prefs();
  CaptureCore.RequireUnlinked(Path.GetDirectoryName(path));
  // File.Exists also returns false for some access failures; only true absence is a fresh start.
  try{File.GetAttributes(path);}catch(FileNotFoundException){return p;}
  CaptureCore.RequireUnlinked(path);
  using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
   if(f.Length>MaxSettingsBytes)throw new IOException("設定ファイルが大きすぎます。");
   using(var reader=new StreamReader(f)){
    string line;
    while((line=reader.ReadLine())!=null){
     var kv=line.Split(new[]{'='},2);if(kv.Length!=2||kv[1].Any(Char.IsControl))continue;
     int n;bool b;Mode m;Theme t;
     switch(kv[0]){
      case "Mode":if(kv[1].IndexOf(',')<0&&Enum.TryParse(kv[1],out m)&&Enum.IsDefined(typeof(Mode),m))p.Mode=m;break;
      case "Delay":if(ParseInt(kv[1],out n)&&Delays.Contains(n))p.Delay=n;break;
      case "Theme":if(kv[1].IndexOf(',')<0&&Enum.TryParse(kv[1],out t)&&Enum.IsDefined(typeof(Theme),t))p.Theme=t;break;
      case "AutoSave":if(Boolean.TryParse(kv[1],out b))p.AutoSave=b;break;
      case "AutoCopy":if(Boolean.TryParse(kv[1],out b))p.AutoCopy=b;break;
      case "Border":if(Boolean.TryParse(kv[1],out b))p.Border=b;break;
      case "AutoCopyEdits":if(Boolean.TryParse(kv[1],out b))p.AutoCopyEdits=b;break;
      case "ConfirmClose":if(Boolean.TryParse(kv[1],out b))p.ConfirmClose=b;break;
      case "MultipleWindows":if(Boolean.TryParse(kv[1],out b))p.MultipleWindows=b;break;
      case "HdrCorrection":if(Boolean.TryParse(kv[1],out b))p.HdrCorrection=b;break;
      case "SaveFolder":if(IsValidSaveFolder(kv[1]))p.SaveFolder=kv[1];break;
      case "PenArgb":if(ParseInt(kv[1],out n)&&Color.FromArgb(n).A==255)p.PenArgb=n;break;
      case "MarkerArgb":if(ParseInt(kv[1],out n)&&Color.FromArgb(n).A==255)p.MarkerArgb=n;break;
      case "PenWidth":if(ParseInt(kv[1],out n)&&n>=1&&n<=64)p.PenWidth=n;break;
      case "MarkerWidth":if(ParseInt(kv[1],out n)&&n>=1&&n<=64)p.MarkerWidth=n;break;
      case "BorderArgb":if(ParseInt(kv[1],out n))p.BorderArgb=n;break;
      case "BorderWidth":if(ParseInt(kv[1],out n)&&IsValidBorderWidth(n))p.BorderWidth=n;break;
     }
    }
   }
  }
  p.baseline=p.Snapshot();return p;
 }
 // Track only persisted fields; events and session warnings never enter snapshots.
 Prefs baseline;
 void ApplyChanges(Prefs before,Prefs target){
  if(before==null||Mode!=before.Mode)target.Mode=Mode;
  if(before==null||Delay!=before.Delay)target.Delay=Delay;
  if(before==null||Theme!=before.Theme)target.Theme=Theme;
  if(before==null||AutoSave!=before.AutoSave)target.AutoSave=AutoSave;
  if(before==null||AutoCopy!=before.AutoCopy)target.AutoCopy=AutoCopy;
  if(before==null||Border!=before.Border)target.Border=Border;
  if(before==null||AutoCopyEdits!=before.AutoCopyEdits)target.AutoCopyEdits=AutoCopyEdits;
  if(before==null||ConfirmClose!=before.ConfirmClose)target.ConfirmClose=ConfirmClose;
  if(before==null||MultipleWindows!=before.MultipleWindows)target.MultipleWindows=MultipleWindows;
  if(before==null||HdrCorrection!=before.HdrCorrection)target.HdrCorrection=HdrCorrection;
  if(before==null||SaveFolder!=before.SaveFolder)target.SaveFolder=SaveFolder;
  if(before==null||PenArgb!=before.PenArgb)target.PenArgb=PenArgb;
  if(before==null||MarkerArgb!=before.MarkerArgb)target.MarkerArgb=MarkerArgb;
  if(before==null||PenWidth!=before.PenWidth)target.PenWidth=PenWidth;
  if(before==null||MarkerWidth!=before.MarkerWidth)target.MarkerWidth=MarkerWidth;
  if(before==null||BorderArgb!=before.BorderArgb)target.BorderArgb=BorderArgb;
  if(before==null||BorderWidth!=before.BorderWidth)target.BorderWidth=BorderWidth;
 }
 Prefs Snapshot(){var copy=new Prefs();ApplyChanges(null,copy);return copy;}
 internal event Action PreferencesChanged;
 internal void PersistSession(string path){
  if(!LoadedWithFallback){
   try{Save(path);SettingsNotice=null;}
   catch(IOException){SaveFailed();}
   catch(UnauthorizedAccessException){SaveFailed();}
   catch(ArgumentException){SaveFailed();}
  }
  var update=PreferencesChanged;if(update!=null)update();
 }
 void SaveFailed(){SettingsNotice="設定を保存できません。変更はこの起動中のみ反映されます。";}
 internal void Save(string path){
  if(LoadedWithFallback)throw new IOException("設定を読み込めなかったため保存しません。");
  // A single short-lived gate covers all installations, including path aliases.
  using(var gate=new System.Threading.Mutex(false,@"Global\Screenshot.Settings.Write.13fe118d")){
   try{if(!gate.WaitOne(TimeSpan.FromSeconds(3)))throw new IOException("設定ファイルは使用中です。");}
   catch(System.Threading.AbandonedMutexException){ /* the prior writer exited; reread the atomic file */ }
   try{
    Prefs latest=Read(path);
    ApplyChanges(baseline??new Prefs(),latest);
    latest.WriteAtomic(path);
    latest.ApplyChanges(null,this);baseline=latest.Snapshot();
   }finally{gate.ReleaseMutex();}
  }
 }
 private void WriteAtomic(string path){
  if(!IsValidSaveFolder(SaveFolder))throw new ArgumentException("保存先にはローカルドライブの絶対パスを指定してください。","SaveFolder");
  if(!IsValidBorderWidth(BorderWidth))throw new ArgumentOutOfRangeException("BorderWidth");
  CaptureCore.RequireUnlinked(Path.GetDirectoryName(path));
  string temp=path+"."+Guid.NewGuid().ToString("N")+".partial";bool owns=false;
  try {
   using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    owns=true;
    using(var writer=new StreamWriter(f,new System.Text.UTF8Encoding(true,true),1024,true)){
     writer.WriteLine("PenArgb="+PenArgb.ToString(CultureInfo.InvariantCulture));
     writer.WriteLine("MarkerArgb="+MarkerArgb.ToString(CultureInfo.InvariantCulture));
     writer.WriteLine("PenWidth="+PenWidth.ToString(CultureInfo.InvariantCulture));
     writer.WriteLine("MarkerWidth="+MarkerWidth.ToString(CultureInfo.InvariantCulture));
     writer.Write("Mode={0}\nDelay={1}\nTheme={2}\nAutoSave={3}\nAutoCopy={4}\nBorder={5}\n",Mode,Delay,Theme,AutoSave,AutoCopy,Border);
     writer.Write("AutoCopyEdits={0}\nConfirmClose={1}\nMultipleWindows={2}\nSaveFolder={3}\nBorderArgb={4}\nBorderWidth={5}\n",AutoCopyEdits,ConfirmClose,MultipleWindows,SaveFolder,BorderArgb.ToString(CultureInfo.InvariantCulture),BorderWidth);
     writer.Write("HdrCorrection={0}\n",HdrCorrection);
    }
    if(f.Length>MaxSettingsBytes)throw new IOException("設定ファイルが大きすぎます。");
    f.Flush(true);
   }
   if(File.Exists(path)){CaptureCore.RequireUnlinked(path);File.Replace(temp,path,null);}else File.Move(temp,path);owns=false;
  } finally {if(owns)File.Delete(temp);}
 }
}
// All Home windows are created and disposed on the WinForms UI thread.
internal sealed class PreferenceSession : IDisposable {
 static readonly Dictionary<string,PreferenceSession> live=new Dictionary<string,PreferenceSession>(StringComparer.OrdinalIgnoreCase);
 readonly string path;
 internal readonly Prefs Values;
 int homes;
 PreferenceSession(string path,Prefs supplied){this.path=path;Values=supplied??Prefs.ReadForSession(path);}
 internal static PreferenceSession Open(string path,Prefs supplied=null){
  path=Path.GetFullPath(path);PreferenceSession session;
  if(!live.TryGetValue(path,out session))live.Add(path,session=new PreferenceSession(path,supplied));
  session.homes++;return session;
 }
 public void Dispose(){if(--homes==0)live.Remove(path);}
}
internal static class CaptureCore {
 internal static Rectangle Desktop(Rectangle[] screens){return screens.Length==0?Rectangle.Empty:screens.Aggregate(Rectangle.Union);}
 internal static Rectangle PathBounds(Point[] points){
  if(points.Length<3)return Rectangle.Empty;
  var rectangle=Rectangle.FromLTRB(points.Min(p=>p.X),points.Min(p=>p.Y),points.Max(p=>p.X)+1,points.Max(p=>p.Y)+1);
  if(rectangle.Width<2||rectangle.Height<2)return Rectangle.Empty;
  Point a=points[0], b=points.FirstOrDefault(p=>p!=a);
  if(!points.Any(p=>(long)(p.X-a.X)*(b.Y-a.Y)!=(long)(p.Y-a.Y)*(b.X-a.X)))return Rectangle.Empty;
  return rectangle;
 }
 internal static GraphicsPath Polygon(Point[] polygon,Point origin){var path=new GraphicsPath();path.AddPolygon(polygon.Select(p=>new Point(p.X-origin.X,p.Y-origin.Y)).ToArray());return path;}
 internal static Bitmap Mask(Bitmap source,Rectangle area,Point[] poly){
  var target=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppArgb);
  try{using(var g=Graphics.FromImage(target))using(var path=Polygon(poly,area.Location)){g.SetClip(path);g.DrawImageUnscaled(source,0,0);}return target;}
  catch{target.Dispose();throw;}
 }
 #if CAPTURE_WORKFLOW_TEST
 internal const bool DesktopCaptureDisabledForWorkflowTests=true;
 #endif
 internal static void ValidateCaptureArea(Rectangle area){
  if(area.Width<=0||area.Height<=0||(long)area.Width*area.Height>64000000L)throw new InvalidOperationException("選択範囲が大きすぎるか、空です。");
 }
 internal static Bitmap Capture(Rectangle area,Rectangle[] display){
 #if CAPTURE_WORKFLOW_TEST
  throw new InvalidOperationException("Desktop capture is disabled in the workflow test build.");
 #else
  ValidateCaptureArea(area);
  var bitmap=new Bitmap(area.Width,area.Height,PixelFormat.Format24bppRgb);
  try{using(var g=Graphics.FromImage(bitmap)){g.Clear(Color.Black);foreach(var screen in display){var r=Rectangle.Intersect(area,screen);if(r.Width>0&&r.Height>0)g.CopyFromScreen(r.Location,new Point(r.X-area.X,r.Y-area.Y),r.Size,CopyPixelOperation.SourceCopy);}}return bitmap;}
  catch{bitmap.Dispose();throw;}
 #endif
 }
 internal static void RequireUnlinked(string path){
  for(string dir=Path.GetFullPath(path);dir!=null;dir=Path.GetDirectoryName(dir)){
   if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("リンクを経由した読み書きには対応していません。");
  }
 }
 internal static string SavePng(Bitmap image,string dir){
  dir=PrepareCaptureFolder(dir);
  string p=Path.Combine(dir,"Snip-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".png");
  string tmp=p+".partial";bool owns=false;
  try {using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){owns=true;image.Save(file,ImageFormat.Png);file.Flush(true);}File.Move(tmp,p);owns=false;return p;}
  finally{if(owns)File.Delete(tmp);}
 }
 internal static void SaveAs(Bitmap image,string path){
  var folder=Path.GetDirectoryName(path);
  if(String.IsNullOrEmpty(folder)||!Prefs.IsValidSaveFolder(folder))throw new IOException("利用できない保存先です。");
  path=Path.GetFullPath(path);
  if(Path.GetFileName(path).IndexOf(':')>=0)throw new IOException("利用できないファイル名です。");
  ImageFormat format;
  switch(Path.GetExtension(path).ToLowerInvariant()){
   case ".png":format=ImageFormat.Png;break;
   case ".jpg":case ".jpeg":format=ImageFormat.Jpeg;break;
   case ".gif":format=ImageFormat.Gif;break;
   default:throw new IOException("PNG、JPEG、GIF のいずれかを指定してください。");
  }
  folder=PrepareCaptureFolder(Path.GetDirectoryName(path));
  bool existed=File.Exists(path);if(existed)RequireUnlinked(path);
  string temp=Path.Combine(folder,".screenshot-"+Guid.NewGuid().ToString("N")+".partial");bool owns=false;
  try{
   using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    owns=true;if(format==ImageFormat.Gif)SaveGif(image,file);else image.Save(file,format);file.Flush(true);
   }
   RequireUnlinked(folder);
   if(existed){RequireUnlinked(path);File.Replace(temp,path,null);}else File.Move(temp,path);
   owns=false;
  }finally{if(owns)File.Delete(temp);}
 }
 static void SaveGif(Bitmap image,Stream output){
  // GDI+ drops binary transparency when encoding an ARGB image as GIF.
  // Keep the original BGRA pixels and let the Windows imaging encoder quantize them.
  int width=image.Width,height=image.Height,rowBytes=checked(width*4);
  var pixels=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
  try {
   var format=System.Windows.Media.PixelFormats.Bgra32;
   System.Windows.Media.Imaging.BitmapSource frame;
   if(pixels.Stride>=rowBytes){
    int size=checked(pixels.Stride*(height-1)+rowBytes);
    frame=System.Windows.Media.Imaging.BitmapSource.Create(width,height,96,96,format,null,pixels.Scan0,size,pixels.Stride);
   } else {
    var rows=new byte[checked(rowBytes*height)];
    for(int y=0;y<height;y++)Marshal.Copy(IntPtr.Add(pixels.Scan0,checked(y*pixels.Stride)),rows,y*rowBytes,rowBytes);
    frame=System.Windows.Media.Imaging.BitmapSource.Create(width,height,96,96,format,null,rows,rowBytes);
   }
   var encoder=new System.Windows.Media.Imaging.GifBitmapEncoder();
   encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));encoder.Save(output);
  } finally {image.UnlockBits(pixels);}
 }
 internal static string PrepareCaptureFolder(string path){return CheckCaptureFolder(path,true);}
 internal static string ExistingCaptureFolder(string path){return CheckCaptureFolder(path,false);}
 static string CheckCaptureFolder(string path,bool create){
  if(String.IsNullOrEmpty(path)||!Prefs.IsValidSaveFolder(path))throw new IOException("利用できない保存先です。");
  string dir=Path.GetFullPath(path), root=Path.GetPathRoot(dir);
  var device=new System.Text.StringBuilder(2048);
  if(Win.QueryDosDevice(root.Substring(0,2),device,device.Capacity)==0||!device.ToString().StartsWith(@"\Device\HarddiskVolume",StringComparison.OrdinalIgnoreCase))throw new IOException("ローカルボリュームを指定してください。");
  if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new IOException("リンクを経由した保存先には対応していません。");
  string current=root;
  foreach(string part in dir.Substring(root.Length).Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries)){
   current=Path.Combine(current,part);
   FileAttributes flags;
   try{flags=File.GetAttributes(current);}catch(FileNotFoundException){if(!create)throw;Directory.CreateDirectory(current);flags=File.GetAttributes(current);}catch(DirectoryNotFoundException){if(!create)throw;Directory.CreateDirectory(current);flags=File.GetAttributes(current);}
   if((flags&FileAttributes.ReparsePoint)!=0||(flags&FileAttributes.Directory)==0)throw new IOException("リンクまたはフォルダーではない保存先には対応していません。");
  }
  return dir;
 }
}
internal static class Win {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]internal static extern uint QueryDosDevice(string name,System.Text.StringBuilder target,int count);
 [StructLayout(LayoutKind.Sequential)] internal struct Rect {public int L,T,R,B; internal Rectangle Box {get{return Rectangle.FromLTRB(L,T,R,B);}}}
 internal delegate bool Visitor(IntPtr hwnd,IntPtr data);
 [DllImport("user32.dll")] internal static extern bool EnumWindows(Visitor cb,IntPtr data);
 [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern int GetWindowTextLength(IntPtr h);
 [DllImport("user32.dll")] internal static extern IntPtr GetShellWindow();
 [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] internal static extern int Frame(IntPtr h,int attr,out Rect rect,int size);
 [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] internal static extern int Flag(IntPtr h,int attr,out int v,int size);
 [DllImport("dwmapi.dll")] internal static extern int DwmFlush();
 [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
 internal static Rectangle Bounds(IntPtr h){Rect r;if(Frame(h,9,out r,16)==0||GetWindowRect(h,out r))return r.Box;return Rectangle.Empty;}
 internal static List<IntPtr> Windows(uint own){
  var list=new List<IntPtr>(); var shell=GetShellWindow();
  EnumWindows((h,x)=>{uint p;int cloak;GetWindowThreadProcessId(h,out p);if(p!=own&&h!=shell&&IsWindowVisible(h)&&!IsIconic(h)&&GetWindowTextLength(h)>0&&(Flag(h,14,out cloak,4)!=0||cloak==0))list.Add(h);return true;},IntPtr.Zero);return list;
 }
}
