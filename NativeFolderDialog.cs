using System;
using System.IO;
using System.Runtime.InteropServices;

internal static class NativeFolderDialog {
 internal const int Cancelled=unchecked((int)0x800704C7);
 const uint NoChangeDir=0x8, PickFolders=0x20, ForceFileSystem=0x40, PathMustExist=0x800, DontAddToRecent=0x02000000;
 static readonly Guid OpenDialogClass=new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
 static readonly Guid ShellItemId=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");

 // FileOpenDialog implements IFileDialog. Keep every slot through GetResult in SDK order.
 [ComImport,Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 internal interface IFileDialog {
  [PreserveSig] int Show(IntPtr owner);
  void SetFileTypes(uint count,IntPtr types);
  void SetFileTypeIndex(uint index);
  void GetFileTypeIndex(out uint index);
  void Advise(IntPtr events,out uint cookie);
  void Unadvise(uint cookie);
  void SetOptions(uint options);
  void GetOptions(out uint options);
  void SetDefaultFolder(IShellItem item);
  void SetFolder(IShellItem item);
  void GetFolder(out IShellItem item);
  void GetCurrentSelection(out IShellItem item);
  void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
  void GetFileName(out IntPtr name);
  void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
  void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
  void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
  void GetResult(out IShellItem item);
  void AddPlace(IShellItem item,int location);
  void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
  void Close(int result);
 }

 [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 internal interface IShellItem {
  void BindToHandler(IntPtr binding,ref Guid handler,ref Guid iid,out IntPtr result);
  void GetParent(out IShellItem parent);
  void GetDisplayName(uint kind,out IntPtr name);
 }
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern int SHCreateItemFromParsingName(string path,IntPtr binding,ref Guid iid,out IShellItem item);

 internal static string ExistingInitialFolder(string path){
  // A first-run Captures folder or a previously selected folder may not exist yet.
  // In that case start at the nearest existing parent without creating directories.
  if(String.IsNullOrEmpty(path)||!Path.IsPathRooted(path))return null;
  for(string folder=path;!String.IsNullOrEmpty(folder);folder=Path.GetDirectoryName(folder)){
   if(Directory.Exists(folder))return folder;
  }
  return null;
 }
 internal static void SetInitialFolder(IFileDialog dialog,string path){
  string folder=ExistingInitialFolder(path);
  if(folder==null)return;
  IShellItem item=null;
  try{
   var iid=ShellItemId;
   int hr=SHCreateItemFromParsingName(folder,IntPtr.Zero,ref iid,out item);
   if(hr>=0&&item!=null)dialog.SetFolder(item);
  }finally{Release(item);}
 }
 internal static IFileDialog Create(string currentFolder){
  var instance=Activator.CreateInstance(Type.GetTypeFromCLSID(OpenDialogClass,true));
  try{
   var dialog=(IFileDialog)instance;
   uint options;dialog.GetOptions(out options);
   dialog.SetOptions(options|NoChangeDir|PickFolders|ForceFileSystem|PathMustExist|DontAddToRecent);
   dialog.SetTitle("スクリーンショットの保存先を選択");
   SetInitialFolder(dialog,currentFolder);
   return dialog;
  }catch{Release(instance);throw;}
 }
 internal static string FileSystemPath(IShellItem item){
  IntPtr path=IntPtr.Zero;
  try{item.GetDisplayName(0x80058000,out path);return Marshal.PtrToStringUni(path);}
  finally{if(path!=IntPtr.Zero)Marshal.FreeCoTaskMem(path);}
 }
 internal static string Result(IFileDialog dialog,int result){
  if(result==Cancelled)return null;
  Marshal.ThrowExceptionForHR(result);
  IShellItem item=null;
  try{dialog.GetResult(out item);return FileSystemPath(item);}
  finally{Release(item);}
 }
 internal static string Pick(IntPtr owner,string currentFolder){
  var dialog=Create(currentFolder);
  try{return Result(dialog,dialog.Show(owner));}
  finally{Release(dialog);}
 }
 internal static void Release(object value){if(value!=null)Marshal.ReleaseComObject(value);}
}
