using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Screenshot")]
[assembly: System.Reflection.AssemblyProduct("Screenshot")]

internal static class App {
 internal const string Name="Screenshot";
 [STAThread] static void Main(string[] args){
#if !CAPTURE_WORKFLOW_TEST
  if(HdrCapture.RunWorker(args))return;
#endif
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  using(var home=new Home()){
   if(args.Length==1)home.Shown+=(s,e)=>{try{home.LoadImageFile(args[0]);}catch(Exception ex){MessageBox.Show(home,"画像を開けません: "+ex.Message,Name,MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
   home.Show();using(var keys=new CaptureHotkeys())Application.Run();
  }
 }
 internal static readonly string[] Modes={"四角形","フリーフォーム","ウィンドウ","全画面"};
}
// Explicit in-process seam for a verified synthetic/owned pixel provider.
// With an injected input, never fall back to OS window enumeration or desktop acquisition.
internal sealed class CaptureWorkflowInput {
 internal readonly Func<Rectangle[]> Displays;
 internal readonly Func<Point,Tuple<IntPtr,Rectangle>> WindowAt;
 internal readonly Func<Rectangle,Rectangle[],IntPtr,Bitmap> Acquire;
 internal Func<Task> BeforeAcquire {get;set;}
 internal CaptureWorkflowInput(Func<Rectangle[]> displays,Func<Point,Tuple<IntPtr,Rectangle>> windowAt,Func<Rectangle,Rectangle[],IntPtr,Bitmap> acquire){
  if(displays==null||windowAt==null||acquire==null)throw new ArgumentNullException("capture workflow delegates");
  Displays=displays;WindowAt=windowAt;Acquire=acquire;
 }
}
internal sealed partial class Home:Form {
 readonly CaptureWorkflowInput captureInput;
 readonly string settings;
 string displayedSettingsNotice;
 readonly string captures;
 readonly Action<string> textClipboard;

 readonly Label status;
 readonly EditorPane preview;
 readonly Action<Bitmap> imageClipboard;
 readonly Timer timer=new Timer{Interval=75};
 readonly Stopwatch countdown=new Stopwatch();
 readonly Prefs prefs;
 PreferenceSession preferenceSession;
 Session session; bool busy; Mode pending; int seconds;
 // All Home requests and release paths run on the application's single UI thread.
 sealed class CaptureReservation {
  internal readonly bool SeparateWindow;
  internal bool Cancelled;
  internal CaptureReservation(bool separateWindow){SeparateWindow=separateWindow;}
 }
 static CaptureReservation processLease;
 CaptureReservation captureLease;
#if CAPTURE_WORKFLOW_TEST
 internal Home CompletedCaptureTarget {get;private set;}
 internal static bool HeadlessCaptureTest {get;set;}
 protected override void SetVisibleCore(bool value){if(value&&HeadlessCaptureTest)throw new InvalidOperationException("Headless capture attempted to show a Home");base.SetVisibleCore(value);}
#else
 static bool HeadlessCaptureTest {get{return false;}}
#endif
#if !CAPTURE_WORKFLOW_TEST
 FrozenDesktop frozen;
 // Exclude our own visible windows without deactivating the application whose
 // popup is being captured. Never leave the editor excluded between shots.
 [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint value);
 [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd,uint value);
 async Task<FrozenDesktop> ReadWithoutHomes(HdrCapture.Output[] layout,Point cursor,bool correct,bool windowMode){
  const uint ExcludeFromCapture=0x11;
  var changed=new Dictionary<IntPtr,uint>();
  FrozenDesktop frame=null;
  try{
   foreach(var home in Application.OpenForms.OfType<Home>().ToArray()){
    if(!home.Visible||!home.IsHandleCreated||Win.IsIconic(home.Handle))continue;
    var hwnd=home.Handle;uint previous;
    if(!GetWindowDisplayAffinity(hwnd,out previous)||!SetWindowDisplayAffinity(hwnd,ExcludeFromCapture))
     throw new InvalidOperationException("Screenshotのウィンドウを最小化してから、もう一度撮影してください。");
    changed.Add(hwnd,previous);
   }
   if(changed.Count!=0)Marshal.ThrowExceptionForHR(Win.DwmFlush());
   frame=await Task.Run(()=>FrozenDesktop.Read(layout,cursor,correct,windowMode));
  }finally{
   bool failed=false;
   foreach(var pair in changed){
    var owner=Control.FromHandle(pair.Key) as Home;
    if(owner!=null&&!owner.IsDisposed&&!SetWindowDisplayAffinity(pair.Key,pair.Value))failed=true;
   }
   if(failed&&frame!=null){
    frame.Dispose();
    throw new InvalidOperationException("ウィンドウのキャプチャ設定を戻せませんでした。Screenshotを再起動してください。");
   }
  }
  return frame;
 }
#endif
 bool pendingOcr, dirty, closingForUpdate;
 readonly bool managedLifetime;
 readonly Func<bool> confirmDiscard;
 readonly Func<IWin32Window,string,string> chooseSave;
 ShareBridge sharing;
 string suggestedName;
 string redactionCopyNotice;
 string EditorStatus(string text){return String.IsNullOrEmpty(redactionCopyNotice)?text:String.IsNullOrEmpty(text)?redactionCopyNotice:redactionCopyNotice+"  ·  "+text;}
 internal Home():this(ClipWriter.Copy,null,null,null,true){}
 internal Home(Action<Bitmap> copyImage,Action<string> copyText,string captureDirectory=null,Prefs shared=null,bool lifetime=false,Func<bool> confirm=null,Func<IWin32Window,string,string> chooseSave=null,CaptureWorkflowInput captureInput=null,string settingsPath=null){
  this.captureInput=captureInput;managedLifetime=lifetime;textClipboard=copyText;
  this.chooseSave=chooseSave??PickSaveFile;
  confirmDiscard=confirm??(()=>MessageBox.Show(this,"未保存の編集内容を破棄しますか？",App.Name,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes);
  captures=captureDirectory??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Captures");
  imageClipboard=copyImage;
  settings=settingsPath??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings.txt");
  preferenceSession=PreferenceSession.Open(settings,shared);prefs=preferenceSession.Values;
  status=new Label{Dock=DockStyle.Bottom,Height=24,TextAlign=ContentAlignment.MiddleCenter,AutoEllipsis=true};
  preview=new EditorPane(text=>status.Text=EditorStatus(text),copyText,expected=>{if(status.Text==EditorStatus(expected))status.Text=EditorStatus(prefs.SettingsNotice??"");},prefs,Persist){Dock=DockStyle.Fill,AccessibleName="切り取りプレビューと編集"};
  preview.ImageEdited+=(s,e)=>{
   dirty=true;
   if(redactionCopyNotice!=null)status.Text="";
   redactionCopyNotice=null;
   if(prefs.AutoCopyEdits)CopyEditedImage(false);
   else if(preview.Document.HasRedactions)status.Text=redactionCopyNotice="黒塗り済み画像は手動でコピーしてください。以前のコピー・保存済みの元画像は変わりません。";
  };
  displayedSettingsNotice=prefs.SettingsNotice;
  BuildUi(displayedSettingsNotice);timer.Tick+=(s,e)=>Tick();
  prefs.SettingsNoticeChanged+=UpdateSettingsNotice;
  prefs.PreferencesChanged+=RefreshPreferences;
  }
 void UpdateSettingsNotice(){
  string next=prefs.SettingsNotice;
  if(next!=null||status.Text==displayedSettingsNotice)status.Text=next??"";
  displayedSettingsNotice=next;
 }
 void Persist(){prefs.PersistSession(settings);}
 void RefreshPreferences(){UpdateMenus();if(renderedPreference!=prefs.Theme)ThemeNow();UpdateSettingsNotice();}

 protected override bool ProcessCmdKey(ref Message msg,Keys k){
  if(showingSettings){if(k==Keys.Escape){SetSettings(false);return true;}return base.ProcessCmdKey(ref msg,k);}
  if(k==(Keys.Alt|Keys.N)||k==(Keys.Control|Keys.N)){Request();return true;}
  if(k==Keys.Escape&&timer.Enabled){CancelTimer();return true;}
  if(!busy&&!timer.Enabled){
   if(preview.HandleKey(k))return true;
   if(k==(Keys.Alt|Keys.M)){ShowMenu(modes,mode,false);return true;}
   if(k==(Keys.Alt|Keys.D)){ShowMenu(delays,delay,false);return true;}
   if(k==(Keys.Control|Keys.O)){OpenImage();return true;}
   if(k==(Keys.Control|Keys.S)){ManualSave();return true;}
   if(k==(Keys.Control|Keys.C)){ManualCopy();return true;}
  }
  return base.ProcessCmdKey(ref msg,k);
 }
 static Home recent;
 protected override void OnActivated(EventArgs e){base.OnActivated(e);recent=this;}
 internal static void RequestFromHotkey(){
  if(processLease!=null)return;
  var homes=Application.OpenForms.OfType<Home>().Where(f=>!f.IsDisposed&&!f.Disposing).ToArray();
  if(homes.Any(f=>f.busy||f.timer.Enabled||!IsWindowEnabled(f.Handle)))return;
  var target=homes.FirstOrDefault(f=>f==recent&&f.Visible)??homes.FirstOrDefault(f=>f.Visible);
  if(target!=null)target.Request(true);
 }
 [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr hwnd);

 void Request(bool fromHotkey=false){
  StartRequest(fromHotkey,false);
 }
 void RequestText(){StartRequest(false,true);}
 void StartRequest(bool fromHotkey,bool textOnly){
  var lease=ReserveCapture();if(lease==null)return;
  try{
  if(captureInput!=null&&!ConfirmReservation(lease))return;
  pendingOcr=textOnly;pending=textOnly?Mode.Rectangle:prefs.Mode;seconds=textOnly?0:prefs.Delay;
  if(fromHotkey&&captureInput==null&&(seconds!=0||pending!=Mode.Fullscreen))CaptureHotkeys.ArmEscape(lease,this,()=>CancelSelectionOrDelay(lease));
  if(seconds==0){BeginCapture();return;}
  mode.Enabled=delay.Enabled=options.Enabled=save.Enabled=copy.Enabled=paint.Enabled=share.Enabled=preview.Enabled=preview.EditorTools.Enabled=extract.Enabled=false;
  start.Text="中止";start.Glyph="close";countdown.Restart();timer.Start();Tick();
  }catch(Exception e){if(captureLease==lease){if(timer.Enabled)EndTimer();ReleaseCapture(lease);status.Text="開始できません: "+e.Message;}}
 }
 CaptureReservation ReserveCapture(){
  if(processLease!=null||IsDisposed||Disposing||showingSettings)return null;
  return captureLease=processLease=new CaptureReservation(SeparateWindow);
 }
 bool ConfirmReservation(CaptureReservation lease){
  if((lease.SeparateWindow||ConfirmDiscard())&&captureLease==lease)return true;
  ReleaseCapture(lease);return false;
 }
 void CancelSelectionOrDelay(object lease){if(lease!=captureLease||lease==null)return;if(timer.Enabled)CancelTimer();else if(session!=null&&session.Started)session.Cancel();else if(busy)captureLease.Cancelled=true;}
 void ReleaseCapture(object lease){if(lease==null||captureLease!=lease)return;CaptureHotkeys.DisarmEscape(lease);
#if !CAPTURE_WORKFLOW_TEST
  if(frozen!=null){frozen.Dispose();frozen=null;}
#endif
  busy=false;captureLease=null;processLease=null;}
 void Tick(){if(!timer.Enabled||captureLease==null)return;int remain=seconds-(int)countdown.Elapsed.TotalSeconds;if(remain>0){status.Text="切り取りまで "+remain+" 秒  ·  Esc で中止";return;}EndTimer();BeginCapture();}
 void EndTimer(){timer.Stop();countdown.Stop();start.Text="＋ 新規";start.Glyph="plus";mode.Enabled=delay.Enabled=options.Enabled=preview.Enabled=preview.EditorTools.Enabled=extract.Enabled=true;save.Enabled=copy.Enabled=paint.Enabled=share.Enabled=preview.HasImage;}
 void CancelTimer(){if(!timer.Enabled)return;try{EndTimer();status.Text="切り取りを中止しました";}finally{ReleaseCapture(captureLease);}}
#if !CAPTURE_WORKFLOW_TEST
 async
#endif
 void BeginCapture(){
  if(busy)return;busy=true;var lease=captureLease;
  try{
#if CAPTURE_WORKFLOW_TEST
   if(captureInput==null)throw new InvalidOperationException("A synthetic pixel provider is required.");
   var screens=captureInput.Displays();
#else
   Rectangle[] screens;
   if(captureInput!=null)screens=captureInput.Displays();
   else{
    var layout=HdrCapture.LiveOutputs();
    screens=layout.Select(o=>o.Bounds).ToArray();
    bool correct=prefs.HdrCorrection,windowMode=pending==Mode.Window;
    var cursor=Cursor.Position;
    var read=ReadWithoutHomes(layout,cursor,correct,windowMode);
    // Create invisible handles while pixels transfer. Do not show, activate, hide
    // or prompt until the entire desktop is frozen. Always join the reader.
    Exception preparationError=null;
    try{
     if(pending!=Mode.Fullscreen){
      session=new Session(pending,screens,Complete);
      session.Prepare();
     }
    }catch(Exception e){preparationError=e;}
    var frame=await read;
    if(lease!=captureLease){frame.Dispose();return;}
    frozen=frame;
    if(preparationError!=null)throw preparationError;
    if(lease.Cancelled||!ConfirmReservation(lease)){
     if(session!=null){session.Dispose();session=null;}
     ReleaseCapture(lease);return;
    }
    frozen.Validate();
    if(session!=null)session.Attach(frame.Images,frame.Windows);
   }
#endif
   if(pending==Mode.Fullscreen){Hide();Complete(CaptureCore.Desktop(screens),screens,null,IntPtr.Zero);return;}
   if(captureInput!=null)session=new Session(pending,screens,Complete,captureInput);
   session.Show();Hide();
  }catch(Exception e){if(lease!=captureLease)return;try{if(session!=null){session.Dispose();session=null;}Restore();status.Text="開始できません: "+e.Message;}finally{ReleaseCapture(captureLease);}}
 }
 async void Complete(Rectangle area,Rectangle[] screens,Point[] polygon,IntPtr selected){
  var lease=captureLease;bool restore=true;
  var old=session;session=null;
  try{
   CaptureHotkeys.DisarmEscape(lease);if(old!=null)old.Dispose();
   if(area.IsEmpty){status.Text="切り取りをキャンセルしました";return;}
   CaptureCore.ValidateCaptureArea(area);
   bool hdrUnavailable=false;Task pendingRead=null;Func<Bitmap> acquire;Action validate;
   if(captureInput!=null){
    if(captureInput.BeforeAcquire!=null)pendingRead=captureInput.BeforeAcquire();
    acquire=()=>AcquireSynthetic(area,screens,selected);
    validate=()=>{
     if(!captureInput.Displays().SequenceEqual(screens))throw new InvalidOperationException("画面構成が変わりました。");
     if(selected!=IntPtr.Zero){var targetWindow=captureInput.WindowAt(new Point(area.X+area.Width/2,area.Y+area.Height/2));if(targetWindow.Item1!=selected||targetWindow.Item2!=area)throw new InvalidOperationException("選んだウィンドウが変わりました。");}
    };
   }else{
#if CAPTURE_WORKFLOW_TEST
    throw new InvalidOperationException("Desktop capture is disabled in the workflow test build.");
#else
    var frame=frozen;
    validate=frame.Validate;
    hdrUnavailable=frame.HasWarning(area);
    acquire=()=>frame.Crop(area);
#endif
   }
   // Only data (never controls or a UI-owned bitmap) crosses the worker boundary.
   if(pendingRead!=null)await pendingRead;
   if(lease!=captureLease)return;
   using(var raw=acquire())using(var masked=polygon==null?null:CaptureCore.Mask(raw,area,polygon)){
    if(lease!=captureLease)return;
    validate();
    var next=masked??raw;
    var target=PublishCapture(next,area,polygon,pendingOcr,lease.SeparateWindow);
#if CAPTURE_WORKFLOW_TEST
    CompletedCaptureTarget=target;
#endif
    if(hdrUnavailable)target.status.Text+=" · HDR補正を利用できないため通常の画像で取得しました。";
    if(target!=this){restore=false;if(!HeadlessCaptureTest){Show();target.Activate();}}
   }
  }catch(Exception e){if(lease==captureLease)status.Text="キャプチャできません: "+e.Message;}
  finally{if(lease==captureLease)try{if(restore)Restore();}finally{ReleaseCapture(lease);}}
 }
 Bitmap AcquireSynthetic(Rectangle area,Rectangle[] screens,IntPtr selected){
   var bitmap=captureInput.Acquire(area,screens,selected);
   if(bitmap==null)throw new InvalidOperationException("Pixel provider returned no image.");
   if(bitmap.Size!=area.Size){bitmap.Dispose();throw new InvalidOperationException("Pixel provider returned incorrect dimensions.");}
   return bitmap;
 }
 // Ownership of the incoming bitmap stays with the caller; loaded documents copy it.
 internal Home AcceptCapture(Bitmap next,Rectangle area,Point[] polygon,bool textOnly){
  var lease=ReserveCapture();if(lease==null)return null;
  try{return ConfirmReservation(lease)?PublishCapture(next,area,polygon,textOnly,lease.SeparateWindow):null;}
  finally{ReleaseCapture(lease);}
 }
 Home PublishCapture(Bitmap next,Rectangle area,Point[] polygon,bool textOnly,bool separateWindow){
    var result=new List<string>();
    if(!textOnly&&prefs.AutoSave)try{result.Add("元画像を保存: "+Path.GetFileName(CaptureCore.SavePng(next,OriginalFolder)));}catch(Exception e){result.Add("自動保存失敗: "+e.Message);}
    if(prefs.Border)AddBorder(next,area,polygon);
    Home target=this;
    if(separateWindow){
     target=new Home(imageClipboard,textClipboard,captures,prefs,managedLifetime,chooseSave:chooseSave,captureInput:captureInput,settingsPath:settings);
     try{target.LoadForEditing(next);if(!HeadlessCaptureTest)target.Show();}catch{target.Dispose();throw;}
    }else LoadForEditing(next);
    target.status.Text=area.Width+" × "+area.Height+" px";
    if(!textOnly&&prefs.CopyOnCapture)try{imageClipboard(next);result.Add("コピー済み");}catch(Exception e){result.Add("自動コピー失敗: "+e.Message);}
    if(result.Count>0)target.status.Text+="  ·  "+String.Join("  ·  ",result);
    if(textOnly)target.BeginInvoke((Action)target.preview.Scan);
    return target;
 }
 void Restore(){if(!HeadlessCaptureTest&&!IsDisposed&&!Disposing){Show();Activate();}}
 internal void LoadForEditing(Bitmap source){preview.LoadImage(source);if(redactionCopyNotice!=null){redactionCopyNotice=null;status.Text=prefs.SettingsNotice??"";}suggestedName="Screenshot "+DateTime.Now.ToString("yyyy-MM-dd HHmmss",System.Globalization.CultureInfo.InvariantCulture);dirty=false;save.Enabled=copy.Enabled=paint.Enabled=share.Enabled=true;ShowBody();}
 bool SeparateWindow{get{return prefs.MultipleWindows&&preview.HasImage;}}
 string OriginalFolder{get{return String.IsNullOrWhiteSpace(prefs.SaveFolder)?captures:prefs.SaveFolder;}}
 bool ConfirmDiscard(){return !dirty||!prefs.ConfirmClose||confirmDiscard();}
 bool BeginInstallerUpdate(AppUpdates.Package package){
  if(!managedLifetime||!AppUpdates.IsInstalledCopy())return false;
  var forms=Application.OpenForms.OfType<Home>().Where(f=>f.managedLifetime).ToArray();
  if(forms.Any(f=>f.busy||f.captureLease!=null||f.timer.Enabled)){
   MessageBox.Show(this,"撮影を完了するか取り消してから、更新してください。",App.Name,MessageBoxButtons.OK,MessageBoxIcon.Information);return false;
  }
  string message="Screenshotを閉じてインストーラーを開きます。設定と保存画像はそのまま使えます。";
  if(forms.Any(f=>f.dirty))message+="\n\n未保存の編集内容があります。残したい場合は「いいえ」を選び、画像を保存してから更新してください。";
  if(MessageBox.Show(this,message,App.Name,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return false;
  var current=Application.OpenForms.OfType<Home>().Where(f=>f.managedLifetime).ToArray();
  if(!forms.SequenceEqual(current)||current.Any(f=>f.busy||f.captureLease!=null||f.timer.Enabled))return false;
  AppUpdates.StartInstaller(package.Path);package.Keep();
  foreach(var window in current){window.closingForUpdate=true;window.Close();}
  return true;
 }
 protected override void OnFormClosing(FormClosingEventArgs e){if(!closingForUpdate&&e.CloseReason==CloseReason.UserClosing&&!ConfirmDiscard())e.Cancel=true;base.OnFormClosing(e);}
 protected override void OnFormClosed(FormClosedEventArgs e){ReleaseCapture(captureLease);if(recent==this)recent=null;base.OnFormClosed(e);if(managedLifetime&&!Application.OpenForms.OfType<Home>().Any(f=>f!=this&&f.managedLifetime))Application.ExitThread();}
 void AddBorder(Bitmap image,Rectangle area,Point[] polygon){
  int width=Math.Min(prefs.BorderWidth,Math.Min(image.Width,image.Height));if(width<1)return;
  using(var g=Graphics.FromImage(image))using(var pen=new Pen(Color.FromArgb(prefs.BorderArgb),width)){
   if(polygon==null){float pad=width/2f;g.DrawRectangle(pen,pad,pad,Math.Max(0,image.Width-width),Math.Max(0,image.Height-width));}
   else using(var path=CaptureCore.Polygon(polygon,area.Location))using(var clip=new Region(path)){g.SetClip(clip,System.Drawing.Drawing2D.CombineMode.Intersect);pen.Width=width*2;g.DrawPath(pen,path);}
  }
 }
 static string PickSaveFile(IWin32Window owner,string name){
  using(var dialog=new SaveFileDialog{AutoUpgradeEnabled=true,Title="名前を付けて保存",Filter="PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg|GIF (*.gif)|*.gif",DefaultExt="png",FileName=name,AddExtension=true,OverwritePrompt=true,CheckPathExists=true,RestoreDirectory=true})
   return dialog.ShowDialog(owner)==DialogResult.OK?dialog.FileName:null;
 }
 void ManualSave(){
  if(!preview.HasImage)return;
  try{
   var path=chooseSave(this,suggestedName);if(path==null)return;
   using(var output=preview.Export())CaptureCore.SaveAs(output,path);
   suggestedName=Path.GetFileNameWithoutExtension(path);dirty=false;status.Text="保存済み: "+Path.GetFileName(path);
  }catch(Exception e){status.Text="保存できません: "+e.Message;}
 }
 void ManualCopy(){if(preview.HasImage)CopyEditedImage(true);}
 void CopyEditedImage(bool manual){
  bool masked=preview.Document.HasRedactions;
  try{
   using(var output=preview.Export())imageClipboard(output);
   redactionCopyNotice=masked?"黒塗り済み画像をコピーしました。以前のコピー履歴・保存済みの元画像は変わりません。":null;
   if(manual||masked)status.Text=redactionCopyNotice??"クリップボードにコピーしました";
  }catch(Exception e){
   redactionCopyNotice=masked?"黒塗り済み画像をコピーできません。クリップボードに元画像が残っている可能性があります: "+e.Message:null;
   status.Text=redactionCopyNotice??("編集内容をコピーできません: "+e.Message);
  }
 }
 void OpenInPaint(){if(!preview.HasImage)return;try{using(var output=preview.Export())PaintBridge.Open(output);}catch(Exception e){status.Text="ペイントで開けません: "+e.Message;}}
 void ShareImage(){if(!preview.HasImage)return;try{if(sharing==null)sharing=new ShareBridge(Handle);using(var output=preview.Export())sharing.Show(output);}catch(Exception e){status.Text="共有を開けません: "+e.GetBaseException().Message;}}
 protected override void OnHandleDestroyed(EventArgs e){if(sharing!=null){sharing.Dispose();sharing=null;}base.OnHandleDestroyed(e);}
 protected override void Dispose(bool disposing){if(disposing){ReleaseCapture(captureLease);if(preferenceSession!=null){prefs.SettingsNoticeChanged-=UpdateSettingsNotice;prefs.PreferencesChanged-=RefreshPreferences;preferenceSession.Dispose();preferenceSession=null;}timer.Dispose();DisposePresentation();if(session!=null)session.Dispose();}base.Dispose(disposing);}
}
internal sealed class Session:IDisposable {
 readonly Rectangle[] screens; readonly Shade[] shades; readonly Mode mode;
 Tuple<IntPtr,Rectangle>[] windows; readonly List<Point> path=new List<Point>();
 readonly Action<Rectangle,Rectangle[],Point[],IntPtr> complete;
 Shade dragOwner;Point anchor;bool ended;
 readonly CaptureWorkflowInput captureInput;
 internal Session(Mode m,Rectangle[] s,Action<Rectangle,Rectangle[],Point[],IntPtr> callback,CaptureWorkflowInput captureInput=null){
  this.captureInput=captureInput;screens=s;mode=m;complete=callback;if(s.Length==0)throw new InvalidOperationException("画面がありません。");
  shades=new Shade[s.Length];Point cursor=captureInput==null?Cursor.Position:Point.Empty;try{for(int i=0;i<s.Length;i++)shades[i]=new Shade(this,s[i],s[i].Contains(cursor),m);}catch{Dispose();throw;}
 }
 internal bool Started{get;private set;}
 internal void Prepare(){foreach(var shade in shades){var handle=shade.Handle;}}
 internal void Attach(Bitmap[] images,Tuple<IntPtr,Rectangle>[] targets){
  windows=targets;
  for(int i=0;i<shades.Length;i++)shades[i].Frame=images[i];
 }
 internal void Show(){
  Started=true;
  if(captureInput!=null)return;
  var active=shades.FirstOrDefault(s=>s.Hint)??shades[0];

  foreach(var s in shades)if(s!=active)s.Show();active.Show();active.Activate();
  SystemEvents.DisplaySettingsChanged+=DisplayChanged;
  if(mode==Mode.Window)Move(active,Cursor.Position);
 }
 void DisplayChanged(object s,EventArgs e){var window=shades.FirstOrDefault(w=>w!=null&&!w.IsDisposed&&w.IsHandleCreated);if(window==null)return;try{window.BeginInvoke((Action)Cancel);}catch(InvalidOperationException){}}
 Rectangle WindowAt(Point p,out IntPtr found){if(captureInput!=null){var target=captureInput.WindowAt(p);found=target.Item1;return target.Item2;}foreach(var w in windows)if(w.Item2.Contains(p)){found=w.Item1;return w.Item2;}found=IntPtr.Zero;return Rectangle.Empty;}
 internal void Begin(Shade s,Point p){if(ended||dragOwner!=null)return;anchor=p;dragOwner=s;if(captureInput==null)s.Capture=true;path.Clear();path.Add(anchor);}
 internal void Move(Shade s,Point p){
  if(ended)return;
  if(mode==Mode.Window){IntPtr h;var selected=WindowAt(p,out h);foreach(var shade in shades)shade.Select(selected,null,true);return;}
  if(dragOwner!=s)return;
  if(mode==Mode.Freeform){if(path[path.Count-1]!=p&&path.Count<16384)path.Add(p);Point[] v=path.ToArray();var b=CaptureCore.PathBounds(v);foreach(var shade in shades)shade.Select(b,v,false);}
  else foreach(var shade in shades)shade.Select(Selection.Bounds(anchor,p),null,false);
 }
 internal void End(Shade s,Point p){
  if(ended||dragOwner!=s)return;
  if(mode==Mode.Window){IntPtr h;Rectangle r=WindowAt(p,out h);Finish(r,null,h);}
  else if(mode==Mode.Freeform){if(path.Count<16384&&path[path.Count-1]!=p)path.Add(p);var v=path.ToArray();Finish(CaptureCore.PathBounds(v),v,IntPtr.Zero);}
  else Finish(Selection.Bounds(anchor,p),null,IntPtr.Zero);
 }
 internal void Lost(Shade s){if(!ended&&dragOwner==s&&!s.Capture)Cancel();}
 internal void Cancel(){Finish(Rectangle.Empty,null,IntPtr.Zero);}
 void Finish(Rectangle r,Point[] path,IntPtr h){if(ended)return;ended=true;complete(r,screens,path,h);}
 public void Dispose(){ended=true;if(captureInput==null)SystemEvents.DisplaySettingsChanged-=DisplayChanged;foreach(var s in shades)if(s!=null)s.Dispose();}
}
internal sealed class Shade:Form {
 readonly Session owner;readonly Rectangle screen;readonly Mode mode;
 Rectangle current;Point[] polygon;bool outlineOnly;
 internal bool Hint{get;private set;}
 internal Bitmap Frame{private get;set;}
 internal Shade(Session owner,Rectangle bounds,bool hint,Mode mode){
  this.owner=owner;this.mode=mode;screen=bounds;Hint=hint;
  Text=App.Name+" Selection";FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
  AutoScaleMode=AutoScaleMode.None;Bounds=bounds;TopMost=true;BackColor=Color.Black;DoubleBuffered=true;SetStyle(ControlStyles.Opaque,true);Cursor=Cursors.Cross;
 }
 // Tool windows stay out of the taskbar without creating a hidden owner per monitor.
 protected override CreateParams CreateParams {
  get { const int AppWindow=0x40000,ToolWindow=0x80;var cp=base.CreateParams;cp.ExStyle=(cp.ExStyle&~AppWindow)|ToolWindow;return cp; }
 }
 protected override void OnShown(EventArgs e){base.OnShown(e);Bounds=screen;}
 internal void Select(Rectangle r,Point[] path,bool outline){
  if(r==current&&path==null&&polygon==null&&outlineOnly==outline)return;
  var previous=current;bool rectangle=polygon==null&&path==null&&!outline&&!outlineOnly;
  current=r;polygon=path;outlineOnly=outline;
  if(Hint&&(previous.IsEmpty||current.IsEmpty)){Invalidate();return;}
  if(!previous.IntersectsWith(screen)&&!r.IntersectsWith(screen))return;
  if(rectangle){
   previous.Offset(-screen.X,-screen.Y);r.Offset(-screen.X,-screen.Y);
   using(var changed=new Region(previous)){changed.Xor(r);changed.Intersect(ClientRectangle);Invalidate(changed);}
  }else{InvalidateSelection(previous);InvalidateSelection(current);}
 }
 void InvalidateSelection(Rectangle bounds){
  bounds.Intersect(screen);if(bounds.Width<=0||bounds.Height<=0)return;
  bounds.Offset(-screen.X,-screen.Y);Invalidate(bounds);
 }
 protected override void OnPaint(PaintEventArgs e){
  base.OnPaint(e);
  if(Frame!=null){
   var graphics=e.Graphics;
   var clip=e.ClipRectangle;
   graphics.DrawImage(Frame,clip,clip,GraphicsUnit.Pixel);
   var state=graphics.Save();
   if(!outlineOnly&&!current.IsEmpty){
    if(polygon==null){var local=current;local.Offset(-screen.X,-screen.Y);graphics.ExcludeClip(local);}
    else if(polygon.Length>=3)using(var shape=CaptureCore.Polygon(polygon,screen.Location))graphics.SetClip(shape,System.Drawing.Drawing2D.CombineMode.Exclude);
   }
   using(var dim=new SolidBrush(Color.FromArgb(148,Color.Black)))graphics.FillRectangle(dim,e.ClipRectangle);
   graphics.Restore(state);
  }
  if(outlineOnly&&current.Width>4&&current.Height>4){var r=current;r.Offset(-screen.X,-screen.Y);using(var p=new Pen(Color.FromArgb(220,200,255),5))e.Graphics.DrawRectangle(p,r.X+2,r.Y+2,r.Width-4,r.Height-4);}
  if(Hint&&current.IsEmpty){
   var g=e.Graphics;float s=g.DpiX/96f,w=344*s;var box=new RectangleF((ClientSize.Width-w)/2f,12*s,w,42*s);
   g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
   using(var p=FluentTheme.Rounded(box,8*s))using(var b=new SolidBrush(Color.FromArgb(32,32,32)))using(var border=new Pen(Color.FromArgb(108,108,108),s)){g.FillPath(b,p);g.DrawPath(border,p);}
   Glyphs.Draw(g,mode==Mode.Window?"window":mode==Mode.Freeform?"lasso":"rect",box.Left+24*s,box.Top+21*s,s,Color.FromArgb(220,200,255));
   string tip=mode==Mode.Window?"ウィンドウを選択":mode==Mode.Freeform?"自由な形を描く":"範囲を選択";
   TextRenderer.DrawText(g,tip+"  ·  右クリック / Esc でキャンセル",SystemFonts.MessageBoxFont,Rectangle.Round(new RectangleF(box.Left+45*s,box.Top,box.Width-50*s,box.Height)),Color.White,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
  }
 }
 protected override bool ProcessCmdKey(ref Message msg,Keys k){if(k==Keys.Escape){owner.Cancel();return true;}return base.ProcessCmdKey(ref msg,k);}
 protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)owner.Begin(this,PointToScreen(e.Location));}
 protected override void OnMouseMove(MouseEventArgs e){owner.Move(this,PointToScreen(e.Location));}
 protected override void OnMouseUp(MouseEventArgs e){if(e.Button==MouseButtons.Left)owner.End(this,PointToScreen(e.Location));else if(e.Button==MouseButtons.Right)owner.Cancel();}
 protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);owner.Lost(this);}
 protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;BeginInvoke((Action)owner.Cancel);}base.OnFormClosing(e);}
}
