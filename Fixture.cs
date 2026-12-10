using System;
using System.Drawing;
using System.Windows.Forms;
class Fixture {
 [STAThread] static void Main(){
  var owner=new ApplicationContext();var screens=Screen.AllScreens;
  foreach(var screen in screens)Show("Screenshot Fixture Screen",screen.Bounds,Color.FromArgb(36,190,118));
  Show("Screenshot Fixture Target",new Rectangle(80,180,440,320),Color.FromArgb(36,190,118));
  Console.WriteLine("READY");Console.Out.Flush();Application.Run(owner);
 }
 static void Show(string name,Rectangle r,Color c){
  var w=new Cover{Text=name,ShowInTaskbar=false,TopMost=true,StartPosition=FormStartPosition.Manual,AutoScaleMode=AutoScaleMode.None,FormBorderStyle=FormBorderStyle.None,Bounds=r,BackColor=c};
  w.Show();w.Update();
 }
 sealed class Cover:Form{
  protected override bool ShowWithoutActivation{get{return true;}}
  protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000000;return p;}}
 }
}
