using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
class PasteReceiver : Form, IMessageFilter {
 int escapeDown,escapeUp;
 public bool PreFilterMessage(ref Message m){
  if(m.WParam==(IntPtr)Keys.Escape){if(m.Msg==0x100||m.Msg==0x104)escapeDown++;if(m.Msg==0x101||m.Msg==0x105)escapeUp++;}return false;
 }
 protected override void WndProc(ref Message m){
  if(m.Msg==0x8009){m.Result=(IntPtr)(m.WParam==IntPtr.Zero?escapeDown:escapeUp);return;}base.WndProc(ref m);
 }
 readonly Label status=new Label{Dock=DockStyle.Fill, Text="READY"};
 [STAThread] static void Main(){Application.EnableVisualStyles();Application.Run(new PasteReceiver());}
 PasteReceiver(){Text="Screenshot Paste Receiver"; Controls.Add(status);Application.AddMessageFilter(this);}
 protected override bool ProcessCmdKey(ref Message m,Keys k){if(k!=(Keys.Control|Keys.V))return base.ProcessCmdKey(ref m,k);try{
 var data=Clipboard.GetDataObject();
 using(var bitmap=Clipboard.GetImage() as Bitmap)using(var stream=data.GetData("PNG") as Stream)using(var png=stream==null?null:new Bitmap(stream)){
 if(bitmap==null||png==null||bitmap.Width!=220||bitmap.Height!=140||png.Size!=bitmap.Size||bitmap.GetPixel(110,70).ToArgb()!=unchecked((int)0xff24be76)||png.GetPixel(110,70).ToArgb()!=unchecked((int)0xff24be76))throw new Exception("formats or pixels differ");
 status.Text="PASS 220x140 Bitmap and PNG #24BE76";
 }
 }catch(Exception e){status.Text="FAIL "+e.Message;}return true;}
}
