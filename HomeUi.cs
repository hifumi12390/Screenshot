using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed partial class Home {
 Panel bar, blank;
 FlowLayoutPanel leading;
 Panel trailing;
 FluentButton start, copy, save, paint, share, options, mode, delay, camera, extract;
 Label empty;
 readonly ContextMenuStrip modes=new ContextMenuStrip(), delays=new ContextMenuStrip(), more=new ContextMenuStrip();
 readonly ToolTip tips=new ToolTip();
 SettingsPane settingsView;
 FluentTheme theme;
 Theme renderedPreference;
 bool showingSettings;
 Icon appIcon;
 readonly System.Collections.Generic.List<Bitmap> menuIcons=new System.Collections.Generic.List<Bitmap>();

 void BuildUi(string warning){
  Text=App.Name;StartPosition=FormStartPosition.CenterScreen;AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
  ClientSize=new Size(584,376);MinimumSize=new Size(555,250);Font=SystemFonts.CaptionFont;
  using(var artwork=typeof(Home).Assembly.GetManifestResourceStream("Screenshot.ico"))
   Icon=appIcon=new Icon(artwork);
  bar=new Panel{Dock=DockStyle.Top,Height=48}; leading=Group();trailing=new Panel{Height=32};
  start=Button("＋ 新規","plus",76,()=>{if(timer.Enabled)CancelTimer();else Request();});start.WithLabel=start.Filled=true;start.AccessibleName="新規切り取り";start.Margin=new Padding(0,0,16,0);
  camera=Button("静止画切り取り","camera",36,()=>start.Focus());camera.Selected=true;camera.TabStop=false;
  mode=Button("切り取りモード","rect",52,()=>ShowMenu(modes,mode,false));mode.Chevron=true;
  delay=Button("切り取りの遅延","no-delay",52,()=>ShowMenu(delays,delay,false));delay.Chevron=true;
  extract=Button("テキストの抽出","text",34,()=>RequestText());
  paint=Button("ペイントで編集します","paint",120,OpenInPaint);paint.WithLabel=true;
  save=Button("名前を付けて保存","save",36,ManualSave);copy=Button("コピー","copy",36,ManualCopy);
  share=Button("共有","share",36,ShareImage);
  options=Button("詳細アプリ バー","more",44,()=>ShowMenu(more,options,true));
  foreach(Mode m in new[]{Mode.Rectangle,Mode.Window,Mode.Fullscreen,Mode.Freeform}){
   Mode choice=m;var item=modes.Items.Add(ModeName(m));item.Tag=m;item.Click+=(s,e)=>{prefs.Mode=choice;Persist();};
  }
  foreach(int v in Prefs.Delays){int choice=v;var item=delays.Items.Add(v==0?"遅延なし":v+" 秒");item.Tag=v;item.Click+=(s,e)=>{prefs.Delay=choice;Persist();};}
  more.Items.Add(new ToolStripMenuItem("ファイルを開く",null,(s,e)=>OpenImage()){Tag="folder",ShortcutKeyDisplayString="Ctrl+O"});
  more.Items.Add(new ToolStripMenuItem("設定",null,(s,e)=>SetSettings(true)){Tag="gear"});

  leading.Controls.AddRange(new Control[]{start,camera,mode,delay,extract});trailing.Controls.AddRange(new Control[]{paint,save,copy,share,options});

  blank=new Panel{Dock=DockStyle.Fill};empty=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Text="切り取りを開始するには Ctrl + N キーを押します"};blank.Controls.Add(empty);
  bar.Controls.AddRange(new Control[]{leading,preview.EditorTools,trailing});
  bar.Layout+=(s,e)=>PlaceBar();bar.Paint+=(s,e)=>{if(theme!=null)using(var p=new Pen(theme.Stroke))e.Graphics.DrawLine(p,0,bar.Height-1,bar.Width,bar.Height-1);};
  Controls.Add(preview);Controls.Add(blank);Controls.Add(status);Controls.Add(bar);
  settingsView=new SettingsPane(prefs,Persist,()=>SetSettings(false),captures,OpenCaptureFolder,BeginInstallerUpdate){Dock=DockStyle.Fill,Visible=false};Controls.Add(settingsView);settingsView.BringToFront();
  status.TextChanged+=(s,e)=>status.Visible=!showingSettings&&status.Text.Length!=0;
  if(warning!=null)status.Text=warning;
  ShowBody();ThemeNow();UpdateMenus();
 }
 static string ModeName(Mode m){return m==Mode.Fullscreen?"全画面表示":App.Modes[(int)m];}
 static FlowLayoutPanel Group(){return new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty};}
 FluentButton Button(string label,string glyph,int width,Action action){var b=new FluentButton(label,glyph,width);b.Click+=(s,e)=>action();tips.SetToolTip(b,label);return b;}
 void PlaceBar(){
  if(theme==null||!bar.IsHandleCreated)return;
  int left=FluentTheme.Px(bar,16),right=FluentTheme.Px(bar,4),top=FluentTheme.Px(bar,8);
  leading.Location=new Point(left,top);
  int next=0;
  bool labeled=bar.ClientSize.Width>=FluentTheme.Px(bar,920);
  paint.WithLabel=labeled;int paintWidth=FluentTheme.Px(bar,labeled?120:36);if(paint.Width!=paintWidth){paint.Width=paintWidth;paint.Invalidate();}
  foreach(var button in new[]{paint,save,copy,share,options}){
   if(button!=options&&!preview.HasImage)continue;
   button.Location=new Point(next,0);next+=button.Width+right;
  }
  trailing.Bounds=new Rectangle(Math.Max(0,bar.ClientSize.Width-right-next),top,next,options.Height);
  int row=FluentTheme.Px(bar,48),editorTop=FluentTheme.Px(bar,6);
  if(preview.HasImage){
   int w=preview.EditorTools.PreferredSize.Width,min=leading.Right+right,max=trailing.Left-w;
   bool fits=min<=max;
   preview.EditorTools.Location=new Point(fits?Math.Max(min,Math.Min(max,(bar.Width-w)/2)):Math.Max(0,(bar.Width-w)/2),editorTop+(fits?0:row));
   if(!fits)row+=FluentTheme.Px(bar,48);
  }
  if(bar.Height!=row)bar.Height=row;
 }
 void UpdateMenus(){
  mode.Glyph=new[]{"rect","lasso","window","full"}[(int)prefs.Mode];delay.Glyph=prefs.Delay==0?"no-delay":"delay";
  mode.AccessibleName="切り取りモード: "+ModeName(prefs.Mode);delay.AccessibleName=prefs.Delay==0?"遅延なし":"遅延: "+prefs.Delay+" 秒";
  tips.SetToolTip(mode,mode.AccessibleName+" (Alt+M)");tips.SetToolTip(delay,delay.AccessibleName+" (Alt+D)");
  foreach(ToolStripMenuItem i in modes.Items)i.Checked=(Mode)i.Tag==prefs.Mode;
  foreach(ToolStripMenuItem i in delays.Items)i.Checked=(int)i.Tag==prefs.Delay;
  mode.Invalidate();delay.Invalidate();
 }
 static void ShowMenu(ContextMenuStrip menu,Control anchor,bool alignRight){menu.Show(anchor,new Point(alignRight?anchor.Width-menu.GetPreferredSize(Size.Empty).Width:0,anchor.Height+2));}
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(theme!=null)FluentTheme.Caption(this,theme.Dark);}
 protected override void OnShown(EventArgs e){base.OnShown(e);PlaceBar();}
 void ThemeNow(){
  renderedPreference=prefs.Theme;
  object val=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1);
  bool dark=prefs.Theme==Theme.Dark||(prefs.Theme==Theme.System&&val is int&&(int)val==0);
  theme=new FluentTheme(dark);BackColor=blank.BackColor=theme.Surface;ForeColor=empty.ForeColor=theme.Text;status.ForeColor=theme.Muted;
  bar.BackColor=leading.BackColor=trailing.BackColor=theme.Bar;
  preview.ThemeColors(theme);settingsView.SetTheme(theme);
  foreach(var b in leading.Controls.OfType<FluentButton>().Concat(trailing.Controls.OfType<FluentButton>()))b.Theme=theme;
  foreach(var m in new[]{modes,delays,more})FluentTheme.Menu(m,theme);
  foreach(var item in more.Items.OfType<ToolStripMenuItem>())if(item.Tag is string)item.Image=null;
  foreach(var bmp in menuIcons)bmp.Dispose();menuIcons.Clear();
  foreach(var item in more.Items.OfType<ToolStripMenuItem>())if(item.Tag is string){
   var bmp=new Bitmap(18,18);using(var g=Graphics.FromImage(bmp)){g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;Glyphs.Draw(g,(string)item.Tag,9,9,1,theme.Text);}menuIcons.Add(bmp);item.Image=bmp;
   item.Padding=new Padding(4,5,12,5);
  }
  FluentTheme.Caption(this,dark);bar.PerformLayout();bar.Invalidate();
 }
 void ShowBody(){
  bool image=preview.HasImage;bar.Visible=!showingSettings;status.Visible=!showingSettings&&status.Text.Length!=0;
  blank.Visible=!showingSettings&&!image;preview.Visible=!showingSettings&&image;settingsView.Visible=showingSettings;
  extract.Visible=!image;paint.Visible=save.Visible=copy.Visible=share.Visible=preview.EditorTools.Visible=image;
  bar.PerformLayout();PlaceBar();
 }
 void SetSettings(bool show){
  if(busy||timer.Enabled)return;
  showingSettings=show;ShowBody();
  if(show){settingsView.BringToFront();settingsView.SelectNextControl(null,true,true,true,false);}else options.Focus();
 }
 void OpenImage(){
  if(!ConfirmDiscard())return;
  using(var d=new OpenFileDialog{AutoUpgradeEnabled=true,Title="画像ファイルを開く",Filter="画像 (*.png;*.jpg;*.jpeg;*.gif;*.bmp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp",CheckFileExists=true,RestoreDirectory=true})
   if(d.ShowDialog(this)==DialogResult.OK)try{LoadImageFile(d.FileName);}catch(Exception ex){status.Text="画像を開けません: "+ex.Message;}
 }
 void OpenCaptureFolder(string path){try{path=CaptureCore.PrepareCaptureFolder(path);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=path,UseShellExecute=true});}catch(Exception ex){MessageBox.Show(this,"保存先を開けません: "+ex.Message,App.Name);}}
 internal void LoadImageFile(string path){
  using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
   if(stream.Length>256L*1024*1024)throw new InvalidDataException("画像ファイルの上限は 256 MiB です。");
   // Use the same deferred WIC frame for metadata and pixels; do not reopen the path.
   var frame=System.Windows.Media.Imaging.BitmapFrame.Create(stream,System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,System.Windows.Media.Imaging.BitmapCacheOption.None);
   int w=frame.PixelWidth,h=frame.PixelHeight;EditorDocument.CheckImageSize(w,h);
   var pixels=new System.Windows.Media.Imaging.FormatConvertedBitmap(frame,System.Windows.Media.PixelFormats.Bgra32,null,0);
   using(var image=new Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
    float dx=(float)frame.DpiX,dy=(float)frame.DpiY;
    if(dx>0&&!float.IsInfinity(dx)&&dy>0&&!float.IsInfinity(dy))image.SetResolution(dx,dy);
    var data=image.LockBits(new Rectangle(0,0,w,h),System.Drawing.Imaging.ImageLockMode.WriteOnly,image.PixelFormat);
    try{pixels.CopyPixels(System.Windows.Int32Rect.Empty,data.Scan0,checked(h*data.Stride),data.Stride);}finally{image.UnlockBits(data);}
    LoadForEditing(image);status.Text=prefs.SettingsNotice??"";
   }
  }
 }
 void DisposePresentation(){tips.Dispose();modes.Dispose();delays.Dispose();more.Dispose();foreach(var bmp in menuIcons)bmp.Dispose();menuIcons.Clear();if(appIcon!=null){Icon=null;appIcon.Dispose();appIcon=null;}}
}
