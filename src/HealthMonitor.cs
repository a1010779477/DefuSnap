using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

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
        [DllImport("kernel32.dll")] static extern bool IsProcessorFeaturePresent(uint feature);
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
                    info.AppendFormat("  句柄 {0}  峰值工作集 {1} MiB",p.HandleCount,p.PeakWorkingSet64>>20);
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
        // A copied executable may coexist with an installed build, so the
        // directory must actually match the per-user installer registration.
        internal static string Installation(string app,string folder)
        {
            try{
                if(string.IsNullOrWhiteSpace(folder))return "未匹配安装记录";
                if(!Path.IsPathRooted(folder) || string.IsNullOrWhiteSpace(app))return "来源未知";
                string installed=Path.GetFullPath(folder).TrimEnd('\\','/');
                string current=Path.GetDirectoryName(Path.GetFullPath(app)).TrimEnd('\\','/');
                return string.Equals(installed,current,StringComparison.OrdinalIgnoreCase)?"安装目录运行":"安装目录外运行";
            }catch{return "来源未知";}
        }
        static string Cpu()
        {
            try{
                var label=Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",null) as string;
                if(!string.IsNullOrWhiteSpace(label) && label.Length<140 && label.IndexOfAny(new[]{'\\','/',':','\r','\n'})<0)return label.Trim();
            }catch{}
            return "型号未知";
        }
        static string VersionOf(string library)
        {
            try{
                var v=FileVersionInfo.GetVersionInfo(Path.Combine(Environment.SystemDirectory,library));
                return v.FileMajorPart+"."+v.FileMinorPart+"."+v.FileBuildPart+"."+v.FilePrivatePart;
            }catch{return "未检出";}
        }
        internal static string EnvironmentInfo()
        {
            var b = new StringBuilder();
            try {
                b.AppendFormat("Windows 内核版本 {0} {1}  进程 {2}  CLR {3}", Environment.OSVersion.Version,
                    Architecture(), Environment.Is64BitProcess ? "x64" : "x86", Environment.Version);
            } catch { b.Append("Windows 版本未知"); }
            try{
                Assembly asm=typeof(HealthMonitor).Assembly;
                var paths=StoragePaths.Current;
                string source=paths.Portable?"免安装版":Installation(asm.Location,
                    Registry.GetValue(@"HKEY_CURRENT_USER\"+StoragePaths.InstallerKey,"InstallPath",null) as string);
                b.AppendLine().Append("运行来源 ").Append(source)
                    .Append("  程序版本 ").Append(asm.GetName().Version)
                    .Append("  构建标识 ").Append(asm.ManifestModule.ModuleVersionId.ToString("N").Substring(0,12));
                using(var p=Process.GetCurrentProcess())b.Append("  主进程 PID ").Append(p.Id);
            }catch{}
            try{
                b.AppendLine().Append("处理器 ").Append(Cpu()).Append("  逻辑处理器 ").Append(Environment.ProcessorCount);
                if(Architecture()!="ARM64"){
                    b.Append("  系统报告 SSE4.2 ").Append(IsProcessorFeaturePresent(38)?"可用":"未检出")
                        .Append("  AVX ").Append(IsProcessorFeaturePresent(39)?"可用":"未检出")
                        .Append("  AVX2 ").Append(IsProcessorFeaturePresent(40)?"可用":"未检出");
                }
                b.AppendLine().Append("OCR 内置 ONNX Runtime ").Append(Environment.Is64BitProcess?"1.32.0 x64":"1.22.1 x86")
                    .Append("  系统目录 vcruntime140.dll ").Append(VersionOf("vcruntime140.dll"))
                    .Append("  msvcp140.dll ").Append(VersionOf("msvcp140.dll"));
            }catch{}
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
