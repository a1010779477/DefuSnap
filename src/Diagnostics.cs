using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DefuSnap
{
    // Only pass fixed UI labels, operation names, durations and dimensions to
    // this API. No screenshots, clipboard data, typed strings or exception messages.
    internal static class AppLog
    {
        internal const string Footer="──── 本次记录结束 ────";
        internal const string Product="一得截图工具 2.4.0 正式版";
        static readonly object state=new object(), disk=new object();
        static readonly Queue<string> actions=new Queue<string>(), events=new Queue<string>(), issues=new Queue<string>();
        static readonly Stopwatch clock=Stopwatch.StartNew();
        static readonly Dictionary<string,long> stageTimes=new Dictionary<string,long>();
        static readonly Timer writer=new Timer(delegate{Flush();},null,Timeout.Infinite,Timeout.Infinite);
        static LogStorage store;
        static bool alive,scheduled,changed,hooked;
        static string environment="",header="",stall="",lastStage="",incident="";
        static readonly Queue<string> ocr=new Queue<string>(),ocrFailures=new Queue<string>();
        static string activeOcr="";
        static int count;
        internal const int ActionLimit=10;
        const int IssueLimit=6,EventLimit=48;
        static bool cleared;
        static string Stamp(){return DateTime.Now.ToString("MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture)+"  ";}
        internal static bool Interrupted {get{return store!=null && store.Interrupted;}}
        internal static bool Failed {get{return store==null || store.Failed;}}
        static string Clip(string value,int size){
            if(string.IsNullOrEmpty(value))return "";
            return value.Length>size?value.Substring(0,size)+"…":value;
        }
        static void Add(Queue<string> queue,string text,int max){
            while(queue.Count>=max)queue.Dequeue();
            queue.Enqueue(text);changed=true;
        }
        static void Schedule(){
            if(!scheduled){scheduled=true;writer.Change(650,Timeout.Infinite);}
        }
        internal static void Start(string root){
            try{
                lock(disk){
                    if(alive)return;
                    if(!hooked){
                        AppDomain.CurrentDomain.UnhandledException+=Unhandled;
                        TaskScheduler.UnobservedTaskException+=BackgroundError;
                        hooked=true;
                    }
                    store=new LogStorage(root);store.Open();
                    lock(state){
                        actions.Clear();events.Clear();issues.Clear();stageTimes.Clear();ocr.Clear();ocrFailures.Clear();activeOcr="";
                        environment=stall=lastStage=incident="";count=0;
                        header="==== "+Product+"  ·  "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz",CultureInfo.InvariantCulture)+" ====";
                        alive=true;scheduled=false;cleared=false;
                        Add(events,Stamp()+"程序启动",EventLimit);
                    }
                    Flush();
                    string info=HealthMonitor.EnvironmentInfo();
                    lock(state){
                        environment=Clip(info,1800);
                        Add(events,Stamp()+"界面无响应检测阈值 "+HealthMonitor.StallDetector.Threshold+" ms",EventLimit);
                    }
                    Flush();
                }
            }catch{} // Diagnostics must never prevent launch.
        }
        static void Unhandled(object sender,UnhandledExceptionEventArgs args){
            if(args.IsTerminating)Crash("未处理的程序异常",args.ExceptionObject as Exception);
            else Fault("工作线程异常",args.ExceptionObject as Exception);
        }
        static void BackgroundError(object sender,UnobservedTaskExceptionEventArgs args){
            Fault("后台任务异常",args.Exception.GetBaseException());
        }
        internal static void Write(string action){
            try{
                lock(state){
                    if(!alive || string.IsNullOrEmpty(action))return;
                    Add(actions,Stamp()+Clip(action,130),ActionLimit);
                }
                Flush();
            }catch{}
        }
        internal static void Runtime(string message){
            try{
                lock(state){
                    if(!alive || string.IsNullOrEmpty(message))return;
                    Add(events,Stamp()+Clip(message,200),EventLimit);Schedule();
                }
            }catch{}
        }
        // A checkpoint is a low-frequency boundary such as entering the
        // encoder. Unlike preview telemetry it is durable before the next step.
        internal static void Checkpoint(string step){
            try{
                lock(state){
                    if(!alive)return;
                    lastStage=Stamp()+Clip(step,160);
                    Add(events,lastStage,EventLimit);
                }
                Flush();
            }catch{}
        }
        internal static void Stage(string module,string step,long ms,int width,int height){
            try{
                lock(state){
                    if(!alive)return;
                    long now=clock.ElapsedMilliseconds,prior;
                    string label=Clip(module,48)+" · "+Clip(step,70);
                    string key=label+(ms<0?"@start":ms>=500?"@slow":"@done");
                    if(stageTimes.TryGetValue(key,out prior) && now-prior<1800)return;
                    if(stageTimes.Count>=128)stageTimes.Clear();
                    stageTimes[key]=now;
                    lastStage=Stamp()+label+(width>0&&height>0?"  "+width+"×"+height:"")+
                        (ms<0?"":"  "+ms+" ms");
                    Add(events,lastStage,EventLimit);Schedule();
                }
            }catch{}
        }
        // Exception.Message / ToString / file paths can contain document names,
        // recognized text or credentials. Report managed code locations only.
        internal static string Cause(Exception ex){
            if(ex==null)return "";
            var b=new StringBuilder();
            for(int k=0;k<3 && ex!=null;k++,ex=ex.InnerException){
                b.AppendLine().Append(k==0?"异常 ":"内部异常 ").Append(ex.GetType().FullName)
                    .Append("  HRESULT 0x").Append(ex.HResult.ToString("X8"));
                var windows=ex as System.ComponentModel.Win32Exception;
                if(windows!=null)b.Append("  Win32 ").Append(windows.NativeErrorCode);
                try{
                    var trace=new StackTrace(ex,false);
                    for(int i=0;i<Math.Min(14,trace.FrameCount);i++){
                        var f=trace.GetFrame(i);var m=f.GetMethod();if(m==null)continue;
                        b.AppendLine().Append("    ").Append(m.DeclaringType).Append('.').Append(m.Name);
                        int il=f.GetILOffset(),native=f.GetNativeOffset();
                        if(il>=0)b.Append(" +IL_").Append(il.ToString("X4"));
                        else if(native>=0)b.Append(" +0x").Append(native.ToString("X"));
                        if(b.Length>2700)break;
                    }
                }catch{}
            }
            return Clip(b.ToString(),3300);
        }
        // OCR progress is retained independently of the rolling UI stages so
        // opening the report or a busy preview cannot erase child diagnostics.
        internal static void Ocr(string record,bool finished,bool error){
            try{
                lock(state){
                    if(!alive)return;
                    activeOcr=finished?"":Stamp()+Clip(record,240);
                    if(finished){
                        string entry=Stamp()+Clip(record,error?2600:850);
                        Add(ocr,entry,8);
                        if(error)Add(ocrFailures,entry,3);
                    }
                    changed=true;
                    if(!error)Schedule();
                }
                if(error)Flush();
            }catch{}
        }
        static string Context(){
            return lastStage.Length>0?Environment.NewLine+"最近阶段  "+lastStage:"";
        }
        internal static void Fault(string where,Exception ex){
            try{
                string message=Stamp()+(ex==null?"[告警] ":"[异常] ")+Clip(where,110)+"  托管线程 "+Thread.CurrentThread.ManagedThreadId+Cause(ex);
                string memory=HealthMonitor.MemoryInfo();
                lock(state){
                    if(!alive)return;
                    count++;
                    Add(issues,message+Context()+Environment.NewLine+memory,IssueLimit);
                }
                Flush();
            }catch{}
        }
        internal static void Hang(int stalledMs){
            try{
                string memory=HealthMonitor.MemoryInfo();
                lock(state){
                    if(!alive)return;
                    stall=Stamp()+"[界面无响应] 已持续 "+stalledMs+" ms，尚未收到新的界面心跳。"+
                        Context()+Environment.NewLine+memory;
                    Add(events,Stamp()+"检测到界面无响应",EventLimit);
                }
                Flush();
            }catch{}
        }
        internal static void Recovered(int stalledMs){
            try{
                lock(state){
                    if(!alive)return;
                    string message=Stamp()+"[界面已恢复] 约 "+stalledMs+" ms";
                    stall+=Environment.NewLine+message;
                    Add(events,message,EventLimit);
                }
                Flush();
            }catch{}
        }
        static string Snapshot(string status){
            var b=new StringBuilder();
            b.AppendLine(header).AppendLine(status);
            if(incident.Length>0)b.AppendLine(incident);
            if(stall.Length>0)b.AppendLine(stall);
            b.AppendLine(environment);
            if(count>0){
                b.Append("异常与告警共 ").Append(count).Append(" 次，以下保留最近 ").Append(issues.Count).AppendLine(" 次");
                foreach(var line in issues)b.AppendLine(line);
            }
            if(ocr.Count>0 || activeOcr.Length>0){
                foreach(var prior in ocrFailures)
                    if(!ocr.Contains(prior))b.AppendLine("较早的 OCR 故障").AppendLine(prior);
                b.AppendLine("独立识别诊断（最近 8 次，阶段耗时从本次请求开始累计）");
                foreach(var item in ocr)b.AppendLine(item);
                if(activeOcr.Length>0)b.AppendLine(activeOcr);
            }
            b.Append("最近 ").Append(ActionLimit).AppendLine(" 次操作");
            foreach(var line in actions)b.AppendLine(line);
            b.Append("运行与预览阶段（最近 ").Append(EventLimit).AppendLine(" 条，重复阶段限频）");
            foreach(var line in events)b.AppendLine(line);
            b.AppendLine(Footer);
            return b.ToString();
        }
        static void Flush(){
            try{
                lock(disk){
                    string data;int actionCount;
                    lock(state){
                        if(scheduled){writer.Change(Timeout.Infinite,Timeout.Infinite);scheduled=false;}
                        if(!alive || !changed)return;
                        data=Snapshot("[运行中]");actionCount=actions.Count;changed=cleared=false;
                    }
                    if(!store.Write(data,false,actionCount))lock(state)changed=true;
                }
            }catch{}
        }
        internal static bool Clear(){
            lock(disk)lock(state){
                if(!alive || store==null)return false;
                writer.Change(Timeout.Infinite,Timeout.Infinite);
                scheduled=changed=false;cleared=true;
                actions.Clear();events.Clear();issues.Clear();stageTimes.Clear();
                ocr.Clear();ocrFailures.Clear();count=0;
                activeOcr=stall=lastStage=incident="";
                return store.Clear();
            }
        }
        internal static void SessionEnding(bool ending){
            lock(disk)if(alive)store.SessionEnding(ending);
        }
        internal static void End(){Finish(null,null);}
        internal static void Crash(string where,Exception ex){Finish(where,ex);}
        static void Finish(string where,Exception error){
            try{
                bool fatal=where!=null;
                lock(disk){
                    if(!alive)return;
                    bool ok=false;
                    try{
                        string detail=fatal?Stamp()+Clip(where,120)+"  托管线程 "+Thread.CurrentThread.ManagedThreadId+Cause(error)+Environment.NewLine+HealthMonitor.MemoryInfo():"";
                        string data;
                        lock(state){
                            alive=false;scheduled=false;writer.Change(Timeout.Infinite,Timeout.Infinite);
                            incident=detail;
                            Add(events,Stamp()+(fatal?"因异常退出":"运行结束"),EventLimit);
                            data=Snapshot(fatal?"【崩溃】捕获到终止程序的异常":"[正常退出]");
                        }
                        ok=store.Write(data,fatal,actions.Count);
                    }finally{store.Close(ok);}
                }
            }catch{}
        }
        internal sealed class Report {
            public string Runs="",Crashes="";
            public int RunCount,CrashCount;
            public string Combined(){
                return (CrashCount==0?"":"【崩溃与异常退出】"+Environment.NewLine+Crashes)+
                       (RunCount==0?"":"【运行与预览】"+Environment.NewLine+Runs);
            }
        }
        internal static Report GetReport(){
            var report=new Report();
            lock(disk){
                Flush();
                if(store!=null){
                    string buffer=null;
                    lock(state)if(alive && !cleared)buffer=Snapshot(Failed && changed?"[仅内存 · 日志写入受限]":"[运行中]");
                    report.Runs=store.Read(false,out report.RunCount,buffer);
                    report.Crashes=store.Read(true,out report.CrashCount);
                }
            }
            return report;
        }
    }
}
