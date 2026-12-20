using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class EditorPane : UserControl {
 readonly Action<string> message;
 readonly Action<string> publishText;
 readonly FlowLayoutPanel tools;
 readonly FluentOverlayPanel shapeBar, textButtons;
 readonly SortedSet<int> selectedWords=new SortedSet<int>();
 readonly FluentButton pen, high, erase, shape, trim, undo, redo, apply, scan;
 readonly FluentButton copyAll, copyTable, quickEdit, quickOptions;
 readonly ContextMenuStrip quickMenu, wordMenu;
 readonly ToolStripMenuItem email, phone, removeRedactions;
 readonly ToolTip toolTips=new ToolTip();
 readonly Surface canvas;
 readonly ContextMenuStrip fillMenu, outlineMenu, emojiMenu;
 readonly ShapePalette fillPalette, outlinePalette;
 readonly FluentButton fill, outline;
 readonly List<Point> path=new List<Point>();
 EditorDocument document;
 Bitmap frame{get{return document==null?null:document.DisplayFrame;}}
 OcrWord[] words=new OcrWord[0];
 Rectangle[] ocrLines=new Rectangle[0];
 string recognizedTable;
 int revision, selected=-1;
 int textAnchor=-1;
 bool isOcr, scanning, scanRequested, dragging, darkTheme;
 // One engine admission for every editor window, regardless of backend.
 static readonly System.Threading.SemaphoreSlim scanSlot=new System.Threading.SemaphoreSlim(1,1);
 System.Threading.CancellationTokenSource waitingForScan;
 void CancelScanWait(){var wait=waitingForScan;if(wait!=null)wait.Cancel();}
 internal Func<Bitmap,Task<OcrWord[]>> recognizeAsync=RecognizeAsync;
 int resizeCorner=-1;
 EditKind kind=EditKind.Pen;
 enum ActionMode { Draw, Erase, Crop, Text }
 ActionMode action;
 Point start, last;
 Rectangle crop;
 RectangleF shapeStart;
 PointF gestureStart,gestureLast;
 readonly Prefs inkPrefs;
 readonly Action saveInk;
 readonly ContextMenuStrip penMenu,markerMenu;
 Color ink {get{return Color.FromArgb(inkPrefs.PenArgb);}}
 Color marker {get{return Color.FromArgb(inkPrefs.MarkerArgb);}}
 float penWidth {get{return inkPrefs.PenWidth;}}
 float markerWidth {get{return inkPrefs.MarkerWidth;}}
 Color shapeColor=ShapePalette.Red, shapeFill=Color.Empty;
 float shapeWidth=4;

 readonly Action<string> clearNotice;
 const string OcrProgress="この PC で文字を認識しています…";
 internal EditorPane(Action<string> notify,Action<string> copyText=null,Action<string> clearNotice=null,Prefs preferences=null,Action persist=null) {
  inkPrefs=preferences??new Prefs();saveInk=persist??delegate{};
  message=notify;
  this.clearNotice=clearNotice??(_=>notify(""));
  publishText=copyText??SetClipboardText;
  tools=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=Padding.Empty,WrapContents=false,Visible=false,TabStop=false,AccessibleName="編集ツール"};
  EnabledChanged+=(s,e)=>tools.Enabled=Enabled;
  canvas=new Surface(this){Dock=DockStyle.Fill,AccessibleName="編集キャンバス",TabStop=true};
  shapeBar=new FluentOverlayPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Padding=new Padding(6),Visible=false,AccessibleName="図形ツール バー"};
  var emoji=Tool("絵文字","emoji",()=>{});emoji.Margin=new Padding(0,0,13,0);shapeBar.Controls.Add(emoji);
  emojiMenu=new ContextMenuStrip{Padding=new Padding(1),ShowImageMargin=false,AccessibleName="絵文字ポップアップ"};
  var grid=new TableLayoutPanel{ColumnCount=6,RowCount=3,Size=new Size(240,120),Margin=Padding.Empty,Padding=Padding.Empty};
  for(int i=0;i<6;i++)grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/6));
  for(int i=0;i<3;i++)grid.RowStyles.Add(new RowStyle(SizeType.Percent,100f/3));
  for(int i=0;i<EmojiGlyphs.Names.Length;i++){
   int glyph=i;var item=new FluentButton("","",32){Size=new Size(32,32),Margin=new Padding(4),AccessibleName=EmojiGlyphs.Names[i]+" の絵文字ボタン。この絵文字をキャンバスに追加します。"};
   item.OverlayPaint=(g,r)=>{try{EmojiGlyphs.Draw(g,glyph,Rectangle.Inflate(r,-5,-5));}catch(InvalidOperationException){DrawMissingEmoji(g,r,item);}catch(System.Runtime.InteropServices.COMException){DrawMissingEmoji(g,r,item);}};
   item.Click+=(s,e)=>InsertEmoji(glyph);
   grid.Controls.Add(item,glyph%6,glyph/6);
  }
  emojiMenu.Items.Add(new ToolStripControlHost(grid){AutoSize=false,Size=grid.Size,Margin=Padding.Empty,Padding=Padding.Empty});
  emoji.ContextMenuStrip=emojiMenu;
  emoji.Click+=(s,e)=>emojiMenu.Show(emoji,new Point((emoji.Width-grid.Width)/2,emoji.Height+4));
  AddShape("正方形","rectangle",EditKind.Rect);AddShape("楕円","ellipse",EditKind.Ellipse);AddShape("直線","line",EditKind.Line);AddShape("矢印","arrow",EditKind.Arrow);
  fillPalette=new ShapePalette(false,(color,width)=>{if(color.HasValue)SetFill(color.Value);});
  fillMenu=PaletteMenu(fillPalette,"塗りつぶし ポップアップ");
  fillMenu.Opening+=(s,e)=>fillPalette.UpdateState(selected>=0?document.ShapeColor(selected,false):shapeFill,1,selected>=0?document.ShapeHasOutline(selected):shapeColor.A!=0);
  fill=new FluentButton("塗りつぶし","",120){Height=32,Margin=new Padding(9,2,4,0),AccessibleName="塗りつぶし",Chevron=true};
  fill.ContextMenuStrip=fillMenu;fill.Click+=(s,e)=>fillMenu.Show(fill,new Point(0,fill.Height));
  outlinePalette=new ShapePalette(true,SetOutline);
  outlineMenu=PaletteMenu(outlinePalette,"アウトライン ポップアップ");
  outlineMenu.Opening+=(s,e)=>outlinePalette.UpdateState(selected>=0?document.ShapeColor(selected,true):NewOutline(),selected>=0?document.ShapeWidth(selected):shapeWidth,selected>=0?document.ShapeHasFill(selected):CanFill(kind)&&shapeFill.A!=0);
  outline=new FluentButton("アウトライン","",126){Height=32,Margin=new Padding(0,2,0,0),AccessibleName="アウトライン",Chevron=true};
  outline.ContextMenuStrip=outlineMenu;outline.Click+=(s,e)=>outlineMenu.Show(outline,new Point(0,outline.Height));
  shapeBar.Controls.AddRange(new Control[]{fill,outline});
  pen=Tool("ボールペン","pen",()=>SelectInk(EditKind.Pen));
  high=Tool("蛍光ペン","highlight",()=>SelectInk(EditKind.Highlighter));
  penMenu=InkMenu(pen,false);markerMenu=InkMenu(high,true);
  inkPrefs.PreferencesChanged+=RefreshInk;RefreshInk();
  erase=Tool("消しゴム","erase",()=>SetTool(ActionMode.Erase,kind));
  shape=Tool("図形","shapes",ShowShapes);
  trim=Tool("画像のトリミング","crop",()=>SetTool(ActionMode.Crop,kind));
  apply=Tool("確定","check",ApplyCrop,"Enter");
  undo=Tool("元に戻す","undo",()=>History(false),"Ctrl+Z");
  redo=Tool("やり直し","redo",()=>History(true),"Ctrl+Y");
  scan=Tool("テキストのスキャン","text",()=>{if(isOcr&&!scanning){CloseText();RefreshButtons();canvas.Invalidate();}else Scan();});
  tools.Controls.AddRange(new Control[]{pen,high,erase,shape,trim,apply,scan,undo,redo});
  trim.Margin=new Padding(14,0,4,0);undo.Margin=new Padding(13,0,0,0);redo.Margin=Padding.Empty;
  textButtons=new FluentOverlayPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(6),WrapContents=false,Visible=false,AccessibleName="テキスト操作バー"};
  copyAll=OverlayButton("すべてのテキストをコピーする","copy",195,()=>CopyText(words));
  copyTable=OverlayButton("表としてコピー","table",120,CopyTable);
  quickEdit=OverlayButton("クイック編集","text",116,QuickRedact);
  quickMenu=new ContextMenuStrip();
  email=new ToolStripMenuItem("メール アドレス"){Checked=true,CheckOnClick=true};
  phone=new ToolStripMenuItem("電話番号"){Checked=true,CheckOnClick=true};
  removeRedactions=new ToolStripMenuItem("すべての編集を削除する",null,(s,e)=>{if(document!=null&&document.RemoveRedactions()){Changed();StartOcr();}});
  quickMenu.Items.AddRange(new ToolStripItem[]{email,phone,new ToolStripSeparator(),removeRedactions});
  quickOptions=OverlayButton("","chevron",36,()=>quickMenu.Show(quickOptions,new Point(0,quickOptions.Height)));quickOptions.AccessibleName="クイック編集オプション";
  quickEdit.Margin=new Padding(9,0,4,0);quickOptions.Margin=Padding.Empty;
  wordMenu=new ContextMenuStrip();wordMenu.Items.Add("コピー",null,(s,e)=>CopyText(Selected()));wordMenu.Items.Add("選択した文字を黒塗り",null,(s,e)=>ApplyRedactions(Selected().Select(w=>Rectangle.Inflate(w.Bounds,3,3)).ToArray()));
  textButtons.Controls.AddRange(new Control[]{copyAll,copyTable,quickEdit,quickOptions});
  textButtons.Paint+=(sender,e)=>{
   int gap=quickEdit.Left-copyTable.Right;
   int width=Math.Min(gap,FluentTheme.Px(textButtons,1)),height=Math.Min(textButtons.Height,FluentTheme.Px(textButtons,24));
   if(width<=0||height<=0)return;
   int x=copyTable.Right+(gap-width)/2,y=(textButtons.Height-height)/2;
   using(var divider=new SolidBrush(textButtons.DividerColor))e.Graphics.FillRectangle(divider,x,y,width,height);
  };
  Controls.Add(canvas);canvas.Controls.Add(shapeBar);canvas.Controls.Add(textButtons);
  shapeBar.SizeChanged+=(s,e)=>PlaceOverlayBar(shapeBar);canvas.SizeChanged+=(s,e)=>PlaceOverlayBar(shapeBar);
  textButtons.SizeChanged+=(s,e)=>PlaceOverlayBar(textButtons);canvas.SizeChanged+=(s,e)=>PlaceOverlayBar(textButtons);
  RefreshButtons();
 }
 FluentButton Tool(string label,string glyph,Action click,string shortcut=null){
  var b=new FluentButton("",glyph,36){Height=36,Margin=new Padding(0,0,4,0),AccessibleName=label,AccessibleDescription=shortcut,TabStop=true};
  toolTips.SetToolTip(b,shortcut==null?label:label+" ("+shortcut+")");b.Click+=(s,e)=>click();return b;
 }
 static void DrawMissingEmoji(Graphics g,Rectangle r,FluentButton button){TextRenderer.DrawText(g,"?",button.Font,r,button.ForeColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);}
 static ContextMenuStrip PaletteMenu(ShapePalette palette,string name){
  var menu=new ContextMenuStrip{ShowImageMargin=false,Padding=new Padding(1),AccessibleName=name};
  menu.Items.Add(new ToolStripControlHost(palette){AutoSize=false,Size=palette.Size,Margin=Padding.Empty,Padding=Padding.Empty});return menu;
 }
 FluentButton OverlayButton(string label,string glyph,int width,Action click){var b=new FluentButton(label,glyph,width){Height=36,WithLabel=label.Length>0};b.Click+=(s,e)=>click();return b;}
 void AddShape(string label,string glyph,EditKind tool){var b=Tool(label,glyph,()=>SetTool(ActionMode.Draw,tool));b.Tag=tool;shapeBar.Controls.Add(b);}
 void PlaceOverlayBar(Control bar){int margin=FluentTheme.Px(canvas,6);bar.Location=new Point(Math.Max(0,(canvas.ClientSize.Width-bar.Width)/2),margin);}
 void SetFill(Color value){if(selected>=0){if(document.RestyleShape(selected,null,null,value))Changed();}else{shapeFill=value;RefreshSwatches();canvas.Invalidate();}}
 void SetOutline(Color? color,float? width){
  if(selected>=0){if(document.RestyleShape(selected,color,width,null))Changed();return;}
  shapeColor=color??shapeColor;shapeWidth=width??shapeWidth;RefreshSwatches();canvas.Invalidate();
 }
 void RefreshSwatches(){
  bool styled=selected>=0&&!document.ShapeIsEmoji(selected);
  fill.Swatch=styled?document.ShapeColor(selected,false):shapeFill;
  outline.Swatch=styled?document.ShapeColor(selected,true):NewOutline();
 }
 static bool CanFill(EditKind tool){return tool==EditKind.Rect||tool==EditKind.Ellipse;}
 Color NewOutline(){return shapeColor.A==0&&!CanFill(kind)?ShapePalette.Red:shapeColor;}
 void ShowShapes(){
  SetTool(ActionMode.Draw,IsShape(kind)?kind:EditKind.Rect);
 }
 void InsertEmoji(int glyph){
  if(document==null)return;
  emojiMenu.Close();ResetGesture();
  try{document.AddEmoji(glyph);selected=document.HitShape(new Point(frame.Width/2,frame.Height/2),0);Changed();canvas.Focus();}
  catch(Exception ex){message("絵文字を追加できません: "+ex.Message);}
 }
 internal FlowLayoutPanel EditorTools{get{return tools;}}
 internal event EventHandler ImageEdited;
 internal EditorDocument Document{get{return document;}}
 internal bool HasImage{get{return document!=null;}}
 internal Bitmap Export(){return document!=null?document.Render():null;}
 internal void LoadImage(Bitmap image){
  var next=new EditorDocument(image);
  CloseText();ResetGesture();if(document!=null)document.Dispose();
  document=next;scan.Enabled=true;selected=-1;action=ActionMode.Draw;kind=EditKind.Pen;tools.Visible=true;RefreshButtons();canvas.Invalidate();
 }
 internal void ThemeColors(FluentTheme theme){
  darkTheme=theme.Dark;
  BackColor=canvas.BackColor=theme.Surface;ForeColor=theme.Text;tools.BackColor=theme.Bar;
  foreach(var b in tools.Controls.OfType<FluentButton>())b.Theme=theme;
  foreach(var bar in new[]{textButtons,shapeBar}){
   bar.ApplyTheme(theme);
   foreach(var b in bar.Controls.OfType<FluentButton>())b.Theme=theme;
  }
  foreach(var menu in new[]{penMenu,markerMenu}){
   FluentTheme.Menu(menu,theme);
   ((ShapePalette)((ToolStripControlHost)menu.Items[0]).Control).ApplyTheme(theme);
  }
  FluentTheme.Menu(fillMenu,theme);FluentTheme.Menu(outlineMenu,theme);
  fillPalette.ApplyTheme(theme);outlinePalette.ApplyTheme(theme);
  FluentTheme.Menu(emojiMenu,theme);
  var grid=((ToolStripControlHost)emojiMenu.Items[0]).Control;grid.BackColor=theme.Card;
  foreach(var item in grid.Controls.OfType<FluentButton>())item.Theme=theme;
  FluentTheme.Menu(quickMenu,theme);FluentTheme.Menu(wordMenu,theme);
 }
 static void MarkTool(FluentButton button,bool active){
  button.Selected=active;button.AccessibleDescription=active?"選択中":null;
 }
 void RefreshButtons(){
  bool hasImage=document!=null,draw=hasImage&&action==ActionMode.Draw;
  MarkTool(pen,draw&&kind==EditKind.Pen);MarkTool(high,draw&&kind==EditKind.Highlighter);
  MarkTool(shape,draw&&IsShape(kind));MarkTool(erase,hasImage&&action==ActionMode.Erase);
  MarkTool(trim,hasImage&&action==ActionMode.Crop);MarkTool(scan,isOcr);
  shapeBar.Visible=draw&&IsShape(kind);
  fill.Enabled=outline.Enabled=hasImage&&!document.ShapeIsEmoji(selected);
  RefreshSwatches();
  foreach(var b in shapeBar.Controls.OfType<FluentButton>())if(b.Tag is EditKind)MarkTool(b,(EditKind)b.Tag==kind);
  undo.Enabled=hasImage&&document.CanUndo;redo.Enabled=hasImage&&document.CanRedo;
  apply.Visible=hasImage&&action==ActionMode.Crop;apply.Enabled=!crop.IsEmpty;
 }
 void Changed(){
  CloseText();RefreshButtons();canvas.Invalidate();
  var handler=ImageEdited;if(handler!=null)handler(this,EventArgs.Empty);
 }
 void History(bool forward){if(document==null)return;ResetGesture();selected=-1;if(forward?document.Redo():document.Undo())Changed();else{RefreshButtons();canvas.Invalidate();}}
 internal bool HandleKey(Keys key){
  if(document==null)return false;
  if(key==(Keys.Control|Keys.Z)){History(false);return true;}
  if(key==(Keys.Control|Keys.Y)||key==(Keys.Control|Keys.Shift|Keys.Z)){History(true);return true;}
  if(key==Keys.Enter&&action==ActionMode.Crop&&!crop.IsEmpty&&!tools.ContainsFocus){ApplyCrop();return true;}
  if(key==Keys.Escape&&(dragging||action==ActionMode.Crop||isOcr||selected>=0||shapeBar.Visible)){CloseText();ResetGesture();selected=-1;action=ActionMode.Draw;kind=EditKind.Pen;RefreshButtons();canvas.Invalidate();return true;}
  if(key==(Keys.Control|Keys.C)&&isOcr){CopyText(Selected());return true;}
  return false;
 }
 void SetTool(ActionMode mode,EditKind tool){CloseText();ResetGesture();selected=-1;action=mode;kind=tool;canvas.Focus();RefreshButtons();canvas.Invalidate();
  if(mode==ActionMode.Crop)message("範囲をドラッグして、確定または Enter。Esc で取り消し。");
  else if(mode==ActionMode.Erase)message("消す線や図形をクリック。墨消しは Undo で戻せます。");
 }
 void RefreshInk(){
  pen.InkStripe=ink;high.InkStripe=marker;pen.Invalidate();high.Invalidate();
 }
 ContextMenuStrip InkMenu(FluentButton button,bool highlight){
  var tool=highlight?EditKind.Highlighter:EditKind.Pen;
  var palette=new ShapePalette(true,(color,width)=>{
   if(highlight){
    if(color.HasValue)inkPrefs.MarkerArgb=color.Value.ToArgb();
    if(width.HasValue)inkPrefs.MarkerWidth=(int)width.Value;
   }else{
    if(color.HasValue)inkPrefs.PenArgb=color.Value.ToArgb();
    if(width.HasValue)inkPrefs.PenWidth=(int)width.Value;
   }
   RefreshInk();saveInk();
  },tool);
  var menu=PaletteMenu(palette,button.AccessibleName+" の色と太さ");
  menu.Opening+=(s,e)=>{
   if(action!=ActionMode.Draw||kind!=tool)SetTool(ActionMode.Draw,tool);
   palette.UpdateState(highlight?marker:ink,highlight?markerWidth:penWidth,false);
  };
  button.ContextMenuStrip=menu;return menu;
 }
 void SelectInk(EditKind tool){
  if(action!=ActionMode.Draw||kind!=tool){SetTool(ActionMode.Draw,tool);return;}
  var button=tool==EditKind.Pen?pen:high;
  button.ContextMenuStrip.Show(button,new Point(0,button.Height+4));
 }
 static bool IsShape(EditKind k){return k==EditKind.Rect||k==EditKind.Ellipse||k==EditKind.Line||k==EditKind.Arrow;}
 bool rotateDrag;
 void ResetGesture(){dragging=false;rotateDrag=false;resizeCorner=-1;textAnchor=-1;path.Clear();crop=Rectangle.Empty;canvas.Capture=false;}
 internal void Begin(Point client){
  if(frame==null||canvas.ImageBox.IsEmpty)return;
  bool handles=selected>=0&&action==ActionMode.Draw&&IsShape(kind);
  var geometry=handles?document.ShapeGeometry(selected):RectangleF.Empty;
  var angle=handles?document.ShapeAngle(selected):0;
  int corner=handles?canvas.HitGrip(geometry,angle,client):-1;
  bool turn=handles&&canvas.HitRotation(geometry,angle,client);
  if(!turn&&corner<0&&!canvas.ImageBox.Contains(client))return;canvas.Focus();var p=canvas.Pixel(client);
  if(action==ActionMode.Text){
   int i=Array.FindIndex(words,w=>w.Bounds.Contains(p));bool extend=(ModifierKeys&Keys.Control)!=0;
   if(!extend)selectedWords.Clear();if(i>=0&&!selectedWords.Add(i))selectedWords.Remove(i);
   if(i>=0&&!extend){textAnchor=i;canvas.Capture=true;}
   canvas.Invalidate();return;
  }
  if(action==ActionMode.Erase){try{if(document.Erase(p,canvas.Tolerance)){selected=-1;Changed();}}catch(Exception e){message("消去できません: "+e.Message);}return;}
  start=last=p;path.Clear();path.Add(p);resizeCorner=corner;rotateDrag=turn;
  if(turn||corner>=0)gestureStart=gestureLast=canvas.PixelUnbounded(client);
  if(action!=ActionMode.Crop&&IsShape(kind)){
   if(resizeCorner<0&&!rotateDrag)selected=document.HitShape(p,canvas.Tolerance);
   if(selected>=0)shapeStart=document.ShapeGeometry(selected);
  }else selected=-1;
  if(action==ActionMode.Crop)crop=Rectangle.Empty;
  dragging=true;canvas.Capture=true;RefreshButtons();canvas.Invalidate();
 }
 internal void Motion(Point client){
  if(textAnchor>=0){
   var pixel=canvas.Pixel(client);int i=Array.FindIndex(words,w=>w.Bounds.Contains(pixel));
   if(i>=0){selectedWords.Clear();for(int n=Math.Min(i,textAnchor);n<=Math.Max(i,textAnchor);n++)selectedWords.Add(n);canvas.Invalidate();}
   return;
  }
  if(!dragging)return;
  if(rotateDrag||resizeCorner>=0){var native=canvas.PixelUnbounded(client);if(native!=gestureLast){gestureLast=native;canvas.Invalidate();}return;}
  var p=canvas.Pixel(client);if(p==last)return;last=p;
  if(action==ActionMode.Crop)crop=Box(start,last);
  else if(!IsShape(kind)&&path.Count<8192)path.Add(p);
  canvas.Invalidate();
 }
 internal void Finish(Point client){
  if(textAnchor>=0){Motion(client);textAnchor=-1;canvas.Capture=false;return;}
  if(!dragging)return;Motion(client);dragging=false;canvas.Capture=false;
  try {
   if(action==ActionMode.Crop){RefreshButtons();canvas.Invalidate();return;}
   if(IsShape(kind)){
    if(selected>=0){if(rotateDrag){if(document.RotateShape(selected,RotationDelta()))Changed();}else if(resizeCorner>=0){bool swap;var r=ResizeBox(out swap);if(document.ResizeShapeGeometry(selected,r,swap))Changed();}else if(document.MoveShape(selected,new Point(last.X-start.X,last.Y-start.Y)))Changed();}
    else if(start!=last){document.Add(kind,new[]{start,last},NewOutline(),shapeWidth,shapeFill);selected=document.HitShape(last,canvas.Tolerance);Changed();}
   }else{document.Add(kind,path.ToArray(),kind==EditKind.Highlighter?marker:ink,kind==EditKind.Highlighter?markerWidth:penWidth);Changed();}
  }catch(Exception ex){message("編集できません: "+ex.Message);}
  finally{path.Clear();resizeCorner=-1;rotateDrag=false;canvas.Invalidate();}
 }
 internal void CaptureLost(){textAnchor=-1;if(dragging){ResetGesture();RefreshButtons();canvas.Invalidate();}}
 void ShowWordMenu(Point client){
  if(!isOcr||scanning||!canvas.ImageBox.Contains(client))return;
  var pixel=canvas.Pixel(client);
  if(!selectedWords.Any(i=>words[i].Bounds.Contains(pixel))){
   int hit=Array.FindIndex(words,w=>w.Bounds.Contains(pixel));
   if(hit<0)return;
   selectedWords.Clear();selectedWords.Add(hit);canvas.Invalidate();
  }
  wordMenu.Show(canvas,client);
 }
 static Rectangle Box(Point a,Point b){return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X)+1,Math.Max(a.Y,b.Y)+1);}
 static PointF Center(RectangleF r){return new PointF(r.X+r.Width/2,r.Y+r.Height/2);}
 float RotationDelta(){var c=Center(shapeStart);if(gestureLast==c)return 0;return (float)((Math.Atan2(gestureLast.Y-c.Y,gestureLast.X-c.X)-Math.Atan2(gestureStart.Y-c.Y,gestureStart.X-c.X))*180/Math.PI);}
 RectangleF ResizeBox(out bool swapCollapsedAxis){
  swapCollapsedAxis=false;
  if(gestureStart==gestureLast)return shapeStart;
  float angle=document.ShapeAngle(selected);
  var d=EditorDocument.RotatePoint(new PointF(gestureLast.X-gestureStart.X,gestureLast.Y-gestureStart.Y),PointF.Empty,-angle);
  float dx=d.X,dy=d.Y;if(Math.Abs(dx)<0.0001f)dx=0;if(Math.Abs(dy)<0.0001f)dy=0;
  bool left=(resizeCorner&1)==0,top=(resizeCorner&2)==0;
  float minW=shapeStart.Width==0?0:1,minH=shapeStart.Height==0?0:1;
  if(minW==0)left=dx<0;if(minH==0)top=dy<0;
  swapCollapsedAxis=(minW==0||minH==0)&&left!=top;
  var r=RectangleF.FromLTRB(left?Math.Min(shapeStart.Right-minW,shapeStart.Left+dx):shapeStart.Left,
   top?Math.Min(shapeStart.Bottom-minH,shapeStart.Top+dy):shapeStart.Top,
   left?shapeStart.Right:Math.Max(shapeStart.Left+minW,shapeStart.Right+dx),
   top?shapeStart.Bottom:Math.Max(shapeStart.Top+minH,shapeStart.Bottom+dy));
  var ctr=Center(r);var offset=EditorDocument.RotatePoint(ctr,Center(shapeStart),angle);
  r.Offset(offset.X-ctr.X,offset.Y-ctr.Y);return r;
 }
 void ApplyCrop(){if(document==null||crop.IsEmpty)return;var area=crop;ResetGesture();action=ActionMode.Draw;selected=-1;try{if(document.Crop(area)){Changed();message(document.Size.Width+" × "+document.Size.Height+" px");}}catch(Exception e){message("トリミングできません: "+e.Message);}RefreshButtons();}
 void ClearOcrResult(){words=new OcrWord[0];ocrLines=new Rectangle[0];recognizedTable=null;selectedWords.Clear();}
 void CloseText(){if(isOcr&&scanning)clearNotice(OcrProgress);revision++;scanRequested=false;CancelScanWait();isOcr=false;ClearOcrResult();textButtons.Visible=false;if(action==ActionMode.Text)action=ActionMode.Draw;}
 internal OcrWord[] RecognizedWords { get { return (OcrWord[])words.Clone(); } }
 internal Point CanvasPoint(Point p) { return canvas.Display(p); }
 internal ContextMenuStrip WordMenu { get { return wordMenu; } }
 static Task<OcrWord[]> RecognizeAsync(Bitmap bitmap){var root=AppDomain.CurrentDomain.BaseDirectory;return Task.Run(()=>PaddleOcr.CanUse(bitmap,root)?PaddleOcr.Read(bitmap,root):LocalOcr.Read(bitmap,null));}
 internal void Scan(){StartOcr();}
 async void StartOcr(){
  if(document==null)return;ResetGesture();selected=-1;isOcr=true;action=ActionMode.Text;textButtons.Visible=true;
  ClearOcrResult();scan.Enabled=false;
  int token=++revision;
  if(scanning){scanRequested=true;TextButtons();RefreshButtons();message(OcrProgress);return;}
  scanning=true;TextButtons();RefreshButtons();
  message(OcrProgress);canvas.Invalidate();
  bool admitted=false;
  try{
   if(token!=revision||IsDisposed)return;
   using(var wait=new System.Threading.CancellationTokenSource()){
    waitingForScan=wait;try{await scanSlot.WaitAsync(wait.Token);admitted=true;}finally{waitingForScan=null;}
   }
   if(token!=revision||IsDisposed)return;
   using(var bitmap=Export()){
    var result=await recognizeAsync(bitmap);
    if(IsDisposed||token!=revision)return;words=result;
    ocrLines=words.GroupBy(w=>w.Line).Select(line=>line.Select(w=>w.Bounds).Aggregate(Rectangle.Union)).ToArray();
    recognizedTable=OcrActions.Table(words);
   }
   message(words.Length==0?"文字が見つかりませんでした。":"");
  }catch(Exception e){if(!IsDisposed&&token==revision)message("OCR を実行できません: "+e.Message);}
  finally{
   if(admitted)ReleaseScanSlot();
   if(!IsDisposed){scanning=false;scan.Enabled=true;TextButtons();canvas.Invalidate();if(scanRequested){scanRequested=false;StartOcr();}}}
 }
 static void ReleaseScanSlot(){
  // A timeout is reported promptly, but native work and cancellation may still own the engine.
  var cleanup=LocalOcr.PendingCleanup;
  if(cleanup.IsCompleted)scanSlot.Release();else cleanup.ContinueWith(t=>scanSlot.Release(),TaskScheduler.Default);
 }
 OcrWord[] Selected(){return selectedWords.Select(i=>words[i]).ToArray();}
 void TextButtons(){copyAll.Enabled=quickEdit.Enabled=words.Length>0&&!scanning;copyTable.Enabled=recognizedTable!=null&&!scanning;removeRedactions.Enabled=document!=null&&document.HasRedactions&&!scanning;}
 static void SetClipboardText(string text){var data=new DataObject();data.SetText(text);Clipboard.SetDataObject(data,true,4,40);}
 void CopyText(OcrWord[] items){if(items.Length==0)return;try{publishText(OcrActions.PlainText(items));message("認識テキストをコピーしました");}catch(Exception e){message("テキストをコピーできません: "+e.Message);}}
 bool ApplyRedactions(Rectangle[] areas){
  if(areas.Length==0)return false;
  try{
   if(!document.Redact(areas)){message("画像内に黒塗りできる範囲がありませんでした。");return false;}
   Changed();message("黒塗りしました。保存済みの元画像は変わりません。");return true;
  }catch(Exception e){message("黒塗りできません: "+e.Message);return false;}
 }
 void QuickRedact(){try{var areas=OcrActions.SensitiveAreas(words,email.Checked,phone.Checked);if(areas.Length==0){message("対象の文字が見つかりませんでした。");return;}if(ApplyRedactions(areas))StartOcr();}catch(Exception e){message("クイック編集を実行できません: "+e.Message);}}
 void CopyTable(){if(recognizedTable==null)return;try{publishText(recognizedTable);message("表をコピーしました");}catch(Exception e){message("表をコピーできません: "+e.Message);}}
 protected override void Dispose(bool disposing){if(disposing){revision++;scanRequested=false;CancelScanWait();inkPrefs.PreferencesChanged-=RefreshInk;penMenu.Dispose();markerMenu.Dispose();toolTips.Dispose();fillMenu.Dispose();outlineMenu.Dispose();emojiMenu.Dispose();quickMenu.Dispose();wordMenu.Dispose();tools.Dispose();if(document!=null){document.Dispose();document=null;}}base.Dispose(disposing);}
 internal sealed class Surface : Control {
  readonly EditorPane editor;
  internal Surface(EditorPane pane){editor=pane;DoubleBuffered=true;ResizeRedraw=true;}
  internal Rectangle ImageBox{get{var image=editor.frame;if(image==null||Width<1||Height<1)return Rectangle.Empty;
   var scale=Math.Min(1,Math.Min((double)Width/image.Width,(double)Height/image.Height));int w=Math.Max(1,(int)(image.Width*scale)),h=Math.Max(1,(int)(image.Height*scale));return new Rectangle((Width-w)/2,(Height-h)/2,w,h);}}
  internal float Tolerance{get{var box=ImageBox;return box.Width==0?6:Math.Max(3f,(float)editor.frame.Width/box.Width*7);}}
  internal Point Pixel(Point p){var r=ImageBox;var im=editor.frame;return new Point(Math.Max(0,Math.Min(im.Width-1,(int)((p.X-r.Left)*(double)im.Width/r.Width))),Math.Max(0,Math.Min(im.Height-1,(int)((p.Y-r.Top)*(double)im.Height/r.Height))));}
  internal PointF PixelUnbounded(Point p){var r=ImageBox;var im=editor.frame;return new PointF((p.X-r.Left)*(float)im.Width/r.Width,(p.Y-r.Top)*(float)im.Height/r.Height);}
  internal Point Display(Point p){var r=ImageBox;var im=editor.frame;return new Point(r.Left+(int)Math.Round(p.X*(double)r.Width/im.Width),r.Top+(int)Math.Round(p.Y*(double)r.Height/im.Height));}
  Rectangle Area(Rectangle r){var a=Display(r.Location);var b=Display(new Point(r.Right,r.Bottom));return Rectangle.FromLTRB(a.X,a.Y,b.X,b.Y);}
  PointF Project(PointF p){var r=ImageBox;var im=editor.frame;return new PointF(r.Left+p.X*r.Width/im.Width,r.Top+p.Y*r.Height/im.Height);}
  PointF Corner(RectangleF r,int index,float angle){
   return Project(EditorDocument.RotatePoint(new PointF((index&1)==0?r.Left:r.Right,(index&2)==0?r.Top:r.Bottom),Center(r),angle));
  }
  static RectangleF Dot(PointF p,int d){return new RectangleF(p.X-d/2f,p.Y-d/2f,d,d);}
  PointF? RotationPosition(RectangleF area,float angle){
   var nativeCenter=Center(area);var center=Project(nativeCenter);
   var edge=Project(EditorDocument.RotatePoint(new PointF(nativeCenter.X,area.Top),nativeCenter,angle));
   var ray=Project(EditorDocument.RotatePoint(new PointF(nativeCenter.X,nativeCenter.Y-1),nativeCenter,angle));
   float dx=ray.X-center.X,dy=ray.Y-center.Y,d=(float)Math.Sqrt(dx*dx+dy*dy),gap=FluentTheme.Px(this,40);
   if(d==0)return null;
   var desired=new PointF(edge.X+dx/d*gap,edge.Y+dy/d*gap);
   var bar=editor.shapeBar;
   return PlaceRotation(ClientSize,bar.Visible?bar.Bounds:Rectangle.Empty,desired,center,Enumerable.Range(0,4).Select(i=>Corner(area,i,angle)).ToArray(),FluentTheme.Px(this,32),FluentTheme.Px(this,14));
  }
  internal static PointF? PlaceRotation(Size available,Rectangle toolbar,PointF desired,PointF center,PointF[] corners,int rotationSize,int gripSize){
   float radius=rotationSize/2f;
   var inner=RectangleF.FromLTRB(radius,radius,available.Width-radius,available.Height-radius);
   if(inner.Width<1||inner.Height<1)return null;
   var blocked=toolbar.IsEmpty?RectangleF.Empty:RectangleF.Inflate(toolbar,radius+1,radius+1);
   var clamp=new PointF(Math.Max(inner.Left,Math.Min(inner.Right,desired.X)),Math.Max(inner.Top,Math.Min(inner.Bottom,desired.Y)));
   var excluded=new List<RectangleF>{blocked,Dot(center,rotationSize)};
   // Both hit tests use squares. Their sum of half widths gives the
   // exact exclusion around each grip, including fractional DPI sizes.
   foreach(var p in corners)excluded.Add(Dot(p,rotationSize+gripSize));
   // The closest free point lies on the clamped ray or an obstacle boundary.
   var xs=new List<float>{clamp.X,inner.Left,inner.Right};var ys=new List<float>{clamp.Y,inner.Top,inner.Bottom};
   foreach(var obstacle in excluded){xs.Add(obstacle.Left-1);xs.Add(obstacle.Right);ys.Add(obstacle.Top-1);ys.Add(obstacle.Bottom);}
   PointF? best=null;float score=float.MaxValue;
   foreach(float x in xs)foreach(float y in ys){
    var p=new PointF(x,y);
    if(x<inner.Left||x>inner.Right||y<inner.Top||y>inner.Bottom||excluded.Any(r=>r.Contains(p)))continue;
    float dx0=x-desired.X,dy0=y-desired.Y,s=dx0*dx0+dy0*dy0;if(s<score){score=s;best=p;}
   }
   return best;
  }
  internal bool HitRotation(RectangleF r,float angle,Point client){var p=RotationPosition(r,angle);return p.HasValue&&Dot(p.Value,FluentTheme.Px(this,32)).Contains(client);}
  internal int HitGrip(RectangleF r,float angle,Point client){
   int size=FluentTheme.Px(this,14),best=-1;float distance=float.MaxValue;
   for(int i=0;i<4;i++){
    var grip=Corner(r,i,angle);if(!Dot(grip,size).Contains(client))continue;
    float dx=client.X-grip.X,dy=client.Y-grip.Y,d=dx*dx+dy*dy;if(d<distance){distance=d;best=i;}
   }
   return best;
  }
  void DrawSelection(Graphics g){
   if(editor.selected<0)return;
   var bounds=editor.document.ShapeGeometry(editor.selected);float angle=editor.document.ShapeAngle(editor.selected);
   if(editor.dragging){var start=editor.start;var last=editor.last;bool swap;if(editor.rotateDrag)angle+=editor.RotationDelta();else if(editor.resizeCorner>=0)bounds=editor.ResizeBox(out swap);else bounds.Offset(last.X-start.X,last.Y-start.Y);}
   var r=bounds;using(var border=new Pen(Color.FromArgb(112,112,112)))using(var circle=new SolidBrush(Color.FromArgb(36,36,36)))using(var icon=new Pen(Color.White)){
    g.DrawPolygon(border,new[]{Corner(r,0,angle),Corner(r,1,angle),Corner(r,3,angle),Corner(r,2,angle)});
    for(int i=0;i<4;i++){var handle=Dot(Corner(r,i,angle),FluentTheme.Px(this,9));g.FillEllipse(Brushes.White,handle);g.DrawEllipse(border,handle);}
    var turn=RotationPosition(r,angle);if(!turn.HasValue)return;var p=turn.Value;g.FillEllipse(circle,Dot(p,FluentTheme.Px(this,32)));
    var arc=Dot(p,FluentTheme.Px(this,14));g.DrawArc(icon,arc,65,285);float s=FluentTheme.Px(this,4);
    g.DrawLines(icon,new[]{new PointF(arc.Right-s,arc.Top+s),new PointF(arc.Right,arc.Top+s*2),new PointF(arc.Right+s/2,arc.Top+s)});
   }
  }
  void DrawOcr(Graphics g){
   if(editor.ocrLines.Length==0)return;
   // Standard 11.2609.15.0 dark-theme reference: RGB 80 at 62.5% opacity.
   var tint=editor.darkTheme&&!SystemInformation.HighContrast?Color.FromArgb(160,80,80,80):Color.FromArgb(100,Color.Black);
   using(var shade=new Region(ImageBox))using(var dim=new SolidBrush(tint)){
    foreach(var line in editor.ocrLines){var r=Rectangle.Inflate(Area(line),9,8);using(var path=FluentTheme.Rounded(r,4))shade.Exclude(path);}
    g.FillRegion(dim,shade);
   }
   using(var selection=new SolidBrush(Color.FromArgb(100,Color.MediumPurple)))
    foreach(var word in editor.Selected())g.FillRectangle(selection,Rectangle.Inflate(Area(word.Bounds),2,3));
  }
  protected override void OnPaint(PaintEventArgs e){
   base.OnPaint(e);if(editor.frame==null||ImageBox.IsEmpty)return;var g=e.Graphics;
   var box=ImageBox;
   var a0=editor.start;var b0=editor.last;
   bool transformed=(editor.rotateDrag||editor.resizeCorner>=0)?editor.gestureStart!=editor.gestureLast:a0!=b0;
   if(editor.dragging&&editor.selected>=0&&transformed){
     var delta=new Point(b0.X-a0.X,b0.Y-a0.Y);
     bool swap=false;var resize=editor.resizeCorner>=0&&!editor.rotateDrag?(RectangleF?)editor.ResizeBox(out swap):null;
     editor.document.DrawShapePreview(g,box,editor.selected,editor.rotateDrag?Point.Empty:delta,resize,editor.rotateDrag?editor.RotationDelta():0,swap);
   }else if(box.Size==editor.frame.Size)g.DrawImageUnscaled(editor.frame,box.Location);
   else{g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.DrawImage(editor.frame,box);}
   var state=g.Save();g.SetClip(ImageBox);g.SmoothingMode=SmoothingMode.AntiAlias;
   try{
    if(editor.isOcr)DrawOcr(g);
    var crop=editor.crop;
    if(!crop.IsEmpty){var r=Area(crop);using(var region=new Region(ImageBox))using(var b=new SolidBrush(Color.FromArgb(110,Color.Black))){region.Exclude(r);g.FillRegion(b,region);}using(var p=new Pen(Color.DeepSkyBlue,2))g.DrawRectangle(p,r);}

    if(editor.dragging&&editor.action==ActionMode.Draw&&editor.selected<0){var a=Display(editor.start);var b=Display(editor.last);var type=editor.kind;
     if(IsShape(type)){
      var geometry=Box(a,b);
      var color=editor.shapeFill;
      if(color.A!=0&&(type==EditKind.Rect||type==EditKind.Ellipse))using(var fill=new SolidBrush(color)){if(type==EditKind.Rect)g.FillRectangle(fill,geometry);else g.FillEllipse(fill,geometry);}
      using(var p=new Pen(editor.NewOutline(),Math.Max(1,editor.shapeWidth*ImageBox.Width/editor.frame.Width))){if(type==EditKind.Rect)g.DrawRectangle(p,geometry);else if(type==EditKind.Ellipse)g.DrawEllipse(p,geometry);else g.DrawLine(p,a,b);}
     }
     else if(editor.path.Count>1){var color=type==EditKind.Highlighter?Color.FromArgb(96,editor.marker):editor.ink;using(var p=new Pen(color,Math.Max(2,(type==EditKind.Highlighter?editor.markerWidth:editor.penWidth)*ImageBox.Width/editor.frame.Width))){p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;g.DrawLines(p,editor.path.Select(Display).ToArray());}}
    }
   }finally{g.Restore(state);}
   DrawSelection(g);
  }
  protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)editor.Begin(e.Location);else if(e.Button==MouseButtons.Right)editor.ShowWordMenu(e.Location);}
  protected override void OnMouseMove(MouseEventArgs e){editor.Motion(e.Location);}
  protected override void OnMouseUp(MouseEventArgs e){if(e.Button==MouseButtons.Left)editor.Finish(e.Location);}
  protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)editor.CaptureLost();}
 }
}
