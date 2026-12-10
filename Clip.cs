using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
internal static class ClipWriter {
 internal static void Copy(Bitmap image){
  using(var png=new MemoryStream())using(var bitmap=(Bitmap)image.Clone()){
   image.Save(png,ImageFormat.Png); png.Position=0;
   var data=new DataObject(); data.SetData(DataFormats.Bitmap,true,bitmap);data.SetData("PNG",false,png);
   Clipboard.SetDataObject(data,true,4,40);
  }
 }
}
