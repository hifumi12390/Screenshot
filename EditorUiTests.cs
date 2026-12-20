using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
internal static class EditorUiTests {
 [STAThread] static void Main(string[] args) {
  if(args.Length==1&&(args[0]=="share-payload"||args[0]=="phone-masks")){
   try{if(args[0]=="share-payload")CheckWinRtSharePayload();else CheckPhoneMasks();}
   catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}return;
  }
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  if(args.Length==3&&args[0]=="folder-dialog"){
   try{CheckNativeFolderDialog(args[1],args[2]);}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}return;
  }
  if(args.Length==1&&args[0]=="settings"){try{CheckHdrSetting();}catch(Exception e){Console.Error.WriteLine(e.Message);Environment.ExitCode=1;}return;}
  if(args.Length==1&&args[0]=="capture-copy"){try{CheckCapturePreferences();}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="palette-state"){try{CheckPaletteState(args[1]);}catch(Exception e){Console.Error.WriteLine(e.Message);Environment.ExitCode=1;}return;}
  if(args.Length==1&&args[0]=="ink"){CheckInk();return;}
  if(args.Length==1){CheckRotationRegression(args[0]);return;}
  using(var editor=new EditorPane(delegate(string s){})) using(var source=new Bitmap(300,200)) {
   using(var g=Graphics.FromImage(source))g.Clear(Color.White);
   editor.LoadImage(source);
   if(!editor.HasImage)throw new Exception("captured image must enter edit UI");
   editor.Document.Add(EditKind.Pen,new[]{new Point(10,30),new Point(160,30)},Color.Red,5);
   using(var pixel=editor.Export())if(pixel.GetPixel(60,30).ToArgb()!=Color.Red.ToArgb())throw new Exception("export must use edited pixels");
   if(!editor.HandleKey(Keys.Control|Keys.Z))throw new Exception("Ctrl+Z must reach editor");
   using(var pixel=editor.Export())if(pixel.GetPixel(60,30).ToArgb()!=Color.White.ToArgb())throw new Exception("undo must restore export pixels");
   Console.WriteLine("PASS edit UI routes export and Ctrl+Z to document");
  }
  CheckMainForm();
  CheckCapturePreferences();
  CheckOcrActions();
  CheckWinRtSharePayload();
  CheckOverlayMessageCoordinates();
  CheckHdrComposition();
  CheckHdrSetting();
  foreach(var test in new[]{"line","tight","4k","dpi"})CheckRotationRegression(test);
  CheckSettingsReadFailure();
  CheckShapeBarFrame();
  CheckImportedShapeCanvas();
 }
 [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
 static extern IntPtr SliderMessage(IntPtr hwnd,int msg,IntPtr key,IntPtr flags);
 static void CheckInk(){
  string root=AppDomain.CurrentDomain.BaseDirectory,path=Path.Combine(root,"ink-"+Guid.NewGuid()+".txt");
  try{
   File.WriteAllText(path,"PenWidth=0\nMarkerWidth=100\nPenArgb=0\nTheme=Dark\n");
   var prefs=Prefs.Read(path);
   Need(prefs.PenWidth==4&&prefs.MarkerWidth==18&&prefs.PenArgb==Color.Crimson.ToArgb(),"invalid ink preferences ignored");
   using(var form=new Home(b=>{},s=>{},shared:prefs,settingsPath:path))using(var source=new Bitmap(600,300)){
    using(var g=Graphics.FromImage(source))g.Clear(Color.White);
    form.ClientSize=new Size(800,600);var pane=Children(form).OfType<EditorPane>().Single();
    pane.LoadImage(source);form.Show();Application.DoEvents();
    foreach(bool marker in new[]{false,true}){
     var button=(FluentButton)FindButton(Children(form),marker?"蛍光ペン":"ボールペン");
     if(marker)button.PerformClick();button.PerformClick();Application.DoEvents();
     var menu=button.ContextMenuStrip;Need(menu.Visible,"ink flyout opens");
     var panel=((ToolStripControlHost)menu.Items[0]).Control;
     FindButton(Children(panel),marker?"パステル グリーン":"ブルー").PerformClick();
     FindButton(Children(panel),marker?"24 px":"8 px").PerformClick();Application.DoEvents();
     Need(menu.Visible&&Children(panel).OfType<TrackBar>().Single().Value==(marker?24:8),"immediate preset selection");
     var slider=Children(panel).OfType<TrackBar>().Single();
     SliderMessage(slider.Handle,0x100,(IntPtr)Keys.Right,IntPtr.Zero);
     SliderMessage(slider.Handle,0x101,(IntPtr)Keys.Right,IntPtr.Zero);
     Application.DoEvents();
     Need(slider.Value==(marker?25:9)&&(marker?Prefs.Read(path).MarkerWidth:Prefs.Read(path).PenWidth)==slider.Value,"slider keyboard change persisted");
     using(var icon=new Bitmap(button.Width,button.Height)){
      button.DrawToBitmap(icon,button.ClientRectangle);
      Need(Enumerable.Range(icon.Height/2,icon.Height-icon.Height/2).Any(row=>icon.GetPixel(icon.Width/2,row).ToArgb()==(marker?Color.FromArgb(128,255,158):Color.FromArgb(0,77,230)).ToArgb()),"toolbar stripe matches selected color");
     }
     FindButton(Children(panel),marker?"24 px":"8 px").PerformClick();
     using(var shot=new Bitmap(panel.Width,panel.Height)){panel.DrawToBitmap(shot,panel.ClientRectangle);shot.Save(Path.Combine(root,marker?"marker.png":"pen.png"));}
     menu.Close();int y=marker?150:50;
     pane.Begin(pane.CanvasPoint(new Point(40,y)));pane.Finish(pane.CanvasPoint(new Point(240,y)));
     using(var image=pane.Export()){
      var pixel=image.GetPixel(120,y);Need(marker?pixel.G==255&&pixel.R>180&&pixel.R<240:pixel.ToArgb()==Color.FromArgb(0,77,230).ToArgb(),"rendered ink color");
      Need(image.GetPixel(120,y+(marker?10:3)).ToArgb()!=Color.White.ToArgb(),"rendered ink width");
     }
    }
   }
   var saved=Prefs.Read(path);
   Need(saved.PenWidth==8&&saved.MarkerWidth==24&&saved.PenArgb==Color.FromArgb(0,77,230).ToArgb()&&saved.MarkerArgb==Color.FromArgb(128,255,158).ToArgb()&&saved.Theme==Theme.Dark,"independent preferences reload");
   using(var reopened=new EditorPane(s=>{},preferences:saved)){
    Need(((FluentButton)FindButton(Children(reopened.EditorTools),"ボールペン")).InkStripe.ToArgb()==saved.PenArgb&&((FluentButton)FindButton(Children(reopened.EditorTools),"蛍光ペン")).InkStripe.ToArgb()==saved.MarkerArgb,"reopened editor restores toolbar colors");
   }
   Console.WriteLine("PASS ink flyouts, sliders, toolbar stripes, export, invalid settings and reload");
  }finally{File.Delete(path);}
 }
 static void CheckPaletteState(string path){
  using(var form=new Home(b=>{},s=>{},shared:new Prefs{Theme=Theme.Dark,AutoCopyEdits=false})){
   form.ClientSize=new Size(1184,760);form.LoadImageFile(path);form.Show();Application.DoEvents();
   var pane=Children(form).OfType<EditorPane>().Single();
   FindButton(Children(form),"図形").PerformClick();
   var fill=FindButton(Children(form),"塗りつぶし");var outline=FindButton(Children(form),"アウトライン");
   Action<Button,string> choose=(button,name)=>{button.PerformClick();Application.DoEvents();var menu=button.ContextMenuStrip;Need(menu.Visible,"palette opens");FindButton(Children(((ToolStripControlHost)menu.Items[0]).Control),name).PerformClick();menu.Close();};
   Func<Button,string,Color,int> count=(button,name,color)=>{using(var b=new Bitmap(button.Width,button.Height)){button.DrawToBitmap(b,button.ClientRectangle);b.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png"));int n=0;for(int x=0;x<b.Width/3;x++)for(int y=0;y<b.Height;y++)if(b.GetPixel(x,y).ToArgb()==color.ToArgb())n++;return n;}};
   var blue=Color.FromArgb(0,77,230);var green=Color.FromArgb(38,230,0);
   var red=Color.FromArgb(230,27,27); // observed outline swatch, Snipping Tool 11.2609.15.0
   using(var g=form.CreateGraphics())Console.WriteLine("Editor: client="+form.ClientSize+" dpi="+g.DpiX+" dark; reference fixture="+Path.GetFileName(path));
   pane.Begin(pane.CanvasPoint(new Point(40,50)));pane.Finish(pane.CanvasPoint(new Point(140,150)));
   using(var b=pane.Export()){
    b.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"initial-outline.png"),System.Drawing.Imaging.ImageFormat.Png);
    Console.WriteLine("Initial rectangle outline: "+b.GetPixel(40,90));
    Need(b.GetPixel(40,90).ToArgb()==red.ToArgb(),"initial rectangle must export the observed red outline");
   }
   pane.HandleKey(Keys.Control|Keys.Z);
   outline.PerformClick();Application.DoEvents();var colors=outline.ContextMenuStrip;
   Need(colors.Visible&&((FluentButton)FindButton(Children(((ToolStripControlHost)colors.Items[0]).Control),"赤")).Selected,"outline palette must select its current red");colors.Close();
   choose(fill,"ブルー");pane.Begin(pane.CanvasPoint(new Point(40,50)));pane.Finish(pane.CanvasPoint(new Point(140,150)));
   choose(outline,"グリーン");using(var b=pane.Export()){Need(b.GetPixel(80,90).ToArgb()==blue.ToArgb()&&b.GetPixel(40,90).ToArgb()==green.ToArgb(),"palette edits reach rendered shape");}
   int f=count(fill,"selected-fill",blue),o=count(outline,"selected-outline",green);Console.WriteLine("Selected color pixels: fill="+f+" outline="+o);Need(f>5&&o>5,"closed palettes must show selected fill and outline colors");
   pane.HandleKey(Keys.Control|Keys.Z);Need(count(outline,"undo-outline",red)>5,"Undo returns outline to drawing default");
   Console.WriteLine("PASS palette choices, selected shape, export and Undo");
  }
 }
 static void CheckImportedShapeCanvas(){
  string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"shape-canvas-"+Guid.NewGuid().ToString("N")+".png");
  try{
   using(var image=new Bitmap(400,210))image.Save(file,System.Drawing.Imaging.ImageFormat.Png);
   using(var home=new Home(b=>{},s=>{},shared:new Prefs{AutoCopyEdits=false})){
    home.ClientSize=new Size(1184,760);home.Show();Application.DoEvents();
    home.LoadImageFile(file);Application.DoEvents();
    var pane=Children(home).OfType<EditorPane>().Single();
    var shape=FindButton(Children(pane.EditorTools),"図形");
    int expectedY=(home.ClientSize.Height-pane.Top-210)/2;
    shape.PerformClick();Application.DoEvents();
    Need(pane.CanvasPoint(Point.Empty).Y==expectedY,"imported image in shape mode must be centered in the full editor viewport");
    Need(!Children(home).OfType<Label>().Any(x=>x.Visible&&x.Text.Contains("ドラッグで挿入")),"shape mode must not show a non-reference footer");
    var scan=FindButton(Children(pane.EditorTools),"テキストのスキャン");
    var status=home.Controls.OfType<Label>().Single();
    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
    bool switched=false,scanningAtSwitch=false;
    string cancelledStatus=null;
    EventHandler switchAtProgress=(s,e)=>{
     if(switched||!status.Text.Contains("文字を認識しています"))return;
     switched=true;scanningAtSwitch=!scan.Enabled;
     shape.PerformClick();cancelledStatus=status.Text;
    };
    status.TextChanged+=switchAtProgress;
    try{scan.PerformClick();}finally{status.TextChanged-=switchAtProgress;}
    var timer=Stopwatch.StartNew();
    while(!scan.Enabled&&timer.ElapsedMilliseconds<19000){Application.DoEvents();Thread.Sleep(20);}
    Need(switched&&scanningAtSwitch&&scan.Enabled&&cancelledStatus==""&&status.Text.Length==0,"switching to shapes clears cancelled OCR progress immediately and after completion");
    switched=false;
    EventHandler preserveNewerNotice=(s,e)=>{
     if(switched||!status.Text.Contains("文字を認識しています"))return;
     switched=true;status.Text="別の通知";shape.PerformClick();
    };
    status.TextChanged+=preserveNewerNotice;
    try{scan.PerformClick();}finally{status.TextChanged-=preserveNewerNotice;}
    timer.Restart();while(!scan.Enabled&&timer.ElapsedMilliseconds<19000){Application.DoEvents();Thread.Sleep(20);}
    Need(switched&&scan.Enabled&&status.Text=="別の通知","cancelling OCR must not clear a newer unrelated notice");
   }
  }finally{File.Delete(file);}
  Console.WriteLine("PASS imported image remains centered in shape mode without a footer");
 }
 static void CheckShapeBarFrame(){
  using(var host=new Form{ClientSize=new Size(800,520)})
  using(var pane=new EditorPane(s=>{}){Dock=DockStyle.Fill})
  using(var image=new Bitmap(400,210)){
   using(var g=Graphics.FromImage(image))g.Clear(Color.CornflowerBlue);
   host.Controls.Add(pane);pane.EditorTools.Dock=DockStyle.Top;host.Controls.Add(pane.EditorTools);
   pane.ThemeColors(new FluentTheme(true));pane.LoadImage(image);host.Show();Application.DoEvents();
   Point before=pane.CanvasPoint(Point.Empty);
   FindButton(Children(pane.EditorTools),"図形").PerformClick();Application.DoEvents();
   var bar=Children(pane).Single(c=>c.AccessibleName=="図形ツール バー");
   Need(bar.Visible&&Math.Abs(bar.Left*2+bar.Width-bar.Parent.ClientSize.Width)<=1&&pane.CanvasPoint(Point.Empty)==before,"shape bar is centered without shifting the image");
   using(var pixels=new Bitmap(bar.Width,bar.Height)){
    bar.DrawToBitmap(pixels,bar.ClientRectangle);
    int corner=pixels.GetPixel(0,0).ToArgb(),edge=pixels.GetPixel(bar.Width/2,0).ToArgb(),inside=pixels.GetPixel(bar.Width/2,3).ToArgb();
    Need(corner!=inside&&edge!=inside&&edge!=corner,"shape toolbar needs a rounded corner and a visible thin frame");
   }
   using(var exported=pane.Export())Need(exported.Size==image.Size&&exported.GetPixel(0,0)==image.GetPixel(0,0),"toolbar styling does not enter the export");
   Need(pane.HandleKey(Keys.Escape)&&!bar.Visible,"Escape still dismisses the shape tools");
  }
  Console.WriteLine("PASS rounded shape toolbar frame, placement, untouched export and Escape");
 }
 static void CheckSettingsReadFailure(){
  string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings-test-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(root);
  string file=Path.Combine(root,"settings.txt");
  byte[] original=System.Text.Encoding.UTF8.GetBytes("Mode=Window\nDelay=5\nTheme=Dark\nHdrCorrection=False\nMultipleWindows=True\n");
  try {
   using(var created=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))created.Write(original,0,original.Length);
   Home started;
   using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None))started=new Home(b=>{},s=>{},settingsPath:file);
   using(started) {
    OpenSettingsForTest(started);
    Need(Children(started).OfType<Label>().Any(l=>l.Visible&&l.Text.Contains("設定を読み込めません")),"a settings read failure stays visible inside Settings");
    ChangeHdrSetting(started);
    Need(File.ReadAllBytes(file).SequenceEqual(original),"after a failed preferences read, later toggles must not overwrite existing settings");
   }
   using(var reopened=new Home(b=>{},s=>{},settingsPath:file))ChangeHdrSetting(reopened);
   var saved=Prefs.Read(file);
   Need(saved.Mode==Mode.Window&&saved.Delay==5&&saved.Theme==Theme.Dark&&saved.HdrCorrection,"after restart and a successful read, the setting can be saved without losing other values");
   Console.WriteLine("PASS an unread settings file survives until restart and successful load");
   using(var home=new Home(b=>{},s=>{},settingsPath:file))using(var fixture=new Bitmap(48,32)){
    home.LoadForEditing(fixture);
    using(var peer=home.AcceptCapture(fixture,new Rectangle(0,0,48,32),null,false)){
    Need(peer!=home,"fixture uses two homes sharing settings");
    OpenSettingsForTest(home);
    using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))ChangeHdrSetting(home,false);
    Need(Children(home).OfType<Label>().Any(l=>l.Visible&&l.Text.Contains("設定を保存できません"))&&Prefs.Read(file).HdrCorrection,"failed save is visible in Settings and leaves disk unchanged");
    OpenSettingsForTest(peer);
    ClickSetting(peer,"各スクリーンショットに境界を追加",true);
    var disk=Prefs.Read(file);
    Need(!disk.HdrCorrection&&disk.Border,"the other window saves the pending change and its new preference");
    Need(!Children(home).OfType<Label>().Any(l=>l.Visible&&l.Text.Contains("設定を保存できません")),"successful save clears the settings failure message");
    FindButton(Children(home),"戻る").PerformClick();
    Need(!Children(home).OfType<Label>().Any(l=>l.Visible&&l.Text.Contains("この起動中のみ反映")),"successful save in another window clears the original window's home warning");
    Console.WriteLine("PASS settings write failure is visible and clears after a successful save");
    }
   }
  } finally {Directory.Delete(root,true);}
 }
 static void OpenSettingsForTest(Home home){
  home.Show();
  typeof(Home).GetMethod("SetSettings",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(home,new object[]{true});
 }
 static void ChangeHdrSetting(Home home,bool expected=true){
  ClickSetting(home,"HDR スクリーンショットのカラー コレクトレーター",expected);
 }
 static void ClickSetting(Home home,string label,bool expected){
  var option=Children(home).OfType<CheckBox>().Single(c=>c.AccessibleName==label);
  typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(option,new object[]{EventArgs.Empty});
  Need(option.Checked==expected,"test setting actually toggled: "+label);
 }
 delegate bool VisitDialog(IntPtr hwnd,IntPtr data);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumThreadWindows(uint id,VisitDialog visit,IntPtr data);
 [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
 [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,System.Text.StringBuilder text,int capacity);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr hwnd,int id);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
 static void CheckNativeFolderDialog(string initial,string second){
  initial=Path.GetFullPath(initial);second=Path.GetFullPath(second);
  Need(Directory.Exists(initial)&&Directory.Exists(second)&&initial!=second,"two existing fixture folders");
  string missing=Path.Combine(initial,"not-created","nested");
  Need(NativeFolderDialog.ExistingInitialFolder(missing)==initial&&!Directory.Exists(missing),"missing initial leaf falls back without creating it");
  Func<NativeFolderDialog.IFileDialog,string> location=d=>{
   NativeFolderDialog.IShellItem item=null;
   try{d.GetFolder(out item);return NativeFolderDialog.FileSystemPath(item);}
   finally{NativeFolderDialog.Release(item);}
  };
  using(var owner=new Form()){
   owner.Show();
   for(int pass=0;pass<2;pass++){
    string expected=pass==0?initial:second;
    var d=NativeFolderDialog.Create(expected);
    try{
     uint flags;d.GetOptions(out flags);Need((flags&0x860)==0x860,"native filesystem folder picker options");
     int step=0;Exception problem=null;
     using(var timer=new System.Windows.Forms.Timer{Interval=500}){
      timer.Tick+=(s,e)=>{
       try{
        IntPtr dialog=IntPtr.Zero;
        EnumThreadWindows(GetCurrentThreadId(),(window,param)=>{
         var title=new System.Text.StringBuilder(160);GetWindowText(window,title,title.Capacity);
         if(GetWindow(window,4)==owner.Handle&&title.ToString()=="スクリーンショットの保存先を選択"){dialog=window;return false;}return true;
        },IntPtr.Zero);
        Need(dialog!=IntPtr.Zero,"native folder dialog belongs to the test owner");
        if(step==0){
         Need(String.Equals(location(d),expected,StringComparison.OrdinalIgnoreCase),"dialog opens the actual current folder");
         Console.WriteLine("PASS native dialog opens in the current folder");
         if(pass==0){timer.Stop();Need(PostMessage(dialog,0x10,IntPtr.Zero,IntPtr.Zero),"native cancel command");return;}
        }
        if(step++>0)throw new InvalidOperationException("Native folder button did not accept the selection");
        IntPtr button=GetDlgItem(dialog,1);
        Need(button!=IntPtr.Zero&&PostMessage(dialog,0x111,(IntPtr)1,button),"activate the native folder selection button");
       }catch(Exception ex){problem=ex;timer.Stop();owner.BeginInvoke(new Action(()=>d.Close(NativeFolderDialog.Cancelled)));}
      };
      Console.WriteLine("Showing native folder dialog, pass "+pass);
      timer.Start();int result=d.Show(owner.Handle);timer.Stop();
      if(problem!=null)throw problem;
      string picked=NativeFolderDialog.Result(d,result);
      Need(pass==0?picked==null:String.Equals(second,picked,StringComparison.OrdinalIgnoreCase),"cancel and confirmed folder results");
     }
    }finally{NativeFolderDialog.Release(d);}
   }
  }
  Console.WriteLine("PASS native Explorer folder dialog starts on either drive, cancels and returns a selected folder");
 }
 static void CheckHdrSetting(){
  var p=new Prefs();int changes=0;string opened=null;
  using(var host=new Form{ClientSize=new Size(712,650)})
  using(var second=new Form{ClientSize=new Size(712,650)})
  using(var pane=new SettingsPane(p,()=>changes++,()=>{},Path.GetTempPath(),folder=>opened=folder))
  using(var peer=new SettingsPane(p,()=>changes++,()=>{})){
   host.Controls.Add(pane);host.Show();Application.DoEvents();
   second.Controls.Add(peer);
   var controls=Children(pane).ToArray();
   var changeFolder=controls.OfType<Button>().Single(b=>b.Text=="保存先を変更");
   var openFolder=controls.OfType<Button>().Single(b=>b.Text=="フォルダーを開く");
   var checkUpdate=controls.OfType<Button>().Single(b=>b.Text=="アップデートを確認");
   Need(changeFolder.Visible&&openFolder.Visible&&!p.AutoSave&&checkUpdate.Visible&&controls.OfType<Label>().Any(l=>l.Text=="現在のバージョン: "+AppUpdates.CurrentLabel),"save path is reachable with autosave off and update UI shows the version");
   openFolder.PerformClick();Need(opened==Path.GetTempPath(),"open default folder");
   string target=Path.Combine(Path.GetTempPath(),"Screenshot sample captures");
   Need(SettingsPane.ApplySaveFolder(p,Path.GetTempPath(),target)&&!SettingsPane.ApplySaveFolder(p,Path.GetTempPath(),target),"set save folder exactly once");
   openFolder.PerformClick();Need(opened==target,"open custom folder without modifying the real desktop");
   Need(SettingsPane.ApplySaveFolder(p,Path.GetTempPath(),Path.GetTempPath())&&p.SaveFolder=="","restore default folder");
   string sample=Path.Combine(Path.GetTempPath(),"autosave-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(sample);
   try{
    string config=Path.Combine(sample,"settings.txt"),custom=Directory.CreateDirectory(Path.Combine(sample,"My captures")).FullName;
    var fresh=new Prefs{AutoSave=true};
    Need(SettingsPane.ApplySaveFolder(fresh,sample,CaptureCore.ExistingCaptureFolder(custom)),"accept local folder");
    fresh.Save(config);
    var loaded=Prefs.Read(config);
    using(var image=new Bitmap(20,20)){
     string saved=CaptureCore.SavePng(image,loaded.SaveFolder);
     Need(loaded.AutoSave&&Path.GetDirectoryName(saved)==custom&&File.Exists(saved),"reload persisted settings and save into the chosen folder");
    }
   }finally{Directory.Delete(sample,true);}
   var toggle=controls.OfType<CheckBox>().SingleOrDefault(c=>c.AccessibleName=="HDR スクリーンショットのカラー コレクトレーター");
   Need(toggle!=null&&!toggle.Checked,"reference HDR row must be present and initially Off");
   var border=controls.OfType<CheckBox>().Single(c=>c.AccessibleName=="各スクリーンショットに境界を追加");
   Need(toggle.Parent.Top>border.Parent.Top&&controls.OfType<Label>().Any(l=>l.Text=="HDR モニターで撮影したスクリーンショットの色を調整します"),"HDR option follows the border and uses the observed description");
   var activate=typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
   activate.Invoke(toggle,new object[]{EventArgs.Empty});Need(toggle.Checked&&p.HdrCorrection&&changes==1,"HDR switch on triggers one settings change");
   second.Show();Application.DoEvents();
   var peerToggle=Children(peer).OfType<CheckBox>().Single(c=>c.AccessibleName==toggle.AccessibleName);
   Need(peerToggle.Checked&&changes==1,"pre-existing settings pane reflects the shared HDR preference when opened");
   activate.Invoke(peerToggle,new object[]{EventArgs.Empty});
   Need(!peerToggle.Checked&&!toggle.Checked&&!p.HdrCorrection&&changes==2,"visible settings panes synchronize without duplicate settings writes");
  }
  Console.WriteLine("PASS reference HDR settings row and toggle behavior");
 }
 static void CheckHdrComposition(){
  var area=new Rectangle(-10,15,5,1);
  byte[] data={0,0,0,0,0,0,0,60, 0,60,0,60,0,60,0,60, 0,68,0,68,0,68,0,60};
  foreach(var format in new[]{System.Drawing.Imaging.PixelFormat.Format24bppRgb,System.Drawing.Imaging.PixelFormat.Format32bppArgb})
  using(var frame=new Bitmap(5,1,format)){
   frame.SetPixel(0,0,Color.Lime);frame.SetPixel(4,0,Color.Blue);
   HdrCapture.Composite(frame,area,new[]{new HdrCapture.Tile(new Rectangle(-9,15,3,1),1000,data)});
   Need(frame.GetPixel(0,0)==Color.FromArgb(Color.Lime.ToArgb())&&frame.GetPixel(4,0)==Color.FromArgb(Color.Blue.ToArgb()),"HDR tiles must not overwrite SDR neighbors");
   var a=frame.GetPixel(1,0);var b=frame.GetPixel(2,0);var c=frame.GetPixel(3,0);
   Need(a.ToArgb()==Color.Black.ToArgb()&&b.R==b.G&&b.G==b.B&&b.R>=225&&b.R<c.R&&c.A==255,"HDR neutral gray and ordered highlights must survive conversion");
   HdrCapture.Composite(frame,area,new[]{new HdrCapture.Tile(new Rectangle(-9,15,3,1),2000,data)});
   Need(frame.GetPixel(2,0).R<b.R,"output-specific SDR white must affect normalized luminance");
  }
  Console.WriteLine("PASS FP16 tile composition preserves SDR neighbors and highlights");
 }
 static void CheckRotationRegression(string test){
  if(test=="dpi"){
   var corners=new[]{new PointF(70,40),new PointF(92,40),new PointF(70,40),new PointF(92,40)};
   foreach(int dpi in new[]{192,96,120,144,240}){
    int rotation=32*dpi/96,grip=(int)Math.Round(14*dpi/96.0);
    var knob=EditorPane.Surface.PlaceRotation(new Size(584,235),new Rectangle(180,6,260,48),new PointF(81,40-40*dpi/96),new PointF(81,40),corners,rotation,grip);
    Need(knob.HasValue,"relocated rotation knob must stay available at "+dpi+" DPI");
    var hit=new RectangleF(knob.Value.X-rotation/2f,knob.Value.Y-rotation/2f,rotation,rotation);
    foreach(var corner in corners)Need(!hit.IntersectsWith(new RectangleF(corner.X-grip/2f,corner.Y-grip/2f,grip,grip)),"rotation and resize hit targets overlap at "+dpi+" DPI");
   }
   Console.WriteLine("PASS disjoint rotation and resize hit areas at 100/125/150/200/250% DPI");return;
  }
  using(var home=new Home(b=>{},t=>{},shared:new Prefs())){
   home.Show();home.MinimumSize=Size.Empty;home.ClientSize=test=="4k"?new Size(850,520):new Size(584,235);Application.DoEvents();
   var controls=Children(home).ToArray();var pane=controls.OfType<EditorPane>().Single();
   var canvas=controls.Single(c=>c.AccessibleName=="編集キャンバス");
   using(var bootstrap=new Bitmap(32,32))home.LoadForEditing(bootstrap);
   Application.DoEvents();
   using(var image=test=="4k"?new Bitmap(3840,2160):new Bitmap(canvas.Width,canvas.Height)){
    using(var g=Graphics.FromImage(image))g.Clear(Color.White);pane.LoadImage(image);
    FindButton(controls,"図形").PerformClick();Application.DoEvents();
    Action<Point,Point> drag=(a,b)=>{pane.Begin(pane.CanvasPoint(a));pane.Finish(pane.CanvasPoint(b));};
    Action<Point> select=p=>drag(p,p);
    if(test=="line"){
     var a=new Point(60,100);var b=new Point(140,100);var target=new Point(160,80);
     pane.Document.Add(EditKind.Line,new[]{a,b},Color.Red,6);select(new Point(100,100));drag(b,target);
     using(var result=pane.Export())Need(result.GetPixel(63,99).ToArgb()==Color.Red.ToArgb()&&result.GetPixel(155,81).ToArgb()==Color.Red.ToArgb(),"horizontal grip keeps the opposite endpoint and follows the mouse upward");
    }else if(test=="tight"){
     int w=canvas.Width,h=canvas.Height;
     pane.Document.Add(EditKind.Rect,new[]{new Point(33,23),new Point(w-34,h-23)},Color.Red,2,Color.White);
     select(new Point(w/2,h/2));
     using(var screen=new Bitmap(w,h)){
      var bar=canvas.Controls.Cast<Control>().Single(k=>k.Controls.Cast<Control>().Any(c=>c.AccessibleName=="絵文字"));int n=0;
      canvas.DrawToBitmap(screen,canvas.ClientRectangle);
      for(int y=bar.Bottom;y<h;y++)for(int x=0;x<w;x++)if(screen.GetPixel(x,y).ToArgb()==Color.FromArgb(36,36,36).ToArgb())n++;
      Need(n>200,"wide top-edge selection still has a rotation control below the toolbar: pixels="+n+", canvas="+canvas.ClientSize+", toolbar="+bar.Bounds+", visible="+bar.Visible+", shape="+pane.Document.ShapeGeometry(0));
     }
    }else if(test=="4k"){
     var start=new Point(1350,1450);var last=new Point(2450,1650);
     pane.Document.Add(EditKind.Rect,new[]{start,last},Color.Red,8,Color.Red);select(new Point(1900,1550));
     var center=pane.CanvasPoint(new Point(1900,1550));var knob=pane.CanvasPoint(new Point(1900,1450));knob.Offset(0,-FluentTheme.Px(canvas,40));
     var end=new Point(center.X+center.Y-knob.Y,center.Y);pane.Begin(knob);pane.Motion(end);
     var before=Stopwatch.StartNew();using(var screen=new Bitmap(canvas.Width,canvas.Height)){
      canvas.DrawToBitmap(screen,canvas.ClientRectangle);
      var p=pane.CanvasPoint(new Point(1900,1850));var color=screen.GetPixel(p.X,p.Y);
      Need(color.R>180&&color.G<90&&color.B<90,"4K rotation must draw the transformed pixels before mouse-up");
     }
     var paintMs=before.ElapsedMilliseconds;pane.Finish(end);
     Need(Math.Abs(pane.Document.ShapeAngle(0)-90)<5,"4K gesture actually rotates 90 degrees");
     Console.WriteLine("4K preview paint and readback ms: "+paintMs);
    }else throw new ArgumentException("Unknown rotation regression: "+test);
   }
  }
  Console.WriteLine("PASS rotation regression: "+test);
 }
 static void CheckOverlayMessageCoordinates(){
  var area=new Rectangle(-310,110,300,260);
  foreach(var mode in new[]{Mode.Rectangle,Mode.Freeform}){
   Rectangle result=Rectangle.Empty;Point[] polygon=null;int calls=0;
   using(var session=new Session(mode,new[]{area},(r,s,p,h)=>{result=r;polygon=p;calls++;})){
    const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    var shade=((Shade[])typeof(Session).GetField("shades",flags).GetValue(session)).Single();
    IntPtr handle=shade.Handle;shade.Bounds=area;
    Action<string,int,int> at=(method,x,y)=>typeof(Shade).GetMethod(method,flags).Invoke(shade,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,y,0)});
    at("OnMouseDown",24,46);at("OnMouseMove",124,46);at("OnMouseUp",124,126);
    Need(calls==1&&result==new Rectangle(area.X+24,area.Y+46,mode==Mode.Freeform?101:100,mode==Mode.Freeform?81:80),"overlay must use message coordinates at a negative origin");
    if(mode==Mode.Freeform)Need(polygon.Length==3&&polygon[1]==new Point(area.X+124,area.Y+46),"lasso must preserve event order");
   }
  }
  Console.WriteLine("PASS rectangle and freeform native events use their own physical coordinates");
 }
 static void CheckWinRtSharePayload(){
  const string ns="Windows.ApplicationModel.DataTransfer";
  var package=Type.GetType(ns+".DataPackage, "+ns+", ContentType=WindowsRuntime",true);
  var view=Type.GetType(ns+".DataPackageView, "+ns+", ContentType=WindowsRuntime",true);
  Func<Color,object> produce=color=>{using(var bitmap=new Bitmap(3,2))using(var bytes=new MemoryStream()){
   bitmap.SetPixel(1,1,color);
   bitmap.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);
   var data=Activator.CreateInstance(package);
   ShareBridge.SetBitmap(data,bytes.ToArray());
   var result=package.GetMethod("GetView").Invoke(data,null);
   Need((bool)view.GetMethod("Contains").Invoke(result,new object[]{"Bitmap"}),"share constructs a real WinRT bitmap package, not a clipboard copy");
   return result;
  }};
  var older=produce(Color.Red);var newer=produce(Color.Blue);
  GC.Collect();GC.WaitForPendingFinalizers();
  System.Threading.Tasks.Task.Run(()=>{
   const string streams="Windows.Storage.Streams";
   var reference=Type.GetType(streams+".RandomAccessStreamReference, "+streams+", ContentType=WindowsRuntime",true);
   var runtime=System.Reflection.Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
   Action<object,Color> read=(payload,color)=>{
    var bitmapRef=AwaitWinRt(runtime,view.GetMethod("GetBitmapAsync"),payload);
    using(var input=(IDisposable)AwaitWinRt(runtime,reference.GetMethod("OpenReadAsync"),bitmapRef))
    using(var stream=(Stream)runtime.GetType("System.IO.WindowsRuntimeStreamExtensions").GetMethod("AsStreamForRead",new[]{Type.GetType(streams+".IInputStream, "+streams+", ContentType=WindowsRuntime",true)}).Invoke(null,new object[]{input}))
    using(var decoded=new Bitmap(stream))Need(decoded.Size==new Size(3,2)&&decoded.GetPixel(1,1).ToArgb()==color.ToArgb(),"delayed consumer must decode the original package's pixels");
   };
   read(newer,Color.Blue);read(older,Color.Red);read(older,Color.Red);
  }).GetAwaiter().GetResult();
  Console.WriteLine("PASS delayed Windows Share bitmap read and reopen");
 }
 static object AwaitWinRt(System.Reflection.Assembly runtime,System.Reflection.MethodInfo method,object target){
  var asTask=runtime.GetType("System.WindowsRuntimeSystemExtensions").GetMethods().Single(m=>m.Name=="AsTask"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType.Name=="IAsyncOperation`1");
  var task=(System.Threading.Tasks.Task)asTask.MakeGenericMethod(method.ReturnType.GetGenericArguments()).Invoke(null,new[]{method.Invoke(target,null)});
  task.GetAwaiter().GetResult();return task.GetType().GetProperty("Result").GetValue(task,null);
 }
 static void CheckPhoneMasks(){
  var bounds=new Rectangle(10,10,120,18);
  foreach(var text in new[]{"(202)555-0147","(202) 555-0147","202-555-0147"}){
   var words=new[]{new OcrWord(text,bounds,0)};
   Need(OcrActions.SensitiveAreas(words,false,true).Single().Contains(bounds),"missing phone mask: "+text);
   Need(OcrActions.SensitiveAreas(words,true,false).Length==0,"phone option disabled: "+text);
  }
  foreach(var text in new[]{"202555-0147","(202)5550147","ID(202)555-0147","(202)555-0147/file"})
   Need(OcrActions.SensitiveAreas(new[]{new OcrWord(text,bounds,0)},false,true).Length==0,"unexpected phone mask: "+text);
  Console.WriteLine("PASS compact parenthesized phone masks and negative boundaries");
 }
 static void CheckOcrActions(){
  CheckPhoneMasks();
  Func<string,int,int,int,OcrWord> word=(text,x,y,row)=>new OcrWord(text,new Rectangle(x,y,40,14),row);
  var grid=new[]{word("Name",10,4,0),word("Count",110,5,1),word("Pears",11,30,2),word("3",109,32,3)};
  Need(OcrActions.Table(grid)=="Name\tCount"+Environment.NewLine+"Pears\t3","aligned columns become TSV despite independent OCR line IDs");
  grid[3]=word("3",65,32,3);Need(OcrActions.Table(grid)==null,"misaligned columns must not become a table");
  var mixedGrid=new[]{
   new OcrWord("商品",new Rectangle(10,10,20,14),0),new OcrWord("名",new Rectangle(31,10,11,14),0),word("Count",120,10,1),
   new OcrWord("保存",new Rectangle(10,34,20,14),2),new OcrWord("先",new Rectangle(31,34,11,14),2),word("3",120,34,3),
   new OcrWord("New",new Rectangle(10,58,24,14),4),new OcrWord("item",new Rectangle(38,58,26,14),4),word("5",120,58,5),
   new OcrWord("設定",new Rectangle(10,82,20,14),6),new OcrWord("名",new Rectangle(31,82,11,14),6,true),word("4",120,82,7)};
  Need(OcrActions.Table(mixedGrid)==String.Join(Environment.NewLine,new[]{"商品名\tCount","保存先\t3","New item\t5","設定 名\t4"}),"TSV uses the text-copy spacing rules within Japanese and English cells");
  Console.WriteLine("PASS OCR table preserves Japanese and English cell spacing");
  var rightAligned=new[]{word("品名",10,4,0),new OcrWord("金額",new Rectangle(152,4,28,14),1),
   word("A",12,30,2),new OcrWord("1200",new Rectangle(144,30,36,14),3),
   word("B",10,57,4),new OcrWord("5",new Rectangle(171,57,9,14),5)};
  Need(OcrActions.Table(rightAligned)==String.Join(Environment.NewLine,new[]{"品名\t金額","A\t1200","B\t5"}),"OCR TSV supports a shared right edge in a numeric column");
  rightAligned[5]=new OcrWord("5",new Rectangle(204,57,9,14),5);
  Need(OcrActions.Table(rightAligned)==null,"OCR TSV must reject a number outside both alignment edges");
  rightAligned[5]=new OcrWord("X",new Rectangle(171,57,9,14),5);
  Need(OcrActions.Table(rightAligned)==null,"right-edge fallback must not infer a column from non-numeric text");
  rightAligned[5]=new OcrWord("1.2.3",new Rectangle(135,57,45,14),5);
  Need(OcrActions.Table(rightAligned)==null,"right-edge fallback must reject version strings with repeated decimal separators");
  rightAligned[3]=new OcrWord("1,200.25",new Rectangle(118,30,62,14),3);
  rightAligned[5]=new OcrWord("－５，５０％",new Rectangle(135,57,45,14),5);
  Need(OcrActions.Table(rightAligned)==String.Join(Environment.NewLine,new[]{"品名\t金額","A\t1,200.25","B\t－５，５０％"}),"right alignment accepts grouped decimals and full-width percentages without changing copied text");
  Console.WriteLine("PASS OCR table copies right-aligned numeric columns without accepting a displaced cell");
  var contact=new[]{word("test@example.invalid",10,4,0),word("03-1234-5678",110,5,0),word("2026/11/21",210,5,0)};
  Need(OcrActions.SensitiveAreas(contact,true,false).Single().Contains(contact[0].Bounds),"email only");
  Need(OcrActions.SensitiveAreas(contact,false,true).Single().Contains(contact[1].Bounds),"phone only and dates ignored");
  Need(OcrActions.SensitiveAreas(contact,true,true).Length==2,"combined quick redaction");
  CheckEmailRedactionPixels();
  using(var bitmap=new Bitmap(300,100))using(var doc=new EditorDocument(bitmap)){
   doc.Add(EditKind.Rect,new[]{new Point(10,10),new Point(80,80)},Color.Red,4,Color.Blue);
   doc.Redact(new[]{new Rectangle(30,30,10,10)});doc.Redact(new[]{new Rectangle(50,50,10,10)});
   using(var output=doc.Render())Need(output.GetPixel(15,15).ToArgb()==Color.Blue.ToArgb()&&output.GetPixel(10,20).ToArgb()==Color.Red.ToArgb()&&output.GetPixel(32,32).ToArgb()==Color.Black.ToArgb(),"fill and outline are distinct beneath opaque masks");
   Need(doc.RestyleShape(0,null,null,Color.Green),"change fill without forgetting the original outline");
   using(var output=doc.Render())Need(output.GetPixel(15,15).ToArgb()==Color.Green.ToArgb()&&output.GetPixel(10,20).ToArgb()==Color.Red.ToArgb(),"only fill changes");
   Need(doc.Undo(),"fill change undo");
   Need(doc.RemoveRedactions()&&!doc.HasRedactions,"remove masks only");
   using(var output=doc.Render())Need(output.GetPixel(32,32).ToArgb()==Color.Blue.ToArgb()&&output.GetPixel(52,52).ToArgb()==Color.Blue.ToArgb(),"the shape survives removal");
   Need(doc.Undo()&&doc.HasRedactions,"remove all is one undoable action");
   using(var output=doc.Render())Need(output.GetPixel(32,32).ToArgb()==Color.Black.ToArgb()&&output.GetPixel(52,52).ToArgb()==Color.Black.ToArgb(),"undo restores both masks");
  }
  Console.WriteLine("PASS aligned table TSV, quick redaction selection, filled shapes, mask removal and undo");
 }
 static void CheckEmailRedactionPixels(){
  var cases=new[]{
   new[]{"連絡先：","alice","＠","example","．","com",".","Note"},
   new[]{"To:","alice",".","smith@example.com","、","確認"},
   new[]{"宛先","team-","@","example",".","co.uk","。","確認"},
   new[]{"宛先","<user@example.com>","備考"},
   new[]{"Mail:","sales","@","example",".","com","and","03-1234-5678"},
   new[]{"Name","alice","@","example",".","com"},
   new[]{"Name","alice","@","example",".","com"},
   new[]{"Name","alice","@","example",".","com"},
   new[]{"Name","alice","example",".","com"},
   new[]{"Name","alice@example.com.","next"},
   new[]{"Label","hello","@","example","．","net","．","next"},
   new[]{"Label","sales+east","@","my-example",".","net","（補足）"},
   new[]{"Label","ops","@","example",".","co",".","uk",".","OK"},
   new[]{"Label","ali","ce","@","example",".","c","om",",","next"},
   new[]{"Label","not","@","-invalid",".","com"},
   new[]{"a@example.com","123"},
   new[]{"a@example.com","/","b@example.net"},
   new[]{"prefix","03-1234-5678@example.com","notes"},
   new[]{"alice","@","example",".","com",".","Note"},
   new[]{"a@example.com","/","b@example.net"},
   new[]{"03-1234","5678 a@example.com","note"},
   new[]{"a@example.com","｜","b@example.net"},
   new[]{"宛先：","a@example.xn--p1ai","備考"},
   new[]{"宛先：","a@example.technology","123"}
  };
  var expected=new[]{new[]{1,2,3,4,5},new[]{1,2,3},new[]{1,2,3,4,5},new[]{1},new[]{1,2,3,4,5,7},new int[0],new int[0],new int[0],new int[0],new[]{1},new[]{1,2,3,4,5},new[]{1,2,3,4,5},new[]{1,2,3,4,5,6,7},new[]{1,2,3,4,5,6,7},new int[0],new[]{0},new[]{0,2},new[]{1},new[]{0,1,2,3,4},new[]{0,2},new[]{0,1},new[]{0,2},new[]{1},new[]{1}};
  for(int n=0;n<cases.Length;n++){
   var words=new List<OcrWord>();int x=5;
   for(int i=0;i<cases[n].Length;i++){
    var s=cases[n][i];bool dot=s=="."||s=="．"||s=="。"||s=="、";
    if(n==5&&i==5)x+=28;
    if(n==4&&i==7)x+=4; // Keep the legacy phone-mask padding out of the email assertions.
    int y=(n==6&&i==5?49:20)+(dot?11:i%2);
    var box=new Rectangle(x,y,dot?4:Math.Max(9,s.Length*8),dot?5:17);
    bool? space=(n==19||n==21)&&i>0?(bool?)false:n==7&&i==5?(bool?)true:null;
    words.Add(new OcrWord(s,box,n==6&&i==5?1:0,space));
    x=box.Right+(n==15||n==16||n==18||n==19||n==21||n==23&&i==1||n==13&&(i==1||i==6)?0:i==0&&n!=17?7:2);
   }
   var masks=OcrActions.SensitiveAreas(words.ToArray(),true,n==4||n==17||n==20);
   using(var image=new Bitmap(x+8,80))using(var g=Graphics.FromImage(image)){
    g.Clear(Color.White);foreach(var w in words)g.FillRectangle(Brushes.Navy,w.Bounds);
    using(var doc=new EditorDocument(image)){
     Need(doc.Redact(masks)==(expected[n].Length!=0),"email redaction applied state in case "+n);
     using(var after=doc.Render())
      for(int i=0;i<words.Count;i++){
       var box=words[i].Bounds;var wanted=expected[n].Contains(i)?Color.Black:Color.Navy;
       for(int y=box.Top;y<box.Bottom;y++)for(int px=box.Left;px<box.Right;px++)
        Need(after.GetPixel(px,y).ToArgb()==wanted.ToArgb(),"email mask pixels in case "+n+", region "+i+" at "+px+","+y);
      }
    }
   }
  }
  var numeric=Enumerable.Range(0,2049).Select(i=>new OcrWord("03-1234-5678@example.com",new Rectangle(10,i*21,191,18),i)).ToArray();
  Need(OcrActions.SensitiveAreas(numeric,true,true).Length==numeric.Length,"numeric email must not allocate duplicate phone masks or consume the mask budget twice");
  Console.WriteLine("PASS "+cases.Length+" email redaction layouts preserve adjacent glyph pixels and cover all target regions");
  using(var image=new Bitmap(720,107))using(var g=Graphics.FromImage(image))using(var font=new Font("Segoe UI",19,GraphicsUnit.Point)){
   g.Clear(Color.White);
   g.DrawString("Contact:",font,Brushes.Black,8,10);g.DrawString("alpha@example.com",font,Brushes.Black,166,10);g.DrawString("Notes",font,Brushes.Black,510,10);
   g.DrawString("宛先：",font,Brushes.Black,8,54);g.DrawString("team+east@example.net",font,Brushes.Black,166,54);g.DrawString("備考",font,Brushes.Black,510,54);
   CheckContactCard(image,LocalOcr.Read(image,"en-US"),"WinRT");
   var root=Environment.CurrentDirectory;
   if(PaddleOcr.CanUse(image,root))CheckContactCard(image,PaddleOcr.Read(image,root),"PP-OCRv5");
  }
 }
 static void CheckContactCard(Bitmap image,OcrWord[] words,string engine){
   var masks=OcrActions.SensitiveAreas(words,true,false);
   using(var doc=new EditorDocument(image)){
    Need(doc.Redact(masks),"rendered contact image must be redacted by actual "+engine);
    using(var after=doc.Render()){
     int covered=0;
     for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++){
      var source=image.GetPixel(x,y);var output=after.GetPixel(x,y);
      if(x<150||x>=490)Need(output.ToArgb()==source.ToArgb(),"actual OCR mask must preserve the labels and notes");
      else if(source.R<224){
       if(!masks.Any(r=>r.Contains(x,y))||output.ToArgb()!=Color.Black.ToArgb())
        throw new Exception(engine+" mask missed synthetic address ink at "+x+","+y+"; words="+String.Join(" | ",words.Select(w=>w.Text+" "+w.Bounds+" "+w.SpaceBefore))+"; masks="+String.Join(" | ",masks));
       covered++;
      }
     }
     Need(covered>500,"rendered fixture includes address ink");
    }
   }
   Console.WriteLine("PASS "+engine+" OCR and final black pixels on a rendered two-row contact card");
 }
 static IEnumerable<Control> Children(Control c){foreach(Control item in c.Controls){yield return item;foreach(var nested in Children(item))yield return nested;}}
 static Button FindButton(IEnumerable<Control> controls,string name){return controls.OfType<Button>().Single(c=>c.Text==name||c.AccessibleName==name);}
 static void Need(bool condition,string reason){if(!condition)throw new Exception(reason);}
 static void CheckCapturePreferences(){
  string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"editor-ui-test-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(dir);
  try{
  string config=Path.Combine(dir,"settings.txt");
  // Exact v1.1.1 flags when a user enabled auto-copy through the UI.
  File.WriteAllText(config,"AutoCopy=False\nAutoCopyEdits=True\n");
  var prefs=Prefs.Read(config);
  prefs.AutoSave=true;prefs.ConfirmClose=true;prefs.SaveFolder=Path.Combine(dir,"originals");
  prefs.Border=true;prefs.BorderWidth=6;prefs.BorderArgb=Color.Lime.ToArgb();
  int copies=0,prompts=0;Color copied=Color.Empty;bool discard=false;
  using(var home=new Home(b=>{copies++;copied=b.GetPixel(3,40);},t=>{},dir,prefs,false,()=>{prompts++;return discard;},settingsPath:config))
  using(var image=new Bitmap(100,80))using(var second=new Bitmap(116,82)){
   using(var g=Graphics.FromImage(image))g.Clear(Color.White);
   home.Show();Need(home.AcceptCapture(image,new Rectangle(0,0,100,80),null,false)==home,"single window mode");
   Need(copies==1&&copied.ToArgb()==Color.Lime.ToArgb(),"v1.1.1 UI auto-copy ON must copy the initial capture (with configured border)");
   string original=Directory.GetFiles(prefs.SaveFolder,"*.png").Single();
   using(var raw=new Bitmap(original))Need(raw.GetPixel(3,40).ToArgb()==Color.White.ToArgb(),"original capture saved before border");
   var pane=Children(home).OfType<EditorPane>().Single();using(var preview=pane.Export())Need(preview.GetPixel(3,40).ToArgb()==Color.Lime.ToArgb(),"configured border color and thickness");
   pane.Document.Add(EditKind.Pen,new[]{new Point(2,40),new Point(14,40)},Color.Red,4);
   Need(pane.HandleKey(Keys.Control|Keys.Z)&&copies==2&&copied.ToArgb()==Color.Lime.ToArgb(),"undo copies rendered result when auto-copy is on");
   Need(pane.HandleKey(Keys.Control|Keys.Y)&&copies==3&&copied.ToArgb()==Color.Red.ToArgb(),"redo copies latest edit");
   home.Close();Need(home.Visible&&prompts==1,"close confirmation can keep edited window open");
   prefs.MultipleWindows=true;prefs.AutoSave=false;prefs.AutoCopy=true;prefs.AutoCopyEdits=false;
   using(var child=home.AcceptCapture(second,new Rectangle(0,0,116,82),null,false)){
    Need(child!=home&&child.Visible&&home.Visible&&copies==4,"separate capture window and legacy initial copy");
    var childPane=Children(child).OfType<EditorPane>().Single();
    childPane.Document.Add(EditKind.Pen,new[]{new Point(2,40),new Point(14,40)},Color.Red,4);
    Need(childPane.HandleKey(Keys.Control|Keys.Z)&&copies==4,"legacy capture-only setting still does not copy edits");
    using(var edited=pane.Export())Need(edited.GetPixel(3,40).ToArgb()==Color.Red.ToArgb(),"previous document stays editable");
    prefs.ConfirmClose=false;child.Close();prefs.ConfirmClose=true;
   }
   var toggle=Children(home).OfType<CheckBox>().Single(c=>c.AccessibleName=="クリップボードに自動コピー");
   prefs.Save(config);
   prefs.PersistSession(config);
   Need(toggle.Checked,"legacy capture-only setting is shown as on");
   var click=typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
   click.Invoke(toggle,new object[]{EventArgs.Empty});
   var off=Prefs.Read(config);
   Need(!toggle.Checked&&!off.AutoCopy&&!off.AutoCopyEdits,"UI off persists both copy paths disabled");
   using(var child=home.AcceptCapture(second,new Rectangle(0,0,116,82),null,false)){
    Need(child!=home&&copies==4,"auto-copy off leaves clipboard untouched on capture");
    FindButton(Children(child),"コピー").PerformClick();
    Need(copies==5,"manual copy still works when auto-copy is off");
    child.Close();
   }
   click.Invoke(toggle,new object[]{EventArgs.Empty});
   var on=Prefs.Read(config);
   Need(toggle.Checked&&on.AutoCopyEdits,"UI on persists the combined setting");
   using(var child=home.AcceptCapture(second,new Rectangle(0,0,116,82),null,false)){
    Need(child!=home&&copies==6,"enabling in settings copies the very next capture");
    child.Close();
   }
   using(var raw=new Bitmap(original))Need(raw.GetPixel(3,40).ToArgb()==Color.White.ToArgb(),"edits must not overwrite original");
   discard=true;home.Close();Need(prompts==2&&!home.Visible,"accepted close discards only that document");
  }
  }finally{Directory.Delete(dir,true);}
  Console.WriteLine("PASS auto-copy from v1.1.1 settings, edits, legacy capture-only, settings toggle persistence, manual copy, original PNG and multi-window");
 }
 static void CheckMainForm(){
  string text=null;Bitmap copied=null;
  string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"editor-ui-test-"+Guid.NewGuid().ToString("N"));
  Need(!Directory.Exists(dir),"fresh test directory required");Directory.CreateDirectory(dir);
  try{
   string path=null;
   using(var home=new Home(b=>{if(copied!=null)copied.Dispose();copied=(Bitmap)b.Clone();},t=>text=t,dir,shared:new Prefs(),chooseSave:(owner,name)=>path,settingsPath:Path.Combine(dir,"settings.txt")))using(var bitmap=new Bitmap(650,230)){
    using(var g=Graphics.FromImage(bitmap))using(var font=new Font("Segoe UI",40,FontStyle.Bold,GraphicsUnit.Pixel)){
     g.Clear(Color.White);g.DrawString("SCREENSHOT TEST",font,Brushes.Black,35,40);
     var dimSamples=new[]{Color.FromArgb(222,230,241),Color.FromArgb(70,130,180),Color.FromArgb(60,179,113),Color.FromArgb(106,90,205)};
     for(int i=0;i<dimSamples.Length;i++)using(var brush=new SolidBrush(dimSamples[i]))g.FillRectangle(brush,32+i*70,175,48,25);
    }
    var controls=Children(home).ToArray();var pane=controls.OfType<EditorPane>().Single();
    home.Show();Application.DoEvents();
    var more=FindButton(controls,"詳細アプリ バー");var newButton=FindButton(controls,"新規切り取り");
    Need(newButton.Visible&&!pane.EditorTools.Visible&&!FindButton(controls,"名前を付けて保存").Visible,"home hides editing-only actions");
    more.PerformClick();Application.DoEvents();
    var menu=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f==home);
    Need(menu==home&&more.Visible,"main window stays mounted on overflow");
    var submenu=typeof(Home).GetField("more",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(home) as ContextMenuStrip;
    Need(submenu.Visible,"overflow opens anchored menu");
    ((ToolStripMenuItem)submenu.Items[1]).PerformClick();submenu.Close();Application.DoEvents();
    var settings=controls.OfType<SettingsPane>().Single();Need(settings.Visible&&!newButton.Visible,"settings replaces the home contents");
    var settingControls=Children(settings).ToArray();
    Need(settingControls.OfType<CheckBox>().Count(c=>c.AccessibleName=="クリップボードに自動コピー")==1&&settingControls.OfType<Label>().Any(c=>c.Text=="撮影直後と編集後の画像を自動でコピーします。"),"one switch describes both auto-copy events");
    var open=FindButton(settingControls,"フォルダーを開く");
    var folder=FindButton(settingControls,"保存先を変更");
    var expand=settingControls.OfType<Button>().Single(c=>c.AccessibleName!=null&&c.AccessibleName.StartsWith("保存先フォルダーを",StringComparison.Ordinal)&&c!=open&&c!=folder);
    bool initiallyVisible=open.Visible;expand.PerformClick();Application.DoEvents();
    Need(open.Visible!=initiallyVisible&&folder.Visible==open.Visible,"save folder actions expand together");
    FindButton(Children(settings),"戻る").PerformClick();Application.DoEvents();
    Need(!settings.Visible&&newButton.Visible,"back returns to initial state");
    home.LoadForEditing(bitmap);Application.DoEvents();
    var small=new Bitmap(400,210);
    using(small){home.LoadForEditing(small);Application.DoEvents();Need(pane.CanvasPoint(new Point(400,210))-new Size(pane.CanvasPoint(Point.Empty))==new Point(400,210),"small images start at one physical pixel per image pixel");}
    home.LoadForEditing(bitmap);Application.DoEvents();
    Need(pane.EditorTools.Visible&&FindButton(controls,"名前を付けて保存").Visible,"editing uses the main toolbar");
    Need(FindButton(controls,"名前を付けて保存").Left<FindButton(controls,"コピー").Left,"save must appear before copy as on the reference");
    home.Size=home.MinimumSize;Application.DoEvents();
    Need(!pane.EditorTools.Bounds.IntersectsWith(FindButton(controls,"名前を付けて保存").Parent.Bounds),"editor toolbar must not overlap save at minimum width");
    Need(controls.OfType<Button>().Any(c=>c.Visible&&c.AccessibleName!=null&&c.AccessibleName.StartsWith("切り取りモード:",StringComparison.Ordinal)),"reference retains mode selection while editing");
    Need(pane.EditorTools.Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.AccessibleName).SequenceEqual(new[]{"ボールペン","蛍光ペン","消しゴム","図形","画像のトリミング","テキストのスキャン","元に戻す","やり直し"}),"observed editor control order");
    Console.WriteLine("PASS home, overflow, in-window settings, back, and editor toolbar layout");
    home.ClientSize=new Size(584,376);Application.DoEvents();
    var canvas=controls.Single(c=>c.AccessibleName=="編集キャンバス");
    Need(canvas.Width>150&&canvas.Height>100,"editing surface visible");
    FindButton(controls,"図形").PerformClick();Application.DoEvents();
    Need(FindButton(controls,"塗りつぶし").Visible&&FindButton(controls,"アウトライン").Visible,"shape bar sits on the canvas");
    var emoji=FindButton(controls,"絵文字");
    Need(emoji.Visible&&emoji.ContextMenuStrip!=null,"reference puts the emoji picker before the geometry buttons");
    var palette=emoji.ContextMenuStrip.Items.OfType<ToolStripControlHost>().Single().Control;
    var stickers=Children(palette).OfType<Button>().ToArray();
    Need(stickers.Length==18&&stickers[0].AccessibleName.StartsWith("赤いハート",StringComparison.Ordinal),"reference uses a six-column 18-item picker starting with the red heart");
    emoji.PerformClick();Application.DoEvents();stickers[0].PerformClick();emoji.ContextMenuStrip.Close();
    var placed=pane.Document.ShapeBounds(0);
    Need(placed==new Rectangle((bitmap.Width-64)/2,(bitmap.Height-64)/2,64,64),"choosing the heart immediately inserts a 64px centered mark");
    using(var output=pane.Export()){
     var pixel=output.GetPixel(bitmap.Width/2,bitmap.Height/2);
     Need(pixel.R>pixel.G+50&&pixel.R>pixel.B,"export includes the actual colored heart");
    }
    Need(pane.HandleKey(Keys.Control|Keys.Z)&&pane.Document.ShapeBounds(0).IsEmpty,"emoji insertion is undone atomically");
    var outlineMenu=FindButton(controls,"アウトライン").ContextMenuStrip;
    Need(outlineMenu!=null,"outline opens a shape flyout instead of a modal dialog");
    var colors=outlineMenu.Items.OfType<ToolStripControlHost>().Single().Control;
    var noOutline=Children(colors).OfType<Button>().Single(i=>i.AccessibleName=="透明");
    Need(Children(colors).OfType<Button>().Count()==36,"30 swatches, custom color and five widths");
    Need(Children(colors).OfType<TrackBar>().Select(t=>t.AccessibleName).SequenceEqual(new[]{"不透明度","線の幅"}),"reference provides inline opacity and width controls");
    var startShape=new Point(20,140);var endShape=new Point(120,190);
    pane.Document.Add(EditKind.Rect,new[]{startShape,endShape},Color.Red,4,Color.Blue);
    var hit=pane.CanvasPoint(new Point(65,165));pane.Begin(hit);pane.Finish(hit);
    FindButton(controls,"アウトライン").PerformClick();Application.DoEvents();
    Need(noOutline.Enabled,"a filled selected shape can have no outline");
    noOutline.PerformClick();outlineMenu.Close();
    using(var fillOnly=pane.Export())Need(fillOnly.GetPixel(19,160).ToArgb()==Color.White.ToArgb()&&fillOnly.GetPixel(55,160).ToArgb()==Color.Blue.ToArgb(),"removing outline preserves fill and removes exterior stroke");
    Need(pane.HandleKey(Keys.Control|Keys.Z),"outline change can be undone");
    using(var restored=pane.Export())Need(restored.GetPixel(19,160).ToArgb()==Color.Red.ToArgb(),"undo restores outline pixels");
    pane.Begin(hit);pane.Finish(hit);
    var topLeft=pane.CanvasPoint(startShape);
    pane.Begin(topLeft);pane.Finish(pane.CanvasPoint(new Point(10,125)));
    var resized=pane.Document.ShapeGeometry(0);
    Need(resized.Left<=11&&resized.Top<=126&&Math.Abs(resized.Right-120)<0.01&&Math.Abs(resized.Bottom-190)<0.01,"top-left resize keeps the opposite corner fixed: "+resized);
    var centerShape=Point.Round(new PointF(resized.Left+resized.Width/2,resized.Top+resized.Height/2));
    var pivot=pane.CanvasPoint(centerShape);var knob=pane.CanvasPoint(new Point(centerShape.X,(int)Math.Round(resized.Top)));knob.Offset(0,-FluentTheme.Px(canvas,40));
    pane.Begin(knob);pane.Finish(new Point(pivot.X+pivot.Y-knob.Y,pivot.Y));
    Need(Math.Abs(pane.Document.ShapeAngle(0)-90)<2,"rotation handle drives the selected shape");
    var nativeCenter=new PointF(resized.Left+resized.Width/2f,resized.Top+resized.Height/2f);
    var oldCorner=EditorDocument.RotatePoint(new PointF(resized.Right,resized.Bottom),nativeCenter,90);
    var rotatingCorner=Point.Round(EditorDocument.RotatePoint(resized.Location,nativeCenter,90));
    pane.Begin(pane.CanvasPoint(rotatingCorner));pane.Finish(pane.CanvasPoint(new Point(rotatingCorner.X+12,rotatingCorner.Y-12)));
    var turned=pane.Document.ShapeGeometry(0);
    var anchored=EditorDocument.RotatePoint(new PointF(turned.Right,turned.Bottom),new PointF(turned.Left+turned.Width/2f,turned.Top+turned.Height/2f),pane.Document.ShapeAngle(0));
    Need(turned.Size!=resized.Size&&Math.Abs(anchored.X-oldCorner.X)<2&&Math.Abs(anchored.Y-oldCorner.Y)<2,"rotated resize keeps opposite handle anchored");
    Need(pane.HandleKey(Keys.Control|Keys.Z)&&pane.HandleKey(Keys.Control|Keys.Z)&&pane.Document.ShapeAngle(0)==0,"Undo restores orientation after rotation and resize");
    Console.WriteLine("PASS rotation handle, rotated resize anchor, and Undo");
    using(var edge=new Bitmap(canvas.Width,canvas.Height)){using(var g=Graphics.FromImage(edge))g.Clear(Color.White);pane.LoadImage(edge);}
    FindButton(controls,"図形").PerformClick();Application.DoEvents();
    pane.Begin(pane.CanvasPoint(new Point(90,0)));pane.Finish(pane.CanvasPoint(new Point(160,50)));
    var bar=canvas.Controls.Cast<Control>().Single(k=>k.Visible);
    int radius=FluentTheme.Px(canvas,16);
    var solid=new List<Point>();
    using(var rendered=new Bitmap(canvas.Width,canvas.Height)){
     canvas.DrawToBitmap(rendered,canvas.ClientRectangle);
     for(int y=0;y<rendered.Height;y++)for(int x=0;x<rendered.Width;x++)if(!bar.Bounds.Contains(x,y)&&rendered.GetPixel(x,y).ToArgb()==Color.FromArgb(36,36,36).ToArgb())solid.Add(new Point(x,y));
    }
    Need(solid.Count>200,"top-edge rotation handle is drawn inside the canvas");
    var safeKnob=new Point((int)Math.Round(solid.Average(p=>p.X)),(int)Math.Round(solid.Average(p=>p.Y)));
    Need(!Rectangle.Inflate(bar.Bounds,radius-1,radius-1).Contains(safeKnob),"top-edge rotation handle is clear of the toolbar");
    var nearPivot=pane.CanvasPoint(new Point(125,25));
    pane.Begin(safeKnob);pane.Finish(new Point(nearPivot.X-(safeKnob.Y-nearPivot.Y),nearPivot.Y+safeKnob.X-nearPivot.X));
    Need(Math.Abs(pane.Document.ShapeAngle(0))>15,"rotation handle at the top must stay inside the canvas and away from the toolbar");
    Console.WriteLine("PASS top-edge rotation handle avoids the shape toolbar");
    pane.LoadImage(bitmap);
    var scan=FindButton(controls,"テキストのスキャン");
    pane.ThemeColors(new FluentTheme(true));home.ClientSize=new Size(800,520);Application.DoEvents();
    Need(scan.Visible&&scan.Enabled&&pane.CanvasPoint(new Point(bitmap.Width,bitmap.Height))-new Size(pane.CanvasPoint(Point.Empty))==new Point(bitmap.Width,bitmap.Height),"OCR fixture uses unscaled source and an enabled scan button");
    SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());scan.PerformClick();
    var wait=Stopwatch.StartNew();
    while(!scan.Enabled&&wait.ElapsedMilliseconds<19000){Application.DoEvents();Thread.Sleep(20);}
    var words=pane.RecognizedWords;
    Need(words.Length>=2&&words[0].Text.ToUpperInvariant()=="SCREENSHOT","real OCR connected to main window; got "+String.Join("|",words.Select(w=>w.Text))+"; "+String.Join(" | ",controls.OfType<Label>().Select(a=>a.Text)));
    Need(!FindButton(controls,"塗りつぶし").Visible&&FindButton(controls,"表としてコピー").Visible&&FindButton(controls,"クイック編集").Visible,"scan shows text bar in place of shape bar");
    Need(!FindButton(controls,"表としてコピー").Enabled,"standard disables table copy when the image contains ordinary text only");
    var ocrBar=Children(pane).Single(c=>c.AccessibleName=="テキスト操作バー");
    Need(ocrBar.Visible&&Math.Abs(ocrBar.Left*2+ocrBar.Width-ocrBar.Parent.ClientSize.Width)<=1,"OCR bar stays centered");
    if(FluentTheme.Px(ocrBar,96)==96){
     var layout=ocrBar.Controls.Cast<Control>().ToArray();
     Need(ocrBar.Size==new Size(500,48)&&layout.Select(c=>c.Left).SequenceEqual(new[]{6,205,338,458}),"OCR bar width and button placements match the 96 DPI reference");
    }
    using(var pixels=new Bitmap(ocrBar.Width,ocrBar.Height)){
     ocrBar.DrawToBitmap(pixels,ocrBar.ClientRectangle);
     int corner=pixels.GetPixel(0,0).ToArgb(),edge=pixels.GetPixel(ocrBar.Width/2,0).ToArgb(),inside=pixels.GetPixel(ocrBar.Width/2,3).ToArgb();
     Need(corner!=inside&&edge!=inside&&edge!=corner,"OCR toolbar needs a rounded corner and a visible thin frame");
     var tableButton=FindButton(controls,"表としてコピー");var editButton=FindButton(controls,"クイック編集");
     int left=tableButton.Right,rightEdge=editButton.Left,mid=ocrBar.Height/2;
     var ink=Enumerable.Range(left,rightEdge-left).Where(x=>pixels.GetPixel(x,mid).ToArgb()!=inside).ToArray();
     Need(ink.Length==FluentTheme.Px(ocrBar,1)&&Math.Abs(ink[0]+ink[ink.Length-1]-(left+rightEdge-1))<=1&&ink.All(x=>pixels.GetPixel(x,3).ToArgb()==inside),"OCR toolbar shows a short vertical separator between copy and edit groups");
    }
    Console.WriteLine("PASS centered OCR toolbar has rounded corners and a visible frame");
    var light=new FluentTheme(false);
    ((FluentOverlayPanel)ocrBar).ApplyTheme(light);
    try{
     var option=ocrBar.Controls.Cast<Control>().Single(c=>c.AccessibleName=="クイック編集オプション");
     using(var pixels=new Bitmap(option.Width,option.Height)){
      option.DrawToBitmap(pixels,option.ClientRectangle);
      var expected=SystemInformation.HighContrast?SystemColors.Window:light.Card;
      Need(pixels.GetPixel(0,0).ToArgb()==expected.ToArgb(),"OCR toolbar button corner follows the panel's current background at paint time");
     }
    }finally{((FluentOverlayPanel)ocrBar).ApplyTheme(new FluentTheme(true));}
    Console.WriteLine("PASS OCR toolbar button corners follow the bar's current paint background");
    FindButton(controls,"すべてのテキストをコピーする").PerformClick();
    Need(text!=null&&text.ToUpperInvariant().Contains("SCREENSHOT TEST"),"actual text passed to copy boundary");
    var target=words[0].Bounds;var center=pane.CanvasPoint(new Point(target.Left+target.Width/2,target.Top+target.Height/2));
    using(var rendered=new Bitmap(canvas.Width,canvas.Height)){
     canvas.DrawToBitmap(rendered,canvas.ClientRectangle);
     var reference=new[]{Color.FromArgb(133,136,140),Color.FromArgb(76,98,117),Color.FromArgb(72,117,92),Color.FromArgb(89,84,126)};
     for(int i=0;i<reference.Length;i++){
      var sample=pane.CanvasPoint(new Point(48+i*70,186));var actual=rendered.GetPixel(sample.X,sample.Y);var want=reference[i];
      Need(Math.Abs(actual.R-want.R)<=1&&Math.Abs(actual.G-want.G)<=1&&Math.Abs(actual.B-want.B)<=1,"OCR dark dimming differs from standard color sample "+i+": "+actual);
     }
     Point glyph=new Point(target.Left+target.Width/2,target.Top+target.Height/2);
     Need(rendered.GetPixel(center.X,center.Y).ToArgb()==bitmap.GetPixel(glyph.X,glyph.Y).ToArgb(),"recognized row still displays original pixels");
    }
    using(var export=pane.Export())Need(export.GetPixel(188,186).ToArgb()==bitmap.GetPixel(188,186).ToArgb(),"OCR dimming must never be included in export");
    Console.WriteLine("PASS OCR dark dimming matches four reference samples; recognized row and export stay unchanged");
    var second=words[1].Bounds;var end=pane.CanvasPoint(new Point(second.Left+second.Width/2,second.Top+second.Height/2));
    text=null;pane.Begin(center);pane.Finish(end);
    Need(pane.HandleKey(Keys.Control|Keys.C)&&text!=null&&text.ToUpperInvariant()=="SCREENSHOT TEST","drag on OCR pixels selects a text range");
    pane.Begin(center);pane.Finish(center);
    canvas.Focus();text=null;
    Need(pane.HandleKey(Keys.Control|Keys.C)&&text!=null&&text.ToUpperInvariant()=="SCREENSHOT","OCR canvas Ctrl+C copies only selected text");
    var right=typeof(EditorPane.Surface).GetMethod("OnMouseDown",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    int contextOpens=0;
    System.ComponentModel.CancelEventHandler detectMenu=(sender,args)=>{contextOpens++;args.Cancel=true;};
    pane.WordMenu.Opening+=detectMenu;
    try{
     right.Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Right,1,end.X,end.Y,0)});
     text=null;
     Need(contextOpens==1&&pane.HandleKey(Keys.Control|Keys.C)&&text!=null&&text.ToUpperInvariant()=="TEST","right-click on another word must target that word, not the old selection");
     var blank=pane.CanvasPoint(new Point(12,160));
     right.Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Right,1,blank.X,blank.Y,0)});
     Need(contextOpens==1,"right-click outside recognized words must not show a stale text menu");
     pane.Begin(center);pane.Finish(end);
     right.Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Right,1,center.X,center.Y,0)});
     text=null;
     Need(contextOpens==2&&pane.HandleKey(Keys.Control|Keys.C)&&text!=null&&text.ToUpperInvariant()=="SCREENSHOT TEST","right-click inside a text range preserves the range");
     var wordsField=typeof(EditorPane).GetField("words",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
     var originalWords=(OcrWord[])wordsField.GetValue(pane);
     try{
      wordsField.SetValue(pane,new[]{
       new OcrWord("A",new Rectangle(0,25,40,20),0),
       new OcrWord("B",new Rectangle(20,25,45,20),0),
       new OcrWord("C",new Rectangle(80,25,25,20),0)
      });
      pane.Begin(pane.CanvasPoint(new Point(50,35)));pane.Finish(pane.CanvasPoint(new Point(90,35)));
      text=null;pane.WordMenu.Items[0].PerformClick();
      Need(text=="B C","overlap fixture must start with B C selected; got ["+text+"]");
      var outside=pane.CanvasPoint(new Point(-1,35));
      right.Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Right,1,outside.X,outside.Y,0)});
      Need(contextOpens==2,"right-click outside the image must not open the menu even when clamped onto a word");
      var overlap=pane.CanvasPoint(new Point(30,35));
      right.Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Right,1,overlap.X,overlap.Y,0)});
      Need(contextOpens==3,"right-click where A and B overlap must open the word menu");
      text=null;pane.WordMenu.Items[0].PerformClick();
      Need(text=="B C","right-click on overlapping A and selected B must copy [B C]; got ["+text+"]");
     }finally{
      wordsField.SetValue(pane,originalWords);
      pane.Begin(center);pane.Finish(end);
     }
     Console.WriteLine("PASS OCR right-click preserves [B C] across overlapping A/B and ignores clicks outside the image");
    }finally{pane.WordMenu.Opening-=detectMenu;}
    Console.WriteLine("PASS OCR right-click targets the word under the pointer or its selected range");
    var quickWordsField=typeof(EditorPane).GetField("words",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    var quickWords=(OcrWord[])quickWordsField.GetValue(pane);
    Need(pane.Document.Redact(Enumerable.Repeat(new Rectangle(0,0,1,1),4096).ToArray()),"fixture fills the redaction budget");
    try{
     quickWordsField.SetValue(pane,new[]{new OcrWord("test@example.invalid",target,0)});
     pane.Begin(center);pane.Finish(center);
     FindButton(controls,"クイック編集").PerformClick();
     Need(scan.Enabled&&pane.RecognizedWords.Length==1&&pane.RecognizedWords[0].Text=="test@example.invalid","rejected quick redaction must preserve OCR results and not start scanning");
     Need(controls.OfType<Label>().Any(l=>l.Text.Contains("上限に達しました")),"rejected quick redaction must keep the reason visible");
     text=null;Need(pane.HandleKey(Keys.Control|Keys.C)&&text=="test@example.invalid","rejected quick redaction must preserve the selection");
    }finally{quickWordsField.SetValue(pane,quickWords);pane.Document.Undo();}
    Console.WriteLine("PASS rejected quick redaction preserves the OCR selection and reports the failure without rescanning");
    pane.Begin(pane.CanvasPoint(new Point(12,160)));text=null;
    Need(pane.HandleKey(Keys.Control|Keys.C)&&text==null,"OCR Ctrl+C without selection must not fall back to image copy");
    pane.Begin(center);pane.Finish(center);pane.WordMenu.Items[1].PerformClick();
    FindButton(controls,"コピー").PerformClick();
    Need(copied!=null&&copied.GetPixel(target.Left,target.Top).ToArgb()==Color.Black.ToArgb(),"flattened black pixels at image-copy boundary");
    FindButton(controls,"名前を付けて保存").PerformClick();
    Need(!Directory.EnumerateFiles(dir).Any(),"Save As cancellation must not write any file");
    path=Path.Combine(dir,"redacted.png");
    FindButton(controls,"名前を付けて保存").PerformClick();
    var saved=Directory.GetFiles(dir,"*.png").Single();
    using(var b=new Bitmap(saved))Need(b.Size==bitmap.Size&&b.GetPixel(target.Left,target.Top).ToArgb()==Color.Black.ToArgb(),"saved PNG contains opaque redaction");
    Need(pane.HandleKey(Keys.Control|Keys.Z),"undo accepted");
    using(var undone=pane.Export())Need(undone.GetPixel(target.Left,target.Top).ToArgb()==bitmap.GetPixel(target.Left,target.Top).ToArgb(),"undo restores original pixels");
    home.Close();Console.WriteLine("PASS editor UI: OCR, selected redact, PNG, undo and both copy payloads (no OS clipboard write)");
   }
  }finally{if(copied!=null)copied.Dispose();}
 }
}
