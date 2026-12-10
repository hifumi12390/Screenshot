using System;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class OcrTests
{
    private static void Need(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static Bitmap Sample(string family, string first, string second)
    {
        var bitmap = new Bitmap(1024, 320);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var font = new Font(family, 64f, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            graphics.Clear(Color.White);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString(first, font, Brushes.Black, 28, 25);
            graphics.DrawString(second, font, Brushes.Black, 28, 165);
        }
        return bitmap;
    }

    private static void Check(string language, string font, string first, string second)
    {
        using (var bitmap = Sample(font, first, second))
        {
            var lines = new[] { "", "" };
            var words = LocalOcr.Read(bitmap, language);
            var image = new Rectangle(Point.Empty, bitmap.Size);
            foreach (OcrWord word in words)
            {
                Need(word.Line >= 0 && word.Line < lines.Length, "Unexpected line index: " + word.Line);
                Need(word.Bounds.Width > 0 && word.Bounds.Height > 0 && image.Contains(word.Bounds), "Invalid bounds");
                Need(word.Bounds.Y >= 25 + 140 * word.Line && word.Bounds.Bottom < 130 + 140 * word.Line,
                    "Bounds must use original pixels and follow the expected row");
                lines[word.Line] += word.Text.Replace(" ", "");
            }
            Need(lines[0] == first.Replace(" ", "") && lines[1] == second.Replace(" ", ""),
                "Unexpected " + language + " OCR: " + string.Join(" / ", lines));
            Console.WriteLine("PASS " + language + " text, line order and bounds");
        }
    }

    private static void Reject<T>(Action run, string description) where T : Exception
    {
        try { run(); }
        catch (T)
        {
            Console.WriteLine("PASS " + description);
            return;
        }
        throw new Exception("Expected " + typeof(T).Name + ": " + description);
    }

    private static void CheckEdges()
    {
        using (var blank = new Bitmap(320, 200))
        {
            using (var graphics = Graphics.FromImage(blank)) graphics.Clear(Color.White);
            Need(LocalOcr.Read(blank, "en-US").Length == 0, "Blank pixels must return no words");
            Console.WriteLine("PASS blank image");
            Reject<InvalidOperationException>(() => LocalOcr.Read(blank, "qzz"), "unavailable recognizer");
            Reject<ArgumentException>(() => LocalOcr.Read(blank, "en-US /invalid"), "invalid language tag");
        }
        using (var wide = new Bitmap(16385, 1))
            Reject<ArgumentException>(() => LocalOcr.Read(wide, "en-US"), "oversized image dimension");
    }

    private static void CheckLargeCapture()
    {
        using(var bitmap=new Bitmap(10500,600))
        {
            using(var g=Graphics.FromImage(bitmap))using(var font=new Font("Segoe UI",46,FontStyle.Bold,GraphicsUnit.Pixel))
            {
                g.Clear(Color.White);
                g.DrawString("LEFT PANEL",font,Brushes.Black,120,35);
                g.DrawString("CENTER PANEL",font,Brushes.Black,3580,140);
                g.DrawString("RIGHT PANEL",font,Brushes.Black,10100,275);
            }
            var words=LocalOcr.Read(bitmap,"en-US");
            var lines=words.GroupBy(w=>w.Line).Select(r=>string.Join(" ",r.Select(w=>w.Text))).ToArray();
            Need(lines.SequenceEqual(new[]{"LEFT PANEL","CENTER PANEL","RIGHT PANEL"}),"large capture line recovery and no duplicates: "+string.Join(" / ",words.Select(w=>w.Text+" "+w.Bounds+" line="+w.Line)));
            Need(words.First(w=>w.Text=="RIGHT").Bounds.Left>10000,"rightmost text retains source pixel coordinates");
        }
        Console.WriteLine("PASS large desktop OCR across tile boundaries and original coordinates");
    }

    internal static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        try
        {
            if(args.Length==2&&args[0]=="--pp"){
                using(var image=Sample("Segoe UI", "Screenshot UI", "Synthetic comparison image")){
                    Need(PaddleOcr.CanUse(image,args[1]),"valid runtime must be selected for a short capture");
                    var result=PaddleOcr.Read(image,args[1]);
                    string text=OcrActions.PlainText(result);
                    Need(text=="Screenshot UI"+Environment.NewLine+"Synthetic comparison image","PP engine must preserve word and line order: "+text);
                    Need(new Rectangle(0,25,image.Width,120).Contains(result.Single(w=>w.Text=="UI").Bounds),"UI word must be selectable in the first row");
                }
                using(var mixedFixture=Sample("Yu Gothic", "メール", "local@example.invalid")){
                    var result=PaddleOcr.Read(mixedFixture,args[1]);
                    Need(OcrActions.PlainText(result).Contains("local@example.invalid"),"mixed script copy must not insert spaces into email");
                    Need(OcrActions.SensitiveAreas(result,true,false).Length>0,"email redaction must resolve actual token rectangles");
                }
                using(var grid=new Bitmap(760,320)){
                    using(var g=Graphics.FromImage(grid))using(var font=new Font("Segoe UI",48,FontStyle.Regular,GraphicsUnit.Pixel)){
                        g.Clear(Color.White);
                        string[][] rows={new[]{"Item","Count","Price"},new[]{"Pear","3","120"},new[]{"Apple","11","300"}};
                        for(int r=0;r<3;r++)for(int c=0;c<3;c++)g.DrawString(rows[r][c],font,Brushes.Black,26+240*c,18+94*r);
                    }
                    var result=PaddleOcr.Read(grid,args[1]);
                    Need(OcrActions.Table(result)==String.Join(Environment.NewLine,new[]{"Item\tCount\tPrice","Pear\t3\t120","Apple\t11\t300"}),"PP table TSV mismatch");
                }
                using(var blank=new Bitmap(320,200)){
                    using(var g=Graphics.FromImage(blank))g.Clear(Color.White);
                    Need(PaddleOcr.Read(blank,args[1]).Length==0,"valid engine returns no text on a blank image");
                }
                using(var wide=new Bitmap(2561,8))Need(!PaddleOcr.CanUse(wide,args[1]),"large captures remain on tiled Windows OCR");
                Console.WriteLine("PASS PP-OCRv5 routed through Screenshot with exact lines and UI selection bounds");
                return 0;
            }
            if(args.Length>=2&&args[0]=="--inspect"){
                foreach(var file in args.Skip(1))using(var bitmap=new Bitmap(file)){
                    var elapsed=System.Diagnostics.Stopwatch.StartNew();
                    var result=LocalOcr.Read(bitmap,null);
                    Console.WriteLine("IMAGE\t"+System.IO.Path.GetFileName(file)+"\t"+elapsed.ElapsedMilliseconds);
                    foreach(var word in result)Console.WriteLine(string.Join("\t",word.Line,word.Bounds.Left,word.Bounds.Top,word.Bounds.Right,word.Bounds.Bottom,Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(word.Text))));
                }
                return 0;
            }
            if(args.Length!=0){
                Need(args.Length==1,"pass one synthetic comparison PNG");
                using(var fixture=new Bitmap(args[0])){
                    var words=LocalOcr.Read(fixture,null);
                    var rows=words.GroupBy(w=>w.Line).Select(r=>String.Join(" ",r.Select(w=>w.Text))).ToArray();
                    Need(rows.SequenceEqual(new[]{"Screenshot UI","Synthetic comparison image"}),"Same-image OCR: "+String.Join(" / ",rows));
                    Need(words.All(w=>new Rectangle(Point.Empty,fixture.Size).Contains(w.Bounds)),"mapped words fit source dimensions");
                }
                Console.WriteLine("PASS same synthetic PNG, including trailing UI, with source-pixel bounds");
                return 0;
            }
            Check("en-US", "Segoe UI", "HELLO WORLD", "LOCAL IMAGE");
            Check("ja-JP", "Yu Gothic", "日本語の文字", "東京の天気");
            CheckEdges();
            CheckLargeCapture();
            var mixed=new[]{"東京","の","天気","を","確認","Weather","today","設定","完了"}.Select((t,i)=>new OcrWord(t,new Rectangle(i*25,12,20,20),i<7?0:1));
            Need(OcrActions.PlainText(mixed)=="東京の天気を確認 Weather today"+Environment.NewLine+"設定完了","clipboard preserves Japanese script adjacency, English spaces, and line boundaries");
            Console.WriteLine("PASS mixed-script OCR clipboard text");
            var abandoned = new TaskCompletionSource<OcrWord[]>();
            Reject<TimeoutException>(() => LocalOcr.RunExclusive(t => abandoned.Task, 20), "OCR worker timeout");
            bool started=false;
            Reject<InvalidOperationException>(() => LocalOcr.RunExclusive(t => {started=true;return abandoned.Task;},20), "timed-out OCR still owns the slot");
            Need(!started,"second worker must never launch");
            abandoned.SetResult(new OcrWord[0]);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(true){try{Need(LocalOcr.RunExclusive(t=>Task.FromResult(new OcrWord[0]),100).Length==0,"next OCR completes");break;}catch(InvalidOperationException){if(clock.ElapsedMilliseconds>2000)throw;Thread.Sleep(10);}}
            Console.WriteLine("PASS OCR slot released after cleanup");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
