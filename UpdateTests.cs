using System;
using System.IO;
using System.Linq;
using System.Threading;

internal static class UpdateTests {
 const string Tag="v1.2.0";
 const string Name="Screenshot-1.2.0-x64.msi";
 const string Url="https://github.com/hifumi12390/Screenshot/releases/download/v1.2.0/"+Name;
 static readonly string Digest=new string('f',64);
 static string Asset(string url,string digest,string size,string state="uploaded"){
  return "{\"name\":\""+Name+"\",\"browser_download_url\":\""+url+"\",\"digest\":\""+digest+"\",\"size\":"+size+",\"state\":\""+state+"\"}";
 }
 static string Feed(string asset,string tag=Tag,bool draft=false,bool preview=false){return "{\"draft\":"+(draft?"true":"false")+",\"prerelease\":"+(preview?"true":"false")+",\"tag_name\":\""+tag+"\",\"assets\":["+asset+"]}";}
 static void Need(bool ok,string name){if(!ok)throw new Exception(name);}
 static void Refuses(Action action,string name){try{action();}catch(InvalidDataException){return;}throw new Exception("Accepted: "+name);}
 static int Main(string[] args){
  try{Run(args);return 0;}catch(Exception ex){
   for(var e=ex;e!=null;e=e.InnerException)Console.Error.WriteLine(e.GetType().FullName+": "+e.Message);
   return 1;
  }
 }
 static void Run(string[] args){
  var current=new Version(1,1,0,0);var asset=Asset(Url,"sha256:"+Digest,"119988224");var feed=Feed(asset);
  var release=AppUpdates.Parse(feed,current);
  Need(release.Version==new Version(1,2,0,0)&&release.Url.AbsoluteUri==Url&&release.Size==119988224&&release.Digest==Digest,"valid release");
  Need(AppUpdates.Parse(feed,new Version(1,2,0))==null&&AppUpdates.Parse(feed,new Version(2,1,0))==null,"equal and newer installs do not downgrade");
  Refuses(()=>AppUpdates.Parse(Feed(asset,"v1.2.0-beta"),current),"invalid tag");
  Refuses(()=>AppUpdates.Parse(Feed(asset,draft:true),current),"draft");
  Refuses(()=>AppUpdates.Parse(Feed(asset,preview:true),current),"preview");
  Refuses(()=>AppUpdates.Parse(Feed(asset+","+asset),current),"duplicate assets");
  Refuses(()=>AppUpdates.Parse(Feed(""),current),"missing MSI");
  Refuses(()=>AppUpdates.Parse(Feed(Asset(Url.Replace("github.com/","github.com.example.invalid/"),"sha256:"+Digest,"32768")),current),"foreign asset");
  Refuses(()=>AppUpdates.Parse(Feed(Asset(Url,"sha256:BAD","2048")),current),"bad digest");
  Refuses(()=>AppUpdates.Parse(Feed(Asset(Url,"sha256:"+Digest,"999999999999")),current),"oversized package");
  Refuses(()=>AppUpdates.Parse(Feed(Asset(Url,"sha256:"+Digest,"2048","open")),current),"not uploaded");
  foreach(var url in new[]{"http://release-assets.githubusercontent.com/x","https://release-assets.githubusercontent.com.example.invalid/x","https://release-assets.githubusercontent.com:444/x","https://evil@objects.githubusercontent.com/x","https://github.com/x"})Need(!AppUpdates.AllowedRedirect(new Uri(url)),"unsafe redirect "+url);
  Need(AppUpdates.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/x?y=1")),"valid redirect");
  using(var source=new MemoryStream(new byte[]{97,98,99}))using(var dest=new MemoryStream()){
   Need(AppUpdates.Copy(source,dest,3,CancellationToken.None,TimeSpan.FromSeconds(1),null)==3,"copy");
   Need(AppUpdates.Matches(dest,3,"ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"),"checksum");
   Need(!AppUpdates.Matches(dest,3,Digest)&&!AppUpdates.Matches(dest,4,Digest),"reject altered or truncated data");
   source.Position=0;Refuses(()=>AppUpdates.Copy(source,dest,2,CancellationToken.None,TimeSpan.FromSeconds(1),null),"overflow");
   using(var c=new CancellationTokenSource()){c.Cancel();try{AppUpdates.Copy(source,dest,3,c.Token,TimeSpan.FromSeconds(1),null);throw new Exception("not cancelled");}catch(OperationCanceledException){}}
  }
  Console.WriteLine("PASS update metadata, comparison, redirect and download integrity guards");
  if(args.Length==1&&args[0]=="--live"){
   var publicRelease=AppUpdates.Check(CancellationToken.None,new Version(0,0,0,0));
   Need(publicRelease!=null,"GitHub latest release");
   Need(AppUpdates.Check(CancellationToken.None,publicRelease.Version)==null,"GitHub already current");
   string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"update-test-"+Guid.NewGuid().ToString("N"));
   try{
    using(var package=AppUpdates.Download(publicRelease,CancellationToken.None,null,root)){
     Need(File.Exists(package.Path)&&new FileInfo(package.Path).Length==publicRelease.Size,"actual download");
     Console.WriteLine("PASS GitHub updater downloaded and verified v"+publicRelease.Version.ToString(3)+" ("+publicRelease.Digest+")");
    }
    Need(!Directory.EnumerateFileSystemEntries(root).Any(),"discarded download cleanup");
   }finally{if(Directory.Exists(root))Directory.Delete(root);}
  }
 }
}
