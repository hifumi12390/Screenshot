using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Draw the installed Windows color font into a software WIC bitmap. The bounded
// cache contains only managed pixel arrays, never GPU surfaces or native handles.
internal static class EmojiGlyphs {
    internal static readonly string[] Names={"赤いハート","星","赤い疑問符","チェック マーク","バツ","火","親指を立てる","親指を下げる","拍手","ばんざい","目","100 点","やや笑顔","少し不愉快な顔","口が開いた顔","目がハートになっている笑顔","嬉し泣きの顔","大声で泣いている顔"};
    static readonly string[] Text={"\u2764\uFE0F","\u2B50","\u2753","\u2705","\u274C","\U0001F525","\U0001F44D","\U0001F44E","\U0001F44F","\U0001F64C","\U0001F440","\U0001F4AF","\U0001F642","\U0001F641","\U0001F62E","\U0001F60D","\U0001F602","\U0001F62D"};
    const int Side=112;
    static readonly byte[][] Pixels=new byte[Text.Length][];
    static readonly Rectangle[] InkBounds=new Rectangle[Text.Length];
    static readonly Guid WicClass=new Guid("CACAF262-9370-4615-A13B-9F5539DA4C0A"), WicId=new Guid("EC5EC8A9-C395-4314-9C77-54D7A935FF70"), Pbgra=new Guid("6FDDC324-4E03-4BFE-B185-3D77768DC910"), D2DId=new Guid("06152247-6F50-465A-9245-118BFD3B6007"), WriteId=new Guid("B859EE5A-D838-4B5B-A2E8-1ADC7D93DB48");

    [StructLayout(LayoutKind.Sequential)] struct Props {internal int Kind,Format,Alpha;internal float X,Y;internal int Usage,Level;}
    [StructLayout(LayoutKind.Sequential)] struct ColorF {internal float R,G,B,A;}
    [StructLayout(LayoutKind.Sequential)] struct RectF {internal float L,T,R,B;}
    [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid cls,IntPtr outer,int context,ref Guid iid,out IntPtr result);
    [DllImport("d2d1.dll")] static extern int D2D1CreateFactory(int kind,ref Guid iid,IntPtr options,out IntPtr result);
    [DllImport("dwrite.dll")] static extern int DWriteCreateFactory(int kind,ref Guid iid,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BitmapCreate(IntPtr self,int w,int h,ref Guid format,int cache,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int TargetCreate(IntPtr self,IntPtr bitmap,ref Props props,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall,CharSet=CharSet.Unicode)] delegate int FormatCreate(IntPtr self,string name,IntPtr collection,int weight,int style,int stretch,float size,string locale,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int BrushCreate(IntPtr self,ref ColorF fg,IntPtr props,out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Begin(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Clear(IntPtr self,ref ColorF background);
    [UnmanagedFunctionPointer(CallingConvention.StdCall,CharSet=CharSet.Unicode)] delegate void DrawText(IntPtr self,string text,int length,IntPtr format,ref RectF rect,IntPtr brush,int opts,int measuring);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int End(IntPtr self,IntPtr tag1,IntPtr tag2);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CopyPixels(IntPtr self,IntPtr rect,int stride,int length,[Out] byte[] bytes);

    static T Slot<T>(IntPtr p,int index) where T:class {return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(p),index*IntPtr.Size),typeof(T));}
    static void Check(int hr){Marshal.ThrowExceptionForHR(hr);}
    static byte[] Raster(string glyph,out Rectangle bounds){
        IntPtr wic=IntPtr.Zero,bitmap=IntPtr.Zero,factory=IntPtr.Zero,target=IntPtr.Zero,write=IntPtr.Zero,format=IntPtr.Zero,brush=IntPtr.Zero;
        var buffer=new byte[Side*Side*4];
        try {
            var cls=WicClass;var iid=WicId;Check(CoCreateInstance(ref cls,IntPtr.Zero,1,ref iid,out wic));
            var pixel=Pbgra;Check(Slot<BitmapCreate>(wic,17)(wic,Side,Side,ref pixel,2,out bitmap)); // IWICImagingFactory::CreateBitmap
            iid=D2DId;Check(D2D1CreateFactory(0,ref iid,IntPtr.Zero,out factory));
            var props=new Props{Kind=1,Format=87,Alpha=1,X=96,Y=96}; // software BGRA, premultiplied
            Check(Slot<TargetCreate>(factory,13)(factory,bitmap,ref props,out target));
            iid=WriteId;Check(DWriteCreateFactory(0,ref iid,out write));
            Check(Slot<FormatCreate>(write,15)(write,"Segoe UI Emoji",IntPtr.Zero,400,0,5,80,"ja-JP",out format));
            var white=new ColorF{R=1,G=1,B=1,A=1};Check(Slot<BrushCreate>(target,8)(target,ref white,IntPtr.Zero,out brush));
            var transparent=new ColorF();var rect=new RectF{L=8,T=0,R=Side,B=Side};
            Slot<Begin>(target,48)(target);Slot<Clear>(target,47)(target,ref transparent);
            Slot<DrawText>(target,27)(target,glyph,glyph.Length,format,ref rect,brush,4,0); // ENABLE_COLOR_FONT
            Check(Slot<End>(target,49)(target,IntPtr.Zero,IntPtr.Zero));
            Check(Slot<CopyPixels>(bitmap,7)(bitmap,IntPtr.Zero,Side*4,buffer.Length,buffer));
        } finally {foreach(var obj in new[]{brush,format,write,target,factory,bitmap,wic})if(obj!=IntPtr.Zero)Marshal.Release(obj);}
        int x0=Side,y0=Side,x1=0,y1=0;
        for(int y=0;y<Side;y++)for(int x=0;x<Side;x++)if(buffer[(y*Side+x)*4+3]!=0){x0=Math.Min(x,x0);y0=Math.Min(y,y0);x1=Math.Max(x+1,x1);y1=Math.Max(y+1,y1);}
        if(x1<=x0||y1<=y0)throw new InvalidOperationException("Windows の絵文字を描画できません。");
        bounds=Rectangle.FromLTRB(x0,y0,x1,y1);return buffer;
    }
    internal static void Prepare(int glyph){lock(Pixels){if(Pixels[glyph]==null)Pixels[glyph]=Raster(Text[glyph],out InkBounds[glyph]);}}
    internal static void Draw(Graphics g,int glyph,RectangleF rect){
        Prepare(glyph);var src=InkBounds[glyph];float factor=Math.Min(rect.Width/src.Width,rect.Height/src.Height);
        var dest=new RectangleF(rect.X+(rect.Width-src.Width*factor)/2,rect.Y+(rect.Height-src.Height*factor)/2,src.Width*factor,src.Height*factor);
        // The temporary Bitmap borrows pinned, immutable bytes for this paint only.
        var pin=GCHandle.Alloc(Pixels[glyph],GCHandleType.Pinned);
        try {using(var image=new Bitmap(Side,Side,Side*4,PixelFormat.Format32bppPArgb,pin.AddrOfPinnedObject()))g.DrawImage(image,dest,src,GraphicsUnit.Pixel);}
        finally {pin.Free();}
    }
}
