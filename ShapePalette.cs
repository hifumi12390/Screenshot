using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class ShapePalette : Panel {
    static readonly string[] Names={"透明","ブラック","ホワイト","シルバー","グレー","濃い灰色","マゼンタ","赤","レッド オレンジ","オレンジ","ゴールド","黄","芝生の緑","グリーン","濃い緑","ティール","ブルー","インディゴ","バイオレット","紫","ベージュ","濃い黄色","ブラウン","濃い茶","パステル ピンク","パステル オレンジ","パステル イエロー","パステル グリーン","パステル ブルー","パステル パープル"};
    static readonly int[] Rgb={0,0x000000,0xffffff,0xd1d3d4,0xa7a9ac,0x808285,0xb31564,0xe61b1b,0xff5500,0xffaa00,0xffce00,0xffe600,0xa2e61b,0x26e600,0x008055,0x00aacc,0x004de6,0x3d00b8,0x6600cc,0x600080,0xf7d7c4,0xbb9167,0x8e562e,0x613d30,0xff80ff,0xffc680,0xffff80,0x80ff9e,0x80d6ff,0xbcb3ff};
    internal static Color Red {get{return Solid(Rgb[7]);}}
    static Color Solid(int rgb){return Color.FromArgb(unchecked((int)0xff000000)|rgb);}
    readonly FluentButton[] swatches, presets=new FluentButton[5];
    readonly int[] colors, sizes;
    readonly bool marker, shape;
    readonly TrackBar opacity, width;
    readonly Label hex, widthText, alphaText;
    readonly Panel sample;
    readonly Action<Color?,float?> edit;
    Color current;
    bool synchronizing;

    internal ShapePalette(bool outline,Action<Color?,float?> edit,EditKind? ink=null){
        this.edit=edit;marker=ink==EditKind.Highlighter;shape=!ink.HasValue;
        int[] order=shape?null:marker?new[]{-2,11,12,13,15,24,25,26,27,28,29,9,7,16,18}:new[]{-1,8,10,13,15,16,18,24,1,3,2,26,27,28,29};
        colors=new int[shape?Rgb.Length:order.Length];
        swatches=new FluentButton[colors.Length+1];
        sizes=marker?new[]{8,12,18,24,32}:new[]{1,2,4,8,12};
        Width=320;
        hex=Caption("色",10);
        for(int i=0;i<swatches.Length;i++){
            int index=i, key=i==colors.Length?-3:shape?i:order[i];
            if(key!=-3)colors[i]=key==-1?0xdc143c:key==-2?0xffd700:Rgb[key];
            string name=key==-3?"その他の色":key==-1?"クリムゾン":key==-2?"金色":Names[key];
            var b=new FluentButton("","",36){AccessibleName=name,Bounds=new Rectangle(16+i%8*36,34+i/8*36,36,36)};
            b.OverlayPaint=(g,r)=>PaintColor(g,b,index);
            if(key==-3)b.Click+=(s,e)=>CustomColor();
            else b.Click+=(s,e)=>Choose(index==0&&shape?Color.Empty:Solid(colors[index]));
            Controls.Add(swatches[i]=b);
        }
        int top=shape?186:114;
        if(shape){
            alphaText=Caption("不透明度",top);
            opacity=Slider("不透明度",top+23,100,()=>{if(current.A!=0)Choose(Color.FromArgb(opacity.Value*255/100,current),true);});
            top+=61;
        }
        if(outline){
            widthText=Caption(shape?"線の幅":"太さ",top);
            for(int i=0;i<sizes.Length;i++){
                int n=sizes[i];
                var b=new FluentButton("","",54){AccessibleName=n+" px",Bounds=new Rectangle(16+i*58,top+25,54,32)};
                b.OverlayPaint=(g,r)=>{
                    using(var p=new Pen(b.Theme.Text,marker?n/2f:n)){
                        p.StartCap=p.EndCap=LineCap.Round;g.DrawLine(p,13,r.Height/2,r.Width-13,r.Height/2);
                    }
                };
                b.Click+=(s,e)=>{width.Value=n;edit(null,n);};
                Controls.Add(presets[i]=b);
            }
            width=Slider(shape?"線の幅":"太さ",top+63,shape?20:64,()=>edit(null,width.Value));
            top+=99;
        }
        sample=new Panel{Bounds=new Rectangle(16,top,288,outline&&!shape?72:46)};
        sample.Paint+=PaintSample;Controls.Add(sample);Height=sample.Bottom+14;
    }
    void PaintColor(Graphics g,FluentButton b,int index){
        var dot=new Rectangle(6,6,23,23);
        if(index==colors.Length){
            using(var p=new Pen(Color.Red,3)){
                int[] rainbow={0xff6060,0xffcf40,0x6bd884,0x43bfff,0x9a80ff,0xfa7bd1};
                for(int i=0;i<6;i++){p.Color=Solid(rainbow[i]);g.DrawArc(p,dot,i*60,61);}
                p.Color=b.Theme.Text;p.Width=1.5f;g.DrawLine(p,12,18,24,18);g.DrawLine(p,18,12,18,24);
            }
        }else if(shape&&index==0){
            using(var p=new Pen(b.Enabled?b.Theme.Text:b.Theme.Muted,1.5f)){g.DrawEllipse(p,dot);g.DrawLine(p,10,25,25,10);}
        }else{
            using(var brush=new SolidBrush(Solid(colors[index])))g.FillEllipse(brush,dot);
            using(var p=new Pen(Color.FromArgb(90,b.Theme.Text)))g.DrawEllipse(p,dot);
        }
        if(b.Selected)using(var p=new Pen(b.Theme.Text,1.7f))g.DrawEllipse(p,3,3,29,29);
    }
    void CustomColor(){
        var menu=Parent as ContextMenuStrip;
        var owner=menu==null||menu.SourceControl==null?null:menu.SourceControl.FindForm();
        if(menu!=null)menu.Close();
        using(var picker=new ColorDialog{Color=current.A==0?Color.White:Solid(current.ToArgb()&0xffffff),FullOpen=true}){
            if(picker.ShowDialog(owner)==DialogResult.OK)Choose(picker.Color);
        }
    }
    void Choose(Color color,bool changeAlpha=false){
        if(shape&&!changeAlpha&&color.A!=0&&current.A!=0)color=Color.FromArgb(current.A,color);
        edit(color,null);UpdateState(color,width==null?1:width.Value,swatches[0].Enabled);
    }
    Label Caption(string text,int y){
        Controls.Add(new Label{Text=text,Bounds=new Rectangle(16,y,135,22),TextAlign=ContentAlignment.MiddleLeft});
        var value=new Label{Bounds=new Rectangle(152,y,150,22),TextAlign=ContentAlignment.MiddleRight};Controls.Add(value);return value;
    }
    TrackBar Slider(string name,int top,int max,Action commit){
        var bar=new TrackBar{AccessibleName=name,AutoSize=false,Bounds=new Rectangle(10,top,300,32),Minimum=1,Maximum=max,TickStyle=TickStyle.None};
        // Update the preview continuously, but keep each drag a single Undo / disk write.
        bool pending=false;
        Action finish=()=>{if(pending&&!synchronizing){pending=false;commit();}};
        bar.ValueChanged+=(s,e)=>{if(!synchronizing)RefreshSample();};
        bar.Scroll+=(s,e)=>{if(!synchronizing){pending=true;if(!bar.Capture&&Control.MouseButtons==MouseButtons.None)finish();}};
        bar.MouseUp+=(s,e)=>finish();bar.MouseCaptureChanged+=(s,e)=>{if(!bar.Capture)finish();};
        bar.KeyUp+=(s,e)=>finish();bar.LostFocus+=(s,e)=>finish();
        Controls.Add(bar);return bar;
    }
    void RefreshSample(){
        if(shape)alphaText.Text=current.A==0?"0 %":opacity.Value+" %";
        if(width!=null){
            widthText.Text=width.Value+" px";
            for(int i=0;i<sizes.Length;i++){presets[i].Enabled=width.Enabled;presets[i].Selected=width.Enabled&&sizes[i]==width.Value;}
        }
        sample.Invalidate();
    }
    void PaintSample(object sender,PaintEventArgs e){
        var g=e.Graphics;int w=sample.Width,h=sample.Height;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var clip=FluentTheme.Rounded(new RectangleF(0,0,w,h),6)){
            g.SetClip(clip);g.FillRectangle(Brushes.WhiteSmoke,0,0,w,h);g.FillRectangle(Brushes.Black,0,0,w/2,h);
        }
        if(current.A==0)return;
        Color color=Color.FromArgb(marker?96:shape?opacity.Value*255/100:255,current);
        if(width==null){using(var brush=new SolidBrush(color))g.FillRectangle(brush,14,9,w-28,h-18);return;}
        using(var p=new Pen(color,width.Value)){
            p.StartCap=p.EndCap=LineCap.Round;int y=h/2,dy=Math.Min(25,h-width.Value);
            g.DrawBezier(p,38,y,w/3,y-dy,w*2/3,y+dy,w-38,y);
        }
    }
    internal void UpdateState(Color color,float size,bool transparency){
        synchronizing=true;
        try{
            current=color;int rgb=color.ToArgb()&0xffffff;
            hex.Text=color.A==0?"透明":"#"+rgb.ToString("X6");
            if(shape){
                swatches[0].Enabled=transparency;opacity.Enabled=color.A!=0;
                opacity.Value=color.A==0?100:Math.Max(1,(int)Math.Round(color.A*100.0/255));
            }
            if(width!=null){width.Value=Math.Max(1,Math.Min(width.Maximum,(int)Math.Round(size)));width.Enabled=color.A!=0;}
            int selected=color.A==0?0:Array.IndexOf(colors,rgb,shape?1:0);
            for(int i=0;i<swatches.Length;i++)swatches[i].Selected=i==(selected<0?colors.Length:selected);
        }finally{synchronizing=false;}
        RefreshSample();
    }
    internal void ApplyTheme(FluentTheme theme){
        BackColor=theme.Card;ForeColor=theme.Text;
        foreach(Control c in Controls){c.BackColor=theme.Card;c.ForeColor=theme.Text;var b=c as FluentButton;if(b!=null)b.Theme=theme;}
    }
}
