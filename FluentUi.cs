using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Presentation only. All icons are local vector primitives, not extracted assets.
internal sealed class FluentTheme {
 internal readonly Color Bar, Surface, Card, Text, Muted, Stroke, Accent, Hover, Pressed;
 internal readonly bool Dark;
 static Color C(int rgb){return Color.FromArgb(unchecked((int)0xff000000)|rgb);}
 internal FluentTheme(bool dark){Dark=dark;
  Bar=C(dark?0x202020:0xf3f3f3); Surface=C(dark?0x262626:0xf9f9f9); Card=C(dark?0x2b2b2b:0xffffff);
  Text=C(dark?0xf5f5f5:0x202020); Muted=C(dark?0xb5b5b5:0x5e5e5e); Stroke=C(dark?0x383838:0xd8d8d8);
  Accent=C(dark?0xc9a9df:0x69429b); Hover=C(dark?0x323232:0xeaeaea); Pressed=C(dark?0x3b3b3b:0xe0e0e0);
 }
 internal static GraphicsPath Rounded(RectangleF r,float radius){
  var p=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));if(d<=0)return p;
  p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
 }
 internal static int Px(Control c,int units){using(var g=c.CreateGraphics())return (int)Math.Round(g.DpiX*units/96f);}
 internal static void Caption(Form f,bool dark){if(!f.IsHandleCreated)return;int v=dark?1:0;if(Win.DwmSetWindowAttribute(f.Handle,20,ref v,4)!=0)Win.DwmSetWindowAttribute(f.Handle,19,ref v,4);v=ColorTranslator.ToWin32(new FluentTheme(dark).Bar);Win.DwmSetWindowAttribute(f.Handle,35,ref v,4);}
 internal static void Menu(ContextMenuStrip menu,FluentTheme theme){menu.BackColor=theme.Card;menu.ForeColor=theme.Text;menu.Renderer=new FluentRenderer(theme); foreach(ToolStripItem item in menu.Items){item.ForeColor=theme.Text;item.BackColor=theme.Card;}}
}
internal sealed class FluentRenderer:ToolStripProfessionalRenderer {
 internal FluentRenderer(FluentTheme t):base(new FluentColorTable(t)){RoundedEdges=false;}
 sealed class FluentColorTable:ProfessionalColorTable {
  readonly FluentTheme t; internal FluentColorTable(FluentTheme t){this.t=t;UseSystemColors=false;}
  public override Color ToolStripDropDownBackground{get{return t.Card;}} public override Color MenuBorder{get{return t.Stroke;}}
  public override Color MenuItemBorder{get{return t.Stroke;}} public override Color MenuItemSelected{get{return t.Hover;}}
  public override Color ImageMarginGradientBegin{get{return t.Card;}} public override Color ImageMarginGradientMiddle{get{return t.Card;}}
  public override Color ImageMarginGradientEnd{get{return t.Card;}} public override Color SeparatorDark{get{return t.Stroke;}} public override Color SeparatorLight{get{return t.Card;}}
 }
}
internal sealed class FluentOverlayPanel:FlowLayoutPanel {
 FluentTheme theme=new FluentTheme(true);
 internal FluentOverlayPanel(){
  SetStyle(ControlStyles.SupportsTransparentBackColor|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
  BackColor=Color.Transparent;
 }
 internal Color FaceColor(bool highContrast){return highContrast?SystemColors.Window:theme.Card;}
 internal Color DividerColor{get{return SystemInformation.HighContrast?SystemColors.WindowText:theme.Stroke;}}
 internal void ApplyTheme(FluentTheme value){theme=value;Invalidate(true);}
 protected override void OnSystemColorsChanged(EventArgs e){base.OnSystemColorsChanged(e);Invalidate(true);}
 protected override void OnPaintBackground(PaintEventArgs e){
  base.OnPaintBackground(e);
  if(Width<2||Height<2)return;
  var g=e.Graphics;var state=g.Save();
  try{
   bool hc=SystemInformation.HighContrast;float scale=g.DpiX/96f;
   g.SmoothingMode=SmoothingMode.AntiAlias;
   using(var path=FluentTheme.Rounded(new RectangleF(scale/2,scale/2,Width-scale,Height-scale),8*scale))
   using(var fill=new SolidBrush(FaceColor(hc)))
   using(var pen=new Pen(hc?SystemColors.WindowText:theme.Stroke,scale)){
    g.FillPath(fill,path);g.DrawPath(pen,path);
   }
  } finally {g.Restore(state);}
 }
}
internal sealed class FluentButton:Button {
 static readonly FluentTheme DefaultTheme=new FluentTheme(true);
 FluentTheme theme=DefaultTheme;bool over,down,selected,chevron,filled;
 internal FluentButton(string label,string glyph,int width){Text=AccessibleName=label;Glyph=glyph;Width=width;Height=32;Margin=new Padding(0,0,4,0);
  FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;UseMnemonic=false;
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
 }
 internal FluentTheme Theme{get{return theme;}set{theme=value??DefaultTheme;Invalidate();}}
 internal string Glyph{get;set;}
 internal bool WithLabel{get;set;}
 internal bool Selected{get{return selected;}set{selected=value;Invalidate();}}
 internal bool Chevron{get{return chevron;}set{chevron=value;Invalidate();}}
 internal bool Filled{get{return filled;}set{filled=value;Invalidate();}}

 protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();base.OnMouseEnter(e);}
 protected override void OnMouseLeave(EventArgs e){over=false;down=false;Invalidate();base.OnMouseLeave(e);}
 protected override void OnMouseDown(MouseEventArgs e){down=e.Button==MouseButtons.Left;Invalidate();base.OnMouseDown(e);}
 protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
 protected override void OnMouseCaptureChanged(EventArgs e){down=false;Invalidate();base.OnMouseCaptureChanged(e);}
 Color? swatch;
 internal Color? Swatch{get{return swatch;}set{if(swatch!=value){swatch=value;Invalidate();}}}
 internal Color InkStripe {get;set;}
 internal Action<Graphics,Rectangle> OverlayPaint;
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;var t=theme;bool hc=SystemInformation.HighContrast;
  Color normal=hc?SystemColors.HighlightText:t.Text, text=Enabled?normal:hc?SystemColors.GrayText:t.Muted;
  var panel=Parent as FluentOverlayPanel;
  g.Clear(panel!=null?panel.FaceColor(hc):Parent==null?t.Bar:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;float s=g.DpiX/96f;
  using(var p=FluentTheme.Rounded(new RectangleF(.5f,.5f,Width-1,Height-1),5*s)){
   if(filled||selected||over||down||hc){Color b=hc?SystemColors.Highlight:down?t.Pressed:over?t.Hover:t.Card;using(var brush=new SolidBrush(b))g.FillPath(brush,p);}
   if(Focused&&ShowFocusCues||selected){using(var pen=new Pen(Focused&&ShowFocusCues?text:t.Stroke,Focused&&ShowFocusCues?1.5f*s:s))g.DrawPath(pen,p);}
  }
  if(!InkStripe.IsEmpty){
   using(var stripe=FluentTheme.Rounded(new RectangleF(Width/2f-10*s,Height-8*s,20*s,3*s),1.5f*s))
   using(var brush=new SolidBrush(InkStripe))using(var edge=new Pen(Color.FromArgb(115,t.Text),s)){
    g.FillPath(brush,stripe);g.DrawPath(edge,stripe);
   }
  }
  if(selected&&!hc)using(var p=FluentTheme.Rounded(new RectangleF(Width/2f-8*s,Height-3*s,16*s,2*s),s))using(var b=new SolidBrush(t.Accent))g.FillPath(b,p);
  if(swatch.HasValue){
   var color=swatch.Value;float x=18*s,y=Height/2f;
   using(var rim=new Pen(text,s)){
    g.DrawEllipse(rim,x-7*s,y-7*s,14*s,14*s);
    if(color.A==0)g.DrawLine(rim,x-5*s,y+5*s,x+5*s,y-5*s);
    else using(var brush=new SolidBrush(Enabled?color:Color.FromArgb(color.A/2,color)))g.FillEllipse(brush,x-5*s,y-5*s,10*s,10*s);
   }
   var label=Rectangle.FromLTRB((int)(34*s),0,Width-(int)(22*s),Height);
   TextRenderer.DrawText(g,Text,Font,label,text,TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
   if(chevron)Glyphs.Draw(g,"chevron",Width-14*s,y,s,text);
  }else if(String.IsNullOrEmpty(Glyph)||WithLabel){
   var r=ClientRectangle;if(!String.IsNullOrEmpty(Glyph)){r.X=(int)(29*s);r.Width-=(int)(33*s);}
   string label=WithLabel&&Glyph=="plus"&&Text.StartsWith("＋ ",StringComparison.Ordinal)?Text.Substring(2):Text;
   TextRenderer.DrawText(g,label,Font,r,text,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|(WithLabel?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
  }
  if(!String.IsNullOrEmpty(Glyph)){
   float x=WithLabel?18*s:Width/2f-(chevron?6*s:0);Glyphs.Draw(g,Glyph,x,Height/2f,s,Glyph=="plus"&&Enabled&&!hc?t.Accent:text);
   if(chevron)Glyphs.Draw(g,"chevron",Width/2f+13*s,Height/2f,s,Enabled&&!hc?t.Muted:text);
  }
  if(OverlayPaint!=null)OverlayPaint(g,ClientRectangle);
 }
}
internal static class Glyphs {
 internal static void Draw(Graphics g,string icon,float x,float y,float scale,Color color){
  var state=g.Save();try{g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
  using(var p=new Pen(color,1.15f)){p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
   Action<float,float,float,float> line=(a,b,c,d)=>g.DrawLine(p,a,b,c,d);
   switch(icon){
    case "plus":line(-6,0,6,0);line(0,-6,0,6);break;
    case "back":line(-7,0,7,0);line(-7,0,-1,-6);line(-7,0,-1,6);break;
    case "chevron":g.DrawLines(p,new[]{new Point(-3,-1),new Point(0,2),new Point(3,-1)});break;
    case "camera":g.DrawRectangle(p,-7,-5,14,11);g.DrawEllipse(p,-3,-3,6,6);line(-3,-7,3,-7);break;
    case "close":line(-5,-5,5,5);line(5,-5,-5,5);break;
    case "rect":g.DrawRectangle(p,-7,-6,13,11);line(6,7,6,3);line(4,5,8,5);break;
    case "window":g.DrawRectangle(p,-7,-6,14,12);line(-7,-3,7,-3);break;
    case "full":foreach(int a in new[]{-1,1})foreach(int b in new[]{-1,1}){line(a*7,b*7,a*3,b*7);line(a*7,b*7,a*7,b*3);}break;
    case "lasso":g.DrawBezier(p,-3,6,-14,0,1,-11,7,-3);g.DrawBezier(p,7,-3,12,4,3,7,-1,3);line(-1,3,2,7);break;
    case "delay":case "no-delay":g.DrawEllipse(p,-6,-5,12,12);line(-2,-8,2,-8);line(0,-8,0,-5);line(0,-2,0,1);line(0,1,3,2);if(icon=="no-delay")line(-7,-7,7,7);break;
    case "more":using(var b=new SolidBrush(color))for(int i=-1;i<=1;i++)g.FillEllipse(b,5*i-1,-1,2,2);break;
    case "copy":g.DrawRectangle(p,-2,-3,8,10);line(-5,4,-5,-6);line(-5,-6,3,-6);break;
    case "table":g.DrawRectangle(p,-7,-6,14,12);line(-7,-2,7,-2);line(-7,2,7,2);line(-2,-6,-2,6);line(2,-6,2,6);break;

    case "rectangle":g.DrawRectangle(p,-7,-6,14,12);break;
    case "ellipse":g.DrawEllipse(p,-7,-6,14,12);break;
    case "emoji":g.DrawEllipse(p,-7,-7,14,14);g.DrawArc(p,-4,-2,8,6,15,150);line(-2,-3,-2,-2);line(2,-3,2,-2);break;
    case "line":line(-6,-6,6,6);break;
    case "arrow":line(6,6,-6,-6);line(-6,-6,0,-6);line(-6,-6,-6,0);break;
    case "paint":g.DrawArc(p,-7,-7,14,14,35,288);g.DrawEllipse(p,-4,-4,1,1);g.DrawEllipse(p,0,-5,1,1);g.DrawEllipse(p,3,-3,1,1);line(2,6,6,0);break;
    case "share":g.DrawLines(p,new[]{new Point(5,3),new Point(5,7),new Point(-7,7),new Point(-7,-4),new Point(-4,-4)});g.DrawLines(p,new[]{new Point(-4,3),new Point(-4,0),new Point(-1,-3),new Point(2,-3),new Point(2,-7),new Point(7,-2),new Point(2,2),new Point(2,-1)});break;
    case "folder":g.DrawLines(p,new[]{new Point(-7,6),new Point(-7,-6),new Point(-2,-6),new Point(0,-3),new Point(7,-3),new Point(7,6),new Point(-7,6)});break;
    case "gear":g.DrawEllipse(p,-5,-5,10,10);g.DrawEllipse(p,-2,-2,4,4);for(int i=0;i<8;i++){double a=i*Math.PI/4;float dx=(float)Math.Cos(a),dy=(float)Math.Sin(a);line(5*dx,5*dy,7*dx,7*dy);}break;
    case "save":g.DrawLines(p,new[]{new Point(-6,-7),new Point(3,-7),new Point(7,-3),new Point(7,7),new Point(-6,7),new Point(-6,-7)});g.DrawRectangle(p,-3,1,7,6);line(-2,-7,-2,-3);line(-2,-3,3,-3);break;
    case "text":foreach(int a in new[]{-1,1})foreach(int b in new[]{-1,1}){line(a*7,b*6,a*4,b*6);line(a*7,b*6,a*7,b*3);}line(-4,-2,4,-2);line(-4,1,4,1);line(-2,4,2,4);break;
    case "pen":case "highlight":case "style":g.DrawPolygon(p,new[]{new Point(-6,6),new Point(-5,1),new Point(4,-7),new Point(7,-4),new Point(-2,5)});line(1,-4,4,-1);if(icon!="pen")line(-7,8,2,8);break;
    case "erase":g.DrawPolygon(p,new[]{new Point(-7,1),new Point(1,-7),new Point(7,-1),new Point(-1,7)});line(-4,-2,2,4);line(-1,7,7,7);break;
    case "shapes":g.DrawRectangle(p,-7,-6,8,8);g.DrawEllipse(p,-1,-1,8,8);break;
    case "crop":g.DrawLines(p,new[]{new Point(-4,-8),new Point(-4,4),new Point(8,4)});g.DrawLines(p,new[]{new Point(-8,-4),new Point(4,-4),new Point(4,8)});break;
    case "check":g.DrawLines(p,new[]{new Point(-6,0),new Point(-2,4),new Point(6,-5)});break;
    case "undo":case "redo":if(icon=="redo")g.ScaleTransform(-1,1);g.DrawBezier(p,-6,-2,6,-8,11,6,0,6);line(-6,-2,-3,-7);line(-6,-2,-1,0);break;
   }
  }}finally{g.Restore(state);}
 }
}
