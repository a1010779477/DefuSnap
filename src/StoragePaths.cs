using System;
using System.IO;

namespace DefuSnap
{
    // Only the ZIP includes the marker. Installed builds keep their own settings
    // even when both copies run under the same Windows account.
    internal sealed class StoragePaths
    {
        internal static readonly StoragePaths Current=new StoragePaths(AppDomain.CurrentDomain.BaseDirectory);
        readonly string root;
        internal readonly bool Portable;
        internal readonly string DataFolder;
        // An unmarked standalone EXE shares the installed release's settings and process.
        internal string RunName {get{return Portable?"DefuSnapPortable":"DefuSnap";}}
        internal string MutexName {get{return @"Local\"+RunName+".Main.12CADBB3";}}
        internal string ShowName {get{return @"Local\"+RunName+".Show.12CADBB3";}}
        internal static string InstallerKey {get{return @"Software\DefuSnap\Installer"+(Environment.Is64BitProcess?"":"-x86");}}
        internal string PortableHistory {get{return Path.Combine(root,"历史截图");}}
        internal StoragePaths(string directory){
            root=Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            Portable=File.Exists(Path.Combine(root,"DefuSnap.portable"));
            DataFolder=Portable?Path.Combine(root,"Data"):
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefuSnap");
        }
        internal bool InstalledAt(string location){
            return !Portable && !String.IsNullOrEmpty(location) && Path.IsPathRooted(location) &&
                String.Equals(Path.GetFullPath(location).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,
                    root,StringComparison.OrdinalIgnoreCase);
        }
        internal string EncodeHistory(string folder){
            if(!Portable)return folder;
            string absolute=Path.GetFullPath(folder);
            return absolute.StartsWith(root,StringComparison.OrdinalIgnoreCase)?@".\"+absolute.Substring(root.Length):absolute;
        }
        internal string ResolveHistory(string value){
            if(Portable && value.StartsWith(@".\",StringComparison.Ordinal)){
                string full=Path.GetFullPath(Path.Combine(root,value));
                if(full.StartsWith(root,StringComparison.OrdinalIgnoreCase))return full;
                throw new InvalidDataException("免安装版历史相对路径超出程序文件夹。");
            }
            return Path.IsPathRooted(value)?Path.GetFullPath(value):null;
        }
    }
}
