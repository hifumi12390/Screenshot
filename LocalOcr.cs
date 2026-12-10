using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal sealed class OcrWord
{
    internal readonly string Text;
    internal readonly Rectangle Bounds;
    internal readonly int Line;
    internal readonly bool? SpaceBefore;

    internal OcrWord(string text, Rectangle bounds, int line, bool? spaceBefore=null)
    {
        Text = text;
        Bounds = bounds;
        Line = line;
        SpaceBefore = spaceBefore;
    }
}

internal static class OcrActions
{
    internal static string PlainText(IEnumerable<OcrWord> words)
    {
        return String.Join(Environment.NewLine,words.GroupBy(w=>w.Line).Select(line=>{
            var text=new System.Text.StringBuilder();
            foreach(var word in line)AppendWord(text,word);
            return text.ToString();
        }));
    }

    static void AppendWord(System.Text.StringBuilder text,OcrWord word){
        if(word.Text.Length==0)return;
        if(text.Length!=0&&(word.SpaceBefore??!(JapaneseText(text[text.Length-1])&&JapaneseText(word.Text[0]))))text.Append(' ');
        text.Append(word.Text);
    }

    static bool JapaneseText(char c){return (c>=0x3000&&c<=0x30ff)||(c>=0x3400&&c<=0x9fff)||(c>=0xf900&&c<=0xfaff)||(c>=0xff61&&c<=0xff9f);}

    private const string LocalChars = @"A-Z0-9!#$%&'*+/=?^_`{|}~\-";
    private const string DomainLabel = @"[A-Z0-9](?:[A-Z0-9-]{0,61}[A-Z0-9])?";
    private const string DomainSuffix = @"(?:[A-Z]{2,63}|XN--[A-Z0-9](?:[A-Z0-9-]{0,57}[A-Z0-9])?)";
    private static readonly Regex Email = new Regex(@"(?<!["+LocalChars+@".@])["+LocalChars+@"]+(?:\.["+LocalChars+@"]+)*@(?:"+DomainLabel+@"\.)+"+DomainSuffix+@"(?![A-Z0-9_@-]|\.[A-Z0-9_.@-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
    // Preserve previously recognized word coverage independently of uncertain
    // geometry-based joins. This is a redaction detector, not an MX validator.
    private static readonly Regex LegacyEmail = new Regex(@"(?<![A-Z0-9._%+\-])[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}(?![A-Z0-9_.])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
    private const string Phone = @"(?<![\w./])(?:\+?\d{1,3}[ .\-])?(?:\(\d{2,4}\)[ .\-]?|\d{2,4}[ .\-])\d{2,4}[ .\-]\d{3,4}(?![\w./])";

    internal static Rectangle[] SensitiveAreas(OcrWord[] words, bool email, bool phone)
    {
        var bounds = new HashSet<Rectangle>();
        if(!email&&!phone)return bounds.ToArray();
        foreach (var group in words.GroupBy(w => w.Line))
        {
            var row=group.ToArray();
            var text=row.Select(w=>w.Text.Normalize(System.Text.NormalizationForm.FormKC)).ToArray();
            var emailWords=email&&text.Any(s=>s.IndexOf('@')>=0)?AddEmailMasks(row,text,bounds):null;
            if(!phone)continue;
            var line = new System.Text.StringBuilder();
            var starts = new int[row.Length];var ends = new int[row.Length];
            for(int i=0;i<row.Length;i++)
            {
                var word=row[i];
                if (line.Length != 0 && word.SpaceBefore != false) line.Append(' ');
                starts[i] = line.Length;
                line.Append(text[i]);
                ends[i] = line.Length;
            }
            int cursor=0;
            foreach (Match match in Regex.Matches(line.ToString(),Phone,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250))){
                while(cursor<row.Length&&ends[cursor]<=match.Index)cursor++;
                // Keep phone-only boxes even when the same number also reaches
                // a box already covered by an email (e.g. a coarse OCR box).
                for(int i=cursor;i<row.Length&&starts[i]<match.Index+match.Length;i++)
                    if(ends[i]>starts[i]&&(emailWords==null||!emailWords[i]))bounds.Add(Rectangle.Inflate(row[i].Bounds,3,3));
            }
        }
        return bounds.ToArray();
    }

    private static bool LocalChar(char c){return c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||"!#$%&'*+/=?^_`{|}~-".IndexOf(c)>=0;}

    // Only inferred joins near an address separator are allowed. Once a domain
    // is already valid, a period across an uncertain gap is a prose boundary.
    private static bool NearEmail(OcrWord before,OcrWord after)
    {
        if(after.SpaceBefore==true)return false;
        var a=before.Bounds;var b=after.Bounds;
        int scale=Math.Max(a.Height,b.Height),gap=b.Left-a.Right;
        return a.Width>0&&b.Width>0&&a.Height>0&&b.Height>0&&b.Left>=a.Left&&
            Math.Min(a.Bottom,b.Bottom)+Math.Max(1,scale/10)>Math.Max(a.Top,b.Top)&&gap<=Math.Max(2,scale/5);
    }

    private static bool JoinEmail(OcrWord[] row,string[] text,int index,System.Text.StringBuilder line)
    {
        var before=row[index-1];var after=row[index];var left=text[index-1];var right=text[index];
        // Standalone list separators are boundaries even when the recognizer
        // reports no space on either side; in-word characters are unaffected.
        if(ListSeparator(left)||ListSeparator(right))return false;
        // PP marks each detector segment as spaced. A visibly overlapping pair
        // can be two crops of the same address, not a printed space. Recover
        // only an unfinished address followed by a plausible dotted domain.
        if(after.SpaceBefore==true&&left.IndexOf('@')>=0&&!Email.IsMatch(left)&&right.IndexOf('@')<0&&right.IndexOf('.')>0){
            var a=before.Bounds;var b=after.Bounds;int overlap=a.Right-b.Left;
            int overlapY=Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top);
            if(b.Left>a.Left&&b.Right>a.Right&&overlap>=Math.Max(2,Math.Min(a.Height,b.Height)/5)&&
                overlapY>0&&overlapY*2>=Math.Min(a.Height,b.Height)&&Email.IsMatch(left+right))return true;
        }
        if(left.Length==0||right.Length==0||!NearEmail(before,after))return false;
        if(after.SpaceBefore==false)return true;
        int gap=after.Bounds.Left-before.Bounds.Right;
        char last=left[left.Length-1],first=right[0];
        bool punctuation=last=='.'||first=='.';
        bool separatorJoin=(last=='@'||last=='.')&&LocalChar(first)||(first=='@'||first=='.')&&LocalChar(last);
        bool touching=gap>=-2&&gap<=0&&LocalChar(last)&&LocalChar(first);
        if(!separatorJoin&&!touching)return false;
        if(left=="."&&(line.Length<2||line[line.Length-2]==' '))return false;
        if(touching||punctuation){
            int count=Math.Min(255,line.Length);
            string tail=line.ToString(line.Length-count,count).TrimEnd('.');
            if(tail.IndexOf('@')>=0&&Email.Matches(tail).Cast<Match>().Any(m=>m.Index+m.Length==tail.Length)){
                if(!punctuation)return false;
                // Common registry-style suffixes can still be incomplete, e.g. co.uk.
                string label=tail.Substring(tail.LastIndexOf('.')+1).ToLowerInvariant();
                if(label!="co"&&label!="com"&&label!="org"&&label!="net"&&label!="gov"&&label!="edu"&&label!="ac")return false;
                string continuation;
                if(last=='.')continuation=right;
                else if(right.Length>1)continuation=right.Substring(1);
                else if(index+1<row.Length&&NearEmail(after,row[index+1]))continuation=text[index+1];
                else return false;
                return continuation.Length==2&&continuation.All(c=>c>='a'&&c<='z');
            }
            if(touching&&right.IndexOf('@')>=0&&Email.IsMatch(right))return false;
        }
        return true;
    }

    private static bool ListSeparator(string text){return text.Length!=0&&text.All(c=>c=='/'||c=='|');}

    private static void MarkEmailWords(OcrWord[] row,string[] text,bool[] selected,bool inferJoins)
    {
        var line=new System.Text.StringBuilder();
        var starts=new int[row.Length];var ends=new int[row.Length];
        for(int i=0;i<row.Length;i++){
            if(i!=0&&(inferJoins?!JoinEmail(row,text,i,line):row[i].SpaceBefore!=false))line.Append(' ');
            starts[i]=line.Length;
            line.Append(text[i]);
            ends[i]=line.Length;
        }
        int cursor=0;
        foreach(Match match in (inferJoins?Email:LegacyEmail).Matches(line.ToString())){
            while(cursor<row.Length&&ends[cursor]<=match.Index)cursor++;
            for(int i=cursor;i<row.Length&&starts[i]<match.Index+match.Length;i++)
                if(ends[i]>starts[i])selected[i]=true;
        }
    }

    private static bool[] AddEmailMasks(OcrWord[] row,string[] text,HashSet<Rectangle> bounds)
    {
        var selected=new bool[row.Length];
        MarkEmailWords(row,text,selected,false);
        MarkEmailWords(row,text,selected,true);
        for(int i=0;i<row.Length;i++)if(selected[i]){
            // Engines report word boxes, not trusted character boxes. Never
            // estimate a partial word that could leave identifying ink visible.
            var box=row[i].Bounds;if(box.Width<=0||box.Height<=0)continue;
            // A detector seam can truncate the last glyph by more than the
            // ordinary margin. Limit extra coverage to a half glyph height.
            bool seam=i>0&&selected[i-1]&&row[i].SpaceBefore==true&&row[i-1].Bounds.Right>box.Left;
            int pad=Math.Min(8,Math.Max(2,box.Height/4));
            int left=box.Left-pad,right=box.Right+(seam?Math.Min(20,Math.Max(2,box.Height/2)):pad);
            if(i>0&&!selected[i-1])left=Math.Min(box.Left,Math.Max(left,row[i-1].Bounds.Right));
            if(i+1<row.Length&&!selected[i+1])right=Math.Max(box.Right,Math.Min(right,row[i+1].Bounds.Left));
            bounds.Add(Rectangle.FromLTRB(left,box.Top,right,box.Bottom));
        }
        return selected;
    }

    private sealed class TableCell
    {
        internal readonly int Left;
        internal int Right;
        internal readonly System.Text.StringBuilder Text = new System.Text.StringBuilder();
        internal TableCell(int left,int right){Left=left;Right=right;}
    }

    // Accept either decimal convention. Repeated separators are only valid as
    // three-digit grouping, so dotted version strings don't establish a column.
    private const string DotDecimal = @"(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]+)?";
    private const string CommaDecimal = @"(?:[0-9]+|[0-9]{1,3}(?:\.[0-9]{3})+)(?:,[0-9]+)?";
    private static readonly Regex NumericCell = new Regex(@"\A[+\-−]?(?:"+DotDecimal+"|"+CommaDecimal+@")\s*%?\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));

    // Copy simple aligned tables as TSV; decline ambiguous layouts rather than invent cells.
    internal static string Table(OcrWord[] words)
    {
        if (words.Length < 4 || words.Length > 5000) return null;
        var heights = words.Select(w => w.Bounds.Height).OrderBy(h => h).ToArray();
        int unit = Math.Max(4,heights[heights.Length/2]);
        var rows = new List<List<OcrWord>>();
        foreach (var word in words.OrderBy(w => w.Bounds.Top + w.Bounds.Height/2))
        {
            var row = rows.LastOrDefault();
            if (row == null || word.Bounds.Top + word.Bounds.Height/2 - row[0].Bounds.Top - row[0].Bounds.Height/2 > unit/2)
                rows.Add(row = new List<OcrWord>());
            row.Add(word);
        }
        var cells = rows.Select(row => {
            var line = new List<TableCell>();
            foreach (var word in row.OrderBy(w => w.Bounds.Left))
            {
                var cell=line.LastOrDefault();
                if(cell==null||word.Bounds.Left-cell.Right>=unit)line.Add(cell=new TableCell(word.Bounds.Left,word.Bounds.Right));
                AppendWord(cell.Text,word);
                cell.Right=Math.Max(cell.Right,word.Bounds.Right);
            }
            return line;
        }).ToArray();
        var anchor = cells.FirstOrDefault();
        if(cells.Length<2||anchor.Count<2||cells.Any(row=>row.Count!=anchor.Count))return null;
        for(int i=0;i<anchor.Count;i++){
            var column=cells.Select(row=>row[i]).ToArray();
            if(column.All(cell=>Math.Abs(cell.Left-anchor[i].Left)<=unit))continue;
            if(column.Length<3||column.Max(cell=>cell.Right)-column.Min(cell=>cell.Right)>unit/2||
                !column.Skip(1).All(cell=>NumericCell.IsMatch(cell.Text.ToString().Normalize(System.Text.NormalizationForm.FormKC))))return null;
        }
        return String.Join(Environment.NewLine,cells.Select(row => String.Join("\t",row.Select(cell => cell.Text.ToString().Replace('\t',' ').Replace('\r',' ').Replace('\n',' ')))));
    }
}

internal static class LocalOcr
{
    private const int MaxPixels = 40 * 1000 * 1000;
    private const int MaxDimension = 16384;
    private const int MaxWords = 100000;
    private const int MaxTextLength = 1000000;
    private const int TimeoutMilliseconds = 15000;
    private const string RuntimeAssembly = ", System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
    private static readonly Lazy<WinRt> Api = new Lazy<WinRt>(() => new WinRt());
    private static int active;
    private static volatile Task pendingCleanup = Task.FromResult(0);
    internal static Task PendingCleanup { get { return pendingCleanup; } }

    // Call on a background thread. Empty means there was no text; failures throw
    // without printing or persisting the image or the recognized text.
    internal static OcrWord[] Read(Bitmap bitmap, string language)
    {
        if (bitmap == null) throw new ArgumentNullException("bitmap");
        if (!string.IsNullOrWhiteSpace(language) &&
            (language.Length > 85 || !Regex.IsMatch(language, @"\A[A-Za-z]{2,8}(?:-[A-Za-z0-9]{1,8})*\z")))
            throw new ArgumentException("Expected an OCR language tag or auto.", "language");
        int width = bitmap.Width, height = bitmap.Height;
        if (width > MaxDimension || height > MaxDimension || (long)width * height > MaxPixels)
            throw new ArgumentException("The image is too large for local OCR.", "bitmap");

        return RunExclusive(token => {
            int limit = (int)(uint)Api.Value.Engine.GetProperty("MaxImageDimension").GetValue(null);
            byte[] pixels = CopyPixels(bitmap);
            if(width>limit||height>limit)
                return Task.Run(()=>RecognizeTiles(pixels,width,height,Math.Min(4096,limit),language,token));
            return Task.Run(() => Recognize(pixels, width, height, language, token));
        }, TimeoutMilliseconds);
    }

    private static async Task<OcrWord[]> RecognizeTiles(byte[] pixels,int width,int height,int edge,string language,CancellationToken token)
    {
        // Nominal cores partition the image. Overlap gives the engine context at a seam,
        // but only a word whose center belongs to this core is emitted from that tile.
        if(edge<512)throw new InvalidOperationException("Windows OCR tile limit is too small.");
        int margin=192, step=edge-2*margin;
        int stepX=width<=edge?width:step, stepY=height<=edge?height:step;
        var words=new List<OcrWord>();int textLength=0;
        var whole=new Rectangle(0,0,width,height);
        for(int y=0;y<height;y+=stepY)for(int x=0;x<width;x+=stepX){
            token.ThrowIfCancellationRequested();
            var core=Rectangle.Intersect(whole,new Rectangle(x,y,stepX,stepY));
            var area=Rectangle.Intersect(whole,Rectangle.Inflate(core,margin,margin));
            int rowBytes=area.Width*4;
            var tile=new byte[rowBytes*area.Height];
            for(int row=0;row<area.Height;row++)Buffer.BlockCopy(pixels,((area.Y+row)*width+area.X)*4,tile,row*rowBytes,rowBytes);
            var recognized=await Recognize(tile,area.Width,area.Height,language,token).ConfigureAwait(false);
            foreach(var word in recognized){
                var box=word.Bounds;box.Offset(area.Location);
                if(!core.Contains(box.Left+box.Width/2,box.Top+box.Height/2))continue;
                if(words.Count==MaxWords||word.Text.Length>MaxTextLength-textLength)throw new InvalidOperationException("Windows OCR output exceeded the supported size.");
                words.Add(new OcrWord(word.Text,box,0));textLength+=word.Text.Length;
            }
        }
        // Reconnect horizontal rows across tile boundaries in source-pixel order.
        var rows=new List<List<OcrWord>>();
        foreach(var word in words.OrderBy(w=>w.Bounds.Top+w.Bounds.Height/2)){
            var last=rows.LastOrDefault();
            if(last==null||!SameRow(last[0].Bounds,word.Bounds))rows.Add(last=new List<OcrWord>());
            last.Add(word);
        }
        return rows.SelectMany((row,i)=>row.OrderBy(w=>w.Bounds.Left).Select(w=>new OcrWord(w.Text,w.Bounds,i))).ToArray();
    }
    static bool SameRow(Rectangle a,Rectangle b){return Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top)>Math.Min(a.Height,b.Height)/2;}

    internal static OcrWord[] RunExclusive(Func<CancellationToken, Task<OcrWord[]>> begin, int timeout)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            throw new InvalidOperationException("Previous OCR is still being cleaned up.");
        var cancellation = new CancellationTokenSource();
        Task<OcrWord[]> work = null;
        bool completed = false;
        try
        {
            work = begin(cancellation.Token);
            try { completed = work.Wait(timeout); }
            catch (AggregateException)
            {
                completed = true;
                return work.GetAwaiter().GetResult();
            }
            if (!completed) throw new TimeoutException("Windows OCR timed out.");
            return work.GetAwaiter().GetResult();
        }
        finally
        {
            if (work == null || completed)
            {
                cancellation.Dispose();
                Interlocked.Exchange(ref active, 0);
            }
            else
            {
                // Cancel away from the caller: a native cancellation callback may block.
                var cancel = Task.Run(() => cancellation.Cancel());
                pendingCleanup = Task.WhenAll(work, cancel).ContinueWith(t =>
                {
                    if (t.IsFaulted) GC.KeepAlive(t.Exception);
                    cancellation.Dispose();
                    Interlocked.Exchange(ref active, 0);
                }, TaskScheduler.Default);
            }
        }
    }

    private static byte[] CopyPixels(Bitmap bitmap)
    {
        int stride = bitmap.Width * 4;
        var pixels = new byte[stride * bitmap.Height];
        using (var opaque = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format32bppRgb))
        {
            // Flatten transparent pixels onto white without resizing or changing coordinates.
            using (var graphics = Graphics.FromImage(opaque))
            {
                graphics.Clear(Color.White);
                graphics.DrawImageUnscaled(bitmap, 0, 0);
            }
            var data = opaque.LockBits(new Rectangle(Point.Empty, opaque.Size), ImageLockMode.ReadOnly, opaque.PixelFormat);
            try
            {
                for (int y = 0; y < bitmap.Height; ++y)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * stride, stride);
            }
            finally { opaque.UnlockBits(data); }
        }
        return pixels;
    }

    private static async Task<OcrWord[]> Recognize(byte[] pixels, int width, int height, string language, CancellationToken token)
    {
        try
        {
            var api = Api.Value;

            object engine = FindEngine(api, language);
            if (engine == null) throw new InvalidOperationException("No matching Windows OCR language is installed.");
            token.ThrowIfCancellationRequested();
            object buffer = api.AsBuffer.Invoke(null, new object[] { pixels });
            using (var source = (IDisposable)api.CreateBitmap.Invoke(null,
                new[] { buffer, api.Bgra8, width, height, api.IgnoreAlpha }))
            {
                var operation = api.Engine.GetMethod("RecognizeAsync").Invoke(engine, new object[] { source });
                Task task = (Task)api.AsTask.Invoke(null, new[] { operation, (object)token });
                await task.ConfigureAwait(false);
                object result = api.Result.GetValue(task);
                return ReadWords(api, result, width, height);
            }
        }
        catch (TargetInvocationException ex)
        {
            throw new InvalidOperationException("Windows OCR could not process the image.", ex.InnerException ?? ex);
        }
        catch (TypeLoadException ex)
        {
            throw new InvalidOperationException("Windows OCR is unavailable.", ex);
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException("Windows OCR could not process the image.", ex);
        }
    }

    private static object FindEngine(WinRt api, string language)
    {
        if (string.IsNullOrWhiteSpace(language) || string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase))
            return api.Engine.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null, null);

        // Use installed recognizers only. A neutral/specific tag can share a primary
        // language (e.g. ja on Windows for a caller asking for ja-JP).
        var available = (IEnumerable)api.Engine.GetProperty("AvailableRecognizerLanguages").GetValue(null);
        object fallback = null;
        var getTag = api.Language.GetProperty("LanguageTag");
        var create = api.Engine.GetMethod("TryCreateFromLanguage");
        string primary = language.Split('-')[0];
        foreach (object candidate in available)
        {
            string tag = (string)getTag.GetValue(candidate);
            if (string.Equals(tag, language, StringComparison.OrdinalIgnoreCase))
                return create.Invoke(null, new[] { candidate });
            if (fallback == null && string.Equals(tag.Split('-')[0], primary, StringComparison.OrdinalIgnoreCase))
                fallback = candidate;
        }
        return fallback == null ? null : create.Invoke(null, new[] { fallback });
    }

    private static OcrWord[] ReadWords(WinRt api, object result, int width, int height)
    {
        var angle=(double?)result.GetType().GetProperty("TextAngle").GetValue(result);
        double radians=(angle.HasValue&&!double.IsNaN(angle.Value)&&!double.IsInfinity(angle.Value)?angle.Value:0)*Math.PI/180;
        double sin=Math.Sin(radians), cos=Math.Cos(radians);
        var words = new List<OcrWord>();
        int lineIndex = 0;
        int textLength = 0;
        foreach (object line in (IEnumerable)api.Lines.GetValue(result))
        {
            foreach (object word in (IEnumerable)api.Words.GetValue(line))
            {
                string text = (string)api.Text.GetValue(word);
                if (string.IsNullOrWhiteSpace(text)) continue;
                var rect = api.Bounds.GetValue(word);
                double x = (double)api.X.GetValue(rect), y = (double)api.Y.GetValue(rect);
                double right = x + (double)api.Width.GetValue(rect), bottom = y + (double)api.Height.GetValue(rect);
                if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(right) || double.IsNaN(bottom) || right <= x || bottom <= y)
                    continue;
                // WinRT reports rectangles in the deskewed coordinate space. Map all four
                // corners back before clipping; crop, selection, and redaction use source pixels.
                if(radians!=0){
                    double cx=width/2.0,cy=height/2.0;
                    double minX=double.PositiveInfinity,minY=minX,maxX=double.NegativeInfinity,maxY=maxX;
                    foreach(double px in new[]{x,right})foreach(double py in new[]{y,bottom}){
                        double dx=px-cx,dy=py-cy,rx=cx+dx*cos-dy*sin,ry=cy+dx*sin+dy*cos;
                        minX=Math.Min(minX,rx);minY=Math.Min(minY,ry);maxX=Math.Max(maxX,rx);maxY=Math.Max(maxY,ry);
                    }
                    x=minX;y=minY;right=maxX;bottom=maxY;
                }
                var bounds = Rectangle.FromLTRB(
                    Clamp(Math.Floor(x), width), Clamp(Math.Floor(y), height),
                    Clamp(Math.Ceiling(right), width), Clamp(Math.Ceiling(bottom), height));
                if (bounds.Width <= 0 || bounds.Height <= 0) continue;
                if (words.Count == MaxWords || text.Length > MaxTextLength - textLength)
                    throw new InvalidOperationException("Windows OCR output exceeded the supported size.");
                words.Add(new OcrWord(text, bounds, lineIndex));
                textLength += text.Length;
            }
            ++lineIndex;
        }
        return words.ToArray();
    }

    private static int Clamp(double point, int max)
    {
        return (int)Math.Max(0.0, Math.Min(max, point));
    }

    // .NET Framework's built-in WinRT projection, loaded on demand so the
    // existing csc build needs no SDK, WinMD references, or extra DLLs.
    private sealed class WinRt
    {
        internal readonly Type Engine = WindowsType("Windows.Media.Ocr.OcrEngine");
        internal readonly Type Language = WindowsType("Windows.Globalization.Language");
        internal readonly PropertyInfo Result, Lines, Words, Text, Bounds, X, Y, Width, Height;
        internal readonly MethodInfo CreateBitmap, AsBuffer, AsTask;
        internal readonly object Bgra8, IgnoreAlpha;

        internal WinRt()
        {
            var result = WindowsType("Windows.Media.Ocr.OcrResult");
            var word = WindowsType("Windows.Media.Ocr.OcrWord");
            var format = WindowsType("Windows.Graphics.Imaging.BitmapPixelFormat");
            var alpha = WindowsType("Windows.Graphics.Imaging.BitmapAlphaMode");
            var buffer = WindowsType("Windows.Storage.Streams.IBuffer");
            Lines = result.GetProperty("Lines");
            Words = WindowsType("Windows.Media.Ocr.OcrLine").GetProperty("Words");
            Text = word.GetProperty("Text");
            Bounds = word.GetProperty("BoundingRect");
            X = Bounds.PropertyType.GetProperty("X");
            Y = Bounds.PropertyType.GetProperty("Y");
            Width = Bounds.PropertyType.GetProperty("Width");
            Height = Bounds.PropertyType.GetProperty("Height");
            Bgra8 = Enum.Parse(format, "Bgra8");
            IgnoreAlpha = Enum.Parse(alpha, "Ignore");
            CreateBitmap = WindowsType("Windows.Graphics.Imaging.SoftwareBitmap").GetMethod("CreateCopyFromBuffer",
                new[] { buffer, format, typeof(int), typeof(int), alpha });
            AsBuffer = Type.GetType("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions" + RuntimeAssembly,
                true).GetMethod("AsBuffer", new[] { typeof(byte[]) });
            var operation = Engine.GetMethod("RecognizeAsync").ReturnType;
            AsTask = Type.GetType("System.WindowsRuntimeSystemExtensions" + RuntimeAssembly, true).GetMethods()
                .Where(m => m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1)
                .Select(m => m.MakeGenericMethod(result))
                .Single(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { operation, typeof(CancellationToken) }));
            Result = AsTask.ReturnType.GetProperty("Result");
        }

        private static Type WindowsType(string name)
        {
            return Type.GetType(name + ", Windows.Foundation, ContentType=WindowsRuntime", true);
        }
    }
}
