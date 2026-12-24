using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DefuSnap
{
    // Only files explicitly recorded by this store can be removed from a
    // group. Names alone aren't ownership evidence in a user-selected folder.
    internal sealed partial class HistoryStore
    {
        internal const int MaxCount=1000;
        internal const string DefaultRule="截图_{日期}_{序号}";
        const string Manifest=".yide-history-v1";
        const string Signature="YideSnap-History-1";
        const string Format="yyyyMMddHHmmssfffffff";
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
        static readonly Regex Legacy=new Regex(@"^DefuSnap_[0-9]{21}_[a-f0-9]{32}\.(?:png|jpg)\z",RegexOptions.CultureInvariant);
        static readonly Regex DateName=new Regex(@"^\d{4}-\d{2}-\d{2}\z",RegexOptions.CultureInvariant);
        static readonly Regex Reserved=new Regex(@"^(?:CON|AUX|PRN|NUL|CONIN\$|CONOUT\$|CLOCK\$|COM[0-9¹²³]|LPT[0-9¹²³])\s*(?:\.|$)",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        static readonly Regex Tokens=new Regex(@"\{(日期|时间|序号|组名|年|月|日|数字)\}",RegexOptions.CultureInvariant);
        readonly string path;
        readonly object gate=new object();
        internal string Folder {get{return path;}}
        static HistoryStore current;
        internal void MakeCurrent(){current=this;}
        internal static string NextSaveName()
        {
            try { if(current!=null)return current.Suggest(DateTime.Now); }
            catch(Exception ex){AppLog.Fault("预览截图名称",ex);}
            return "截图_"+DateTime.Now.ToString("yyyyMMdd_HHmmss",Inv);
        }
        static string dataRoot=Program.DataFolder;
        static string OldFolder {get{return Path.Combine(dataRoot,"History");}}
        internal static string DefaultFolder {
            get {
                try {
                    if(StoragePaths.Current.Portable)return StoragePaths.Current.PortableHistory;
                    using(var installed=Registry.CurrentUser.OpenSubKey(StoragePaths.InstallerKey)){
                        string location=installed==null?null:installed.GetValue("InstallPath") as string;
                        if(!StoragePaths.Current.InstalledAt(location))return OldFolder;
                        string dir=Path.Combine(location,"历史截图");
                        if(!SafeFolder(dir))return OldFolder;
                        string probe=Path.Combine(Directory.Exists(dir)?dir:location,".yide-"+Guid.NewGuid().ToString("N"));
                        using(new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
                        return dir;
                    }
                }catch(Exception){return OldFolder;}
            }
        }
        internal static string InitialFolder(string data)
        {
            dataRoot=data;
            if(StoragePaths.Current.Portable)return DefaultFolder;
            string old=OldFolder;
            if(Directory.Exists(old)){
                try{
                    if(File.Exists(Path.Combine(old,Manifest)))return old;
                    foreach(string f in Directory.EnumerateFiles(old,"DefuSnap_*"))if(Legacy.IsMatch(Path.GetFileName(f)))return old;
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            return DefaultFolder;
        }
        public HistoryStore(string folder)
        {
            string full=Path.GetFullPath(folder);
            path=full.Length==Path.GetPathRoot(full).Length?full:full.TrimEnd(Path.DirectorySeparatorChar);
        }

        internal static string Day(DateTime date){return date.ToString("yyyy-MM-dd",Inv);}
        static bool SafeFolder(string directory)
        {
            try{return (File.GetAttributes(directory)&(FileAttributes.ReparsePoint|FileAttributes.Directory))==FileAttributes.Directory;}
            catch(FileNotFoundException){return true;}
            catch(DirectoryNotFoundException){return true;}
        }
        static bool SafeFile(string file)
        {
            return File.Exists(file) && (File.GetAttributes(file)&FileAttributes.ReparsePoint)==0;
        }
        internal static bool ValidName(string value,int max)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Length<=max && value.Trim()==value &&
                value[0]!='.' && !value.EndsWith(".",StringComparison.Ordinal) &&
                value.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !Reserved.IsMatch(value);
        }
        internal static bool CustomName(string name){return ValidName(name,36)&&!DateName.IsMatch(name);}
        internal static string Render(string rule,string group,DateTime date,long n)
        {
            if(String.IsNullOrWhiteSpace(rule)||rule.Length>100)throw new ArgumentException("命名规则长度应在 1–100 个字符之间。");
            if(Tokens.Replace(rule,"").IndexOfAny(new[]{'{','}'})>=0)throw new ArgumentException("请通过下方按钮插入日期、序号等字段。");
            string s=Tokens.Replace(rule,delegate(Match match){
                switch(match.Groups[1].Value){
                    case "日期":return date.ToString("yyyyMMdd",Inv);
                    case "时间":return date.ToString("HHmmss",Inv);
                    case "组名":return group;
                    case "年":return date.ToString("yyyy",Inv);
                    case "月":return date.ToString("MM",Inv);
                    case "日":return date.ToString("dd",Inv);
                    case "数字":return n.ToString(Inv);
                    default:return n.ToString("D3",Inv);
                }
            });
            if(!ValidName(s,150)||Regex.IsMatch(s,@"\.(?:png|jpe?g)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                throw new ArgumentException("请输入有效的文件名，不含扩展名和 \\ / : * ? \" < > |。");
            return s;
        }

        sealed class Entry
        {
            internal string Group,Name,Hash;
            internal long Utc,Size;
        }
        sealed class Group
        {
            internal string Rule="";
            internal long Last;
            internal bool Created;
        }
        readonly Dictionary<string,Group> groups=new Dictionary<string,Group>(Paths);
        readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>(Paths);
        bool loaded;
        long lastTime;
        string active="",rule=DefaultRule;
        bool automaticTrim;
        internal string Active { get{ EnsureLoaded();return active; } }
        internal string ActiveName { get{return Active==""?Day(DateTime.Now):active;} }
        internal bool AutoTrim { get{EnsureLoaded();return automaticTrim;} }
        internal string[] CustomGroups()
        {
            EnsureLoaded();
            var names=new List<string>();
            foreach(string name in groups.Keys)if(!DateName.IsMatch(name))names.Add(name);
            names.Sort(Paths);return names.ToArray();
        }
        internal string RuleFor(string name)
        {
            EnsureLoaded();Group g;
            if(String.IsNullOrEmpty(name))return rule;
            return groups.TryGetValue(name,out g)?g.Rule:"";
        }
        internal long Next(string name)
        {
            EnsureLoaded();Group g;
            return groups.TryGetValue(name,out g)?g.Last+1:1;
        }
        string Suggest(DateTime when)
        {
            string group=Active==""?Day(when):active;
            string format=RuleFor(group);
            return Render(format==""?rule:format,group,when,Next(group));
        }
        internal void Configure(string group,string format,bool useGroup,bool forget,bool autoTrim)
        {
            lock(gate){
                EnsureLoaded();
                if(group!=""&&!CustomName(group))throw new ArgumentException("请输入 1–36 个字符的有效组名，避开日期组名称和 Windows 保留名。");
                if(forget){
                    List();
                    foreach(var e in entries.Values)if(Paths.Equals(e.Group,group))throw new InvalidOperationException("请先清理或另存本组的图片，再删除空组。");
                    groups.Remove(group);
                    if(Paths.Equals(active,group))active="";
                }else{
                    if(group==""||format!="")Render(format,group==""?Day(DateTime.Now):group,DateTime.Now,Next(group));
                    if(group==""){
                        foreach(var p in groups)if(p.Value.Rule=="")Render(format,p.Key,DateTime.Now,p.Value.Last+1);
                        rule=format;
                    }else{
                        if(format=="")Render(rule,group,DateTime.Now,Next(group));
                        Group g;
                        if(!groups.TryGetValue(group,out g)){
                            string d=Path.Combine(path,group);
                            if(!SafeFolder(d)||Directory.Exists(d)||File.Exists(d))throw new IOException("已有同名文件或文件夹，请换一个组名。");
                            groups.Add(group,g=new Group());
                        }
                        g.Rule=format;
                    }
                    if(useGroup)active=group;
                }
                automaticTrim=autoTrim;
                try{Save();}catch{loaded=false;throw;}
            }
        }

        void EnsureLoaded()
        {
            if(loaded)return;
            groups.Clear();entries.Clear();active="";rule=DefaultRule;automaticTrim=false;
            string file=Path.Combine(path,Manifest);
            if(!SafeFolder(path))throw new IOException("历史目录不能使用重定向链接。");
            if(File.Exists(file)){
                if(!SafeFile(file)||new FileInfo(file).Length>4194304)throw new InvalidDataException("历史索引不可用，请检查目录。");
                string[] rows=File.ReadAllLines(file,Encoding.UTF8);
                if(rows.Length<2||rows[0]!=Signature)throw new InvalidDataException("历史索引无效，已保留原有文件。");
                string[] info=rows[1].Split('\t');
                if(info.Length!=3)throw new InvalidDataException("历史设置不完整。");
                active=info[0];rule=info[1];automaticTrim=info[2]=="1";
                Render(rule,Day(DateTime.Now),DateTime.Now,1);
                for(int i=2;i<rows.Length;i++){
                    string[] c=rows[i].Split('\t');
                    long n,size;
                    if(c.Length==5&&c[0]=="g"&&ValidName(c[1],36)&&Int64.TryParse(c[2],out n)&&n>=0&&n<Int64.MaxValue-1){
                        if(c[3]!="")Render(c[3],c[1],DateTime.Now,n+1);
                        groups.Add(c[1],new Group{Last=n,Rule=c[3],Created=c[4]=="1"});
                    }else if(c.Length==6&&c[0]=="f"&&groups.ContainsKey(c[1])&&ValidName(c[2],175)&&
                        Regex.IsMatch(c[2],@"\.(png|jpg)\z")&&Int64.TryParse(c[3],out n)&&n>0&&n<=DateTime.MaxValue.Ticks&&
                        Int64.TryParse(c[4],out size)&&size>=8&&Regex.IsMatch(c[5],@"^[0-9A-F]{64}\z")){
                        entries.Add(Path.Combine(path,c[1],c[2]),new Entry{Group=c[1],Name=c[2],Utc=n,Size=size,Hash=c[5]});
                        lastTime=Math.Max(n,lastTime);
                    }else throw new InvalidDataException("历史索引不完整，原有文件已保留。");
                }
                if(active!=""&&(!CustomName(active)||!groups.ContainsKey(active)))throw new InvalidDataException("历史组设置不完整。");
            }
            loaded=true;
        }
        string Save(string backup=null)
        {
            if(!SafeFolder(path))throw new IOException("历史目录已改变，请重新选择。");
            Directory.CreateDirectory(path);
            string file=Path.Combine(path,Manifest),temp=file+"."+Guid.NewGuid().ToString("N");
            try{
                using(var output=new StreamWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None),new UTF8Encoding(false))){
                    output.WriteLine(Signature);
                    output.WriteLine(active+"\t"+rule+"\t"+(automaticTrim?"1":"0"));
                    foreach(var p in groups)output.WriteLine("g\t"+p.Key+"\t"+p.Value.Last.ToString(Inv)+"\t"+p.Value.Rule+"\t"+(p.Value.Created?"1":"0"));
                    foreach(var e in entries.Values)output.WriteLine("f\t"+e.Group+"\t"+e.Name+"\t"+e.Utc.ToString(Inv)+"\t"+e.Size.ToString(Inv)+"\t"+e.Hash);
                }
                if(new FileInfo(temp).Length>4194304)throw new InvalidDataException("历史索引过大，请先清理不需要的历史记录。");
                // During migration retain the original index until options have
                // committed. An empty backup path requires a brand new index.
                string digest=backup==null?null:Digest(temp);
                if(backup!=""&&SafeFile(file))File.Replace(temp,file,backup);
                else File.Move(temp,file);
                return digest;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        // Zero pauses new history writes. It is never a request to empty the store.
        static void CheckLimit(int limit){if(limit<0||limit>MaxCount)throw new ArgumentOutOfRangeException("limit");}
        static string Digest(byte[] data){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(data)).Replace("-","");}
        static string Digest(string file){using(var h=SHA256.Create())using(var f=File.OpenRead(file))return BitConverter.ToString(h.ComputeHash(f)).Replace("-","");}
        public string Add(byte[] bytes,int limit)
        {
            CheckLimit(limit);
            if(limit==0)return null;
            if(bytes==null||bytes.Length<8)throw new InvalidDataException("截图数据不完整。");
            string ext;
            if(bytes[0]==0x89&&bytes[1]==0x50&&bytes[2]==0x4e&&bytes[3]==0x47&&bytes[4]==13&&bytes[5]==10&&bytes[6]==26&&bytes[7]==10)ext=".png";
            else if(bytes[0]==0xff&&bytes[1]==0xd8&&bytes[2]==0xff)ext=".jpg";
            else throw new InvalidDataException("截图格式有误。");
            lock(gate){
                EnsureLoaded();
                DateTime now=new DateTime(Math.Max(DateTime.UtcNow.Ticks,lastTime+1),DateTimeKind.Utc);
                string group=active==""?Day(now.ToLocalTime()):active;
                string folder=Path.Combine(path,group);
                if(!SafeFolder(path)||!SafeFolder(folder))throw new IOException("历史目录无法写入，请更换目录。");
                string suggested=Suggest(now.ToLocalTime());
                string file=Path.Combine(folder,suggested+ext);
                for(int i=2;File.Exists(file)||Directory.Exists(file);i++)
                    file=Path.Combine(folder,suggested+" ("+i.ToString(Inv)+")"+ext);
                bool create=!Directory.Exists(folder);
                Directory.CreateDirectory(folder);
                string temp=Path.Combine(folder,".yide-"+Guid.NewGuid().ToString("N")+".tmp");
                try{
                    using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(bytes,0,bytes.Length);
                    File.Move(temp,file);
                }finally{if(File.Exists(temp))File.Delete(temp);}
                try{
                    Group g;
                    if(!groups.TryGetValue(group,out g))groups.Add(group,g=new Group());
                    g.Last++;if(create)g.Created=true;
                    entries[file]=new Entry{Group=group,Name=Path.GetFileName(file),Utc=now.Ticks,Size=bytes.Length,Hash=Digest(bytes)};
                    Save();lastTime=now.Ticks;
                }catch{
                    loaded=false;
                    if(SafeFolder(folder)&&SafeFile(file)&&Digest(bytes)==Digest(file))File.Delete(file);
                    throw;
                }
                Trim(limit);
                return file;
            }
        }
        internal static DateTime Date(string file)
        {
            if(!Legacy.IsMatch(Path.GetFileName(file)))return File.GetLastWriteTime(file);
            return DateTime.ParseExact(Path.GetFileName(file).Substring(9,21),Format,Inv,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal).ToLocalTime();
        }
        internal DateTime Timestamp(string file)
        {
            Entry e;
            return entries.TryGetValue(file,out e)?new DateTime(e.Utc,DateTimeKind.Utc).ToLocalTime():Date(file);
        }
        internal string GroupOf(string file)
        {
            Entry e;
            return entries.TryGetValue(file,out e)?e.Group:Day(Date(file));
        }
        internal static string ExportName(string file)
        {
            return Legacy.IsMatch(Path.GetFileName(file))?"截图_"+Date(file).ToString("yyyyMMdd_HHmmss",Inv):Path.GetFileNameWithoutExtension(file);
        }
        internal string Rename(string file,string stem)
        {
            if(!ValidName(stem,150)||Regex.IsMatch(stem,@"\.(png|jpe?g)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                throw new ArgumentException("请输入 1–150 个字符的有效文件名，不含扩展名。");
            lock(gate){
                EnsureLoaded();
                Entry previous;
                bool managed=entries.TryGetValue(file,out previous);
                if(!managed && (!Paths.Equals(Path.GetDirectoryName(file),path) || !Legacy.IsMatch(Path.GetFileName(file))))
                    throw new IOException("没有找到这条历史记录。");
                if(!SafeFolder(path)||!SafeFolder(Path.GetDirectoryName(file))||!SafeFile(file))
                    throw new IOException("原图片已移动或不可用。");
                if(stem==ExportName(file))return file;
                string group=GroupOf(file),dir=Path.Combine(path,group);
                string name=stem+Path.GetExtension(file),target=Path.Combine(dir,name);
                string layer=EditArchive.FileFor(file),newLayer=EditArchive.FileFor(target);
                if(!SafeFolder(dir)||!SafeFolder(Path.GetDirectoryName(layer))||!SafeFolder(Path.GetDirectoryName(newLayer)))
                    throw new IOException("历史组或标注目录无法使用。");
                if(!Paths.Equals(target,file) && (entries.ContainsKey(target)||File.Exists(target)||Directory.Exists(target)||
                    File.Exists(newLayer)||Directory.Exists(newLayer)))throw new IOException("组中已有同名文件，请换一个名称。");
                string hash=Digest(file);
                if(managed && hash!=previous.Hash)throw new IOException("图片已被其他程序修改，请另存后再操作。");
                bool hasLayer=EditArchive.LocalFile(layer);
                if(!hasLayer && (File.Exists(layer)||Directory.Exists(layer)))throw new IOException("标注文件不可用。");
                long time=managed?previous.Utc:Date(file).ToUniversalTime().Ticks;
                long size=new FileInfo(file).Length;
                bool moved=false,layerMoved=false,created=!Directory.Exists(dir);
                try{
                    if(created)Directory.CreateDirectory(dir);
                    if(hasLayer)Directory.CreateDirectory(Path.GetDirectoryName(newLayer));
                    File.Move(file,target);moved=true;
                    if(hasLayer){File.Move(layer,newLayer);layerMoved=true;}
                    if(!groups.ContainsKey(group))groups.Add(group,new Group{Created=created});
                    entries.Remove(file);
                    entries.Add(target,new Entry{Group=group,Name=name,Utc=time,Size=size,Hash=hash});
                    Save();
                    return target;
                }catch{
                    loaded=false;
                    // Never overwrite a file created by someone else during a failed rename.
                    try{if(layerMoved)File.Move(newLayer,layer);}
                    finally{if(moved)File.Move(target,file);}
                    if(created){TryEmpty(Path.GetDirectoryName(newLayer));TryEmpty(dir);}
                    throw;
                }
            }
        }
        internal string[] List()
        {
            lock(gate){
                EnsureLoaded();
                if(!Directory.Exists(path))return new string[0];
                if(!SafeFolder(path))throw new IOException("历史目录已改变，请重新选择。");
                var times=new Dictionary<string,long>(Paths);
                foreach(var item in entries){
                    string file=item.Key;
                    if(SafeFolder(Path.GetDirectoryName(file))&&SafeFile(file)&&new FileInfo(file).Length==item.Value.Size)
                        times[file]=item.Value.Utc;
                }
                foreach(var file in Directory.EnumerateFiles(path,"DefuSnap_*",SearchOption.TopDirectoryOnly)){
                    if(!Legacy.IsMatch(Path.GetFileName(file))||!SafeFile(file))continue;
                    try{times[file]=Date(file).ToUniversalTime().Ticks;}catch(FormatException){}
                }
                var items=new List<string>(times.Keys);
                items.Sort(delegate(string a,string b){int t=times[b].CompareTo(times[a]);return t==0?Paths.Compare(b,a):t;});
                return items.ToArray();
            }
        }
        internal void ClearOrphanEdits()
        {
            MakeCurrent();
            try{
                EnsureLoaded();
                string dir=Path.Combine(path,".defu-edits");
                if(Directory.Exists(dir)&&SafeFolder(dir)){
                    foreach(string dfe in Directory.EnumerateFiles(dir,"DefuSnap_*.dfe")){
                        string file=Path.GetFileNameWithoutExtension(dfe);
                        if(Legacy.IsMatch(file)&&!File.Exists(Path.Combine(path,file))&&SafeFile(dfe))File.Delete(dfe);
                    }
                }
                var orphaned=new List<string>();
                foreach(string f in entries.Keys){
                    string folder=Path.GetDirectoryName(f);
                    if(SafeFolder(folder)&&Directory.Exists(folder)&&!File.Exists(f)){
                        string dfe=EditArchive.FileFor(f);
                        if(EditArchive.LocalFile(dfe))File.Delete(dfe);
                        orphaned.Add(f);
                    }
                }
                if(orphaned.Count>0){
                    foreach(string file in orphaned)entries.Remove(file);
                    ForgetEmptyFolders();Save();
                }
            }catch(Exception ex){AppLog.Fault("清理孤立图层",ex);}
        }
        void ForgetEmptyFolders()
        {
            var live=new HashSet<string>(Paths);
            foreach(var entry in entries.Values)live.Add(entry.Group);
            var expired=new List<string>();
            foreach(var p in groups){
                if(live.Contains(p.Key))continue;
                string folder=Path.Combine(path,p.Key);
                if(p.Value.Created&&SafeFolder(folder)&&Directory.Exists(folder)){
                    string edits=Path.Combine(folder,".defu-edits");
                    if(Directory.Exists(edits)&&SafeFolder(edits))TryEmpty(edits);
                    TryEmpty(folder);
                    if(!Directory.Exists(folder))p.Value.Created=false;
                }
                if(DateName.IsMatch(p.Key)&&p.Key!=Day(DateTime.Now))expired.Add(p.Key);
            }
            foreach(string key in expired)groups.Remove(key);
        }
        static void TryEmpty(string folder)
        {
            try{Directory.Delete(folder,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        public void Trim(int limit)
        {
            CheckLimit(limit);
            if(limit==0)return;
            lock(gate){
                string[] files=List();
                if(files.Length>limit)Delete(new ArraySegment<string>(files,limit,files.Length-limit));
            }
        }
        internal void Delete(IEnumerable<string> files)
        {
            lock(gate){
                var valid=new HashSet<string>(List(),Paths);
                int failures=0;bool changed=false;
                foreach(string file in files){
                    if(!valid.Remove(file))continue;
                    try{
                        Entry entry;
                        bool managed=entries.TryGetValue(file,out entry);
                        if(!SafeFolder(Path.GetDirectoryName(file))||!SafeFile(file)){failures++;continue;}
                        if(managed&&Digest(file)!=entry.Hash){
                            entries.Remove(file);changed=true;
                            AppLog.Write("历史文件已由外部替换，保留磁盘文件");
                            continue;
                        }
                        string project=EditArchive.FileFor(file);
                        File.Delete(file);
                        if(managed){entries.Remove(file);changed=true;}
                        if(EditArchive.LocalFile(project))File.Delete(project);
                    }catch(IOException){failures++;}
                    catch(UnauthorizedAccessException){failures++;}
                }
                if(changed){ForgetEmptyFolders();Save();}
                if(failures>0)throw new IOException("有 "+failures+" 张历史截图无法删除，请检查文件是否正被占用。");
            }
        }
    }
}
