using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace DefuSnap
{
    // All access is serialized by AppLog. A locked marker is tied to one run.
    // A subsequent launch can recover the last completed write after a hard exit.
    internal sealed class LogStorage
    {
        const string Pattern="yyyyMMddHHmmssfffffff";
        readonly string folder;
        string run,marker,crash;
        FileStream lease;
        internal bool Interrupted {get;private set;}
        internal bool Failed {get;private set;}
        internal LogStorage(string root){folder=Path.Combine(root,"Logs");}
        static bool Plain(string path){
            try{return File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;}
            catch{return false;}
        }
        List<string> Files(string prefix,string suffix){
            var files=new List<string>();
            var pattern=new Regex("^"+Regex.Escape(prefix)+"[0-9]{21}"+Regex.Escape(suffix)+@"\z",
                RegexOptions.CultureInvariant);
            foreach(var path in Directory.EnumerateFiles(folder,prefix+"*"+suffix)){
                if(!pattern.IsMatch(Path.GetFileName(path)) || !Plain(path))continue;
                files.Add(path);
            }
            files.Sort(StringComparer.Ordinal);files.Reverse();
            return files;
        }
        static string ReadSmall(string file){
            if(!Plain(file))return "";
            using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                // Bounded UTF-8 snapshots now include separate child-process
                // traces as well as the managed exception and preview stages.
                if(f.Length>256*1024)return "";
                using(var r=new StreamReader(f,Encoding.UTF8,true))return r.ReadToEnd();
            }
        }
        static void Save(string path,string data){
            // Never open an existing temporary file for writing. Only remove our own
            // matching regular file if a previous replacement was interrupted.
            string temp=path+".part";
            if(Plain(temp))File.Delete(temp);
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var w=new StreamWriter(f,new UTF8Encoding(true)))w.Write(data);
            if(Plain(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
        }
        static void Remove(string path){
            try{if(Plain(path))File.Delete(path);}catch{}
        }
        // Run snapshots and crash reports share the same operation budget.
        // Trim only the action section, retaining diagnostic stages and fault details.
        int lastBudget=-1;
        static string Id(string file){return Path.GetFileName(file).Split('-')[1].Substring(0,21);}
        bool OtherSession(string file){
            string active=Path.Combine(folder,"Run-"+Id(file)+".active");
            return !String.Equals(active,marker,StringComparison.OrdinalIgnoreCase) && File.Exists(active);
        }
        void Trim(int actionCount){
            int left=AppLog.ActionLimit-actionCount;
            if(lastBudget==left)return;
            var files=Files("Run-",".txt");
            files.AddRange(Files("Crash-",".txt"));
            files.Sort((a,b)=>String.CompareOrdinal(Id(b),Id(a)));
            int kept=1;
            foreach(string file in files){
                if(file==run || file==crash || OtherSession(file))continue;
                if(kept++>=AppLog.ActionLimit){Remove(file);continue;}
                string contents=ReadSmall(file);
                var section=Regex.Match(contents,@"(?m)^最近 [0-9]+ 次操作\r?\n");
                if(!section.Success)continue;
                int start=section.Index+section.Length;
                int end=contents.IndexOf("运行与预览阶段（",start,StringComparison.Ordinal);
                if(end<=start)continue;
                string[] rows=contents.Substring(start,end-start).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                int retain=Math.Min(left,rows.Length);
                if(retain<rows.Length){
                    var trimmed=new StringBuilder(contents.Substring(0,start));
                    for(int i=rows.Length-retain;i<rows.Length;i++)trimmed.AppendLine(rows[i]);
                    Save(file,trimmed.Append(contents.Substring(end)).ToString());
                }
                left-=retain;
            }
            lastBudget=AppLog.ActionLimit-actionCount;
        }
        internal bool Clear(){
            if(lease==null)return false;
            try{
                if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return false;
                bool ok=true;
                foreach(string prefix in new[]{"Run-","Crash-"})
                    foreach(string suffix in new[]{".txt",".txt.part"})
                        foreach(string file in Files(prefix,suffix)){
                            if(OtherSession(file))continue;
                            Remove(file);if(File.Exists(file))ok=false;
                        }
                lastBudget=-1;Interrupted=false;Failed=!ok;return ok;
            }catch{Failed=true;return false;}
        }
        // A pending Windows logoff/shutdown can terminate us before the
        // message loop unwinds. A cancelled query resets the marker.
        internal void SessionEnding(bool ending){
            if(lease==null)return;
            try{
                lease.Position=0;lease.WriteByte(ending?(byte)1:(byte)0);lease.Flush(true);
            }catch{Failed=true;}
        }
        void Recover(){
            foreach(var stale in Files("Run-",".active")){
                try{
                    string label=Path.GetFileNameWithoutExtension(stale).Substring(4);
                    string original=Path.ChangeExtension(stale,".txt");
                    string dest=Path.Combine(folder,"Crash-"+label+".txt");
                    // FileShare.None prevents treating another live session as a crash.
                    using(var probe=new FileStream(stale,FileMode.Open,FileAccess.Read,FileShare.None)){
                        if(!Plain(dest)){
                            string prior=ReadSmall(original);
                            var pending=ReadSmall(original+".part");
                            bool latest=pending.EndsWith(AppLog.Footer+Environment.NewLine,StringComparison.Ordinal) &&
                                (prior.Length==0 || File.GetLastWriteTimeUtc(original+".part")>=File.GetLastWriteTimeUtc(original));
                            if(latest)prior=pending;
                            bool shutdown=probe.ReadByte()==1;
                            if(shutdown || prior.Contains("[正常退出]")){
                                if(shutdown)prior=prior.Replace("[运行中]","[正常退出] Windows 结束会话");
                                if(latest || (shutdown && prior.Length>0))Save(original,prior);
                                Remove(original+".part");
                            }
                            else{
                                string saved=latest||Plain(original)?File.GetLastWriteTime(latest?original+".part":original).ToString("yyyy-MM-dd HH:mm:ss"):"无已写入的运行快照";
                                Save(dest,"【未正常退出】下次启动时检测到，原因未确定"+Environment.NewLine+
                                    "最后写入 "+saved+"   检测时间 "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+Environment.NewLine+
                                    "未收到正常退出信号。强制关进程、系统重启、断电或底层故障均有可能。"+Environment.NewLine+
                                    (prior.Length==0?"尚未生成可恢复的运行记录。":prior.Replace("[运行中]","[退出前的最后记录]")));
                            }
                        }
                        if(Plain(dest)){
                            Interrupted=true;Remove(original);Remove(original+".part");Remove(dest+".part");
                        }
                    }
                    Remove(stale);
                }catch(IOException){}catch(UnauthorizedAccessException){Failed=true;}
            }
        }
        internal void Open(){
            try{
                if((Directory.CreateDirectory(folder).Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("日志目录不能是重定向链接。");
                Recover();
                var previous=Files("Crash-",".txt");
                var normal=Files("Run-",".txt");
                if(previous.Count>0 && (normal.Count==0 || String.CompareOrdinal(
                        Path.GetFileName(previous[0]).Substring(6),Path.GetFileName(normal[0]).Substring(4))>0))
                    Interrupted=true;
                string id=DateTime.UtcNow.ToString(Pattern,CultureInfo.InvariantCulture);
                run=Path.Combine(folder,"Run-"+id+".txt");
                marker=Path.ChangeExtension(run,".active");
                crash=Path.Combine(folder,"Crash-"+id+".txt");
                lease=new FileStream(marker,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
            }catch{Failed=true;}
        }
        internal bool Write(string data,bool fatal,int actionCount=0){
            if(lease==null)return false;
            try{
                Save(fatal?crash:run,data);
                if(fatal)Remove(run);
                try{Trim(actionCount);}catch{Failed=true;}
                return true;
            }catch{Failed=true;return false;}
        }
        internal void Close(bool written){
            if(lease==null)return;
            try{lease.Dispose();}catch{Failed=true;}
            lease=null;
            // Keep the marker if the final record failed, so the old snapshot
            // can still be recovered after a full disk or temporary lock.
            if(written)Remove(marker);
        }
        internal string Read(bool fatal,out int count,string inMemory=null){
            var report=new StringBuilder();count=0;
            if(!fatal && inMemory!=null){report.AppendLine(inMemory);count=1;}
            try{
                if(!Directory.Exists(folder) || (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return report.ToString();
                foreach(var f in Files(fatal?"Crash-":"Run-",".txt")){
                    if(count>=AppLog.ActionLimit)break;
                    if(!fatal && inMemory!=null && String.Equals(f,run,StringComparison.OrdinalIgnoreCase))continue;
                    try{
                        string contents=ReadSmall(f);
                        if(string.IsNullOrWhiteSpace(contents))continue;
                        report.AppendLine(contents.TrimEnd()).AppendLine();
                        count++;
                    }catch{Failed=true;}
                }
            }catch{Failed=true;}
            return report.ToString();
        }
    }
}
