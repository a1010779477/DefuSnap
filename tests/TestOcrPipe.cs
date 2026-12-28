using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Threading;

namespace DefuSnap
{
    // This executable uses the actual worker, cancellation logic and logger.
    // Substitute only inference so a native-style exit is deterministic and
    // no installed models, screenshots or user history are touched.
    internal static class TextEngine
    {
        internal static string Recognize(Bitmap sample,CancellationToken token,OcrLayout layout=null,bool repairLine=false)
        {
            OcrWorker.Stage(3);
            OcrWorker.Stage(4);
            OcrWorker.Stage(7);
            if(sample.Width==22)throw new Win32Exception(126,@"C:\HiddenUser\SecretMessage");
            OcrWorker.Stage(10);
            if(sample.Width==23)Environment.Exit(unchecked((int)0xC000001D));
            if(sample.Width==24)Thread.Sleep(7000);
            if(sample.Width==25)Thread.Sleep(5350);
            for(int i=0;i<1000;i++){
                OcrWorker.Stage(6);
                OcrWorker.Stage(12);
            }
            if(sample.GetPixel(0,0).R!=255)throw new InvalidDataException("Pixel data damaged");
            if(layout!=null)layout.Add(0,"Se",new Rectangle(2,5,30,17),new System.Collections.Generic.List<float>{.25f,.75f},new[]{false,true});
            return (repairLine?"Line-":"")+"SecretOcrValue-"+System.Diagnostics.Process.GetCurrentProcess().Id;
        }
    }

    internal static class TestOcrPipe
    {
        static int checks;
        static void Verify(bool ok,string description){
            if(!ok)throw new InvalidOperationException(description);
            checks++;
        }
        static string Sample(int width,CancellationToken token=default(CancellationToken)){
            using(var image=new Bitmap(width,41)){
                using(var g=Graphics.FromImage(image))g.Clear(Color.White);
                return OcrWorker.Recognize(image,token);
            }
        }
        static void Fail(int width,string expected){
            try{Sample(width);}
            catch(InvalidOperationException ex){
                AppLog.Fault("模拟识别异常",ex);
                Verify(ex.Message.Contains(expected),"Friendly failure "+width);
                Verify(!ex.Message.Contains("Secret") && !ex.Message.Contains("HiddenUser"),"No raw message");
                return;
            }
            throw new Exception("Expected recognition failure "+width);
        }
        static void Tests(string root){
            AppLog.Start(root);
            Verify(HealthMonitor.Installation(@"C:\Example\Sample.exe",@"c:\example\")=="安装目录运行","Install match");
            Verify(HealthMonitor.Installation(@"C:\Other\Sample.exe",@"C:\Example")=="安装目录外运行","Portable copy");
            Verify(HealthMonitor.Installation("sample.exe","")=="未匹配安装记录","No registration");
            string first=Sample(41);
            Verify(first.StartsWith("SecretOcrValue-"),"OCR reply reaches caller");
            using(var sample=new Bitmap(41,41)){
                sample.SetPixel(0,0,Color.White);
                Verify(OcrWorker.RecognizeRepairLine(sample,CancellationToken.None)=="Line-"+first,
                    "Repair uses a single line and leaves the worker available");
                var layout=new OcrLayout();
                Verify(OcrWorker.RecognizeWithLayout(sample,CancellationToken.None,layout)==first &&
                    layout.Glyphs.Count==2 && layout.Glyphs[1].Offset==1 &&
                    !layout.Glyphs[0].Uncertain && layout.Glyphs[1].Uncertain &&
                    layout.Glyphs[1].Box==new RectangleF(17,5,15,17),"Optional character geometry survives the worker pipe");
            }
            Verify(first==Sample(42),"Immediate worker reuse");
            Verify(first==Sample(25),"Idle timer must not kill a busy child");
            Fail(22,"126");
            Fail(23,"不支持的指令");
            Verify(Sample(41)!=first,"A new worker succeeds after an exit");
            using(var source=new CancellationTokenSource(200)){
                bool canceled=false;
                try{Sample(24,source.Token);}
                catch(OperationCanceledException){canceled=true;}
                Verify(canceled,"Worker cancellation");
            }
            string fresh=Sample(41);
            Verify(fresh.StartsWith("SecretOcrValue-"),"Recovery after cancellation");
            AppLog.Fault("示例",new Exception(@"C:\HiddenUser\SecretInput"));
            string log=AppLog.GetReport().Combined();
            Verify(log.Contains("Win32 126") && log.Contains("组件报告异常"),"Managed child diagnostics");
            Verify(log.Contains("退出码 0xC000001D") && log.Contains("最后阶段 加载识字模型"),"Native exit and stage");
            Verify(log.Contains("子进程 PID") && log.Contains("复用") && log.Contains("排队"),"Worker reuse and timing");
            Verify(log.Contains("已取消") && log.Contains("运行来源") && log.Contains("构建标识"),"Environment and cancellation");
            Verify(!log.Contains(root) && !log.Contains("Secret") && !log.Contains("HiddenUser"),"No paths, output or exception messages");
            Verify(log.Length<35000,"No per-cell trace flood");
            for(int n=0;n<10;n++)Sample(130+n);
            string later=AppLog.GetReport().Combined();
            Verify(later.Contains("较早的 OCR 故障") && later.Contains("退出码 0xC000001D"),"Fault retained after successes");
            Thread.Sleep(5350);
            Verify(Sample(42)!=fresh,"Idle child released");
            AppLog.End();
            Verify(AppLog.GetReport().Combined().Contains("[正常退出]"),"Journal closed successfully");
            AppLog.Start(root);
            AppLog.Write("模拟退出");
            AppLog.Crash("模拟测试",new InvalidOperationException(@"C:\HiddenUser\SecretInput"));
            var crash=AppLog.GetReport();
            Verify(crash.CrashCount==1 && crash.Crashes.Contains("模拟退出") &&
                crash.Crashes.Contains("InvalidOperationException") && !crash.Crashes.Contains("SecretInput"),"Crash trace and privacy");
            Console.WriteLine((Environment.Is64BitProcess?"x64":"x86")+" OCR pipe checks passed: "+checks);
        }
        [STAThread] public static int Main(string[] args){
            if(args.Length==1 && args[0]==OcrWorker.Switch){
                OcrWorker.Serve();
                return Environment.ExitCode;
            }
            try{Tests(AppDomain.CurrentDomain.BaseDirectory);return 0;}
            catch(Exception ex){Console.Error.WriteLine(ex);AppLog.End();return 1;}
        }
    }
}
