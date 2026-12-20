using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DefuSnap
{
    internal sealed class HistoryStore
    {
        static readonly Regex Pattern = new Regex(@"^DefuSnap_[0-9]{21}_[a-f0-9]{32}\.(?:png|jpg)\z", RegexOptions.CultureInvariant);
        DateTime lastTime;
        const string Format = "yyyyMMddHHmmssfffffff";
        readonly string path;
        readonly object gate = new object();
        internal string Folder {get{return path;}}
        public HistoryStore(string folder) { string full = Path.GetFullPath(folder);
            path = full.Length == Path.GetPathRoot(full).Length ? full : full.TrimEnd(Path.DirectorySeparatorChar); }
        static void CheckLimit(int limit) { if (limit < 1 || limit > 100) throw new ArgumentOutOfRangeException("limit"); }
        public string Add(byte[] bytes, int limit)
        {
            CheckLimit(limit);
            if (bytes == null || bytes.Length < 8) throw new InvalidDataException("截图数据不完整。");
            string ext;
            if (bytes[0]==0x89 && bytes[1]==0x50 && bytes[2]==0x4e && bytes[3]==0x47 && bytes[4]==13 && bytes[5]==10 && bytes[6]==26 && bytes[7]==10) ext=".png";
            else if (bytes[0]==0xff && bytes[1]==0xd8 && bytes[2]==0xff) ext=".jpg";
            else throw new InvalidDataException("截图格式有误。");
            lock (gate)
            {
                Directory.CreateDirectory(path);
                DateTime now = DateTime.UtcNow;
                if (now <= lastTime) now = lastTime.AddTicks(1);
                lastTime = now;
                string name = "DefuSnap_" + now.ToString(Format, CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N") + ext;
                string file = Path.Combine(path, name);
                string partial = file + ".part";
                try
                {
                    using (var fileStream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        fileStream.Write(bytes, 0, bytes.Length);
                    File.Move(partial, file);
                }
                finally { if (File.Exists(partial)) File.Delete(partial); }
                Trim(limit);
                return file;
            }
        }
        internal static DateTime Date(string file)
        {
            return DateTime.ParseExact(Path.GetFileName(file).Substring(9,21), Format, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal).ToLocalTime();
        }
        internal string[] List()
        {
            lock (gate)
            {
                if (!Directory.Exists(path)) return new string[0];
                var items = new List<string>();
                foreach (var file in Directory.EnumerateFiles(path, "DefuSnap_*", SearchOption.TopDirectoryOnly))
                {
                    if (!Pattern.IsMatch(Path.GetFileName(file))) continue;
                    try { Date(file); }
                    catch (FormatException) { continue; }
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                    items.Add(file);
                }
                items.Sort(StringComparer.Ordinal); items.Reverse();
                return items.ToArray();
            }
        }
        internal void ClearOrphanEdits(){
            // A user or the stable build may have removed an image independently.
            try{
                string dir=Path.Combine(path,".defu-edits");
                if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return;
                foreach(string dfe in Directory.EnumerateFiles(dir,"DefuSnap_*.dfe")){
                    string file=Path.GetFileNameWithoutExtension(dfe);
                    if(Pattern.IsMatch(file)&&!File.Exists(Path.Combine(path,file))&&(File.GetAttributes(dfe)&FileAttributes.ReparsePoint)==0)
                        File.Delete(dfe);
                }
            }catch(Exception ex){AppLog.Fault("清理孤立图层",ex);}
        }
        public void Trim(int limit)
        {
            CheckLimit(limit);
            lock (gate)
            {
                string[] files = List();
                if (files.Length <= limit) return;
                Delete(new ArraySegment<string>(files, limit, files.Length - limit));
            }
        }
        internal void Delete(IEnumerable<string> files)
        {
            lock (gate)
            {
                var valid = new HashSet<string>(List(), StringComparer.Ordinal);
                int failures = 0;
                foreach (string file in files)
                {
                    if (!valid.Contains(file)) continue;
                    try { var project=EditArchive.FileFor(file);if(EditArchive.LocalFile(project))File.Delete(project);File.Delete(file); }
                    catch (IOException) { failures++; }
                    catch (UnauthorizedAccessException) { failures++; }
                }
                if (failures > 0) throw new IOException("有 " + failures + " 张历史截图无法删除，请检查文件是否正被占用。");
            }
        }
    }
}
