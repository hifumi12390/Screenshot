using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal static class AppUpdates {
 internal const string ReleasePage="https://github.com/hifumi12390/Screenshot/releases/latest";
 static readonly Uri Api=new Uri("https://api.github.com/repos/hifumi12390/Screenshot/releases/latest");
 const string DownloadRoot="https://github.com/hifumi12390/Screenshot/releases/download/";
 const int JsonLimit=1024*1024;
 internal const long MaxPackage=512L*1024*1024;
 internal static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
 internal static string CurrentLabel {get{return Current.ToString(3);}}
 internal sealed class Release {
  internal readonly Version Version;
  internal readonly Uri Url;
  internal readonly string Digest;
  internal readonly long Size;
  internal Release(Version version,Uri url,string digest,long size){Version=version;Url=url;Digest=digest;Size=size;}
 }
 internal sealed class Package : IDisposable {
  internal readonly string Path;
  readonly string directory;
  readonly FileStream lease;
  bool handedOff;
  internal Package(string path,string directory,FileStream lease){Path=path;this.directory=directory;this.lease=lease;}
  internal void Keep(){handedOff=true;}
  public void Dispose(){lease.Dispose();if(!handedOff)Clean(directory,Path);}
 }
 static void Clean(string folder,string path){try{File.Delete(path);Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}}
 static object Require(IDictionary<string,object> values,string key){object result;if(!values.TryGetValue(key,out result)||result==null)throw new InvalidDataException("Missing release field: "+key);return result;}
 static Version ReadVersion(string tag){
  Version version;
  if(!Regex.IsMatch(tag??"",@"\Av(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z",RegexOptions.CultureInvariant)||!Version.TryParse(tag.Substring(1)+".0",out version))throw new InvalidDataException("Invalid release version");
  if(version.Major>255||version.Minor>255||version.Build>65535)throw new InvalidDataException("Version exceeds the Windows Installer range");
  return version;
 }
 internal static Release Parse(string json,Version installed){
  var values=new JavaScriptSerializer{MaxJsonLength=JsonLimit,RecursionLimit=20}.Deserialize<Dictionary<string,object>>(json);
  if(values==null||!Object.Equals(Require(values,"draft"),false)||!Object.Equals(Require(values,"prerelease"),false))throw new InvalidDataException("Not a stable published release");
  var tag=Require(values,"tag_name") as string;
  var version=ReadVersion(tag);
  if(version<=new Version(installed.Major,installed.Minor,Math.Max(0,installed.Build),0))return null;
  var name="Screenshot-"+version.ToString(3)+"-x64.msi";
  var assets=Require(values,"assets") as IEnumerable;
  if(assets==null||assets is string)throw new InvalidDataException("Invalid release assets");
  Release result=null;
  foreach(var item in assets){
   var asset=item as IDictionary<string,object>;
   if(asset==null||!Object.Equals(Require(asset,"name"),name))continue;
   if(result!=null)throw new InvalidDataException("Duplicate package");
   var url=DownloadRoot+tag+"/"+name;
   if(!Object.Equals(Require(asset,"browser_download_url"),url)||!Object.Equals(Require(asset,"state"),"uploaded"))throw new InvalidDataException("Unexpected package location or state");
   var digest=Require(asset,"digest") as string;
   var length=Require(asset,"size");
   if(digest==null||!Regex.IsMatch(digest,@"\Asha256:[0-9a-f]{64}\z",RegexOptions.CultureInvariant)||!(length is int||length is long))throw new InvalidDataException("Invalid package identity");
   long size=Convert.ToInt64(length,CultureInfo.InvariantCulture);
   if(size<512||size>MaxPackage)throw new InvalidDataException("Invalid package size");
   result=new Release(version,new Uri(url),digest.Substring(7),size);
  }
  if(result==null)throw new InvalidDataException("Missing x64 MSI");
  return result;
 }
 internal static bool AllowedRedirect(Uri url){
  return url!=null&&url.IsAbsoluteUri&&url.Scheme==Uri.UriSchemeHttps&&url.IsDefaultPort&&String.IsNullOrEmpty(url.UserInfo)&&String.IsNullOrEmpty(url.Fragment)&&
   (String.Equals(url.Host,"release-assets.githubusercontent.com",StringComparison.OrdinalIgnoreCase)||String.Equals(url.Host,"objects.githubusercontent.com",StringComparison.OrdinalIgnoreCase));
 }
 static HttpWebRequest Request(Uri url,string accept){
  // The legacy framework compiler targets defaults older than GitHub's TLS floor.
  ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
  var request=(HttpWebRequest)WebRequest.Create(url);
  request.UserAgent="Screenshot/"+CurrentLabel;request.Accept=accept;
  request.Timeout=20000;request.ReadWriteTimeout=25000;request.AllowAutoRedirect=false;
  return request;
 }
 static HttpWebResponse Response(HttpWebRequest request,CancellationToken token){
  token.ThrowIfCancellationRequested();return (HttpWebResponse)request.GetResponse();
 }
 internal static Release Check(CancellationToken token,Version installed=null){
  var request=Request(Api,"application/vnd.github+json");
  request.Headers["X-GitHub-Api-Version"]="2022-11-28";
  using(token.Register(()=>request.Abort()))using(var response=Response(request,token))using(var stream=response.GetResponseStream())using(var bytes=new MemoryStream()){
   Copy(stream,bytes,JsonLimit,token,TimeSpan.FromSeconds(25),null);
   return Parse(new UTF8Encoding(false,true).GetString(bytes.ToArray()),installed??Current);
  }
 }
 internal static long Copy(Stream source,Stream dest,long limit,CancellationToken token,TimeSpan timeout,Action<long> progress){
  var clock=Stopwatch.StartNew();var buffer=new byte[65536];long bytes=0;int n;
  while(true){
   token.ThrowIfCancellationRequested();if(clock.Elapsed>timeout)throw new IOException("Download timed out");
   if((n=source.Read(buffer,0,buffer.Length))==0)return bytes;
   bytes+=n;if(bytes>limit)throw new InvalidDataException("Response exceeds expected size");
   dest.Write(buffer,0,n);if(progress!=null)progress(bytes);
  }
 }
 internal static bool Matches(Stream stream,long size,string digest){
  if(stream.Length!=size)return false;
  stream.Position=0;
  using(var sha=SHA256.Create())return String.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""),digest,StringComparison.OrdinalIgnoreCase);
 }
 internal static Package Download(Release release,CancellationToken token,Action<long> progress,string stagingRoot=null){
  if(release==null)throw new ArgumentNullException("release");
  var root=CaptureCore.PrepareCaptureFolder(stagingRoot??System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Screenshot","Updates"));
  var dir=System.IO.Path.Combine(root,Guid.NewGuid().ToString("N"));
  var path=System.IO.Path.Combine(dir,"Screenshot-"+release.Version.ToString(3)+"-x64.msi");
  CaptureCore.PrepareCaptureFolder(dir);
  try{
   var url=release.Url;
   for(int i=0;i<4;i++){
    var request=Request(url,"application/octet-stream");
    using(token.Register(()=>request.Abort()))using(var response=Response(request,token)){
     int status=(int)response.StatusCode;
     if(status==301||status==302||status==303||status==307||status==308){
      Uri next;
      if(!Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out next)||!AllowedRedirect(next))throw new InvalidDataException("Unexpected download redirect");
      url=next;continue;
     }
     if(status!=200||(response.ContentLength>=0&&response.ContentLength!=release.Size))throw new InvalidDataException("Unexpected package response");
     using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))using(var stream=response.GetResponseStream()){
      if(Copy(stream,file,release.Size,token,TimeSpan.FromMinutes(12),progress)!=release.Size)throw new InvalidDataException("Incomplete package");
     }
     token.ThrowIfCancellationRequested();
     var lease=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
     try{if(!Matches(lease,release.Size,release.Digest))throw new InvalidDataException("Package SHA-256 mismatch");return new Package(path,dir,lease);}catch{lease.Dispose();throw;}
    }
   }
   throw new InvalidDataException("Too many release redirects");
  }catch{Clean(dir,path);throw;}
 }
 internal static bool IsInstalledCopy(){
  var root=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Screenshot");
  return String.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'),root,StringComparison.OrdinalIgnoreCase);
 }
 internal static void StartInstaller(string path){
  using(var proc=Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory,"msiexec.exe"),"/i \""+path+"\""){UseShellExecute=false})){
   if(proc==null)throw new IOException("Windows Installer is unavailable");
  }
 }
}
