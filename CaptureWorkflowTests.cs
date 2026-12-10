using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

// Test entry point only. Build with the fail-closed Core.cs test source (no desktop acquisition).
internal static class CaptureWorkflowTests {
 const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
 static readonly Rectangle Left=new Rectangle(-760,-80,760,360);
 static readonly Rectangle Right=new Rectangle(0,0,720,280);
 static readonly Rectangle RectangleArea=new Rectangle(-334,28,610,188);
 static readonly Rectangle LassoArea=new Rectangle(-648,8,620,222);
 static readonly Rectangle WindowArea=new Rectangle(73,48,620,188);
 static readonly Rectangle FullArea=new Rectangle(-760,-80,1480,360);
 static readonly IntPtr OwnedTarget=new IntPtr(0x6057); // test identity; never dereferenced as an HWND
 static readonly Color LeftColor=Color.FromArgb(239,242,246),RightColor=Color.FromArgb(246,238,232);
 static readonly Color WindowColor=Color.FromArgb(222,237,236),Excluded=Color.Magenta;
 static readonly Color AccentA=Color.FromArgb(21,127,71),AccentB=Color.FromArgb(29,63,176);
 static ConstructorInfo InputConstructor, HomeConstructor;

 [STAThread] static int Main(string[] args){
  try{
   // Fail before creating any window if the tested assembly was not explicitly built with the guard.
   Need(typeof(CaptureCore).GetField("DesktopCaptureDisabledForWorkflowTests",BindingFlags.Static|BindingFlags.NonPublic)!=null,"test build must physically exclude desktop acquisition");
   Need(!Directory.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ocr-runtime")),"test uses local WinRT OCR only; an adjacent PP runtime is not permitted");
   var input=typeof(Home).Assembly.GetType("CaptureWorkflowInput",false);
   Need(input!=null,"missing fail-closed CaptureWorkflowInput seam");
   InputConstructor=input.GetConstructor(Private,null,new[]{typeof(Func<Rectangle[]>),typeof(Func<Point,Tuple<IntPtr,Rectangle>>),typeof(Func<Rectangle,Rectangle[],IntPtr,Bitmap>)},null);
   HomeConstructor=typeof(Home).GetConstructor(Private,null,new[]{typeof(Action<Bitmap>),typeof(Action<string>),typeof(string),typeof(Prefs),typeof(bool),typeof(Func<bool>),typeof(Func<IWin32Window,string,string>),input,typeof(string)},null);
   Need(InputConstructor!=null&&HomeConstructor!=null,"capture workflow seam signature changed");
   bool headless=args.Length==0||(args.Length==1&&args[0]=="--headless");
   bool interactive=args.Length==1&&args[0]=="--interactive";
   bool measure=args.Length==1&&args[0]=="--buffer-metrics";
   bool review=args.Length==1&&args[0]=="--final-review";
   Need(headless||interactive||review||measure||(args.Length==1&&args[0]=="--repeat"),"only --headless, --interactive, --repeat, --buffer-metrics or --final-review is accepted; no external paths");
   var basePath=Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
   Need(Char.ToUpperInvariant(basePath[0])=='C'||(headless&&Char.ToUpperInvariant(basePath[0])=='H'),"use an unlinked local C: directory (or H: for --headless)");
   CaptureCore.RequireUnlinked(basePath);
   // Always create an isolated, unique destination; no cleanup of existing files.
   string root=Path.Combine(basePath,"workflow-"+Guid.NewGuid().ToString("N"));
   Need(!Directory.Exists(root)&&!File.Exists(root),"output directory already exists");
   Directory.CreateDirectory(root);
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   if(headless){Home.HeadlessCaptureTest=true;TestReservedDestination(root);TestReservations(root);}
   if(review){FinalReview(root);return 0;}
   if(measure){BufferMetrics(root);return 0;}
   int rounds=headless||interactive?1:8;
   for(int round=1;round<=rounds;round++){
    string destination=rounds==1?root:Path.Combine(root,"round-"+round);
    if(rounds!=1)Directory.CreateDirectory(destination);
    foreach(Mode mode in Enum.GetValues(typeof(Mode)))Run(mode,destination);
    if(rounds!=1)Console.WriteLine("ROUND "+round+" "+DateTime.UtcNow.ToString("o"));
   }
   Console.WriteLine(rounds==1?"PASS: four synthetic workflows in one process; evidence: "+root:
    "PASS: "+rounds+" rounds of all four synthetic workflows in one process; evidence: "+root);
   return 0;
  }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());return 1;}
 }

 static void PumpUntil(Func<bool> ready){var clock=Stopwatch.StartNew();while(!ready()&&clock.ElapsedMilliseconds<3000){Application.DoEvents();Thread.Sleep(1);}}
 static void TestReservedDestination(string root){
  var area=new Rectangle(0,0,16385,2);
  var input=new CaptureWorkflowInput(()=>new[]{area},p=>Tuple.Create(IntPtr.Zero,area),(a,s,h)=>new Bitmap(a.Width,a.Height));
  var prefs=new Prefs{Mode=Mode.Fullscreen,ConfirmClose=true};int prompts=0,copies=0,scans=0;
  bool discard=true;
  using(var home=new Home(b=>copies++,s=>{},root,prefs,confirm:()=>{prompts++;prefs.MultipleWindows=true;return discard;},captureInput:input,settingsPath:Path.Combine(root,"route.txt")))
  using(var seed=new Bitmap(8,8)){
   var pane=Field<EditorPane>(home,"preview");home.LoadForEditing(seed);
   var handle=home.Handle;pane.recognizeAsync=b=>{scans++;return System.Threading.Tasks.Task.FromResult(new OcrWord[0]);};
   Call(pane,"ApplyRedactions",new[]{new Rectangle(0,0,2,2)});
   // The confirmation changes preferences reentrantly. This text capture still replaces the confirmed document.
   Call(home,"RequestText");var selection=Field<Session>(home,"session");var shade=Field<Shade[]>(selection,"shades")[0];
   Need(home.AcceptCapture(seed,new Rectangle(Point.Empty,seed.Size),null,false)==null,"direct capture bypassed reservation");
   selection.Begin(shade,Point.Empty);selection.End(shade,new Point(12,2));PumpUntil(()=>scans==1);
   Need(prompts==1&&pane.Document.Size==new Size(12,2)&&scans==1,"text capture changed destination during confirmation: "+Status(home));
   Call(pane,"ApplyRedactions",new[]{new Rectangle(0,0,2,2)});var original=pane.Document;
   // No discard prompt was required at reservation. A later preference change must not overwrite the edited source.
   prefs.AutoCopy=true;input.BeforeAcquire=()=>{prefs.MultipleWindows=false;return null;};
   Call(home,"Request",false);
   using(var target=home.CompletedCaptureTarget){
    Need(target!=null&&target!=home&&pane.Document==original&&prompts==1&&copies==1,"separate capture overwrote source or failed: "+Status(home));
    Need(Field<EditorPane>(target,"preview").Document.Size==area.Size,"long narrow capture rejected or resized");
   }
   discard=false;
   Need(home.AcceptCapture(seed,new Rectangle(Point.Empty,seed.Size),null,false)==null&&pane.Document==original&&prompts==2&&copies==1,"direct capture bypassed discard cancellation");
   Console.WriteLine("PASS: reserved destination for text/image captures and 16385-pixel-wide capture");
  }
 }
 static void TestReservations(string root){
  var area=new Rectangle(0,0,8,8);int acquisitions=0;Rectangle live=area;IntPtr window=OwnedTarget;
  var input=new CaptureWorkflowInput(()=>new[]{live},p=>Tuple.Create(window,area),(a,s,h)=>{acquisitions++;return new Bitmap(a.Width,a.Height);});
  var prefs=new Prefs{Mode=Mode.Rectangle,Delay=10,AutoSave=false,AutoCopy=false};
  using(var first=new Home(b=>{},s=>{},root,prefs,captureInput:input))
  using(var second=new Home(b=>{},s=>{},root,prefs,captureInput:input)){
   Call(first,"Request",true);Call(second,"Request",false);Call(second,"RequestText");
   Need(Field<System.Windows.Forms.Timer>(first,"timer").Enabled&&!Field<System.Windows.Forms.Timer>(second,"timer").Enabled&&Field<Session>(second,"session")==null,"countdown must own all entrypoints");
   var firstLease=Field<object>(first,"captureLease");Call(first,"CancelSelectionOrDelay",firstLease);
   Need(!Field<System.Windows.Forms.Timer>(first,"timer").Enabled,"background Esc did not cancel countdown");
   Call(first,"Request",true);Call(first,"CancelSelectionOrDelay",firstLease);
   Need(Field<System.Windows.Forms.Timer>(first,"timer").Enabled,"stale Esc canceled next request");Call(first,"CancelTimer");
   prefs.Delay=0;Call(second,"RequestText");Call(first,"Request",false);
   Need(Field<Session>(second,"session")!=null&&Field<Session>(first,"session")==null,"selection lost its reservation");Field<Session>(second,"session").Cancel();
   var wait=new System.Threading.Tasks.TaskCompletionSource<bool>();input.BeforeAcquire=()=>wait.Task;prefs.Mode=Mode.Fullscreen;
   Call(first,"Request",false);Call(second,"RequestText");Need(Field<bool>(first,"busy")&&Field<Session>(second,"session")==null,"pending worker lost reservation");
   first.Dispose();Call(second,"RequestText");wait.SetResult(true);Application.DoEvents();
   Need(acquisitions==0&&Field<Session>(second,"session")!=null,"closed worker published or released another owner's lease");Field<Session>(second,"session").Cancel();
   foreach(bool moveWindow in new[]{false,true}){
    wait=new System.Threading.Tasks.TaskCompletionSource<bool>();prefs.Mode=moveWindow?Mode.Window:Mode.Fullscreen;Call(second,"Request",false);
    if(moveWindow){var selection=Field<Session>(second,"session");var shade=Field<Shade[]>(selection,"shades")[0];selection.Begin(shade,area.Location);selection.End(shade,area.Location);}
    bool pumped=false;int ui=Thread.CurrentThread.ManagedThreadId;var handle=second.Handle;second.BeginInvoke((Action)(()=>pumped=ui==Thread.CurrentThread.ManagedThreadId));PumpUntil(()=>pumped);
    Need(pumped&&Field<bool>(second,"busy"),"UI did not dispatch while worker was pending: window="+moveWindow+", pumped="+pumped+", busy="+Field<bool>(second,"busy")+", "+Status(second));
    if(moveWindow)window=IntPtr.Zero;else live.Offset(1,0);
    wait.SetResult(true);PumpUntil(()=>!Field<bool>(second,"busy"));
    Need(!Field<bool>(second,"busy")&&!Field<EditorPane>(second,"preview").HasImage&&Status(second).Contains("変わりました"),"stale target/layout reached editor");live=area;
   }
   prefs.Delay=10;Call(second,"Request",false);second.Dispose();
   using(var third=new Home(b=>{},s=>{},root,prefs,captureInput:input)){Call(third,"Request",false);Need(Field<System.Windows.Forms.Timer>(third,"timer").Enabled,"disposed countdown stranded reservation");Call(third,"CancelTimer");}
   Console.WriteLine("PASS: process reservation, delayed Esc, stale completion, responsive wait and revalidation");
  }
 }

 // Exercise Request -> injected pixels -> AcceptCapture -> visible editor. No save/copy or real input.
 static void BufferMetrics(string root){
  var area=new Rectangle(0,0,3840,2160);int calls=0;
  var services=new CaptureWorkflowInput(()=>new[]{area},pt=>{throw new Exception("unexpected selection");},(rect,screens,target)=>{
   Need(rect==area&&target==IntPtr.Zero,"wrong capture");calls++;
   var b=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppArgb);
   using(var g=Graphics.FromImage(b)){g.Clear(Color.CornflowerBlue);g.FillRectangle(Brushes.Gold,301,207,2431,1579);}return b;
  });
  var prefs=new Prefs{Mode=Mode.Fullscreen,AutoSave=false,AutoCopy=false,AutoCopyEdits=false,Border=false};
  using(var home=new Home(b=>{throw new Exception("copy");},t=>{throw new Exception("copy");},root,prefs,captureInput:services,settingsPath:Path.Combine(root,"settings.txt")))
  using(var proc=Process.GetCurrentProcess()){
   home.ShowInTaskbar=false;home.Show();Call(home,"Request",false);home.Refresh();Application.DoEvents();
   var pane=Field<EditorPane>(home,"preview");Need(pane.HasImage,"no capture");
   proc.Refresh();var cpu=proc.TotalProcessorTime;var clock=Stopwatch.StartNew();
   for(int i=0;i<12;i++){Call(home,"Request",false);home.Refresh();Application.DoEvents();}
   clock.Stop();proc.Refresh();Need(calls==13,"missed capture");
   Console.WriteLine("METRIC capture elapsed_ms={0:F3} cpu_ms={1:F3} private={2} ws={3} peak_ws={4}",clock.Elapsed.TotalMilliseconds,(proc.TotalProcessorTime-cpu).TotalMilliseconds,proc.PrivateMemorySize64,proc.WorkingSet64,proc.PeakWorkingSet64);
   { // Pump the shown form without sending input or ending its owning UI thread.
    proc.Refresh();cpu=proc.TotalProcessorTime;clock.Restart();while(clock.ElapsedMilliseconds<3000){Application.DoEvents();Thread.Sleep(20);}clock.Stop();proc.Refresh();
    Console.WriteLine("METRIC idle elapsed_ms={0:F3} cpu_ms={1:F3} private={2} ws={3}",clock.Elapsed.TotalMilliseconds,(proc.TotalProcessorTime-cpu).TotalMilliseconds,proc.PrivateMemorySize64,proc.WorkingSet64);
   }
   var mask=new Rectangle(247,153,521,404);Call(pane,"ApplyRedactions",new[]{mask});home.Refresh();Application.DoEvents();
   proc.Refresh();cpu=proc.TotalProcessorTime;clock.Restart();long retained=0,ws=0;
   for(int i=0;i<96;i++)using(var exported=pane.Export()){
    Need(exported.GetPixel(mask.X,mask.Y).ToArgb()==Color.Black.ToArgb(),"redaction missing");
    if(i==95){proc.Refresh();retained=proc.PrivateMemorySize64;ws=proc.WorkingSet64;}
   }
   clock.Stop();proc.Refresh();Console.WriteLine("METRIC edited-export elapsed_ms={0:F3} cpu_ms={1:F3} private={2} ws={3}",clock.Elapsed.TotalMilliseconds,(proc.TotalProcessorTime-cpu).TotalMilliseconds,retained,ws);
   using(var exported=pane.Export()){
    // Every ARGB pixel, including boundaries between the background, inset and redaction.
    var data=exported.LockBits(area,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);var row=new int[area.Width];
    try{for(int y=0;y<area.Height;y++){
     System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
     for(int x=0;x<row.Length;x++)if(row[x]!=(mask.Contains(x,y)?Color.Black:new Rectangle(301,207,2431,1579).Contains(x,y)?Color.Gold:Color.CornflowerBlue).ToArgb())throw new Exception("edited pixel mismatch at "+x+","+y);
    }}finally{exported.UnlockBits(data);}exported.SetPixel(0,0,Color.Red);
   }
   using(var other=pane.Export())Need(other.GetPixel(0,0).ToArgb()==Color.CornflowerBlue.ToArgb(),"export mutation reached document");
   pane.HandleKey(Keys.Control|Keys.Z);home.Refresh();using(var undone=pane.Export())Need(undone.GetPixel(mask.X,mask.Y).ToArgb()==Color.CornflowerBlue.ToArgb(),"undo missing");
   Need(!Directory.EnumerateFileSystemEntries(root).Any(),"unexpected save");
   Console.WriteLine("PASS: 4K edited ARGB, export ownership, undo and no file output");
  }
 }

 // Same guarded fixture compiled against either source revision. No system clipboard.
 static void FinalReview(string root){
  using(var pane=new EditorPane(s=>{}))using(var input=new Bitmap(113,67,PixelFormat.Format32bppArgb)){
   input.SetResolution(137,153);
   for(int y=0;y<input.Height;y++)for(int x=0;x<input.Width;x++)input.SetPixel(x,y,Color.FromArgb(new[]{0,1,127,254,255}[x%5],(x+37)%256,(y+49)%256,(x+y+71)%256));
   Need(input.GetPixel(0,0).ToArgb()==Color.FromArgb(0,37,49,71).ToArgb(),"hidden RGB fixture");
   pane.LoadImage(input);
   foreach(var phase in new[]{"pristine","edited","undo"}){
    if(phase=="edited")Call(pane,"ApplyRedactions",new[]{new Rectangle(12,13,24,25)});
    if(phase=="undo")Need(pane.HandleKey(Keys.Control|Keys.Z),"undo");
    using(var b=pane.Export())using(var stream=new MemoryStream()){
     Need(b.Size==input.Size&&b.HorizontalResolution==137&&b.VerticalResolution==153,"export geometry or DPI");
     for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++)Need(b.GetPixel(x,y).ToArgb()==(phase=="edited"&&new Rectangle(12,13,24,25).Contains(x,y)?Color.Black:input.GetPixel(x,y)).ToArgb(),"export RGBA");
     Signature(phase,"export",b);b.Save(stream,ImageFormat.Png);stream.Position=0;
     using(var png=new Bitmap(stream)){Need(png.Size==b.Size&&Math.Abs(png.HorizontalResolution-137)<.03&&Math.Abs(png.VerticalResolution-153)<.03,"PNG geometry or DPI");
      for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++)Need(png.GetPixel(x,y).ToArgb()==b.GetPixel(x,y).ToArgb(),"PNG RGBA");Signature(phase,"png",png); }
    }
   }
  }
  foreach(bool copy in new[]{false,true}){
   int copies=0;var area=new Rectangle(0,0,3840,2160);
   var input=new CaptureWorkflowInput(()=>new[]{area},p=>{throw new Exception("selection");},(a,s,t)=>{var b=new Bitmap(a.Width,a.Height);using(var g=Graphics.FromImage(b)){g.Clear(Color.CornflowerBlue);g.FillEllipse(Brushes.Gold,230,120,2600,1840);}return b;});
   var prefs=new Prefs{Mode=Mode.Fullscreen,AutoSave=false,AutoCopy=false,AutoCopyEdits=copy,Border=false};
   using(var home=new Home(b=>{using(var m=new MemoryStream())using(var native=(Bitmap)b.Clone()){b.Save(m,ImageFormat.Png);m.Position=0;var data=new DataObject();data.SetData(DataFormats.Bitmap,true,native);data.SetData("PNG",false,m);Need(m.Length>0,"PNG");copies++;}},s=>{throw new Exception("text copy");},root,prefs,captureInput:input,settingsPath:Path.Combine(root,"settings.txt"))){
    home.ShowInTaskbar=false;home.Show();Call(home,"Request",false);home.Refresh();Application.DoEvents();
    var pane=Field<EditorPane>(home,"preview");var canvas=Field<Control>(pane,"canvas");int paints=0;
    canvas.Paint+=(s,e)=>paints++;var change=typeof(EditorPane).GetMethod("Changed",Private);
    for(int i=0;i<8;i++){
     Need(pane.Document.Redact(new[]{new Rectangle(220,130,450,350)}),"redact");
     int previous=paints;var timer=Stopwatch.StartNew();change.Invoke(pane,null);canvas.Update();timer.Stop();
     Need(paints==previous+1&&copies==(copy?i+1:0),"first WM_PAINT or copy count");
     if(i!=0)Console.WriteLine("PAINT copy={0} sample={1} ms={2:F3}",copy,i,timer.Elapsed.TotalMilliseconds);
     pane.Document.Undo(); // reset before next identical transaction
    }
   }
  }
  Need(!Directory.EnumerateFileSystemEntries(root).Any(),"unexpected output");
  using(var icons=new Bitmap(96,48))using(var g=Graphics.FromImage(icons)){
   g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.Clear(Color.Black);
   Glyphs.Draw(g,"line",24,24,3,Color.White);Glyphs.Draw(g,"arrow",72,24,3,Color.White);
   icons.Save(Path.Combine(root,"icons.png"),ImageFormat.Png);Console.WriteLine("ICONS "+Path.Combine(root,"icons.png"));
   Need(icons.GetPixel(6,6).R>192&&icons.GetPixel(42,6).R<48&&icons.GetPixel(54,18).R>192&&icons.GetPixel(66,6).R>192&&icons.GetPixel(90,42).R>192,"expected descending line and northwest arrow");
  }
 }
 static void Signature(string phase,string kind,Bitmap b){
  using(var raw=new MemoryStream())using(var sha=System.Security.Cryptography.SHA256.Create()){
   for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++){Color c=b.GetPixel(x,y);raw.WriteByte(c.R);raw.WriteByte(c.G);raw.WriteByte(c.B);raw.WriteByte(c.A);}
   Console.WriteLine("QUALITY {0} {1} {2}x{3} dpi={4:R},{5:R} rgba={6} hidden={7:X8}",phase,kind,b.Width,b.Height,b.HorizontalResolution,b.VerticalResolution,BitConverter.ToString(sha.ComputeHash(raw.ToArray())).Replace("-",""),b.GetPixel(0,0).ToArgb());
  }
 }

 static void Run(Mode mode,string root){
  var area=mode==Mode.Rectangle?RectangleArea:mode==Mode.Freeform?LassoArea:mode==Mode.Window?WindowArea:FullArea;
  var screens=new[]{Left,Right};
  var markerA=new Rectangle(17,15,9,7);var markerB=new Rectangle(544,mode==Mode.Freeform?109:156,13,9);
  var erase=new Rectangle(30,38,232,70);var keep=new Rectangle(278,38,234,70);
  var excludedText=new Rectangle(372,128,200,70);
  int captureCalls=0,displayCalls=0,windowHitCalls=0,saveCalls=0,unexpectedCopies=0;
  bool selectWindow=true, failAcquisition=false;
  var originals=Path.Combine(root,mode+"-originals");
  var savePath=Path.Combine(root,mode+"-edited.png");
  using(var pixels=new Bitmap(FullArea.Width,FullArea.Height,PixelFormat.Format32bppArgb))
  using(var owned=new Bitmap(WindowArea.Width,WindowArea.Height,PixelFormat.Format32bppArgb)){
   using(var g=Graphics.FromImage(pixels)){
    g.Clear(Excluded);
    if(mode!=Mode.Window){
     Fill(g,LeftColor,Local(Left,FullArea.Location));Fill(g,RightColor,Local(Right,FullArea.Location));
     g.TranslateTransform(area.X-FullArea.X,area.Y-FullArea.Y);
     // The lasso hole has a synthetic foreign word and a disallowed color, both within the bounding box.
     if(mode==Mode.Freeform){Fill(g,Excluded,new Rectangle(350,120,270,102));Text(g,"FOREIGN",excludedText);}
     PaintFixture(g,markerA,markerB,erase,keep);
    }else Text(g,"FOREIGN",Local(WindowArea,FullArea.Location)); // desktop pixels directly under the owned-window target
   }
   using(var g=Graphics.FromImage(owned)){g.Clear(WindowColor);PaintFixture(g,markerA,markerB,erase,keep);}
   Func<Rectangle[]> displays=()=>{displayCalls++;return new[]{Left,Right};};
   Func<Point,Tuple<IntPtr,Rectangle>> window=point=>{
    windowHitCalls++;
    return selectWindow&&WindowArea.Contains(point)?Tuple.Create(OwnedTarget,WindowArea):Tuple.Create(IntPtr.Zero,Rectangle.Empty);
   };
   Func<Rectangle,Rectangle[],IntPtr,Bitmap> capture=(requested,seen,target)=>{
    captureCalls++;
    Need(requested==area,mode+": capture bounds "+requested+" expected "+area);
    Need(seen.SequenceEqual(screens),mode+" : display rectangles differ");
    Need(target==(mode==Mode.Window?OwnedTarget:IntPtr.Zero),mode+" : wrong or missing window identity");
    if(failAcquisition)throw new InvalidOperationException("synthetic acquisition failure");
    if(target==OwnedTarget)return owned.Clone(new Rectangle(Point.Empty,owned.Size),PixelFormat.Format32bppArgb);
    var result=new Bitmap(requested.Width,requested.Height,PixelFormat.Format32bppArgb);
    try{
     using(var g=Graphics.FromImage(result)){
      g.Clear(Color.Black);
      foreach(var screen in seen){
       var clipped=Rectangle.Intersect(screen,requested);if(clipped.Width<=0||clipped.Height<=0)continue;
       g.DrawImage(pixels,Local(clipped,requested.Location),Local(clipped,FullArea.Location),GraphicsUnit.Pixel);
      }
     }
     return result;
    }catch{result.Dispose();throw;}
   };
   var services=InputConstructor.Invoke(new object[]{displays,window,capture});
   var prefs=new Prefs{Mode=mode,Theme=Theme.Light,AutoSave=true,AutoCopy=false,AutoCopyEdits=false,Border=false};
   Action<Bitmap> imageSink=b=>{unexpectedCopies++;throw new InvalidOperationException("unexpected image copy");};
   Action<string> textSink=t=>{unexpectedCopies++;throw new InvalidOperationException("unexpected text copy");};
   Func<IWin32Window,string,string> picker=(owner,name)=>{saveCalls++;Need(!String.IsNullOrWhiteSpace(name),"missing suggested filename");return savePath;};
   using(var home=(Home)HomeConstructor.Invoke(new object[]{imageSink,textSink,originals,prefs,false,null,picker,services,Path.Combine(root,mode+"-settings.txt")})){
    home.ShowInTaskbar=false;
    var pane=Field<EditorPane>(home,"preview");
    if(mode!=Mode.Fullscreen){
     Call(home,"Request",false);var cancelled=Field<Session>(home,"session");Need(cancelled!=null,Status(home));
     if(mode==Mode.Window){selectWindow=false;Drive(mode,cancelled,area);selectWindow=true;}
     else cancelled.Cancel();
     Need(Field<Session>(home,"session")==null&&!Field<bool>(home,"busy")&&!pane.HasImage&&captureCalls==0&&!Directory.Exists(originals),mode+": cancellation acquired or published pixels");
    }
    failAcquisition=true;
    RequestCapture(home,mode,area);
    Need(captureCalls==1&&Field<Session>(home,"session")==null&&!Field<bool>(home,"busy")&&!pane.HasImage&&!Directory.Exists(originals)&&Status(home).Contains("synthetic acquisition failure"),mode+": provider error fell through, published pixels or stranded the session: "+Status(home));
    failAcquisition=false;
    int hitsBefore=windowHitCalls;
    RequestCapture(home,mode,area);
    Need(Field<Session>(home,"session")==null&&!Field<bool>(home,"busy"),mode+": selection lifecycle did not finish");
    Need(captureCalls==2&&displayCalls==(mode==Mode.Fullscreen?3:4)&&windowHitCalls-hitsBefore==(mode==Mode.Window?3:0),mode+": incorrect capture or selection dispatch: "+Status(home));
    Need(pane.HasImage,mode+": capture did not reach Home editor: "+Status(home));
    // The pristine canvas must not retain a separate raster in either owner.
    var model=Field<Bitmap>(pane.Document,"original");
    foreach(object owner in new object[]{pane,pane.Document})
     Need(!owner.GetType().GetFields(Private).Where(f=>f.FieldType==typeof(Bitmap)).Select(f=>f.GetValue(owner)).Any(b=>b!=null&&!Object.ReferenceEquals(b,model)),"pristine editor retains a second bitmap");
    string original=Directory.GetFiles(originals).Single();Need(Path.GetExtension(original)==".png",mode+": autosave must publish a single PNG");
    var originalBytes=File.ReadAllBytes(original);
    using(var expected=Expected(mode,area,pixels,owned)){
     using(var png=new Bitmap(original))EqualPixels(expected,png,mode+" autosave");
     using(var preview=pane.Export())EqualPixels(expected,preview,mode+" original editor output");
     Scan(pane,home,mode,erase,keep,true);
     Call(pane,"ApplyRedactions",new[]{erase});
     Need(pane.Document.HasRedactions&&Field<bool>(home,"dirty"),mode+": edit was not committed through editor");
     for(int y=erase.Top;y<erase.Bottom;y++)for(int x=erase.Left;x<erase.Right;x++)expected.SetPixel(x,y,Color.Black);
     using(var edited=pane.Export())EqualPixels(expected,edited,mode+" edited pixels");
     Scan(pane,home,mode,erase,keep,false);
     Call(home,"ManualSave");
     Need(saveCalls==1&&File.Exists(savePath)&&!Field<bool>(home,"dirty"),mode+": manual PNG failed: "+Status(home));
     using(var png=new Bitmap(savePath))EqualPixels(expected,png,mode+" manual PNG");
     if(mode==Mode.Freeform){
      savePath=Path.Combine(root,"Freeform-edited.gif");
      Call(home,"ManualSave");
      Need(saveCalls==2&&File.Exists(savePath),"freeform manual GIF failed: "+Status(home));
      using(var gif=new Bitmap(savePath)){
       Need(gif.RawFormat.Guid==ImageFormat.Gif.Guid&&gif.Size==expected.Size,"freeform edited GIF has wrong format or dimensions");
       for(int y=0;y<gif.Height;y++)for(int x=0;x<gif.Width;x++){
        var pixel=gif.GetPixel(x,y);
        if(pixel.A!=expected.GetPixel(x,y).A)throw new Exception("freeform edited GIF mask differs at "+x+","+y);
        if(erase.Contains(x,y)&&(pixel.R>12||pixel.G>12||pixel.B>12))throw new Exception("freeform edited GIF did not preserve black redaction at "+x+","+y);
       }
      }
      Console.WriteLine("PASS: freeform capture through editor to GIF preserves the full alpha mask and opaque black redaction");
     }
    }
    Need(unexpectedCopies==0,mode+": copy sinks were called with copying disabled");
    Need(originalBytes.SequenceEqual(File.ReadAllBytes(original))&&Directory.GetFiles(originals).Length==1,mode+": edits/save changed original file");
    Console.WriteLine("PASS: "+mode+" "+area.Width+"x"+area.Height+" acquisition failure, original/edit PNG all pixels, OCR text/bounds before and after edit");
   }
  }
 }

 static void RequestCapture(Home home,Mode mode,Rectangle area){
  Call(home,"Request",false);
  if(mode==Mode.Fullscreen)return;
  var active=Field<Session>(home,"session");Need(active!=null,Status(home));Drive(mode,active,area);
 }

 static void Drive(Mode mode,Session session,Rectangle area){
  var shades=Field<Shade[]>(session,"shades");var shade=shades[0];
  if(mode==Mode.Freeform){
   // Integer, concave L: right and bottom endpoints are inclusive in PathBounds.
   int x=area.X,y=area.Y,r=area.Right-1,b=area.Bottom-1;
   session.Begin(shade,new Point(x,y));
   session.Move(shade,new Point(r,y));session.Move(shade,new Point(r,y+120));
   session.Move(shade,new Point(x+350,y+120));session.Move(shade,new Point(x+350,b));
   session.Move(shade,new Point(x,b));session.End(shade,new Point(x,y));
  }else if(mode==Mode.Window){
   var p=new Point(area.X+31,area.Y+27);var w=shades[1];
   session.Begin(w,p);session.Move(w,p);session.End(w,p);
  }else{
   // Reverse drag beginning on the second virtual monitor and ending at a negative coordinate.
   session.Begin(shades[1],new Point(area.Right,area.Bottom));session.Move(shades[1],area.Location);session.End(shades[1],area.Location);
  }
 }

 static Bitmap Expected(Mode mode,Rectangle area,Bitmap desktop,Bitmap owned){
  // The oracle evaluates the fixture in image coordinates independently of the acquisition code and mask.
  var expected=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppArgb);
  for(int y=0;y<area.Height;y++)for(int x=0;x<area.Width;x++){
   var screen=new Point(area.X+x,area.Y+y);
   Color pixel;
   if(mode==Mode.Window)pixel=owned.GetPixel(x,y);
   else if(mode==Mode.Freeform&&(x==area.Width-1||y==area.Height-1||(x>=350&&y>=120)))pixel=Color.Transparent;
   else if(Left.Contains(screen)||Right.Contains(screen))pixel=desktop.GetPixel(screen.X-FullArea.X,screen.Y-FullArea.Y);
   else pixel=Color.Black;
   Need(pixel.ToArgb()!=Excluded.ToArgb(),mode+": oracle unexpectedly includes excluded synthetic pixel");
   expected.SetPixel(x,y,pixel);
  }
  return expected;
 }

 static void Scan(EditorPane pane,Home home,Mode mode,Rectangle erase,Rectangle keep,bool before){
  pane.Scan();
  var elapsed=Stopwatch.StartNew();
  while(Field<bool>(pane,"scanning")&&elapsed.ElapsedMilliseconds<25000){Application.DoEvents();Thread.Sleep(10);}
  Need(!Field<bool>(pane,"scanning"),mode+": OCR timed out");
  var words=pane.RecognizedWords;
  string expected=before?"VIOLET ORANGE":"ORANGE";
  string actual=String.Join(" ",words.Select(w=>w.Text.ToUpperInvariant()));
  Need(actual==expected,mode+": OCR expected '"+expected+"', got '"+actual+"'; "+Status(home));
  foreach(var word in words)Need((word.Text.ToUpperInvariant()=="VIOLET"?erase:keep).Contains(word.Bounds)&&word.Bounds.Width>0&&word.Bounds.Height>0,mode+": OCR bounds outside fixture text slot: "+word.Bounds);
 }

 static void PaintFixture(Graphics g,Rectangle first,Rectangle second,Rectangle erase,Rectangle keep){
  Fill(g,AccentA,first);Fill(g,AccentB,second);
  Text(g,"VIOLET",erase);Text(g,"ORANGE",keep);
 }
 static void Text(Graphics g,string text,Rectangle slot){
  g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
  using(var font=new Font("Arial",43,FontStyle.Bold,GraphicsUnit.Pixel))g.DrawString(text,font,Brushes.Black,new PointF(slot.X+3,slot.Y+5),StringFormat.GenericTypographic);
 }
 static void Fill(Graphics g,Color color,Rectangle r){using(var b=new SolidBrush(color))g.FillRectangle(b,r);}
 static Rectangle Local(Rectangle r,Point origin){r.Offset(-origin.X,-origin.Y);return r;}
 static string Status(Home home){return Field<Label>(home,"status").Text;}
 static void EqualPixels(Bitmap expected,Bitmap actual,string when){
  Need(expected.Size==actual.Size,when+": unexpected dimensions "+actual.Size);
  for(int y=0;y<expected.Height;y++)for(int x=0;x<expected.Width;x++){
   var a=expected.GetPixel(x,y);var b=actual.GetPixel(x,y);
   if(a.A==0&&b.A==0)continue; // irrelevant hidden RGB under zero alpha is not compared
   Need(a.ToArgb()==b.ToArgb(),when+": pixel ("+x+","+y+") expected "+a+" got "+b);
  }
 }
 static T Field<T>(object owner,string name){return (T)owner.GetType().GetField(name,Private).GetValue(owner);}
 static void Call(object owner,string name,params object[] args){owner.GetType().GetMethod(name,Private).Invoke(owner,args);}
 static void Need(bool pass,string text){if(!pass)throw new InvalidOperationException(text);}
}
