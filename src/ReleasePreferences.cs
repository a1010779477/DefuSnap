using System;
using System.IO;

namespace DefuSnap
{
    internal static class ReleasePreferences
    {
        // Keep the stable release's existing shortcut and settings. Only
        // seed fields that a pre-1.3 configuration could not have stored.
        internal static void ImportNewSettings(string path,string options)
        {
            string old=Path.Combine(path,"preview130");
            foreach(string name in new[]{"drawing.ini","quick.ini"}){
                try{
                    string source=Path.Combine(old,name),target=Path.Combine(path,name);
                    if(!File.Exists(target) && File.Exists(source) && new FileInfo(source).Length<=4096)
                        File.Copy(source,target,false);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            string file=Path.Combine(path,"preview-130.ini");
            if(!File.Exists(file))return;
            string temp=options+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                if(new FileInfo(file).Length>8192)return;
                bool exists=File.Exists(options);
                string[] stable=exists?File.ReadAllLines(options):new string[0];
                if(exists && stable.Length!=8)return;
                string[] newer=File.ReadAllLines(file);
                if(newer.Length!=12 || !Path.IsPathRooted(newer[11]))return;
                Array.Copy(stable,newer,stable.Length);
                File.WriteAllLines(temp,newer);
                if(exists)File.Replace(temp,options,null);
                else File.Move(temp,options);
            }catch(Exception ex){AppLog.Fault("导入已有偏好",ex);}
            finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
        }
    }
}
