using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class PaddleOcr {
    const int TimeoutMs = 45000, MaxOutput = 10*1024*1024;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false,true);
    static int active;
    internal static bool CanUse(Bitmap image,string appRoot){
        // Keep the proven Windows tiled engine for large desktop captures until
        // PP tile seams preserve text and word boundaries on that corpus.
        if(Math.Max(image.Width,image.Height)>2560||(long)image.Width*image.Height>4200000)return false;
        try{
            var flags=File.GetAttributes(Path.Combine(appRoot,"ocr-runtime"));
            if((flags&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)
                throw new IOException("OCR ランタイムのフォルダーが不正です。");
            return true;
        }catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}
    }
    static string RegularFile(string directory,string relative){
        for(var path=Path.Combine(directory,relative);path!=null;path=Path.GetDirectoryName(path)){
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("OCR runtime cannot use linked files.");
        }
        return Path.Combine(directory,relative);
    }
    internal static OcrWord[] Read(Bitmap image,string appRoot){
        if(Interlocked.CompareExchange(ref active,1,0)!=0)throw new InvalidOperationException("別の OCR を実行しています。");
        try{return ReadCore(image,appRoot);}finally{Interlocked.Exchange(ref active,0);}
    }
    static OcrWord[] ReadCore(Bitmap image,string appRoot){
        if(image==null)throw new ArgumentNullException("image");
        int width=image.Width,height=image.Height;
        if(Math.Max(width,height)>16384||(long)width*height>40000000)throw new ArgumentException("画像が OCR の上限を超えています。");
        var root=Path.GetFullPath(appRoot);
        var worker=RegularFile(root,"pp_ocr_worker.py");
        var runtime=Path.Combine(root,"ocr-runtime");
        var python=RegularFile(runtime,@"python.exe");
        RegularFile(runtime,@"models\ch_PP-OCRv5_det_mobile.onnx");
        RegularFile(runtime,@"models\ch_PP-OCRv5_rec_mobile.onnx");
        using(var png=new MemoryStream()){
            image.Save(png,ImageFormat.Png);png.Position=0;
            var start=new ProcessStartInfo{FileName=python,Arguments="-I -B \""+worker+"\" \""+Path.Combine(runtime,"models")+"\"",WorkingDirectory=runtime,
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Utf8};
            using(var process=Process.Start(start)){
                if(process==null)throw new InvalidOperationException("PP-OCRv5 を起動できません。");
                var output=Task.Run(()=>ReadOutput(process.StandardOutput));
                var error=Task.Run(()=>process.StandardError.BaseStream.CopyTo(Stream.Null));
                var input=Task.Run(()=>{using(var pipe=process.StandardInput.BaseStream)png.CopyTo(pipe);});
                try {
                    if(!process.WaitForExit(TimeoutMs))throw new TimeoutException("PP-OCRv5 が制限時間内に完了しませんでした。");
                    if(process.ExitCode!=0)throw new InvalidOperationException("PP-OCRv5 を実行できません。OCRランタイムとモデルを確認してください。");
                    if(!Task.WaitAll(new Task[]{input,output,error},5000))throw new TimeoutException("PP-OCRv5 の画像転送が完了しませんでした。");
                    return Parse(output.Result,width,height);
                } finally {
                    if(!process.HasExited){try{process.Kill();}catch(InvalidOperationException){}process.WaitForExit(3000);}
                    try{Task.WaitAll(new Task[]{input,output,error},3000);}catch(AggregateException){}
                }
            }
        }
    }
    static string ReadOutput(TextReader reader){
        char[] chunk=new char[4096];var text=new StringBuilder();int n;bool overflow=false;
        while((n=reader.Read(chunk,0,chunk.Length))!=0){
            if(text.Length+n>MaxOutput)overflow=true;
            if(!overflow)text.Append(chunk,0,n);
        }
        if(overflow)throw new InvalidDataException("OCR output exceeded bounds.");
        return text.ToString();
    }
    static OcrWord[] Parse(string data,int width,int height){
        var words=new List<OcrWord>();int last=-1,total=0;
        using(var lines=new StringReader(data)){
            if(lines.ReadLine()!="SCREENSHOT-PP-OCR-2")throw new InvalidDataException("Unrecognized OCR output.");
            string row;
            while((row=lines.ReadLine())!=null){
                if(row=="END"){if(lines.ReadLine()==null)return words.ToArray();break;}
                string[] f=row.Split('\t');if(f.Length!=7||words.Count>=100000||(f[5]!="0"&&f[5]!="1"))break;
                var v=new int[5];
                for(int i=0;i<v.Length;i++)if(!int.TryParse(f[i],NumberStyles.None,CultureInfo.InvariantCulture,out v[i]))throw new InvalidDataException("Invalid OCR coordinates.");
                if(v[0]<last||v[0]>last+1||v[1]>=v[3]||v[2]>=v[4]||v[3]>width||v[4]>height)break;
                var text=Utf8.GetString(Convert.FromBase64String(f[6]));
                total+=text.Length;
                if(total>1000000||String.IsNullOrWhiteSpace(text)||text.IndexOfAny(new[]{'\r','\n','\0','\t'})>=0)break;
                words.Add(new OcrWord(text,Rectangle.FromLTRB(v[1],v[2],v[3],v[4]),v[0],f[5]=="1"));last=v[0];
            }
        }
        throw new InvalidDataException("Invalid OCR output.");
    }
}
