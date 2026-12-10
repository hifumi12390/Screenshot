using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class ShapePalette : Panel {
    static readonly string[] Names={"透明","ブラック","ホワイト","シルバー","グレー","濃い灰色","マゼンタ","赤","レッド オレンジ","オレンジ","ゴールド","黄","芝生の緑","グリーン","濃い緑","ティール","ブルー","インディゴ","バイオレット","紫","ベージュ","濃い黄色","ブラウン","濃い茶","パステル ピンク","パステル オレンジ","パステル イエロー","パステル グリーン","パステル ブルー","パステル パープル"};
    static readonly int[] Rgb={0,0x000000,0xffffff,0xd1d3d4,0xa7a9ac,0x808285,0xb31564,0xe61b1b,0xff5500,0xffaa00,0xffce00,0xffe600,0xa2e61b,0x26e600,0x008055,0x00aacc,0x004de6,0x3d00b8,0x6600cc,0x600080,0xf7d7c4,0xbb9167,0x8e562e,0x613d30,0xff80ff,0xffc680,0xffff80,0x80ff9e,0x80d6ff,0xbcb3ff};
    readonly FluentButton[] swatches=new FluentButton[Names.Length];
    internal static Color Red {get{return Color.FromArgb(unchecked((int)0xff000000)|Rgb[7]);}}
    readonly TrackBar opacity, width;
    readonly Panel sample;
    readonly Action<Color?,float?> edit;
    Color current;
    bool synchronizing;
    internal ShapePalette(bool outline,Action<Color?,float?> edit){
        this.edit=edit; Size=new Size(312,outline?493:352);
        AddCaption("色",12);
        for(int i=0;i<swatches.Length;i++){
            int index=i;
            var swatch=new FluentButton("","",40){Bounds=new Rectangle(16+(i%6)*48,39+(i/6)*48,40,40),AccessibleName=Names[i]};
            swatch.OverlayPaint=(g,r)=>{
                var dot=Rectangle.Inflate(r,-4,-4);
                if(index==0)using(var p=new Pen(swatch.Theme.Text,2)){g.DrawEllipse(p,dot);g.DrawLine(p,dot.Left+4,dot.Bottom-4,dot.Right-4,dot.Top+4);}
                else using(var brush=new SolidBrush(Color.FromArgb(unchecked((int)0xff000000)|Rgb[index])))g.FillEllipse(brush,dot);
            };
            swatch.Click+=(s,e)=>{int alpha=current.A==0?255:opacity.Value*255/100;var color=index==0?Color.Empty:Color.FromArgb((alpha<<24)|Rgb[index]);edit(color,null);UpdateState(color,width==null?1:width.Value,swatches[0].Enabled);};
            Controls.Add(swatches[i]=swatch);
        }
        AddCaption("不透明度",288);
        opacity=Slider("不透明度",314,1,100);opacity.Value=100;
        opacity.Scroll+=(s,e)=>{if(!synchronizing&&sample!=null)sample.Invalidate();};
        CommitSlider(opacity,()=>{if(current.A==0)return;current=Color.FromArgb(opacity.Value*255/100,current);edit(current,null);});
        if(outline){
            AddCaption("線の幅",359);
            sample=new Panel{Bounds=new Rectangle(16,387,280,53)};
            sample.Paint+=(s,e)=>{e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var p=new Pen(current,width.Value)){p.StartCap=p.EndCap=LineCap.Round;e.Graphics.DrawBezier(p,18,29,118,-10,199,67,260,19);}};
            Controls.Add(sample);
            width=Slider("線の幅",447,1,20);width.Value=4;
            width.Scroll+=(s,e)=>sample.Invalidate();
            CommitSlider(width,()=>edit(null,width.Value));
        }
    }
    void AddCaption(string text,int top){Controls.Add(new Label{Text=text,Bounds=new Rectangle(16,top,280,22)});}
    TrackBar Slider(string name,int top,int min,int max){var bar=new TrackBar{AccessibleName=name,Bounds=new Rectangle(12,top,286,34),AutoSize=false,Minimum=min,Maximum=max,TickStyle=TickStyle.None};Controls.Add(bar);return bar;}
    void CommitSlider(TrackBar bar,Action commit){bar.MouseUp+=(s,e)=>{if(!synchronizing)commit();};bar.KeyUp+=(s,e)=>{if(!synchronizing&&(e.KeyCode==Keys.Left||e.KeyCode==Keys.Right||e.KeyCode==Keys.Up||e.KeyCode==Keys.Down||e.KeyCode==Keys.PageUp||e.KeyCode==Keys.PageDown||e.KeyCode==Keys.Home||e.KeyCode==Keys.End))commit();};}
    internal void UpdateState(Color color,float size,bool transparency){
        synchronizing=true;
        try{
            current=color;swatches[0].Enabled=transparency;opacity.Enabled=color.A!=0;
            opacity.Value=color.A==0?100:Math.Max(1,(int)Math.Round(color.A*100.0/255));
            if(width!=null){width.Value=Math.Max(width.Minimum,Math.Min(width.Maximum,(int)Math.Round(size)));width.Enabled=color.A!=0;sample.Invalidate();}
            for(int i=0;i<swatches.Length;i++)swatches[i].Selected=i==0?color.A==0:color.A!=0&&(color.ToArgb()&0xffffff)==Rgb[i];
        }finally{synchronizing=false;}
    }
    internal void ApplyTheme(FluentTheme theme){BackColor=theme.Card;ForeColor=theme.Text;foreach(Control c in Controls){c.BackColor=theme.Card;c.ForeColor=theme.Text;}foreach(var b in swatches)b.Theme=theme;}
}
