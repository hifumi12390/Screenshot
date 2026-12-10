using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;

// Windows Share runs in the system. This class supplies only the flattened in-memory image;
// no recipient is chosen and no original, clipboard write, or intermediate file is needed.
internal sealed class ShareBridge : IDisposable {
    const string DataNamespace="Windows.ApplicationModel.DataTransfer";
    static readonly Guid ManagerId=new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShareWindow {
        [PreserveSig] int GetForWindow(IntPtr window,ref Guid iid,out IntPtr result);
        [PreserveSig] int ShowShareUIForWindow(IntPtr window);
    }
    [DllImport("combase.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int WindowsCreateString(string text,int length,out IntPtr value);
    [DllImport("combase.dll",ExactSpelling=true)]
    static extern int WindowsDeleteString(IntPtr value);
    [DllImport("combase.dll",ExactSpelling=true)]
    static extern int RoGetActivationFactory(IntPtr name,ref Guid iid,out IntPtr result);

    readonly IntPtr window;
    readonly IShareWindow bridge;
    readonly object manager;
    readonly Delegate handler;
    readonly Action unsubscribe;
    byte[] pending;
    bool disposed;

    internal ShareBridge(IntPtr window) {
        this.window=window;
        var name=DataNamespace+".DataTransferManager";
        var managerType=RuntimeType(DataNamespace,"DataTransferManager");
        IntPtr text=IntPtr.Zero,factory=IntPtr.Zero,instance=IntPtr.Zero;
        try {
            Marshal.ThrowExceptionForHR(WindowsCreateString(name,name.Length,out text));
            var iid=typeof(IShareWindow).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text,ref iid,out factory));
            bridge=(IShareWindow)Marshal.GetObjectForIUnknown(factory);
            iid=ManagerId;
            Marshal.ThrowExceptionForHR(bridge.GetForWindow(window,ref iid,out instance));
            // Let the CLR project IInspectable as its reported WinRT class.
            manager=Marshal.GetObjectForIUnknown(instance);
            var evt=managerType.GetEvent("DataRequested");
            var args=evt.EventHandlerType.GetMethod("Invoke").GetParameters().Select(a=>Expression.Parameter(a.ParameterType)).ToArray();
            var callback=typeof(ShareBridge).GetMethod("OnRequest",BindingFlags.NonPublic|BindingFlags.Instance);
            handler=Expression.Lambda(evt.EventHandlerType,Expression.Call(Expression.Constant(this),callback,Expression.Convert(args[1],typeof(object))),args).Compile();
            unsubscribe=(Action)typeof(ShareBridge).GetMethod("Subscribe",BindingFlags.NonPublic|BindingFlags.Static).MakeGenericMethod(evt.EventHandlerType).Invoke(null,new object[]{evt,manager,handler});
        } finally {
            if(instance!=IntPtr.Zero)Marshal.Release(instance);
            if(factory!=IntPtr.Zero)Marshal.Release(factory);
            if(text!=IntPtr.Zero)WindowsDeleteString(text);
        }
    }
    static Type RuntimeType(string ns,string name){return Type.GetType(ns+"."+name+", "+ns+", ContentType=WindowsRuntime",true);}
    static Action Subscribe<T>(EventInfo evt,object manager,Delegate handler){
        var add=(Func<T,EventRegistrationToken>)Delegate.CreateDelegate(typeof(Func<T,EventRegistrationToken>),manager,evt.GetAddMethod());
        var remove=(Action<EventRegistrationToken>)Delegate.CreateDelegate(typeof(Action<EventRegistrationToken>),manager,evt.GetRemoveMethod());
        var value=(T)(object)handler;
        WindowsRuntimeMarshal.AddEventHandler(add,remove,value);
        return ()=>WindowsRuntimeMarshal.RemoveEventHandler(remove,value);
    }
    internal void Show(Bitmap image){
        if(disposed)throw new ObjectDisposedException("ShareBridge");
        using(var buffer=new MemoryStream()){image.Save(buffer,ImageFormat.Png);Interlocked.Exchange(ref pending,buffer.ToArray());}
        try{Marshal.ThrowExceptionForHR(bridge.ShowShareUIForWindow(window));}
        catch{Interlocked.Exchange(ref pending,null);throw;}
    }
    void OnRequest(object eventArgs){
        object request=null;
        try {
            var png=Interlocked.Exchange(ref pending,null);
            request=RuntimeType(DataNamespace,"DataRequestedEventArgs").GetProperty("Request").GetValue(eventArgs,null);
            if(png==null)throw new InvalidOperationException("No image attached.");
            var package=RuntimeType(DataNamespace,"DataRequest").GetProperty("Data").GetValue(request,null);
            SetBitmap(package,png);
        }catch(Exception){
            if(request!=null)try{RuntimeType(DataNamespace,"DataRequest").GetMethod("FailWithDisplayText").Invoke(request,new object[]{"画像を共有できません。"});}catch(Exception){}
        }
    }
    internal static void SetBitmap(object package,byte[] png){
        var type=RuntimeType(DataNamespace,"DataPackage");
        var props=type.GetProperty("Properties").GetValue(package,null);
        RuntimeType(DataNamespace,"DataPackagePropertySet").GetProperty("Title").SetValue(props,"Screenshot",null);
        var ns="Windows.Storage.Streams";
        var asm=Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
        var stream=Activator.CreateInstance(RuntimeType(ns,"InMemoryRandomAccessStream"));
        var output=RuntimeType(ns,"IRandomAccessStream").GetMethod("GetOutputStreamAt").Invoke(stream,new object[]{0UL});
        using(var writer=(Stream)asm.GetType("System.IO.WindowsRuntimeStreamExtensions",true).GetMethod("AsStreamForWrite",new[]{RuntimeType(ns,"IOutputStream")}).Invoke(null,new[]{output})){
            writer.Write(png,0,png.Length);
        }
        // The stream reference keeps its backing stream alive for the OS share operation.
        var reference=RuntimeType(ns,"RandomAccessStreamReference").GetMethod("CreateFromStream").Invoke(null,new[]{stream});
        type.GetMethod("SetBitmap").Invoke(package,new[]{reference});
    }
    public void Dispose(){
        if(disposed)return;disposed=true;
        Interlocked.Exchange(ref pending,null);
        try{unsubscribe();}catch(COMException){}
        GC.KeepAlive(handler);GC.KeepAlive(manager);
    }
}
