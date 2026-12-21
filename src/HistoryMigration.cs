using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DefuSnap
{
    internal sealed partial class HistoryStore
    {
        // Resolve the existing part of each local path before creating anything.
        // This also catches 8.3 aliases and drive letters mapped with SUBST.
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,FileShare share,IntPtr security,
                                                uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder name,uint length,uint flags);
        static string CanonicalFolder(string directory)
        {
            string root=Path.GetPathRoot(directory);
            if(root.Length!=3||root[1]!=':'||new DriveInfo(root).DriveType==DriveType.Network)
                throw new IOException("请选择本机磁盘上的历史目录。");
            var ancestor=new DirectoryInfo(directory);
            DirectoryInfo existing=null;
            for(var d=ancestor;d!=null;d=d.Parent){
                if(!SafeFolder(d.FullName))throw new IOException("历史目录及上级目录不能使用链接或重解析点。");
                if(existing==null&&d.Exists)existing=d;
            }
            if(existing==null)throw new IOException("历史目录所在磁盘不可用。");
            using(var handle=CreateFile(existing.FullName,0,FileShare.Read|FileShare.Write|FileShare.Delete,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){
                var name=new StringBuilder(32768);
                uint n=handle.IsInvalid?0:GetFinalPathNameByHandle(handle,name,(uint)name.Capacity,0);
                if(n==0||n>=name.Capacity)throw new IOException("无法确认历史目录的实际位置。");
                string tail=directory.Substring(existing.FullName.Length).TrimStart('\\');
                return Path.Combine(name.ToString(),tail).TrimEnd('\\')+"\\";
            }
        }
        internal Migration PrepareMigration(string destination)
        {
            if(String.IsNullOrWhiteSpace(destination)||!Path.IsPathRooted(destination)||destination.IndexOfAny(new[]{'\r','\n'})>=0)
                throw new ArgumentException("请选择有效的本机文件夹。");
            var target=new HistoryStore(destination);
            if(Paths.Equals(path,target.path))return null;
            string oldRoot=CanonicalFolder(path),newRoot=CanonicalFolder(target.path);
            if(Paths.Equals(oldRoot,newRoot))return null;
            if(oldRoot.StartsWith(newRoot,StringComparison.OrdinalIgnoreCase)||newRoot.StartsWith(oldRoot,StringComparison.OrdinalIgnoreCase))
                throw new IOException("新旧历史目录不能互相包含，请选择独立的文件夹。");
            return new Migration(this,target,oldRoot,newRoot);
        }

        // No source file is removed until the new image/layer pairs, index
        // and options have all been written. Directory moves are never used.
        internal sealed class Migration
        {
            sealed class Pair
            {
                internal string Original,Copy,Hash,LayerHash;
            }
            readonly HistoryStore source;
            internal readonly HistoryStore Destination;
            readonly string sourceIndex,destinationIndex,oldRoot,newRoot;
            readonly string[] originals;
            readonly List<Pair> copies=new List<Pair>();
            readonly List<string> created=new List<string>();
            internal readonly Dictionary<string,string> Moved=new Dictionary<string,string>(Paths);
            internal readonly int CombinedCount;
            internal volatile int Progress;
            internal int Count { get{return originals.Length;} }
            internal string Warning {get;private set;}
            bool started;
            static string Index(HistoryStore store){return Path.Combine(store.path,Manifest);}
            static string Fingerprint(HistoryStore store)
            {
                string file=Index(store);
                if(!SafeFolder(store.path))throw new IOException("历史目录被替换。");
                if(!Exists(file))return null;
                if(!SafeFile(file)||new FileInfo(file).Length>4194304)throw new InvalidDataException("历史索引不可用。");
                return Digest(file);
            }
            static bool Exists(string file)
            {
                try{File.GetAttributes(file);return true;}
                catch(FileNotFoundException){return false;}
                catch(DirectoryNotFoundException){return false;}
            }
            internal Migration(HistoryStore from,HistoryStore to,string originalRoot,string targetRoot)
            {
                source=from;Destination=to;
                oldRoot=originalRoot;newRoot=targetRoot;
                sourceIndex=Fingerprint(from);destinationIndex=Fingerprint(to);
                from.loaded=false;
                originals=from.List();
                CombinedCount=originals.Length+to.List().Length;
                foreach(var s in new[]{from,to}){
                    foreach(string key in s.groups.Keys)CheckGroup(Path.Combine(s.path,key));
                }
                var visible=new HashSet<string>(originals,Paths);
                foreach(string file in from.entries.Keys)
                    if(!visible.Contains(file)&&Exists(file))Warning="部分原图已在外部修改，已留在原目录。";
            }
            void ValidateRoots()
            {
                if(!Paths.Equals(oldRoot,CanonicalFolder(source.path))||!Paths.Equals(newRoot,CanonicalFolder(Destination.path)))
                    throw new IOException("历史目录已改变，请重新选择。");
            }
            static void CheckGroup(string folder)
            {
                if(!SafeFolder(folder)||!SafeFolder(Path.Combine(folder,".defu-edits")))
                    throw new IOException("历史分组或标注目录包含链接或同名文件，请先检查目录。");
            }
            void EnsureFolder(string folder)
            {
                if(!SafeFolder(folder))throw new IOException("历史目录无效。");
                if(!Directory.Exists(folder)){
                    Directory.CreateDirectory(folder);
                    created.Add(folder);
                    if(!SafeFolder(folder))throw new IOException("历史目录已改变。");
                }
            }
            void MergeGroups()
            {
                var target=Destination;
                if(sourceIndex==null&&originals.Length==0)return;
                // Incoming preferences win. Preserve effective naming rules
                // on unrelated, already existing destination groups.
                foreach(var p in target.groups){
                    if(!source.groups.ContainsKey(p.Key)&&!DateName.IsMatch(p.Key)&&p.Value.Rule==""&&target.rule!=source.rule)
                        p.Value.Rule=target.rule;
                }
                target.active=source.active;target.rule=source.rule;target.automaticTrim=source.automaticTrim;
                foreach(var p in source.groups){
                    Group group;
                    if(!target.groups.TryGetValue(p.Key,out group))target.groups.Add(p.Key,group=new Group());
                    group.Rule=p.Value.Rule;group.Last=Math.Max(group.Last,p.Value.Last);
                }
            }
            static bool Matches(string file,string expected)
            {
                return SafeFolder(Path.GetDirectoryName(file))&&SafeFile(file)&&Digest(file)==expected;
            }
            static void CopyFile(string file,string output,string expected)
            {
                // Write and verify a private temporary file before publishing
                // with a no-overwrite rename on the destination volume.
                string temp=Path.Combine(Path.GetDirectoryName(output),".yide-"+Guid.NewGuid().ToString("N")+".tmp");
                bool owned=false;
                try{
                    using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                    using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        owned=true;
                        input.CopyTo(stream);stream.Flush(true);
                    }
                    if(!Matches(temp,expected))throw new IOException("历史文件在迁移期间发生变化。");
                    File.SetLastWriteTimeUtc(temp,File.GetLastWriteTimeUtc(file));
                    File.Move(temp,output);owned=false;
                }finally{if(owned)File.Delete(temp);}
            }
            void CopyOne(string file)
            {
                var target=Destination;
                string group=source.GroupOf(file),folder=Path.Combine(target.path,group);
                CheckGroup(Path.GetDirectoryName(file));CheckGroup(folder);
                if(!SafeFile(file))throw new IOException("历史图片已被替换或移除。");
                Entry entry;
                bool managed=source.entries.TryGetValue(file,out entry);
                string hash=Digest(file);
                if(managed&&hash!=entry.Hash){
                    Warning="部分原图已在外部修改，已留在原目录。";
                    return;
                }
                string layer=EditArchive.FileFor(file);
                bool hasLayer=Exists(layer);
                if(hasLayer&&!EditArchive.LocalFile(layer))throw new IOException("历史标注不是普通文件。");
                Group metadata;
                if(!target.groups.TryGetValue(group,out metadata))target.groups.Add(group,metadata=new Group());
                if(!Directory.Exists(folder)){EnsureFolder(folder);metadata.Created=true;}
                string name=Path.GetFileName(file),output=Path.Combine(folder,name);
                for(int i=2;target.entries.ContainsKey(output)||Exists(output)||Exists(EditArchive.FileFor(output));i++){
                    string suffix=" ("+i.ToString(Inv)+")"+Path.GetExtension(name);
                    string stem=Path.GetFileNameWithoutExtension(name);
                    if(stem.Length+suffix.Length>175)stem=stem.Substring(0,175-suffix.Length);
                    output=Path.Combine(folder,stem+suffix);
                }
                var pair=new Pair{Original=file,Hash=hash};
                copies.Add(pair);
                CopyFile(file,output,hash);
                pair.Copy=output;
                if(hasLayer){
                    string to=EditArchive.FileFor(output),digest=Digest(layer);
                    EnsureFolder(Path.GetDirectoryName(to));
                    CopyFile(layer,to,digest);
                    pair.LayerHash=digest;
                }
                long time=managed?entry.Utc:Date(file).ToUniversalTime().Ticks;
                target.entries.Add(output,new Entry{Group=group,Name=Path.GetFileName(output),Utc=time,
                    Size=new FileInfo(output).Length,Hash=hash});
                target.lastTime=Math.Max(target.lastTime,time);
                Moved.Add(file,output);
            }
            static bool RemovePair(Pair pair,bool original)
            {
                if(pair.Copy==null)return true;
                string file=original?pair.Original:pair.Copy;
                string layer=EditArchive.FileFor(file);
                try{
                    CheckGroup(Path.GetDirectoryName(file));
                    if(!Matches(file,pair.Hash))return false;
                    if(pair.LayerHash!=null&&!Matches(layer,pair.LayerHash))return false;
                    if(original){
                        CheckGroup(Path.GetDirectoryName(pair.Copy));
                        if(!Matches(pair.Copy,pair.Hash))return false;
                        if(pair.LayerHash==null?Exists(layer):!Matches(EditArchive.FileFor(pair.Copy),pair.LayerHash))return false;
                    }
                    File.Delete(file);
                    if(pair.LayerHash!=null)File.Delete(layer);
                    return true;
                }catch(Exception ex){AppLog.Fault("历史迁移清理",ex);return false;}
            }
            bool Rollback(string backup,string published)
            {
                try{
                    var target=Destination;
                    if(!Paths.Equals(newRoot,CanonicalFolder(target.path)))return false;
                    if(published!=null){
                        if(Fingerprint(target)!=published)return false;
                        if(destinationIndex==null)File.Delete(Index(target));
                        else{
                            if(!Matches(backup,destinationIndex))return false;
                            File.Replace(backup,Index(target),null);
                        }
                    }
                    bool complete=true;
                    foreach(var pair in copies)if(!RemovePair(pair,false))complete=false;
                    for(int i=created.Count-1;i>=0;i--)if(SafeFolder(created[i]))TryEmpty(created[i]);
                    return complete;
                }catch(Exception ex){AppLog.Fault("撤回历史迁移",ex);return false;}
                finally{Destination.loaded=false;Moved.Clear();}
            }
            void Cleanup(string backup,string published)
            {
                try{
                    ValidateRoots();
                    if(Fingerprint(Destination)!=published)throw new IOException();
                    if(destinationIndex!=null&&Matches(backup,destinationIndex))File.Delete(backup);
                    if(Fingerprint(source)!=sourceIndex)throw new IOException();
                    foreach(var item in copies)if(!RemovePair(item,true))
                        Warning="部分旧文件正被占用或已改变，已保留在原目录。";
                    if(Warning==null&&sourceIndex!=null&&Fingerprint(source)==sourceIndex)File.Delete(Index(source));
                    foreach(var p in source.groups){
                        if(!p.Value.Created)continue;
                        string folder=Path.Combine(source.path,p.Key);
                        if(!SafeFolder(folder)||!Directory.Exists(folder))continue;
                        string layers=Path.Combine(folder,".defu-edits");
                        if(Directory.Exists(layers)&&SafeFolder(layers))TryEmpty(layers);
                        TryEmpty(folder);
                    }
                }catch(Exception ex){
                    AppLog.Fault("历史迁移后清理",ex);
                    Warning="旧目录部分文件未能清理，已保留原件。";
                }finally{source.loaded=false;}
            }
            internal void Execute(Action commitSettings)
            {
                if(started)throw new InvalidOperationException("请重新选择历史目录。");
                started=true;
                string backup=Index(Destination)+"."+Guid.NewGuid().ToString("N")+".bak";
                string published=null;
                lock(source.gate){
                    try{
                        ValidateRoots();
                        EnsureFolder(Destination.path);
                        MergeGroups();
                        foreach(string file in originals){CopyOne(file);Progress++;}
                        ValidateRoots();
                        if(Fingerprint(source)!=sourceIndex||Fingerprint(Destination)!=destinationIndex)
                            throw new IOException("历史索引已更改，请重试。");
                        published=Destination.Save(destinationIndex==null?"":backup);
                        if(Fingerprint(Destination)!=published||new HistoryStore(Destination.path).List().Length!=CombinedCount-originals.Length+Moved.Count)
                            throw new IOException("新目录历史校验失败。");
                        commitSettings();
                    }catch(Exception ex){
                        if(!Rollback(backup,published))
                            throw new IOException("历史迁移未完成，旧目录已保留。目标目录可能有尚未清理的副本。",ex);
                        throw;
                    }
                    Cleanup(backup,published);
                }
            }
        }
    }
}
