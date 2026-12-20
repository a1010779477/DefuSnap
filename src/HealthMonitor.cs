using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    // Construct and dispose on the thread which owns the WinForms message loop.
    // Only a timestamp crosses from the UI to the worker. Never Invoke a hung UI.
    internal sealed class HealthMonitor : IDisposable
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer { Interval = 500 };
        readonly StallDetector detector = new StallDetector();
        System.Threading.Timer worker;
        long lastBeat;
        int sampling;
        volatile bool disposed;

        public HealthMonitor()
        {
            try {
                pulse.Tick += Beat;
                pulse.Start();
                worker = new System.Threading.Timer(Check, null, 1000, 1000);
            } catch {
                Dispose();
                AppLog.Runtime("界面响应监测未能启动");
            }
        }
        void Beat(object sender, EventArgs args) { Interlocked.Exchange(ref lastBeat, clock.ElapsedMilliseconds); }

        void Check(object state)
        {
            if (disposed || Interlocked.Exchange(ref sampling, 1) != 0) return;
            try {
                long beat = Interlocked.Read(ref lastBeat), now = clock.ElapsedMilliseconds;
                // Check access only when a stall is plausible. No desktop name,
                // window, image, keystroke or other input is read here.
                bool active = now - beat < StallDetector.Threshold || DesktopAvailable();
                int change = detector.Observe(now, beat, active);
                if (disposed) return;
                if (change > 0) AppLog.Hang(change);
                if (change < 0) AppLog.Recovered(-change);
            } catch { /* Health reporting must not be a source of crashes. */ }
            finally { Interlocked.Exchange(ref sampling, 0); }
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (worker != null) worker.Dispose();
            pulse.Tick -= Beat;
            pulse.Dispose();
        }

        // One positive duration at the start of a stall, one negative on recovery.
        // Do not charge long sampling gaps (sleep, process suspension, debugger)
        // or an inaccessible lock screen to the application.
        internal sealed class StallDetector
        {
            internal const int Threshold = 8000;
            long sampled, previousBeat, since, excluded;
            bool reported;
            internal int Observe(long now, long beat, bool active)
            {
                long gap = now - sampled;
                sampled = now;
                if (gap > 3500 || !active) {
                    if (!reported) since = now;
                    else excluded += Math.Max(0, gap);
                }
                if (beat != previousBeat) {
                    previousBeat = beat;
                    long duration = beat - since - excluded;
                    since = Math.Max(since, beat);
                    excluded = 0;
                    if (reported) {
                        reported = false;
                        return -(int)Math.Min(int.MaxValue, Math.Max(Threshold, duration));
                    }
                }
                if (!active || reported || now - since < Threshold) return 0;
                reported = true;
                return (int)Math.Min(int.MaxValue, now - since);
            }
        }

        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        static bool DesktopAvailable()
        {
            IntPtr desk = OpenInputDesktop(0, false, 1); // DESKTOP_READOBJECTS
            if (desk == IntPtr.Zero) return false;
            CloseDesktop(desk);
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus {
            internal uint Length, Load;
            internal ulong Total, Available, Page, FreePage, Virtual, FreeVirtual, Extended;
        }
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        struct NativeInfo { [FieldOffset(0)] internal ushort Architecture; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")] static extern void GetNativeSystemInfo(out NativeInfo info);
        [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt, uint mode);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint dx, out uint dy);

        internal static string MemoryInfo()
        {
            var info = new StringBuilder();
            try {
                var m = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
                if (GlobalMemoryStatusEx(ref m))
                    info.AppendFormat("物理内存可用 {0} / {1} MiB", m.Available >> 20, m.Total >> 20);
            } catch {}
            try {
                using (var p = Process.GetCurrentProcess()) {
                    info.AppendFormat("  进程工作集 {0} MiB  专用内存 {1} MiB", p.WorkingSet64 >> 20, p.PrivateMemorySize64 >> 20);
                    info.AppendFormat("  GDI 对象 {0}  USER 对象 {1}", GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 1));
                }
            } catch {}
            return info.Length == 0 ? "内存信息不可用" : info.ToString().TrimStart();
        }

        static string Architecture()
        {
            try {
                NativeInfo system;
                GetNativeSystemInfo(out system);
                switch (system.Architecture) {
                    case 0: return "x86";
                    case 9: return "x64";
                    case 12: return "ARM64";
                }
            } catch {}
            return Environment.Is64BitOperatingSystem ? "64 位" : "32 位";
        }
        static string Scale(Rectangle r)
        {
            try {
                uint x, y;
                IntPtr monitor = MonitorFromPoint(new Point(r.Left + r.Width/2, r.Top + r.Height/2), 0);
                if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out x, out y) == 0 && x > 0)
                    return Math.Round(x * 100d / 96) + "%";
            } catch {}
            return "缩放未知";
        }
        internal static string EnvironmentInfo()
        {
            var b = new StringBuilder();
            try {
                b.AppendFormat("Windows 内核版本 {0} {1}  进程 {2}  CLR {3}", Environment.OSVersion.Version,
                    Architecture(), Environment.Is64BitProcess ? "x64" : "x86", Environment.Version);
            } catch { b.Append("Windows 版本未知"); }
            try {
                var displays = Screen.AllScreens;
                b.AppendLine().Append("显示器 ").Append(displays.Length);
                for (int i = 0; i < Math.Min(displays.Length, 16); ++i) {
                    var r = displays[i].Bounds;
                    b.AppendFormat("  {0}{1}×{2} {3}", displays[i].Primary ? "主屏 " : "", r.Width, r.Height, Scale(r));
                }
            } catch { b.Append("  显示信息不可用"); }
            return b.AppendLine().Append(MemoryInfo()).ToString();
        }
    }
}
