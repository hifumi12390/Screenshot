using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class HdrCaptureTests {
    static readonly Rectangle Crop = new Rectangle(11, 7, 91, 57);
    static readonly Rectangle PayloadBounds = new Rectangle(-111, -37, Crop.Width, Crop.Height);

    [STAThread] static int Main(string[] args) {
        try {
            if (args.Length == 1 && args[0] == "--owned-fixture") {
                Require(HdrCapture.HasAppParentPipes(),"both redirected pipes belong to the live same-image parent");
                using(var input=new StreamReader(Console.OpenStandardInput(),Encoding.ASCII))
                    Require(input.ReadToEnd()=="owned-window-fixture","request round-trips through anonymous stdin");
                using (var fixture = new Fixture()) {
                    fixture.Show(); fixture.Update(); Application.DoEvents();
                    var bytes = HdrCapture.CaptureOwnedWindow(fixture.Handle, new Size(160,96), Crop, Application.DoEvents);
                    HdrCapture.WriteTiles(Console.OpenStandardOutput(), new[] { new HdrCapture.Tile(PayloadBounds, 1000, bytes) });
                }
                return 0;
            }
            if (args.Length == 1 && args[0] == "--short-pipe") {
                Console.OpenStandardOutput().WriteByte(23); return 0;
            }
            if (args.Length == 1 && args[0] == "--stall-pipe") {
                Thread.Sleep(10000); return 0;
            }
            if (args.Length != 0) throw new InvalidOperationException("Unknown test route (no monitor route in this executable)");
            var layout = new[] {
                new HdrCapture.Output(new Rectangle(-4,-2,4,3),IntPtr.Zero,"left",0),
                new HdrCapture.Output(new Rectangle(1,-1,3,2),IntPtr.Zero,"right",0)
            };
            using (var snapshot = new FrozenDesktop(layout,false)) {
                snapshot.Images[0] = new Bitmap(4,3);
                snapshot.Images[1] = new Bitmap(3,2);
                snapshot.Images[0].SetPixel(3,1,Color.Red);
                snapshot.Images[1].SetPixel(0,0,Color.Blue);
                using(var crop=snapshot.Crop(new Rectangle(-1,-1,3,1))) {
                    snapshot.Images[0].SetPixel(3,1,Color.Green);
                    Require(crop.GetPixel(0,0).ToArgb()==Color.Red.ToArgb() &&
                        crop.GetPixel(1,0).ToArgb()==Color.Black.ToArgb() &&
                        crop.GetPixel(2,0).ToArgb()==Color.Blue.ToArgb(),"frozen crop, origin and gap");
                }
            }
            Console.WriteLine("PASS frozen crop across negative origin, display gap and independent image ownership");
            var tiles = HdrCapture.Exchange("--owned-fixture", new[] {PayloadBounds}, new uint[] {1000}, 12000,"owned-window-fixture");
            var tile = tiles[0];
            Require(tiles.Length == 1 && tile.Bounds == PayloadBounds && tile.SdrWhiteLevel == 1000, "tile metadata");
            Require(tile.Rgba16.Length == Crop.Width * Crop.Height * 8, "packed FP16 length");
            Pixel(tile.Rgba16, 35, 18, 1, 1, 1);
            Pixel(tile.Rgba16, 80, 18, 1, 0, 0);
            Pixel(tile.Rgba16, 35, 49, 0, 1, 0);
            Pixel(tile.Rgba16, 80, 49, 0, 0, 1);
            // A one-pixel origin error moves one of each adjacent pair across a known edge.
            Pixel(tile.Rgba16, 68, 18, 1, 1, 1);
            Pixel(tile.Rgba16, 69, 18, 1, 0, 0);
            Pixel(tile.Rgba16, 35, 40, 1, 1, 1);
            Pixel(tile.Rgba16, 35, 41, 0, 1, 0);
            Console.WriteLine("PASS x64 winexe -> single child -> owned HWND WGC FP16 -> cropped staging -> anonymous stdout; 91x57, 8 RGBA checks");
            var left = new Rectangle(-200, -30, 200, 160);
            var right = new Rectangle(0, 0, 330, 210);
            var far = new Rectangle(330, 0, 180, 210);
            var selection = new Rectangle(-13, -8, 37, 44);
            var outputs = new[] {
                new HdrCapture.Output(left, IntPtr.Zero, "A", 1750),
                new HdrCapture.Output(right, IntPtr.Zero, "B", 0),
                new HdrCapture.Output(far, IntPtr.Zero, "C", null)
            };
            var plan = HdrCapture.Plan(selection, new[] {left,right,far}, outputs);
            Require(plan.Length == 1 && plan[0].Bounds == new Rectangle(-13,-8,13,44) &&
                plan[0].Crop == new Rectangle(187,22,13,44) && plan[0].Output.White == 1750, "mixed SDR/HDR plan");
            Require(HdrCapture.Plan(right, new[] {left,right,far}, outputs).Length == 0, "SDR-only plan");
            outputs[1] = new HdrCapture.Output(right, IntPtr.Zero, "B", 2600);
            plan = HdrCapture.Plan(selection, new[] {left,right,far}, outputs);
            Require(plan.Length == 2 && plan[1].Bounds == new Rectangle(0,0,24,36) && plan[1].Output.White == 2600, "two HDR outputs / separate whites");
            outputs[1] = new HdrCapture.Output(right, IntPtr.Zero, "B", null);
            Reject<NotSupportedException>(() => HdrCapture.Plan(selection, new[] {left,right}, outputs));
            outputs[1] = new HdrCapture.Output(left, IntPtr.Zero, "B", 2600);
            Reject<NotSupportedException>(() => HdrCapture.Plan(left, new[] {left}, outputs));
            CheckDispatch();
            Require(!HdrCapture.RunWorker(new[] {"not-worker"}), "normal entry passes through");
            Require(HdrCapture.RunWorker(new[] {HdrCapture.WorkerArgument,"argv-target-is-not-accepted"}) && Environment.ExitCode != 0, "worker refuses capture targets in argv");
            Environment.ExitCode = 0;
            Require(HdrCapture.TryCapture(Rectangle.Empty, new[] {left}).Status == HdrCapture.CaptureStatus.Unavailable,
                "invalid request fails before any display metadata read");
            SizeOf("PathInfo", 72); SizeOf("ModeInfo", 64); SizeOf("SourceName", 84);
            SizeOf("AdvancedColor2", 36); SizeOf("WhiteLevel", 24); SizeOf("MonitorInfo", 104);
            Reject<IOException>(() => HdrCapture.Exchange("--short-pipe", new[] {PayloadBounds}, new uint[] {1000}, 2000));
            var watch = Stopwatch.StartNew();
            Reject<TimeoutException>(() => HdrCapture.Exchange("--stall-pipe", new[] {PayloadBounds}, new uint[] {1000}, 500));
            Require(watch.ElapsedMilliseconds < 5000, "timed-out child reclaimed within deadline");
            Console.WriteLine("PASS x64 ABI sizes / synthetic output planning / SDR-only / multi-HDR / unknown + ambiguous rejection / CLI guard / short pipe / timeout");
            return 0;
        } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void CheckDispatch() {
        var area=new Rectangle(-8,4,20,12);var screens=new[]{new Rectangle(-20,0,40,40)};
        bool current=true;int hdr=0,sdr=0;
        var original=new[]{new HdrCapture.Output(screens[0],new IntPtr(1),"original",0)};
        Func<HdrCapture.Output[]> live=()=>current?original:new[]{new HdrCapture.Output(screens[0],new IntPtr(1),"replacement",0)};
        Func<Rectangle[],Bitmap> normal=s=>{sdr++;return new Bitmap(20,12);};
        bool warning;
        try {
            using(HdrCapture.CaptureConfirmed(area,original,live,()=>{},()=>{
                hdr++;current=false;return new HdrCapture.Result(HdrCapture.CaptureStatus.Unavailable,new HdrCapture.Tile[0],null);
            },normal,out warning)) {}
            throw new Exception("capture accepted stale display coordinates");
        }catch(InvalidOperationException){Require(hdr==1&&sdr==0,"topology change must not reach GDI fallback");}
        current=true;
        try {
            using(HdrCapture.CaptureConfirmed(new Rectangle(0,0,9000,8000),original,live,()=>{},()=>{hdr++;return null;},normal,out warning)) {}
            throw new Exception("oversized capture reached acquisition");
        }catch(InvalidOperationException){Require(hdr==1&&sdr==0,"oversized capture rejected before worker");}
        using(var frame=HdrCapture.CaptureConfirmed(area,original,live,()=>{},()=>new HdrCapture.Result(HdrCapture.CaptureStatus.Captured,
            new[]{new HdrCapture.Tile(area,1000,new byte[1])},null),normal,out warning))
            Require(frame.Size==area.Size&&sdr==2&&warning,"invalid HDR composition must be discarded and replaced with a fresh GDI frame");
        var large=new Rectangle(0,0,9000,8000);
        Reject<InvalidOperationException>(()=>HdrCapture.Plan(large,new[]{large,new Rectangle(9000,0,1,1)},original));
        using(HdrCapture.CaptureConfirmed(area,original,live,()=>{},()=>{throw new Exception("off must not activate HDR acquisition");},normal,out warning,false))
            Require(!warning&&sdr==3,"HDR off uses only the existing SDR path");
        Console.WriteLine("PASS HDR dispatch rejects replacement at identical coordinates and oversized shots, and reacquires SDR after composition failure");
    }
    static void Require(bool pass, string message) { if (!pass) throw new Exception(message); }
    static void SizeOf(string type, int expected) {
        Require(Marshal.SizeOf(typeof(HdrCapture).GetNestedType(type, BindingFlags.NonPublic)) == expected, type + " ABI size");
    }
    static void Reject<T>(Action test) where T : Exception {
        try { test(); } catch (T) { return; }
        throw new Exception("Expected rejection: " + typeof(T).Name);
    }
    static void Pixel(byte[] data, int x, int y, int r, int g, int b) {
        int p = (y * Crop.Width + x) * 8;
        int[] expected = {r, g, b, 1};
        for (int j = 0; j < 4; ++j) {
            ushort value = BitConverter.ToUInt16(data, p + j * 2);
            bool pass = expected[j] == 0 ? (value & 0x7fff) <= 0x2000 : value >= 0x3b00 && value <= 0x3d00;
            Require(pass, String.Format("pixel {0},{1} channel {2}: 0x{3:x4}", x, y, j, value));
        }
    }

    sealed class Fixture : Form {
        internal Fixture() {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; Location = new Point(160,160);
            ClientSize = new Size(160,96);
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; }
        }
        protected override void OnPaint(PaintEventArgs e) {
            e.Graphics.FillRectangle(Brushes.White, 0, 0, 80, 48);
            e.Graphics.FillRectangle(Brushes.Red, 80, 0, 80, 48);
            e.Graphics.FillRectangle(Brushes.Lime, 0, 48, 80, 48);
            e.Graphics.FillRectangle(Brushes.Blue, 80, 48, 80, 48);
        }
    }
}
