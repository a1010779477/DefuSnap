using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;

namespace DefuSnap
{
    // The trace consists exclusively of counters and known labels. It never
    // receives the bitmap, OCR text, a filename or a native error message.
    internal sealed class OcrTrace
    {
        internal const int StallMs=90000;
        internal static readonly string[] Names={
            "等待组件","发送选区","接收图像","校验组件和字典","准备本地引擎",
            "版面定位","文字解码","加载 onnxruntime.dll","初始化运行库",
            "加载检测模型","加载识字模型","检测推理","识字推理","传回结果"
        };
        readonly Stopwatch elapsed=Stopwatch.StartNew();
        static int counter;
        readonly int id=Interlocked.Increment(ref counter);
        readonly Size size;
        readonly StringBuilder steps=new StringBuilder();
        int pid,phase;
        long queueMs;
        bool warm;
        internal OcrTrace(Size dimensions){size=dimensions;}
        internal void Begin(bool reuse){
            warm=reuse;
            queueMs=elapsed.ElapsedMilliseconds;
            Step(0);
        }
        internal void Child(Process child){
            pid=child.Id;
            Step(1);
        }
        string Summary(string status){
            return "OCR #"+id+"  "+status+"  "+size.Width+"×"+size.Height+
                "  "+(pid==0?"":("子进程 PID "+pid+"  "+(warm?"复用":"新建")+"  "))+
                "排队 "+queueMs+" ms  总耗时 "+elapsed.ElapsedMilliseconds+" ms  最后阶段 "+Names[phase];
        }
        internal void Step(int stage){
            phase=stage;
            if(steps.Length<460){
                if(steps.Length>0)steps.Append("  →  ");
                steps.Append(Names[stage]).Append(" +").Append(elapsed.ElapsedMilliseconds).Append("ms");
            }
            AppLog.Ocr(Summary("进行中"),false,false);
        }
        internal void Finish(string status,int? exit,string safeDetails){
            bool error=status!="完成" && status!="已取消" && status!="进程内已取消" && status!="进程内完成";
            string report=Summary(status);
            if(exit.HasValue)report+="  退出码 0x"+exit.Value.ToString("X8")+" ("+exit.Value+")";
            else if(error && pid!=0)report+="  退出码不可用";
            report+=Environment.NewLine+"    "+steps;
            if(!string.IsNullOrEmpty(safeDetails))report+=Environment.NewLine+"    组件内部"+safeDetails;
            AppLog.Ocr(report,true,error);
        }
        internal string Hint(int? exit,int native,bool timeout,bool reported){
            string where="识别组件在「"+Names[phase]+"」时";
            string suffix="请重试，若仍失败请导出「全部日志」。";
            if(timeout)return where+"长时间无响应。请缩小选区后重试。";
            if(native!=0 && phase==7)
                return "无法加载文字识别组件（错误 "+native+"）。请检查 Microsoft Visual C++ v14 运行库（"+
                    (Environment.Is64BitProcess?"x64":"x86")+"）。";
            if(reported && phase==3)return "无法准备识别组件。请检查磁盘空间和用户目录权限，或重新获取完整安装包。";
            if(exit==unchecked((int)0xc000001d))return where+"遇到不支持的指令。请导出「全部日志」反馈设备兼容性问题。";
            return where+(reported?"遇到异常。":"中断。")+suffix;
        }
    }
}
