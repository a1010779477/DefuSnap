using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace DefuSnap
{
    internal sealed class BatchFile
    {
        public string Source, Name, Output, Error;
        public string DefaultName
        {
            get { return "截图_"+HistoryStore.Date(Source).ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture); }
        }
    }

    internal static class BatchExport
    {
        static readonly Regex Reserved = new Regex(@"^(CON|AUX|PRN|NUL|CONIN\$|CONOUT\$|CLOCK\$|COM[0-9¹²³]|LPT[0-9¹²³])\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();
        static readonly UTF8Encoding StrictText = new UTF8Encoding(false,true);

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder buffer,uint length,uint flags);

        // Resolve existing directory aliases (junctions, short paths) without
        // creating a probe file. Lexical equality is checked separately.
        static string RealFolder(string path)
        {
            if(!Directory.Exists(path))return path;
            using(var dir=CreateFile(path,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){
                if(dir.IsInvalid)return path;
                var text=new StringBuilder(1024);
                uint n=GetFinalPathNameByHandle(dir,text,(uint)text.Capacity,0);
                return n>0 && n<text.Capacity ? text.ToString().TrimEnd('\\') : path;
            }
        }
        static string FolderPath(string path)
        {
            if(String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) ||
               path.StartsWith(@"\\?\",StringComparison.Ordinal) || path.StartsWith(@"\\.\",StringComparison.Ordinal))
                throw new ArgumentException();
            string root=Path.GetPathRoot(path);
            if(root.Length<3)throw new ArgumentException();
            string absolute=Path.GetFullPath(path);
            return absolute.Length>Path.GetPathRoot(absolute).Length ? absolute.TrimEnd('\\') : absolute;
        }
        static bool Jpeg(string ext)
        {
            return String.Equals(ext,".jpg",StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(ext,".jpeg",StringComparison.OrdinalIgnoreCase);
        }
        static string Description(Exception error)
        {
            if(error is PathTooLongException)return "路径过长，请缩短文件名或选择层级较少的文件夹。";
            if(error is FileNotFoundException)return "找不到原截图，可能已从历史中删除。";
            if(error is DirectoryNotFoundException || error is DriveNotFoundException)return "找不到原目录或目标文件夹，请检查路径。";
            if(error is UnauthorizedAccessException || error is SecurityException)return "无法读写文件，请检查文件夹权限。";
            if(error is IOException){
                int code=error.HResult&0xffff;
                if(code==32 || code==33)return "文件正在使用，请关闭占用它的程序后重试。";
                if(code==39 || code==112)return "目标磁盘空间不足。";
                return "读写文件失败，请检查磁盘和文件夹后重试。";
            }
            return "文件名或路径无效，请检查后重试。";
        }
        static string BaseName(BatchFile row,string ext)
        {
            string name=String.IsNullOrWhiteSpace(row.Name)?row.DefaultName:row.Name;
            if(name.IndexOfAny(InvalidChars)>=0){
                row.Error="文件名不能包含 \\ / : * ? \" < > | 或控制字符。";return null;
            }
            StrictText.GetByteCount(name);
            string tail=Path.GetExtension(name);
            if(String.Equals(tail,ext,StringComparison.OrdinalIgnoreCase) || (Jpeg(tail)&&Jpeg(ext)))
                name=name.Substring(0,name.Length-tail.Length);
            else if(Jpeg(tail) || String.Equals(tail,".png",StringComparison.OrdinalIgnoreCase)){
                row.Error="请去掉扩展名，原图格式为 "+ext+"。";return null;
            }
            if(String.IsNullOrWhiteSpace(name) || name.EndsWith(".",StringComparison.Ordinal) || name.EndsWith(" ",StringComparison.Ordinal)){
                row.Error="请输入有效名称，末尾不能是句点或空格。";return null;
            }
            int dot=name.IndexOf('.');
            if(Reserved.IsMatch((dot<0?name:name.Substring(0,dot)).Trim())){
                row.Error="这是 Windows 保留名称，请换一个文件名。";return null;
            }
            return name;
        }
        static string Reserve(string folder,string name,string ext,HashSet<string> used)
        {
            for(int index=1;;index++){
                string suffix=index==1?"":" ("+index.ToString(CultureInfo.InvariantCulture)+")";
                string leaf=name+suffix+ext;
                string path=Path.Combine(folder,leaf);
                if(leaf.Length>255 || path.Length>=260)throw new PathTooLongException();
                if(!used.Add(path) || File.Exists(path) || Directory.Exists(path))continue;
                return path;
            }
        }
        static void FailAll(IList<BatchFile> files,string reason)
        {
            foreach(var row in files){row.Output=null;row.Error=reason;}
        }

        // Preview never writes. Each result lives on its input row, preserving
        // the selection order even when several captures share one timestamp.
        public static void Plan(string folder,IList<BatchFile> files)
        {
            if(files==null)throw new ArgumentNullException("files");
            if(files.Count==0)return;
            var folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string target,real;
            try{
                target=FolderPath(folder);
                if(File.Exists(target)){FailAll(files,"请选择文件夹作为保存位置。");return;}
                real=RealFolder(target);
            }catch(Exception ex){FailAll(files,Description(ex));return;}
            foreach(var row in files){
                row.Output=row.Error=null;
                try{
                    string source=Path.GetFullPath(row.Source);
                    string cache=FolderPath(Path.GetDirectoryName(source));
                    if(folders.Add(cache) && (String.Equals(target,cache,StringComparison.OrdinalIgnoreCase) ||
                       String.Equals(real,RealFolder(cache),StringComparison.OrdinalIgnoreCase))){
                        FailAll(files,"请选择历史截图缓存以外的文件夹。");return;
                    }
                    string ext=Path.GetExtension(source).ToLowerInvariant();
                    if(ext!=".png" && !Jpeg(ext)){row.Error="仅支持 PNG 和 JPEG 格式的历史截图。";continue;}
                    string name=BaseName(row,ext);
                    if(name!=null)row.Output=Reserve(target,name,ext,used);
                }catch(Exception ex){row.Error=Description(ex);}
            }
        }

        public static void Save(string folder,IList<BatchFile> files)
        {
            Plan(folder,files);
            if(files.Count==0)return;
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var row in files){
                if(row.Error!=null){
                    foreach(var skipped in files){
                        skipped.Output=null;
                        if(skipped.Error==null)skipped.Error="本批次存在无效名称，尚未保存。";
                    }
                    return;
                }
                used.Add(row.Output);
            }
            string target=Path.GetDirectoryName(files[0].Output);
            try{Directory.CreateDirectory(target);}
            catch(Exception ex){FailAll(files,Description(ex));return;}
            foreach(var row in files){
                try{
                    if((File.GetAttributes(row.Source)&FileAttributes.ReparsePoint)!=0){
                        row.Error="原截图是文件链接，无法导出。";row.Output=null;continue;
                    }
                    // Another process may create a file between preview and
                    // copy. Never replace it or reuse a later row's reservation.
                    for(;;){
                        try{File.Copy(row.Source,row.Output,false);break;}
                        catch(IOException ex){
                            int code=ex.HResult&0xffff;
                            if(code!=80 && code!=183)throw;
                            string ext=Path.GetExtension(row.Output);
                            row.Output=Reserve(target,BaseName(row,ext),ext,used);
                        }
                    }
                }catch(Exception ex){row.Output=null;row.Error=Description(ex);}
            }
        }
    }
}
