using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Headless: no Show, clipboard, screen capture, focus calls or OCR engine.
internal static class EditorSafetyTests {
 static void Need(bool condition,string why){if(!condition)throw new Exception(why);}
 static object Call(object target,string name,params object[] args){return target.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(target,args);}
 static void FakeOcr(EditorPane pane,Func<Bitmap,Task<OcrWord[]>> read){pane.recognizeAsync=read;SynchronizationContext.SetSynchronizationContext(null);}
 static void RedactionNotice(){
  bool fail=true;var prefs=new Prefs{AutoCopyEdits=true};
  using(var home=new Home(b=>{if(fail)throw new IOException("busy");Need(b.GetPixel(0,0).ToArgb()==Color.Black.ToArgb(),"copy was not masked");},s=>{},shared:prefs))using(var image=new Bitmap(8,8)){
   home.LoadForEditing(image);var pane=home.Controls.OfType<EditorPane>().Single();var status=home.Controls.OfType<Label>().Single();
   FakeOcr(pane,b=>Task.FromResult(new[]{new OcrWord("a@example.com",new Rectangle(0,0,3,3),0)}));pane.Scan();
   var result=new TaskCompletionSource<OcrWord[]>();FakeOcr(pane,b=>result.Task);Call(pane,"QuickRedact");Need(pane.Document.HasRedactions&&status.Text.Contains("busy")&&status.Text.Contains("認識しています"),"quick redaction or scan progress hid the clipboard failure");result.SetResult(new OcrWord[0]);Need(status.Text.Contains("busy"),"rescan erased the clipboard failure");
   fail=false;Call(home,"ManualCopy");pane.Scan();Need(!status.Text.Contains("busy")&&status.Text.Contains("コピーしました"),"successful retry retained stale failure");
   home.LoadForEditing(image);pane.Scan();Need(!status.Text.Contains("黒塗り"),"new document inherited warning");
   prefs.AutoCopyEdits=false;Call(pane,"ApplyRedactions",new[]{new Rectangle(0,0,2,2)});pane.Scan();Need(status.Text.Contains("手動でコピー")&&status.Text.Contains("元画像"),"rescan erased manual-copy warning");
  }
 }
 static void LatestScan(){
  using(var pane=new EditorPane(s=>{}))using(var a=new Bitmap(3,1))using(var b=new Bitmap(4,1))using(var c=new Bitmap(5,1)){
   var widths=new List<int>();var jobs=new List<TaskCompletionSource<OcrWord[]>>();FakeOcr(pane,img=>{widths.Add(img.Width);jobs.Add(new TaskCompletionSource<OcrWord[]>());return jobs.Last().Task;});
   pane.LoadImage(a);pane.Scan();pane.LoadImage(b);pane.Scan();pane.LoadImage(c);pane.Scan();pane.Scan();Need(widths.SequenceEqual(new[]{3}),"parallel scan");
   jobs[0].SetResult(new[]{new OcrWord("old",Rectangle.Empty,0)});Need(widths.SequenceEqual(new[]{3,5})&&pane.RecognizedWords.Length==0,"did not coalesce requests for latest document");
   jobs[1].SetResult(new[]{new OcrWord("latest",Rectangle.Empty,0)});Need(pane.RecognizedWords.Single().Text=="latest","latest OCR not published");
   pane.Scan();pane.LoadImage(b);pane.Scan();pane.LoadImage(c);jobs[2].SetException(new IOException("obsolete"));Need(widths.Count==3&&pane.RecognizedWords.Length==0,"cancelled queued scan ran on replacement");
  }
 }
 // Dispatch only async test continuations, never a Windows message or a real window.
 sealed class TestContext : SynchronizationContext, IDisposable {
  readonly System.Collections.Concurrent.BlockingCollection<Action> callbacks=new System.Collections.Concurrent.BlockingCollection<Action>();
  readonly SynchronizationContext previous=Current;
  internal TestContext(){SetSynchronizationContext(this);}
  public override void Post(SendOrPostCallback callback,object state){callbacks.Add(()=>callback(state));}
  internal void Until(Func<bool> done){while(!done()){Action next;Need(callbacks.TryTake(out next,3000),"missing OCR continuation");next();}}
  public void Dispose(){SetSynchronizationContext(previous);callbacks.Dispose();}
 }
 static void CrossPaneScan(){
  using(var first=new EditorPane(s=>{}))using(var second=new EditorPane(s=>{}))using(var closed=new EditorPane(s=>{}))
  using(var a=new Bitmap(3,1))using(var b=new Bitmap(5,1))using(var ctx=new TestContext()){
   var running=new TaskCompletionSource<OcrWord[]>();var widths=new List<int>();int closedCalls=0;
   first.recognizeAsync=img=>running.Task;
   second.recognizeAsync=img=>{widths.Add(img.Width);return Task.FromResult(new[]{new OcrWord("latest",Rectangle.Empty,0)});};
   closed.recognizeAsync=img=>{closedCalls++;return Task.FromResult(new OcrWord[0]);};
   first.LoadImage(a);first.Scan();closed.LoadImage(a);closed.Scan();closed.Dispose();
   second.LoadImage(a);second.Scan();second.LoadImage(b);second.Scan();second.Scan();
   Need(closedCalls==0&&widths.Count==0,"panes overlapped recognition");running.SetResult(new OcrWord[0]);
   ctx.Until(()=>second.RecognizedWords.Length!=0);Need(widths.SequenceEqual(new[]{5})&&closedCalls==0,"stale cross-pane scan executed");
  }
 }
 static void CrossPaneTimeout(){
  bool timedOut=false,started=false;var pending=new TaskCompletionSource<OcrWord[]>();
  using(var first=new EditorPane(s=>{if(s.Contains("timed out"))timedOut=true;}))using(var second=new EditorPane(s=>{}))
  using(var image=new Bitmap(3,1))using(var ctx=new TestContext()){
   first.recognizeAsync=b=>Task.Run(()=>LocalOcr.RunExclusive(t=>pending.Task,20));
   second.recognizeAsync=b=>{started=true;return Task.FromResult(new[]{new OcrWord("next",Rectangle.Empty,0)});};
   first.LoadImage(image);first.Scan();ctx.Until(()=>timedOut);
   try{second.LoadImage(image);second.Scan();Need(!started,"new OCR ran during timed-out WinRT cleanup");}finally{pending.TrySetResult(new OcrWord[0]);}
   ctx.Until(()=>second.RecognizedWords.Length!=0);Need(started,"OCR failed to resume after cleanup");
  }
 }
 static void ImportBudget(){
  var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"import-"+Guid.NewGuid().ToString("N"));
  try{using(var home=new Home(b=>{},s=>{},shared:new Prefs()))using(var image=new Bitmap(8,8)){
   image.SetResolution(180,300);
   using(var g=Graphics.FromImage(image))g.Clear(Color.Red);
   foreach(var format in new[]{ImageFormat.Png,ImageFormat.Jpeg,ImageFormat.Bmp,ImageFormat.Gif}){
    image.Save(path,format);home.LoadImageFile(path);
    using(var actual=home.Controls.OfType<EditorPane>().Single().Export()){
     var color=actual.GetPixel(4,4);Need(color.R>240&&color.G<12&&color.B<12&&color.A==255,"bad imported pixels: "+format);
     if(format==ImageFormat.Png)using(var output=new MemoryStream()){
      actual.Save(output,ImageFormat.Png);output.Position=0;
      using(var saved=new Bitmap(output))Need(Math.Abs(saved.HorizontalResolution-180)<0.05&&Math.Abs(saved.VerticalResolution-300)<0.05,"export lost PNG resolution: "+saved.HorizontalResolution+" x "+saved.VerticalResolution);
     }
    }
   }
   var pane=home.Controls.OfType<EditorPane>().Single();var before=pane.Document;
   using(var wide=new Bitmap(16385,1))wide.Save(path,ImageFormat.Png);
   try{home.LoadImageFile(path);throw new Exception("oversize image accepted");}catch(InvalidDataException){}
   using(var f=File.OpenWrite(path))f.SetLength(256L*1024*1024+1);
   try{home.LoadImageFile(path);throw new Exception("oversize file accepted");}catch(InvalidDataException){}
   EditorDocument.CheckImageSize(10000,4000);
   try{EditorDocument.CheckImageSize(10000,4001);throw new Exception("pixel budget ignored");}catch(InvalidDataException){}
   try{EditorDocument.CheckImageSize(Int32.MaxValue,Int32.MaxValue);throw new Exception("large dimensions ignored");}catch(InvalidDataException){}
   Need(pane.Document==before,"rejection replaced document");
  }}finally{File.Delete(path);}
 }
 [STAThread] static int Main(){try{RedactionNotice();Console.WriteLine("PASS RedactionNotice");LatestScan();Console.WriteLine("PASS LatestScan");CrossPaneScan();Console.WriteLine("PASS CrossPaneScan");CrossPaneTimeout();Console.WriteLine("PASS CrossPaneTimeout");ImportBudget();Console.WriteLine("PASS ImportBudget");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
