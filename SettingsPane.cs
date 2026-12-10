using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class SettingsPane : UserControl {
 readonly Action back;
 readonly Panel header, scroll, content;
 readonly FluentButton backButton;
 readonly Label title, preferenceNotice, captureHeading, appearanceHeading, widthLabel, colorLabel, folderTitle;
 readonly Row[] rows;
 readonly Row saveRow, borderRow;
 readonly ComboBox themeChoice;
 readonly LinkLabel folderPath;
 readonly Button openFolderButton, colorButton;
 readonly NumericUpDown borderWidth;
 readonly Panel colorSwatch;
 readonly ToolTip tips=new ToolTip();
 readonly Func<string> currentFolder;
 readonly Prefs preferences;
 readonly Action refreshValues;
 readonly Toggle hdrToggle;
 readonly Font titleFont, headingFont;
 float scale=1f;
 bool arranging;
 bool darkScroll;
 [DllImport("uxtheme.dll", CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr handle,string app,string subId);

 internal SettingsPane(Prefs prefs, Action changed, Action back, string defaultCaptureFolder=null, Action<string> openFolder=null) {
  if(prefs==null)throw new ArgumentNullException("prefs");
  if(changed==null)throw new ArgumentNullException("changed");
  if(back==null)throw new ArgumentNullException("back");
  this.back=back;
  preferences=prefs;
  Dock=DockStyle.Fill; AutoScaleMode=AutoScaleMode.None; TabStop=false; AccessibleName="設定";
  Font=SystemFonts.MessageBoxFont;
  titleFont=new Font(Font.FontFamily,16f,FontStyle.Bold);
  headingFont=new Font(Font.FontFamily,10.5f,FontStyle.Regular);
  header=new Panel{Dock=DockStyle.Top,Height=59,TabIndex=0};
  scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,TabIndex=1,TabStop=false};
  content=new Panel{TabStop=false};
  backButton=new FluentButton("","back",36){AccessibleName="戻る",TabIndex=0,TabStop=true};
  backButton.Click+=(s,e)=>this.back();
  title=MakeLabel("設定",titleFont);
  preferenceNotice=MakeLabel(prefs.SettingsNotice??"",null);
  preferenceNotice.Visible=preferenceNotice.Text.Length!=0;
  title.TextAlign=ContentAlignment.MiddleLeft;
  captureHeading=MakeLabel("領域の切り取り",headingFont);
  appearanceHeading=MakeLabel("外観",headingFont);

  header.Controls.AddRange(new Control[]{backButton,title,preferenceNotice});

  var save=MakeSwitch("元のスクリーンショットを自動的に保存する",prefs.AutoSave,value=>{if(prefs.AutoSave!=value){prefs.AutoSave=value;changed();}});
  var copyEdits=MakeSwitch("変更をクリップボードに自動的にコピーする",prefs.AutoCopyEdits,value=>{if(prefs.AutoCopyEdits!=value){prefs.AutoCopyEdits=value;changed();}});
  var confirmClose=MakeSwitch("編集した後でウィンドウを閉じる際に確認する",prefs.ConfirmClose,value=>{if(prefs.ConfirmClose!=value){prefs.ConfirmClose=value;changed();}});
  var multiple=MakeSwitch("複数のウィンドウ",prefs.MultipleWindows,value=>{if(prefs.MultipleWindows!=value){prefs.MultipleWindows=value;changed();}});
  var border=MakeSwitch("各スクリーンショットに境界を追加",prefs.Border,value=>{if(prefs.Border!=value){prefs.Border=value;changed();}});
  hdrToggle=MakeSwitch("HDR スクリーンショットのカラー コレクトレーター",prefs.HdrCorrection,value=>{if(prefs.HdrCorrection!=value){prefs.HdrCorrection=value;changed();}});

  saveRow=new Row(save.AccessibleName,"",save,2,"保存先フォルダー");
  string captureFolder=String.IsNullOrEmpty(defaultCaptureFolder)?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Captures"):defaultCaptureFolder;
  currentFolder=()=>String.IsNullOrEmpty(prefs.SaveFolder)?captureFolder:prefs.SaveFolder;
  folderTitle=MakeLabel("スクリーンショットの保存先",null);
  folderPath=new LinkLabel{AccessibleName="スクリーンショットの保存先を変更",AutoEllipsis=true,UseMnemonic=false,TabIndex=0};
  openFolderButton=MakeAction("フォルダーを開く",1);
  openFolderButton.AccessibleName="保存先フォルダーを開く";
  openFolderButton.Enabled=openFolder!=null;
  tips.SetToolTip(openFolderButton,"保存先フォルダーを開く");
  FitFolderPath(Int32.MaxValue);
  folderPath.LinkClicked+=(s,e)=>{
   using(var dialog=new FolderBrowserDialog{Description="スクリーンショットの保存先を選択してください。",SelectedPath=String.IsNullOrEmpty(prefs.SaveFolder)?captureFolder:"",ShowNewFolderButton=false}) {
    if(dialog.ShowDialog(this)!=DialogResult.OK||String.IsNullOrEmpty(dialog.SelectedPath))return;
    string selected;
    try{selected=CaptureCore.ExistingCaptureFolder(dialog.SelectedPath);}
    catch(Exception ex){
     if(!(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException||ex is System.Security.SecurityException))throw;
     MessageBox.Show(this,"この保存先は選択できません: "+ex.Message,"保存先フォルダー",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;
    }
    string folder=String.Equals(selected,captureFolder,StringComparison.OrdinalIgnoreCase)?String.Empty:selected;
    if(String.Equals(prefs.SaveFolder??String.Empty,folder,StringComparison.OrdinalIgnoreCase))return;
    prefs.SaveFolder=folder;FitFolderPath(folderPath.Width);changed();
   }
  };
  openFolderButton.Click+=(s,e)=>{if(openFolder!=null)openFolder(currentFolder());};
  saveRow.Details.Controls.AddRange(new Control[]{folderTitle,folderPath,openFolderButton});
  saveRow.Expanded=prefs.AutoSave;

  borderRow=new Row(border.AccessibleName,"",border,5,"境界の幅と色");
  widthLabel=MakeLabel("幅 (px)",null);
  colorLabel=MakeLabel("色",null);
  widthLabel.TextAlign=colorLabel.TextAlign=ContentAlignment.MiddleLeft;
  borderWidth=new NumericUpDown{AccessibleName="境界の幅 (px)",Minimum=Prefs.MinBorderWidth,Maximum=Prefs.MaxBorderWidth,TabIndex=0,TextAlign=HorizontalAlignment.Right};
  borderWidth.Value=Prefs.IsValidBorderWidth(prefs.BorderWidth)?prefs.BorderWidth:Prefs.DefaultBorderWidth;
  borderWidth.ValueChanged+=(s,e)=>{int value=(int)borderWidth.Value;if(prefs.BorderWidth!=value){prefs.BorderWidth=value;changed();}};
  colorSwatch=new Panel{TabStop=false,BorderStyle=BorderStyle.FixedSingle};
  colorButton=MakeAction("",1);
  colorButton.AccessibleName="境界の色を変更";
  Action showColor=()=>{
   Color color=Color.FromArgb(prefs.BorderArgb);
   colorSwatch.BackColor=Color.FromArgb(color.R,color.G,color.B);
   colorButton.Text="#"+(color.ToArgb()&0xffffff).ToString("X6");
   colorButton.AccessibleDescription=colorButton.Text;
   colorButton.Invalidate();
  };
  showColor();
  colorButton.Click+=(s,e)=>{
   using(var dialog=new ColorDialog{Color=Color.FromArgb(prefs.BorderArgb),FullOpen=true}) {
    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
    int value=dialog.Color.ToArgb();
    if(prefs.BorderArgb!=value){prefs.BorderArgb=value;showColor();changed();}
   }
  };
  borderRow.Details.Controls.AddRange(new Control[]{widthLabel,borderWidth,colorLabel,colorSwatch,colorButton});

  themeChoice=new ComboBox{AccessibleName="アプリ テーマ",DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false};
  themeChoice.Items.AddRange(new object[]{"システム設定を使う","ライト","ダーク"});
  themeChoice.SelectedIndex=Enum.IsDefined(typeof(Theme),prefs.Theme)?(int)prefs.Theme:0;
  Action commitTheme=()=>{
   if(themeChoice.SelectedIndex<0)return;
   var selected=(Theme)themeChoice.SelectedIndex;
   if(prefs.Theme!=selected){prefs.Theme=selected;changed();}
  };
  themeChoice.SelectionChangeCommitted+=(s,e)=>commitTheme();
  themeChoice.KeyUp+=(s,e)=>{
   if(!themeChoice.DroppedDown&&(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down||e.KeyCode==Keys.Home||e.KeyCode==Keys.End||e.KeyCode==Keys.PageUp||e.KeyCode==Keys.PageDown))commitTheme();
  };
  themeChoice.DrawItem+=(s,e)=>{
   e.DrawBackground();
   if(e.Index<0)return;
   TextRenderer.DrawText(e.Graphics,themeChoice.GetItemText(themeChoice.Items[e.Index]),themeChoice.Font,e.Bounds,e.ForeColor,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
   e.DrawFocusRectangle();
  };
  rows=new[]{
   new Row("自動的に変更にコピー","スクリーンショットの編集内容はクリップボードに自動的にコピーされます",copyEdits,1),
   saveRow,
   new Row(confirmClose.AccessibleName,"",confirmClose,3),
   new Row(multiple.AccessibleName,"別のウィンドウで新しいスクリーンショットを開く",multiple,4),
   borderRow,
   new Row(hdrToggle.AccessibleName,"HDR モニターで撮影したスクリーンショットの色を調整します",hdrToggle,6),
   new Row(themeChoice.AccessibleName,"",themeChoice,8)
  };
  captureHeading.TabIndex=0;appearanceHeading.TabIndex=7;
  content.Controls.AddRange(new Control[]{captureHeading,appearanceHeading});
  content.Controls.AddRange(rows);
  foreach(var row in rows)if(row.Expand!=null) {
   EventHandler expand=(s,e)=>{row.Expanded=!row.Expanded;Arrange();};
   row.Expand.Click+=expand;
   row.Title.Click+=expand;row.Description.Click+=expand;
  }
  scroll.Controls.Add(content);
  Controls.Add(scroll); Controls.Add(header);
  scroll.SizeChanged+=(s,e)=>Arrange();
  scroll.HandleCreated+=(s,e)=>ApplyNativeTheme();
  themeChoice.HandleCreated+=(s,e)=>ApplyNativeTheme();
  SetTheme(new FluentTheme(prefs.Theme==Theme.Dark));
  Arrange();
  refreshValues=()=>{
   save.Checked=prefs.AutoSave;copyEdits.Checked=prefs.AutoCopyEdits;confirmClose.Checked=prefs.ConfirmClose;
   multiple.Checked=prefs.MultipleWindows;border.Checked=prefs.Border;SyncHdrToggle();
   borderWidth.Value=prefs.BorderWidth;themeChoice.SelectedIndex=(int)prefs.Theme;showColor();FitFolderPath(folderPath.Width);
  };
  prefs.PreferencesChanged+=refreshValues;
  prefs.HdrCorrectionChanged+=SyncHdrToggle;
  prefs.SettingsNoticeChanged+=SyncSettingsNotice;
 }
 void SyncHdrToggle(){hdrToggle.Checked=preferences.HdrCorrection;}
 void SyncSettingsNotice(){
  preferenceNotice.Text=preferences.SettingsNotice??"";
  preferenceNotice.Visible=preferenceNotice.Text.Length!=0;
  Arrange();
 }

 internal void SetTheme(FluentTheme theme) {
  bool highContrast=SystemInformation.HighContrast;
  darkScroll=theme.Dark&&!highContrast;ApplyNativeTheme();
  Color surface=highContrast?SystemColors.Window:theme.Dark?theme.Bar:theme.Surface;
  Color text=highContrast?SystemColors.WindowText:theme.Text;
  Color muted=highContrast?text:theme.Muted;
  Color stroke=highContrast?text:theme.Stroke;
  BackColor=scroll.BackColor=content.BackColor=header.BackColor=surface;
  ForeColor=title.ForeColor=preferenceNotice.ForeColor=captureHeading.ForeColor=appearanceHeading.ForeColor=folderTitle.ForeColor=text;
  backButton.Theme=theme;
  backButton.Invalidate();
  foreach(var row in rows) {
   row.BackColor=highContrast?SystemColors.Window:theme.Card;
   row.ForeColor=row.Title.ForeColor=text;
   row.Description.ForeColor=muted;
   row.Stroke=stroke;
   row.Input.ForeColor=text;
   row.Input.BackColor=row.BackColor;
   if(row.Expand!=null) {
    row.Expand.BackColor=row.BackColor;row.Expand.ForeColor=muted;row.Expand.Hover=highContrast?SystemColors.Control:theme.Hover;
    row.Details.BackColor=row.BackColor;
    row.Expand.Invalidate();
   }
   var toggle=row.Input as Toggle;
   if(toggle!=null)toggle.ApplyColors(theme);
   row.Input.Invalidate();
   row.Invalidate();
  }
  folderPath.BackColor=saveRow.BackColor;borderWidth.BackColor=surface;
  folderPath.ForeColor=muted;borderWidth.ForeColor=widthLabel.ForeColor=colorLabel.ForeColor=text;
  folderPath.LinkColor=folderPath.VisitedLinkColor=highContrast?SystemColors.HotTrack:theme.Accent;folderPath.ActiveLinkColor=text;
  foreach(var button in new[]{openFolderButton,colorButton}) {
   button.BackColor=surface;button.ForeColor=text;
   button.FlatAppearance.BorderColor=stroke;
   button.FlatAppearance.MouseOverBackColor=highContrast?SystemColors.Control:theme.Hover;
   button.FlatAppearance.MouseDownBackColor=highContrast?SystemColors.Control:theme.Pressed;
  }
 }

 void ApplyNativeTheme(){
  if(scroll.IsHandleCreated)SetWindowTheme(scroll.Handle,darkScroll?"DarkMode_Explorer":null,null);
  if(themeChoice.IsHandleCreated)SetWindowTheme(themeChoice.Handle,darkScroll?"DarkMode_CFD":null,null);
 }
 protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UpdateScale(); }
 protected override void WndProc(ref Message m) {
  base.WndProc(ref m);
  if(m.Msg==0x02E3)UpdateScale(); // WM_DPICHANGED_AFTERPARENT
 }
 void UpdateScale() {
  using(var graphics=CreateGraphics())scale=graphics.DpiX/96f;
  Arrange();
 }
 protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
  if(keyData==Keys.Escape&&!themeChoice.DroppedDown){back();return true;}
  return base.ProcessCmdKey(ref msg,keyData);
 }
 protected override void Dispose(bool disposing) {
  if(disposing&&preferences!=null){preferences.PreferencesChanged-=refreshValues;preferences.HdrCorrectionChanged-=SyncHdrToggle;preferences.SettingsNoticeChanged-=SyncSettingsNotice;}
  base.Dispose(disposing);
  if(disposing){tips.Dispose();if(titleFont!=null)titleFont.Dispose();if(headingFont!=null)headingFont.Dispose();}
 }

 static Label MakeLabel(string text, Font font) {
  return new Label{Text=text,Font=font,UseMnemonic=false,Margin=Padding.Empty,AutoSize=false};
 }
 static Button MakeAction(string text,int index) {
  return new Button{Text=text,TabIndex=index,FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,AutoEllipsis=true};
 }
 static Toggle MakeSwitch(string name, bool value, Action<bool> set) {
  var control=new Toggle{AccessibleName=name,Checked=value};
  control.Click+=(s,e)=>set(control.Checked);
  return control;
 }
 int Px(int n) { return (int)Math.Round(n*scale); }
 int TextHeight(Label label,int width) {
  return TextRenderer.MeasureText(label.Text,label.Font,new Size(Math.Max(1,width),32767),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
 }
 void Arrange() {
  if(arranging||scroll==null||rows==null||IsDisposed||Disposing)return;
  arranging=true;
  try {
   int noticeWidth=Math.Max(1,header.ClientSize.Width-Px(72));
   int noticeHeight=preferenceNotice.Text.Length==0?0:TextHeight(preferenceNotice,noticeWidth)+Px(8);
   header.Height=Px(66)+noticeHeight;
   preferenceNotice.SetBounds(Px(56),Px(62),noticeWidth,noticeHeight);
   int width=scroll.Width;
   int inset=width<Px(405)?Px(14):Px(56);
   backButton.SetBounds(0,Px(25),Px(48),Px(28));
   title.SetBounds(Px(56),Px(25),Math.Max(1,header.ClientSize.Width-Px(65)),Px(28));
   themeChoice.ItemHeight=Math.Max(Px(19),themeChoice.Font.Height+Px(2));
   themeChoice.DropDownHeight=3*themeChoice.ItemHeight+Px(4);
   int height=PlaceRows(width,inset,0);
   int gutter=0;
   if(height>scroll.ClientSize.Height) {
    gutter=Math.Max(Px(17),SystemInformation.VerticalScrollBarWidth);
    height=PlaceRows(width,inset,gutter);
   }
   // The scroll panel moves its single content child; preserve the current offset on resize.
   content.Size=new Size(Math.Max(1,width-gutter),height);
   scroll.AutoScrollMinSize=new Size(0,height);
  } finally {arranging=false;}
 }
 int PlaceRows(int width,int inset,int gutter) {
  int rowWidth=Math.Max(1,Math.Min(Px(710),width-inset-Math.Max(inset,gutter)));
  int y=Px(11);
  captureHeading.SetBounds(inset,y,rowWidth,Px(20));
  y+=Px(29);
  for(int i=0;i<rows.Length;i++) {
   var row=rows[i];
   Label heading=row.Input==themeChoice?appearanceHeading:null;
   if(heading!=null) {
    y+=Px(12);
    heading.SetBounds(inset,y,rowWidth,Px(24));
    y+=Px(30);
   }
   bool isTheme=row.Input==themeChoice;
   int pad=Math.Min(Px(17),rowWidth/4),gap=Px(10),controlWidth=Px(isTheme?156:74);
   int room=Math.Max(1,rowWidth-2*pad);
   int arrowWidth=isTheme?0:Math.Min(Px(40),room/3);
   bool stack=room<controlWidth+arrowWidth+gap+Px(isTheme?135:94);
   int textWidth=stack?room:Math.Max(1,room-controlWidth-arrowWidth-gap);
   int titleHeight=Math.Max(Px(20),TextHeight(row.Title,textWidth)),descHeight=row.Description.Text.Length==0?0:TextHeight(row.Description,textWidth);
   int textHeight=titleHeight+descHeight;
   int controlHeight=isTheme?themeChoice.PreferredHeight:Px(40);
   controlWidth=Math.Min(room-arrowWidth,controlWidth);
   int headerHeight=Math.Max(Px(row.Expand==null?62:66),Px(18)+(stack?textHeight+Px(5)+controlHeight:Math.Max(textHeight,controlHeight)));
   int textTop=stack?Px(9):(headerHeight-textHeight)/2;
   int inputY=stack?textTop+textHeight+Px(5):(headerHeight-controlHeight)/2;
   int detailHeight=row.Expanded?PlaceDetails(row,room):0;
   row.SetBounds(inset,y,rowWidth,headerHeight+detailHeight);
   row.Title.SetBounds(pad,textTop,textWidth,titleHeight);
   row.Description.SetBounds(pad,textTop+titleHeight,textWidth,descHeight);
   row.Input.SetBounds(pad+room-arrowWidth-controlWidth,inputY,controlWidth,controlHeight);
   if(row.Expand!=null) {
    row.Expand.SetBounds(pad+room-arrowWidth,inputY,arrowWidth,controlHeight);
    row.Details.SetBounds(pad,headerHeight+1,room,Math.Max(0,detailHeight-1));
    row.Invalidate();
   }
   y+=row.Height+Px(6);
  }
  return y+Px(12);
 }

 void FitFolderPath(int width){
  string exact=currentFolder(),path=exact;
  for(int chars=exact.Length-1;chars>=0&&TextRenderer.MeasureText(path+" 変更",folderPath.Font).Width>width;chars--)
   path=exact.Substring(0,chars/2)+"…"+exact.Substring(exact.Length-(chars-chars/2));
  if(tips.GetToolTip(folderPath)!=exact)tips.SetToolTip(folderPath,exact);
  string label=path+" 変更";if(folderPath.Text==label)return;
  folderPath.Text=label;folderPath.Links.Clear();folderPath.Links.Add(path.Length+1,2);
 }
 int PlaceDetails(Row row,int room) {
  int pad=Px(9),gap=Px(6),actionHeight=Math.Max(Px(27),Font.Height+Px(8));
  int fieldWidth=Math.Min(Px(80),Math.Max(1,(room-gap)/2));
  if(row==saveRow) {
   int left=Px(16), buttonWidth=Px(108), x=Math.Max(left,room-Px(56)-buttonWidth), available=Math.Max(1,x-left-gap);
   bool stack=available<Px(150);
   folderTitle.SetBounds(left,Px(12),stack?Math.Max(1,room-left):available,Px(20));
   folderPath.SetBounds(left,Px(32),stack?Math.Max(1,room-left):available,Px(18));
   FitFolderPath(folderPath.Width);
   openFolderButton.SetBounds(stack?left:x,stack?Px(54):Px(16),buttonWidth,Px(32));
   return Px(stack?96:63);
  }
  int numberHeight=borderWidth.PreferredHeight;
  int colorY=pad+actionHeight+gap;
  int swatchWidth=Math.Min(Px(21),room/5);
  int labelWidth=Math.Max(1,room-fieldWidth-swatchWidth-2*gap);
  widthLabel.SetBounds(0,pad,labelWidth,actionHeight);
  borderWidth.SetBounds(room-fieldWidth,pad+Math.Max(0,(actionHeight-numberHeight)/2),fieldWidth,numberHeight);
  colorLabel.SetBounds(0,colorY,labelWidth,actionHeight);
  colorSwatch.SetBounds(Math.Max(0,room-fieldWidth-gap-swatchWidth),colorY+(actionHeight-swatchWidth)/2,swatchWidth,swatchWidth);
  colorButton.SetBounds(room-fieldWidth,colorY,fieldWidth,actionHeight);
  return colorY+actionHeight+pad+1;
 }

 sealed class Row : Panel {
  internal readonly Label Title,Description;
  internal readonly Control Input;
  internal readonly ExpandButton Expand;
  internal readonly Panel Details;
  internal Color Stroke;
  readonly string detailName;
  bool expanded;
  internal Row(string name,string description,Control input,int index,string detailName=null) {
   TabIndex=index; TabStop=false;
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
   Title=MakeLabel(name,null); Description=MakeLabel(description,null); Input=input;
   Title.TabIndex=0; Description.TabIndex=1; Input.TabIndex=2; Input.AccessibleDescription=description;
   Controls.AddRange(new Control[]{Title,Description,Input});
   if(detailName!=null) {
    this.detailName=detailName;
    Expand=new ExpandButton{TabIndex=3};
    Details=new Panel{TabIndex=4,TabStop=false};
    Controls.AddRange(new Control[]{Expand,Details});
    Title.Cursor=Description.Cursor=Cursors.Hand;
    Expanded=false;
   }
  }
  internal bool Expanded {
   get{return expanded;}
   set {
    expanded=value;Expand.Expanded=value;
    Expand.AccessibleName=detailName+(value?"を折りたたむ":"を展開する");
    Details.Visible=value;Expand.Invalidate();
   }
  }
  protected override void OnPaintBackground(PaintEventArgs e) {
   if(Width<2||Height<2){base.OnPaintBackground(e);return;}
   var g=e.Graphics;
   g.Clear(Parent==null?BackColor:Parent.BackColor);
   g.SmoothingMode=SmoothingMode.AntiAlias;
   using(var outline=FluentTheme.Rounded(new RectangleF(.5f,.5f,Width-1,Height-1),6*g.DpiX/96f)) {
    using(var fill=new SolidBrush(BackColor))g.FillPath(fill,outline);
    using(var pen=new Pen(Stroke))g.DrawPath(pen,outline);
   }
   if(expanded&&Details.Width>0)using(var pen=new Pen(Stroke))g.DrawLine(pen,Details.Left,Details.Top-1,Details.Right-1,Details.Top-1);
  }
 }

 sealed class ExpandButton : Button {
  internal bool Expanded;
  internal Color Hover=SystemColors.Control;
  bool hot;
  internal ExpandButton() {
   FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
  }
  protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
  protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=false;Invalidate();}
  protected override void OnPaint(PaintEventArgs e) {
   var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
   float dpi=g.DpiX/96f;
   if(hot)using(var path=FluentTheme.Rounded(new RectangleF(1,1,Width-2,Height-2),4*dpi))using(var fill=new SolidBrush(Hover))g.FillPath(fill,path);
   if(Width>=10*dpi) {
    var state=g.Save();g.TranslateTransform(Width/2f,Height/2f);
    if(Expanded)g.RotateTransform(180);
    Glyphs.Draw(g,"chevron",0,0,dpi,ForeColor);
    g.Restore(state);
   }
   if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-2,-2),ForeColor,BackColor);
  }
 }

 // Native checkbox click, keyboard, and accessibility behavior with a switch paint only.
 sealed class Toggle : CheckBox {
  Color accent=SystemColors.Highlight, stroke=SystemColors.ControlDark, muted=SystemColors.ControlText, hover=SystemColors.Control;
  bool hot;
  internal Toggle() {
   SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
   Cursor=Cursors.Hand; AccessibleRole=AccessibleRole.CheckButton; TabStop=true;
  }
  internal void ApplyColors(FluentTheme theme) { accent=theme.Accent; stroke=theme.Stroke; muted=theme.Muted; hover=theme.Hover; }
  protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
  protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot=true; Invalidate(); }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot=false; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override void OnPaint(PaintEventArgs e) {
   e.Graphics.Clear(BackColor);
   float dpi=e.Graphics.DpiX/96f;
   float w=Math.Min(39*dpi,Width-4*dpi),h=Math.Min(20*dpi,Height-4*dpi);
   if(h<=0||w<h)return;
   float x=dpi,y=(Height-h)/2;
   e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
   bool highContrast=SystemInformation.HighContrast;
   int textX=(int)(x+w+10*dpi);
   if(Width>textX)TextRenderer.DrawText(e.Graphics,Checked?"オン":"オフ",Font,new Rectangle(textX,0,Width-textX,Height),
    ForeColor,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
   Color onColor=highContrast?SystemColors.Highlight:accent;
   Color offKnob=highContrast?SystemColors.WindowText:muted;
   using(var path=new GraphicsPath()) {
    path.AddArc(x,y,h,h,90,180); path.AddArc(x+w-h,y,h,h,270,180); path.CloseFigure();
    using(var fill=new SolidBrush(Checked?onColor:hot&&!highContrast?hover:BackColor))e.Graphics.FillPath(fill,path);
    if(!Checked)using(var outline=new Pen(highContrast?offKnob:stroke,dpi))e.Graphics.DrawPath(outline,path);
   }
   float knob=12*dpi;
   Color onKnob=highContrast?SystemColors.HighlightText:(accent.GetBrightness()>.5f?Color.FromArgb(32,32,32):Color.White);
   if(knob<=h)using(var fill=new SolidBrush(Checked?onKnob:offKnob)) {
    e.Graphics.FillEllipse(fill,Checked?x+w-(h+knob)/2:x+(h-knob)/2,y+(h-knob)/2,knob,knob);
   }
   if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-1,-1),ForeColor,BackColor);
  }
 }
}
