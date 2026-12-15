using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Single capture lease owns CPU pixels. No live desktop reads after selection starts.
internal sealed class FrozenDesktop : IDisposable {
    readonly HdrCapture.Output[] layout;
    readonly List<Rectangle> warnings = new List<Rectangle>();
    internal readonly Bitmap[] Images;
    internal readonly Tuple<IntPtr,Rectangle>[] Windows;

    readonly IntPtr[] dibs;
    [StructLayout(LayoutKind.Sequential)]
    struct Header {
        internal int Size, Width, Height;
        internal short Planes, Bits;
        internal int Compression, Bytes, Xppm, Yppm, Used, Important;
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref Header info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst,int dx,int dy,int w,int h,IntPtr src,int x,int y,int op);

    // Direct top-down BGRX readback avoids the extra GDI+ staging bitmap and RGB conversion.
    Bitmap ReadSdr(int index, Rectangle area) {
        CaptureCore.ValidateCaptureArea(area);
        var info = new Header { Size=Marshal.SizeOf(typeof(Header)), Width=area.Width, Height=-area.Height, Planes=1, Bits=32 };
        IntPtr screen=GetDC(IntPtr.Zero), dc=IntPtr.Zero, old=IntPtr.Zero, bits;
        try {
            if (screen==IntPtr.Zero || (dc=CreateCompatibleDC(screen))==IntPtr.Zero ||
                (dibs[index]=CreateDIBSection(screen,ref info,0,out bits,IntPtr.Zero,0))==IntPtr.Zero ||
                (old=SelectObject(dc,dibs[index]))==IntPtr.Zero ||
                !BitBlt(dc,0,0,area.Width,area.Height,screen,area.X,area.Y,0x40CC0020) || !GdiFlush())
                throw new InvalidOperationException("画面を取得できませんでした。");
            return new Bitmap(area.Width,area.Height,checked(area.Width*4),PixelFormat.Format32bppRgb,bits);
        } finally {
            if (old!=IntPtr.Zero) SelectObject(dc,old);
            if (dc!=IntPtr.Zero) DeleteDC(dc);
            if (screen!=IntPtr.Zero) ReleaseDC(IntPtr.Zero,screen);
        }
    }
    internal FrozenDesktop(HdrCapture.Output[] outputs, bool windowMode) {
        dibs = new IntPtr[outputs.Length];
        layout = outputs;
        Images = new Bitmap[layout.Length];
        if (windowMode) using (var p = Process.GetCurrentProcess())
            Windows = Win.Windows((uint)p.Id).Select(h => Tuple.Create(h, Win.Bounds(h))).ToArray();
    }

    internal static FrozenDesktop Read(HdrCapture.Output[] layout, Point cursor, bool correct, bool windowMode) {
        var frame = new FrozenDesktop(layout, windowMode);
        try {
            // Allocate only physical tiles, not the potentially huge gaps between screens.
            var order = Enumerable.Range(0,layout.Length).OrderByDescending(n => layout[n].Bounds.Contains(cursor)).ToArray();
            var sdr = order.Where(i => !correct || layout[i].White==0).ToArray();
            var hdr = order.Except(sdr).ToArray();
            Action readSdr = () => Parallel.ForEach(sdr, new ParallelOptions { MaxDegreeOfParallelism=4 },
                i => frame.Images[i]=frame.ReadSdr(i,layout[i].Bounds));
            // Start HDR without waiting for SDR readback. Keep only one FP16 worker live.
            Action readHdr = () => {
                foreach (int i in hdr) {
                    var area = layout[i].Bounds;
                    var single = new[] { area };
                    bool warning;
                    frame.Images[i] = HdrCapture.CaptureConfirmed(area,layout,HdrCapture.LiveOutputs,delegate {},
                        () => HdrCapture.TryCapture(area,single), screens => CaptureCore.Capture(area,screens),out warning);
                    if (warning) frame.warnings.Add(area);
                }
            };
            if (hdr.Length==0) readSdr();
            else if (sdr.Length==0) readHdr();
            else Parallel.Invoke(readHdr,readSdr);
            return frame;
        } catch { frame.Dispose(); throw; }
    }

    internal void Validate() { HdrCapture.RequireLayout(layout,HdrCapture.LiveOutputs()); }
    internal bool HasWarning(Rectangle area) { return warnings.Any(r => r.IntersectsWith(area)); }
    internal Bitmap Crop(Rectangle area) {
        CaptureCore.ValidateCaptureArea(area);
        var result = new Bitmap(area.Width,area.Height,PixelFormat.Format24bppRgb);
        try {
            using (var g = Graphics.FromImage(result)) {
                g.Clear(Color.Black);
                for (int i=0; i<Images.Length; ++i) {
                    var screen = layout[i].Bounds;
                    var part = Rectangle.Intersect(screen,area);
                    if (part.Width<=0 || part.Height<=0) continue;
                    var dest = part; dest.Offset(-area.X,-area.Y);
                    part.Offset(-screen.X,-screen.Y);
                    g.DrawImage(Images[i],dest,part,GraphicsUnit.Pixel);
                }
            }
            return result;
        } catch { result.Dispose(); throw; }
    }
    public void Dispose() {
        for (int i=0;i<Images.Length;++i) {
            if (Images[i]!=null) { Images[i].Dispose(); Images[i]=null; }
            if (dibs[i]!=IntPtr.Zero) { DeleteObject(dibs[i]); dibs[i]=IntPtr.Zero; }
        }
    }
}

internal static class HdrCapture {
    const int Fp16Format = 10; // DXGI_FORMAT_R16G16B16A16_FLOAT; linear scRGB, not PQ.
    const int MaxDimension = 16384; // D3D11_TEXTURE2D dimension limit.
    const int MaxBytes = 256 * 1024 * 1024;
    const int MaxTiles = 32;
    const int MaxRequestBytes = 8192;
    const int Protocol = 0x31364448; // "HD61", little endian.
    internal const string WorkerArgument = "--screenshot-hdr-fp16-worker-v1";

    internal enum CaptureStatus { Captured, SdrOnly, Unavailable }
    internal sealed class Result {
        internal readonly CaptureStatus Status;
        internal readonly Tile[] Tiles;
        internal readonly string Reason;
        internal Result(CaptureStatus status, Tile[] tiles, string reason) { Status = status; Tiles = tiles; Reason = reason; }
    }

    internal static Output[] LiveOutputs(){return ReadOutputs(null);}

    internal static void RequireLayout(Output[] layout,Output[] now){
        if(layout.Length==0||layout.Length!=now.Length||layout.Any(r=>String.IsNullOrEmpty(r.Identity)||
            now.Count(n=>n.Bounds==r.Bounds&&n.Identity==r.Identity&&n.Handle==r.Handle&&n.White==r.White)!=1))
            throw new InvalidOperationException("画面構成が変わりました。もう一度選択してください。");
    }
    // Do not publish pixels if geometry was invalidated during acquisition.
    internal static Bitmap CaptureConfirmed(Rectangle area,Output[] layout,Func<Output[]> live,
        Action checkWindow,Func<Result> readHdr,Func<Rectangle[],Bitmap> readSdr,out bool warning,bool enableCorrection=true){
        CaptureCore.ValidateCaptureArea(area);
        Action requireCurrent=()=>{
            RequireLayout(layout,live());
            checkWindow();
        };
        var screens=layout.Select(r=>r.Bounds).ToArray();
        requireCurrent();var hdr=enableCorrection?readHdr():null;
        if(enableCorrection)requireCurrent();
        warning=hdr!=null&&hdr.Status==CaptureStatus.Unavailable;
        if(hdr!=null&&hdr.Status==CaptureStatus.Captured){
            var sdr=screens.Where(s=>!hdr.Tiles.Any(t=>t.Bounds==Rectangle.Intersect(area,s))).ToArray();
            var frame=readSdr(sdr);bool preserve=false;
            try {
                try { Composite(frame,area,hdr.Tiles); }
                catch(Exception e) { if(!IsCaptureFailure(e)&&!(e is ExternalException))throw; warning=true; }
                if(!warning){requireCurrent();preserve=true;return frame;}
            }finally{if(!preserve)frame.Dispose();}
            requireCurrent();
        }
        var normal=readSdr(screens);
        try{requireCurrent();return normal;}catch{normal.Dispose();throw;}
    }

    // Call before showing selection overlays, with PerMonitorV2 physical bounds.
    // This returns only HDR tiles; the caller owns tone mapping, existing GDI SDR pixels and any mask.
    // Never returns a partially valid HDR shot. SdrOnly and Unavailable contain no pixels.
    internal static Result TryCapture(Rectangle area, Rectangle[] screens) {
        try {
            ValidateRequest(area, screens);
            var shot = Plan(area, screens, ReadOutputs(area));
            if (shot.Length == 0) return new Result(CaptureStatus.SdrOnly, new Tile[0], null);
            var bounds = Array.ConvertAll(shot, p => p.Bounds);
            var whites = Array.ConvertAll(shot, p => p.Output.White.Value);
            var tiles = Exchange(WorkerArgument, bounds, whites, 12000, EncodeRequest(area, screens, shot));
            return new Result(CaptureStatus.Captured, tiles, null);
        } catch (Exception ex) {
            if (!IsCaptureFailure(ex)) throw;
            return new Result(CaptureStatus.Unavailable, new Tile[0], ex.Message);
        }
    }

    // Call first in Main, before creating Home, reading settings or loading an image.
    // true = private argument consumed, including malformed requests; immediately return from Main.
    internal static bool RunWorker(string[] args) {
        if (args == null || args.Length == 0 || args[0] != WorkerArgument) return false;
        Environment.ExitCode = 2;
        try {
            if(args.Length!=1||!HasAppParentPipes())return true;
            string request=ReadRequest(Console.OpenStandardInput());
            args=request.Split(' ');
            if(args.Length<5||args.Length>MaxTiles+4||args[0]!=WorkerArgument)return true;
            var area = ParseRect(args[1]);
            int count = Int32.Parse(args[2], CultureInfo.InvariantCulture);
            if (count < 1 || count > MaxTiles || args.Length != count + 4) return true;
            var screens = new Rectangle[count];
            for (int i = 0; i < count; ++i) screens[i] = ParseRect(args[3 + i]);
            ValidateRequest(area, screens);
            var plan = Plan(area, screens, ReadOutputs(area));
            if (plan.Length == 0 || request != EncodeRequest(area, screens, plan)) return true;

            var tiles = new Tile[plan.Length];
            using (var capture = new GraphicsCapture()) {
                for (int i = 0; i < tiles.Length; ++i) {
                    var p = plan[i];
                    tiles[i] = new Tile(p.Bounds, p.Output.White.Value,
                        capture.Read(p.Output.Handle, true, p.Output.Bounds.Size, p.Crop, null));
                }
            }
            if (request != EncodeRequest(area, screens, Plan(area, screens, ReadOutputs(area)))) return true;
            WriteTiles(Console.OpenStandardOutput(), tiles);
            Environment.ExitCode = 0;
        } catch (Exception ex) {
            if (!IsCaptureFailure(ex)) throw;
            // No partial payload, no UI, and nothing written to disk on the failure path.
            Environment.ExitCode = 3;
        }
        return true;
    }

    // The kernel implements anonymous pipes as local named-pipe objects.
    // Bind both endpoints to the live, same-image parent rather than accepting
    // arbitrary FILE_TYPE_PIPE handles (including endpoints on another host).
    internal static bool HasAppParentPipes(){
        using(var self=Process.GetCurrentProcess()){
            ProcessBasic info;int size=Marshal.SizeOf(typeof(ProcessBasic));
            if(NtQueryInformationProcess(self.Handle,0,out info,size,IntPtr.Zero)!=0)return false;
            long id=info.ParentId.ToInt64();if(id<=0||id>Int32.MaxValue)return false;
            uint parentId=(uint)id;
            var input=GetStdHandle(-10);var output=GetStdHandle(-11);
            uint a,b,c,d;
            if(GetFileType(input)!=3||GetFileType(output)!=3||
                !GetNamedPipeServerProcessId(input,out a)||!GetNamedPipeClientProcessId(input,out b)||
                !GetNamedPipeServerProcessId(output,out c)||!GetNamedPipeClientProcessId(output,out d)||
                a!=parentId||b!=parentId||c!=parentId||d!=parentId)return false;
            using(var parent=Process.GetProcessById((int)id))
                return !parent.HasExited&&parent.SessionId==self.SessionId&&
                    String.Equals(parent.MainModule.FileName,self.MainModule.FileName,StringComparison.OrdinalIgnoreCase);
        }
    }

    static string ReadRequest(Stream input){
        using(input){
            var chars=new StringBuilder();int value;
            while((value=input.ReadByte())!=-1){
                if(value<32||value>126||chars.Length>=MaxRequestBytes)throw new InvalidDataException("Invalid HDR worker request");
                chars.Append((char)value);
            }
            return chars.ToString();
        }
    }

    static bool IsCaptureFailure(Exception ex) {
        return ex is IOException || ex is InvalidDataException || ex is TimeoutException || ex is NotSupportedException ||
            ex is COMException || ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException ||
            ex is ArgumentException || ex is FormatException || ex is OverflowException ||
            ex is DllNotFoundException || ex is EntryPointNotFoundException;
    }

    internal sealed class Output {
        internal readonly Rectangle Bounds;
        internal readonly IntPtr Handle;
        internal readonly string Identity;
        internal readonly uint? White; // null = unknown, 0 = definitely SDR (including WCG), otherwise HDR.
        internal Output(Rectangle bounds, IntPtr handle, string identity, uint? white) {
            Bounds = bounds; Handle = handle; Identity = identity; White = white;
        }
    }
    internal sealed class Slice {
        internal readonly Output Output;
        internal readonly Rectangle Bounds, Crop;
        internal Slice(Output output, Rectangle bounds) {
            Output = output; Bounds = bounds;
            Crop = new Rectangle(bounds.X - output.Bounds.X, bounds.Y - output.Bounds.Y, bounds.Width, bounds.Height);
        }
    }

    internal static Slice[] Plan(Rectangle area, Rectangle[] screens, Output[] outputs) {
        ValidateRequest(area, screens);
        var hdr = new List<Slice>();
        var covered = new List<Rectangle>();
        long bytes = 0;
        foreach (var screen in screens) {
            if (!screen.IntersectsWith(area)) continue;
            var bounds = Rectangle.Intersect(area, screen);
            Output selected = null;
            foreach (var output in outputs) {
                if (output.Bounds != screen) continue;
                if (selected != null) throw new NotSupportedException("Ambiguous display bounds");
                selected = output;
            }
            if (selected == null || !selected.White.HasValue) throw new NotSupportedException("Cannot establish output HDR mode or SDR white level");
            foreach (var prior in covered)
                if (prior.IntersectsWith(bounds)) throw new NotSupportedException("Overlapping display bounds");
            covered.Add(bounds);
            if (selected.White.Value == 0) continue;
            bytes += ByteCount(bounds);
            if (bytes > MaxBytes) throw new NotSupportedException("FP16 capture exceeds its byte budget");
            hdr.Add(new Slice(selected, bounds));
        }
        foreach (var output in outputs) {
            if (output.Bounds.IntersectsWith(area) && Array.IndexOf(screens, output.Bounds) < 0)
                throw new NotSupportedException("Display topology changed");
        }
        if (covered.Count == 0) throw new NotSupportedException("No display intersects the capture area");
        return hdr.ToArray();
    }

    static void ValidateRequest(Rectangle area, Rectangle[] screens) {
        CaptureCore.ValidateCaptureArea(area);
        if (!ValidRect(area) || screens == null || screens.Length < 1 || screens.Length > MaxTiles)
            throw new ArgumentException("Invalid HDR capture geometry");
        foreach (var s in screens) if (!ValidRect(s)) throw new ArgumentException("Invalid display bounds");
    }
    static bool ValidRect(Rectangle r) {
        return r.Width > 0 && r.Height > 0 && (long)r.X + r.Width <= Int32.MaxValue && (long)r.Y + r.Height <= Int32.MaxValue;
    }
    static Rectangle ParseRect(string arg) {
        var c = arg.Split(',');
        if (c.Length != 4) throw new FormatException("Invalid HDR rectangle argument");
        var n = Array.ConvertAll(c, s => Int32.Parse(s, CultureInfo.InvariantCulture));
        return new Rectangle(n[0], n[1], n[2], n[3]);
    }
    static string RectArg(Rectangle b) {
        return String.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", b.X, b.Y, b.Width, b.Height);
    }
    static string EncodeRequest(Rectangle area, Rectangle[] screens, Slice[] shot) {
        var text = new StringBuilder(WorkerArgument).Append(' ').Append(RectArg(area)).Append(' ')
            .Append(screens.Length.ToString(CultureInfo.InvariantCulture));
        foreach (var b in screens) text.Append(' ').Append(RectArg(b));
        text.Append(" v1");
        foreach (var p in shot) text.Append(':').Append(p.Output.Identity).Append(',')
            .Append(p.Output.White.Value.ToString(CultureInfo.InvariantCulture)).Append(',').Append(RectArg(p.Output.Bounds));
        return text.ToString();
    }

    static string PathIdentity(PathInfo p){
        return String.Format(CultureInfo.InvariantCulture, "{0:X8}.{1:X8}.{2:X8}.{3:X8}.{4:X8}.{5:X8}.{6:X8}",
            p.Source.Adapter.High,p.Source.Adapter.Low,p.Source.Id,p.Target.Adapter.High,p.Target.Adapter.Low,p.Target.Id,p.Target.Rotation);
    }

    static Output[] ReadOutputs(Rectangle? area) {
        const uint onlyActivePaths = 2;
        PathInfo[] paths = null;
        uint gotPaths = 0;
        for (int attempt = 0; attempt < 3; ++attempt) {
            uint nPaths, nModes;
            RequireWin32(GetDisplayConfigBufferSizes(onlyActivePaths, out nPaths, out nModes), "GetDisplayConfigBufferSizes");
            if (nPaths == 0 || nPaths > 256 || nModes > 1024) throw new NotSupportedException("Unexpected display topology size");
            var candidate = new PathInfo[nPaths];
            int rc = QueryDisplayConfig(onlyActivePaths, ref nPaths, candidate, ref nModes, new ModeInfo[nModes], IntPtr.Zero);
            if (rc == 122) continue; // ERROR_INSUFFICIENT_BUFFER: topology changed while sizing.
            RequireWin32(rc, "QueryDisplayConfig");
            paths = candidate; gotPaths = nPaths; break;
        }
        if (paths == null) throw new NotSupportedException("Display topology is changing");
        var byName = new Dictionary<string, List<PathInfo>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < gotPaths; ++i) {
            var p = paths[i];
            var source = new SourceName { Header = Header(1, Marshal.SizeOf(typeof(SourceName)), p.Source.Adapter, p.Source.Id) };
            RequireWin32(GetSourceName(ref source), "DisplayConfig source name");
            if (String.IsNullOrEmpty(source.GdiName)) throw new NotSupportedException("Missing GDI display source name");
            List<PathInfo> group;
            if (!byName.TryGetValue(source.GdiName, out group)) byName.Add(source.GdiName, group = new List<PathInfo>());
            group.Add(p);
        }

        var outputs = new List<Output>();
        MonitorEnum visit = delegate(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr arg) {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(monitor, ref info)) return false;
            var bounds = Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
            if (area.HasValue&&!bounds.IntersectsWith(area.Value)) return true;
            List<PathInfo> group;
            if (!byName.TryGetValue(info.Device, out group)) { outputs.Add(new Output(bounds,monitor,null,null)); return true; }
            // A cloned source can use GDI only, but both target identities must remain stable.
            string identity=String.Join("+",group.Select(PathIdentity).OrderBy(x=>x,StringComparer.Ordinal));
            uint? white=group.Count==1&&group[0].Target.Available!=0?ReadWhite(group[0].Target):null;
            outputs.Add(new Output(bounds,monitor,identity,white));
            return true;
        };
        if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, visit, IntPtr.Zero))
            throw new NotSupportedException("Cannot enumerate physical monitor bounds");
        return outputs.ToArray();
    }

    static uint? ReadWhite(PathTarget target) {
        var modern = new AdvancedColor2 { Header = Header(15, Marshal.SizeOf(typeof(AdvancedColor2)), target.Adapter, target.Id) };
        if (GetAdvancedColor2(ref modern) != 0) {
            var legacy = new AdvancedColor { Header = Header(9, Marshal.SizeOf(typeof(AdvancedColor)), target.Adapter, target.Id) };
            // Legacy advanced-color=on does not distinguish WCG/ACM from HDR. Do not guess.
            if (GetAdvancedColor(ref legacy) == 0 && (legacy.Flags & 2) == 0) return 0;
            return null;
        }
        if (modern.Mode == 0 || modern.Mode == 1) return 0;
        if (modern.Mode != 2) return null;
        var white = new WhiteLevel { Header = Header(11, Marshal.SizeOf(typeof(WhiteLevel)), target.Adapter, target.Id) };
        if (GetWhiteLevel(ref white) != 0 || white.Value == 0) return null;
        return white.Value;
    }

    static void RequireWin32(int code, string stage) {
        if (code != 0) throw new System.ComponentModel.Win32Exception(code, stage + " (" + code + ")");
    }
    static DeviceHeader Header(uint type, int size, Luid adapter, uint id) {
        return new DeviceHeader { Type = type, Size = (uint)size, Adapter = adapter, Id = id };
    }

    [StructLayout(LayoutKind.Sequential)] struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct PathSource { public Luid Adapter; public uint Id, Mode, Flags; }
    [StructLayout(LayoutKind.Sequential)] struct PathTarget {
        public Luid Adapter;
        public uint Id, Mode, Technology, Rotation, Scaling, RefreshNumerator, RefreshDenominator, Scanline, Available, Flags;
    }
    [StructLayout(LayoutKind.Sequential)] struct PathInfo { public PathSource Source; public PathTarget Target; public uint Flags; }
    // QueryDisplayConfig needs DISPLAYCONFIG_MODE_INFO storage even though the plan uses HMONITOR bounds.
    [StructLayout(LayoutKind.Explicit, Size=64)] struct ModeInfo { [FieldOffset(16)] public ulong UnionAlignment; }
    [StructLayout(LayoutKind.Sequential)] struct DeviceHeader { public uint Type, Size; public Luid Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct SourceName {
        public DeviceHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string GdiName;
    }
    [StructLayout(LayoutKind.Sequential)] struct AdvancedColor2 { public DeviceHeader Header; public uint Flags, Encoding, Bits, Mode; }
    [StructLayout(LayoutKind.Sequential)] struct AdvancedColor { public DeviceHeader Header; public uint Flags, Encoding, Bits; }
    [StructLayout(LayoutKind.Sequential)] struct WhiteLevel { public DeviceHeader Header; public uint Value; }
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct MonitorInfo {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string Device;
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate bool MonitorEnum(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);
    [DllImport("kernel32.dll", ExactSpelling=true)] static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32.dll", ExactSpelling=true)] static extern uint GetFileType(IntPtr handle);
    [StructLayout(LayoutKind.Sequential)] struct ProcessBasic {
        public IntPtr ExitStatus,Peb,Affinity,Priority,ProcessId,ParentId;
    }
    [DllImport("ntdll.dll",ExactSpelling=true)] static extern int NtQueryInformationProcess(IntPtr handle,int kind,out ProcessBasic info,int length,IntPtr returned);
    [DllImport("kernel32.dll",ExactSpelling=true)] static extern bool GetNamedPipeServerProcessId(IntPtr handle,out uint pid);
    [DllImport("kernel32.dll",ExactSpelling=true)] static extern bool GetNamedPipeClientProcessId(IntPtr handle,out uint pid);
    [DllImport("user32.dll", ExactSpelling=true)] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnum callback, IntPtr arg);
    [DllImport("user32.dll", EntryPoint="GetMonitorInfoW", ExactSpelling=true)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", ExactSpelling=true)] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll", ExactSpelling=true)] static extern int QueryDisplayConfig(uint flags, ref uint nPaths, [Out] PathInfo[] paths,
        ref uint nModes, [Out] ModeInfo[] modes, IntPtr topology);
    [DllImport("user32.dll", EntryPoint="DisplayConfigGetDeviceInfo", ExactSpelling=true)] static extern int GetSourceName(ref SourceName source);
    [DllImport("user32.dll", EntryPoint="DisplayConfigGetDeviceInfo", ExactSpelling=true)] static extern int GetAdvancedColor2(ref AdvancedColor2 color);
    [DllImport("user32.dll", EntryPoint="DisplayConfigGetDeviceInfo", ExactSpelling=true)] static extern int GetAdvancedColor(ref AdvancedColor color);
    [DllImport("user32.dll", EntryPoint="DisplayConfigGetDeviceInfo", ExactSpelling=true)] static extern int GetWhiteLevel(ref WhiteLevel white);

    internal sealed class Tile {
        internal readonly Rectangle Bounds; // Physical virtual-desktop pixels.
        internal readonly uint SdrWhiteLevel; // Units of 80 nits / 1000.
        internal readonly byte[] Rgba16; // Packed top-down little-endian binary16, R G B A.
        internal Tile(Rectangle bounds, uint white, byte[] data) { Bounds = bounds; SdrWhiteLevel = white; Rgba16 = data; }
    }

    // Normalize linear scRGB to the output's SDR white, then apply a soft
    // highlight shoulder. This provisional curve is not a Snipping Tool match.
    internal static void Composite(Bitmap frame, Rectangle area, Tile[] tiles) {
        var format=frame.PixelFormat;
        int bytesPerPixel=format==PixelFormat.Format32bppArgb?4:(format==PixelFormat.Format24bppRgb?3:0);
        if (frame.Size != area.Size || bytesPerPixel==0)
            throw new ArgumentException("Invalid HDR composition target");
        foreach (var tile in tiles)
            if (!area.Contains(tile.Bounds) || tile.SdrWhiteLevel == 0 || tile.Rgba16.Length != ByteCount(tile.Bounds))
                throw new InvalidDataException("Invalid HDR composition tile");
        foreach (var tile in tiles) {
            Rectangle bounds = tile.Bounds; bounds.Offset(-area.X, -area.Y);
            var locked = frame.LockBits(bounds, ImageLockMode.WriteOnly, format);
            try {
                var row = new byte[bounds.Width * bytesPerPixel];
                float normalize = 1000f / tile.SdrWhiteLevel;
                var raw = tile.Rgba16;
                for (int y = 0, i = 0; y < bounds.Height; ++y) {
                    for (int x = 0, j = 0; x < bounds.Width; ++x, i += 8, j += bytesPerPixel) {
                        float r = HalfLinear[raw[i] | raw[i+1] << 8] * normalize;
                        float g = HalfLinear[raw[i+2] | raw[i+3] << 8] * normalize;
                        float b = HalfLinear[raw[i+4] | raw[i+5] << 8] * normalize;
                        float peak = Math.Max(r, Math.Max(g,b)), scale = 1;
                        if (peak > .75f) { float excess = peak - .75f; scale = (.75f + .25f * excess / (.25f + excess)) / peak; }
                        row[j] = EncodeSrgb(b * scale); row[j+1] = EncodeSrgb(g * scale);
                        row[j+2] = EncodeSrgb(r * scale); if(bytesPerPixel==4)row[j+3] = 255;
                    }
                    Marshal.Copy(row, 0, IntPtr.Add(locked.Scan0, y * locked.Stride), row.Length);
                }
            } finally { frame.UnlockBits(locked); }
        }
    }

    static readonly float[] HalfLinear = MakeHalfTable();
    static float[] MakeHalfTable() {
        var values = new float[65536];
        for (int i = 0; i < 0x7c00; ++i) {
            int e = i >> 10, m = i & 1023;
            values[i] = e == 0 ? m / 16777216f : (float)((1 + m / 1024.0) * Math.Pow(2, e - 15));
        }
        return values;
    }
    static readonly byte[] SrgbTable = MakeSrgbTable();
    static byte[] MakeSrgbTable() {
        var table = new byte[4097];
        for (int i = 0; i < table.Length; ++i) {
            double v = i / 4096.0;
            table[i] = (byte)Math.Round(255 * (v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1/2.4) - .055));
        }
        return table;
    }
    static byte EncodeSrgb(float v) { return SrgbTable[(int)(4096f * Math.Min(1f, v) + .5f)]; }

    static int ByteCount(Rectangle bounds) {
        long n = (long)bounds.Width * bounds.Height * 8;
        if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.Width > MaxDimension || bounds.Height > MaxDimension || n > MaxBytes)
            throw new InvalidDataException("Unsupported FP16 dimensions");
        return (int)n;
    }

    internal static void WriteTiles(Stream output, Tile[] tiles) {
        using (var writer = new BinaryWriter(output)) {
            writer.Write(Protocol); writer.Write(tiles.Length);
            foreach (var tile in tiles) {
                writer.Write(tile.Bounds.X); writer.Write(tile.Bounds.Y);
                writer.Write(tile.Bounds.Width); writer.Write(tile.Bounds.Height);
                writer.Write(tile.SdrWhiteLevel); writer.Write(tile.Rgba16.Length);
                writer.Write(tile.Rgba16);
            }
        }
    }

    static Tile[] ReadTiles(Stream input, Rectangle[] expected, uint[] whites) {
        using (var reader = new BinaryReader(input)) {
            if (reader.ReadInt32() != Protocol || reader.ReadInt32() != expected.Length)
                throw new InvalidDataException("Invalid HDR worker header");
            var tiles = new Tile[expected.Length];
            for (int i = 0; i < tiles.Length; ++i) {
                var b = new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                uint white = reader.ReadUInt32(); int size = reader.ReadInt32();
                if (b != expected[i] || white != whites[i] || size != ByteCount(b))
                    throw new InvalidDataException("Unexpected HDR worker tile");
                var bytes = reader.ReadBytes(size);
                if (bytes.Length != size) throw new EndOfStreamException("Incomplete HDR worker tile");
                tiles[i] = new Tile(b, white, bytes);
            }
            if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("Trailing HDR worker output");
            return tiles;
        }
    }

    // One hidden same-EXE process; anonymous redirected binary stdout only, no file or named endpoint.
    internal static Tile[] Exchange(string args, Rectangle[] expected, uint[] whites, int timeoutMs,string privateRequest=null) {
        if (expected.Length == 0 || expected.Length > MaxTiles || expected.Length != whites.Length)
            throw new InvalidDataException("Invalid HDR tile count");
        long bytes = 0;
        for (int i = 0; i < expected.Length; ++i) {
            bytes += ByteCount(expected[i]);
            if (whites[i] == 0 || bytes > MaxBytes) throw new InvalidDataException("Invalid HDR tile budget or white level");
        }
        var start = new ProcessStartInfo {
            FileName = System.Reflection.Assembly.GetExecutingAssembly().Location,
            Arguments = args, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardInput=privateRequest!=null
        };
        var clock = Stopwatch.StartNew();
        using (var proc = Process.Start(start)) {
            Task<Tile[]> reading = null;
            Task writing = null;
            try {
                if(privateRequest!=null){
                    var data=Encoding.ASCII.GetBytes(privateRequest);
                    if(data.Length>MaxRequestBytes)throw new InvalidDataException("HDR worker request is too large");
                    writing=Task.Factory.StartNew(()=>{using(var input=proc.StandardInput.BaseStream)input.Write(data,0,data.Length);},
                        CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                }
                var pipe = proc.StandardOutput.BaseStream;
                reading = Task.Factory.StartNew(() => ReadTiles(pipe, expected, whites), CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default);
                if ((writing!=null&&!writing.Wait(Math.Max(0,timeoutMs-(int)clock.ElapsedMilliseconds))) ||
                    !reading.Wait(Math.Max(0, timeoutMs - (int)clock.ElapsedMilliseconds)) ||
                    !proc.WaitForExit(Math.Max(0, timeoutMs - (int)clock.ElapsedMilliseconds)))
                    throw new TimeoutException("HDR worker timed out");
                if (proc.ExitCode != 0) throw new IOException("HDR worker failed: " + proc.ExitCode);
                return reading.Result;
            } catch (AggregateException ex) {
                throw new IOException("HDR worker returned no complete frame", ex.GetBaseException());
            } finally {
                if (!proc.HasExited) {
                    try { proc.Kill(); }
                    catch (InvalidOperationException) { if (!proc.HasExited) throw; }
                    if (!proc.WaitForExit(2000)) throw new IOException("HDR worker did not exit after termination");
                }
                if (reading != null && !reading.IsCompleted) {
                    try { reading.Wait(1000); } catch (AggregateException) { /* failure already reported */ }
                }
                if(writing!=null&&!writing.IsCompleted){try{writing.Wait(1000);}catch(AggregateException){}}
            }
        }
    }

    // Shared capture primitive for owned synthetic HWND acceptance; no worker CLI HWND route.
    internal static byte[] CaptureOwnedWindow(IntPtr hwnd, Size size, Rectangle crop, Action pump) {
        uint owner;
        if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out owner) == 0 || owner != GetCurrentProcessId())
            throw new InvalidOperationException("Capture fixture must belong to the current process");
        using (var capture = new GraphicsCapture()) return capture.Read(hwnd, false, size, crop, pump);
    }

    sealed class GraphicsCapture : IDisposable {
        IntPtr device, context, wrappedDevice;
        bool roInitialized;

        internal GraphicsCapture() {
            IntPtr dxgi = IntPtr.Zero, wrapped = IntPtr.Zero, support = IntPtr.Zero;
            bool ready = false;
            try {
                Check(RoInitialize(Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? 0u : 1u), "RoInitialize");
                roInitialized = true;
                support = Factory("Windows.Graphics.Capture.GraphicsCaptureSession", "2224a540-5974-49aa-b232-0882536f4cb5");
                byte supported;
                Check(Method<ReadBool>(support, 6)(support, out supported), "GraphicsCaptureSession.IsSupported");
                if (supported == 0) throw new NotSupportedException("Windows Graphics Capture is unavailable");
                Check(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7,
                    out device, IntPtr.Zero, out context), "D3D11CreateDevice");
                dxgi = Interface(device, "54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out wrapped), "CreateDirect3D11DeviceFromDXGIDevice");
                wrappedDevice = Interface(wrapped, "a37624ab-8d5f-4650-9d3e-9eae3d9bc670");
                ready = true;
            } finally {
                Release(wrapped); Release(dxgi); Release(support);
                if (!ready) Dispose();
            }
        }

        // One item, one frame, one cropped CPU staging texture. Reuse only the device within the shot.
        internal byte[] Read(IntPtr target, bool monitor, Size expected, Rectangle crop, Action pump) {
            IntPtr interop = IntPtr.Zero, item = IntPtr.Zero, statics = IntPtr.Zero, pool = IntPtr.Zero,
                session = IntPtr.Zero, cursor = IntPtr.Zero, frame = IntPtr.Zero, surface = IntPtr.Zero,
                access = IntPtr.Zero, texture = IntPtr.Zero, staging = IntPtr.Zero;
            try {
                int count = ByteCount(crop);
                if (crop.X < 0 || crop.Y < 0 || crop.Width > expected.Width - crop.X || crop.Height > expected.Height - crop.Y ||
                    expected.Width > MaxDimension || expected.Height > MaxDimension)
                    throw new InvalidDataException("FP16 crop lies outside its source");
                interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", "3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
                var iid = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
                Check(Method<TargetItem>(interop, monitor ? 4 : 3)(interop, target, ref iid, out item),
                    monitor ? "CreateForMonitor" : "CreateForWindow");
                NativeSize size;
                Check(Method<ReadSize>(item, 7)(item, out size), "CaptureItem.Size");
                if (size.Width != expected.Width || size.Height != expected.Height)
                    throw new InvalidDataException("Capture item dimensions changed");
                statics = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", "589b103f-6bbc-5df5-a991-02e28b3b66d5");
                Check(Method<CreatePool>(statics, 6)(statics, wrappedDevice, Fp16Format, 2, size, out pool), "CreateFreeThreaded(FP16)");
                Check(Method<MakeSession>(pool, 10)(pool, item, out session), "CreateCaptureSession");
                cursor = Interface(session, "2c39ae40-7d2e-5044-804e-8b6799d4cf9e");
                Check(Method<WriteBool>(cursor, 7)(cursor, 0), "IsCursorCaptureEnabled=false");
                Check(Method<NoArgs>(session, 6)(session), "StartCapture");
                var next = Method<ReadPointer>(pool, 7);
                var timer = Stopwatch.StartNew();
                while (frame == IntPtr.Zero && timer.ElapsedMilliseconds < 4000) {
                    if (pump != null) pump();
                    Check(next(pool, out frame), "TryGetNextFrame");
                    if (frame == IntPtr.Zero) Thread.Sleep(12);
                }
                if (frame == IntPtr.Zero) throw new TimeoutException("No FP16 frame arrived");
                NativeSize content;
                Check(Method<ReadSize>(frame, 8)(frame, out content), "Frame.ContentSize");
                if (content.Width != size.Width || content.Height != size.Height) throw new InvalidDataException("Capture frame resized");
                Check(Method<ReadPointer>(frame, 6)(frame, out surface), "Frame.Surface");
                access = Interface(surface, "a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
                iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Check(Method<GetInterface>(access, 3)(access, ref iid, out texture), "Surface.GetInterface(Texture2D)");
                TextureDesc desc;
                Method<GetDesc>(texture, 10)(texture, out desc);
                if (desc.Format != Fp16Format || desc.Width != size.Width || desc.Height != size.Height ||
                    desc.ArraySize != 1 || desc.MipLevels != 1 || desc.SampleCount != 1)
                    throw new InvalidDataException("Unexpected capture texture layout");
                desc.Width = (uint)crop.Width; desc.Height = (uint)crop.Height;
                desc.Usage = 3; desc.BindFlags = 0; desc.CpuAccess = 0x20000; desc.MiscFlags = 0;
                Check(Method<CreateTexture>(device, 5)(device, ref desc, IntPtr.Zero, out staging), "CreateTexture2D(staging)");
                var box = new Box { Left = (uint)crop.Left, Top = (uint)crop.Top, Right = (uint)crop.Right, Bottom = (uint)crop.Bottom, Back = 1 };
                Method<CopyRegion>(context, 46)(context, staging, 0, 0, 0, 0, texture, 0, ref box);
                return ReadRows(staging, crop.Width, crop.Height, count);
            } finally {
                Release(staging); Release(texture); Release(access); Release(surface); Release(cursor);
                Close(frame); Close(session); Close(pool);
                Release(item); Release(statics); Release(interop);
            }
        }

        byte[] ReadRows(IntPtr staging, int width, int height, int count) {
            Mapped map;
            Check(Method<MapResource>(context, 14)(context, staging, 0, 1, 0, out map), "Map(staging)");
            try {
                int row = width * 8;
                if (map.Data == IntPtr.Zero || map.RowPitch < row || (long)map.RowPitch * height > Int32.MaxValue)
                    throw new InvalidDataException("Unexpected FP16 row pitch");
                var result = new byte[count];
                for (int y = 0; y < height; ++y)
                    Marshal.Copy(IntPtr.Add(map.Data, y * (int)map.RowPitch), result, y * row, row);
                return result;
            } finally { Method<Unmap>(context, 15)(context, staging, 0); }
        }

        public void Dispose() {
            Release(wrappedDevice); wrappedDevice = IntPtr.Zero;
            Release(context); context = IntPtr.Zero;
            Release(device); device = IntPtr.Zero;
            if (roInitialized) { RoUninitialize(); roInitialized = false; }
        }
    }

    static void Check(int hr, string stage) { if (hr < 0) throw new COMException(stage + " (0x" + hr.ToString("X8") + ")", hr); }
    static T Method<T>(IntPtr self, int index) where T : class {
        if (self == IntPtr.Zero) throw new InvalidDataException("Missing capture interface");
        IntPtr ptr = Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), index * IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr, typeof(T));
    }
    static IntPtr Factory(string name, string iid) {
        IntPtr str, factory; var id = new Guid(iid);
        Check(WindowsCreateString(name, (uint)name.Length, out str), "WindowsCreateString");
        try { Check(RoGetActivationFactory(str, ref id, out factory), name); return factory; }
        finally { WindowsDeleteString(str); }
    }
    static IntPtr Interface(IntPtr self, string iid) {
        var id = new Guid(iid); IntPtr ptr;
        Check(Marshal.QueryInterface(self, ref id, out ptr), "QueryInterface " + iid);
        return ptr;
    }
    static void Release(IntPtr ptr) { if (ptr != IntPtr.Zero) Marshal.Release(ptr); }
    static void Close(IntPtr ptr) {
        if (ptr == IntPtr.Zero) return;
        IntPtr closable = IntPtr.Zero;
        try {
            var id = new Guid("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
            // Cleanup must not mask the capture failure or skip release of other native objects.
            if (Marshal.QueryInterface(ptr, ref id, out closable) >= 0) Method<NoArgs>(closable, 6)(closable);
        } finally { Release(closable); Release(ptr); }
    }

    [StructLayout(LayoutKind.Sequential)] struct NativeSize { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] struct TextureDesc {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, MiscFlags;
    }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public uint Left, Top, Front, Right, Bottom, Back; }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int NoArgs(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int ReadBool(IntPtr self, out byte value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int WriteBool(IntPtr self, byte value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int ReadSize(IntPtr self, out NativeSize size);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int ReadPointer(IntPtr self, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int TargetItem(IntPtr self, IntPtr target, ref Guid iid, out IntPtr item);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int CreatePool(IntPtr self, IntPtr device, int format, int buffers, NativeSize size, out IntPtr pool);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int MakeSession(IntPtr self, IntPtr item, out IntPtr session);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int GetInterface(IntPtr self, ref Guid iid, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void GetDesc(IntPtr self, out TextureDesc desc);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int CreateTexture(IntPtr self, ref TextureDesc desc, IntPtr initial, out IntPtr texture);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void CopyRegion(IntPtr self, IntPtr dest, uint dstSub, uint x, uint y, uint z, IntPtr src, uint srcSub, ref Box region);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int MapResource(IntPtr self, IntPtr resource, uint sub, uint type, uint flags, out Mapped map);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void Unmap(IntPtr self, IntPtr resource, uint sub);
    [DllImport("combase.dll", ExactSpelling=true)] static extern int RoInitialize(uint type);
    [DllImport("combase.dll", ExactSpelling=true)] static extern void RoUninitialize();
    [DllImport("combase.dll", ExactSpelling=true, CharSet=CharSet.Unicode)] static extern int WindowsCreateString(string s, uint length, out IntPtr hstring);
    [DllImport("combase.dll", ExactSpelling=true)] static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll", ExactSpelling=true)] static extern int RoGetActivationFactory(IntPtr hstring, ref Guid iid, out IntPtr factory);
    [DllImport("d3d11.dll", ExactSpelling=true)] static extern int D3D11CreateDevice(IntPtr adapter, uint type, IntPtr software, uint flags, IntPtr levels, uint levelCount, uint sdk, out IntPtr device, IntPtr level, out IntPtr context);
    [DllImport("d3d11.dll", ExactSpelling=true)] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr wrapped);
    [DllImport("user32.dll", ExactSpelling=true)] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll", ExactSpelling=true)] static extern uint GetCurrentProcessId();
}
