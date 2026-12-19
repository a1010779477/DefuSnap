using System;
using System.IO;
using System.Text;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace DefuSnap
{
    // The same user can run the 32- and 64-bit editions side by side.
    // Cache only signed dependencies, model data and notices, never a user's image.
    static class ModelBundle
    {
        internal static string Folder
        {
            get {
                string name=Environment.Is64BitProcess?"OCR-v5-1.32.0-x64":"OCR-v5-1.22.1-x86";
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefuSnap",name);
            }
        }
        static bool Good(string path,string sha)
        {
            if(!File.Exists(path))return false;
            using(var h=SHA256.Create())using(var f=File.OpenRead(path))
                return BitConverter.ToString(h.ComputeHash(f)).Replace("-","")==sha;
        }
        internal static string Prepare()
        {
            var assembly=Assembly.GetExecutingAssembly();
            string root=Folder;
            Directory.CreateDirectory(root);
            using(var reader=new StreamReader(assembly.GetManifestResourceStream("Defu.models"))) {
                string item;
                while((item=reader.ReadLine())!=null) {
                    if(item.Length==0)continue;
                    var cols=item.Split('|');string path=Path.Combine(root,cols[0]);
                    if(Good(path,cols[1]))continue;
                    string partial=path+"."+Guid.NewGuid().ToString("N")+".part";
                    try {
                        using(var input=assembly.GetManifestResourceStream("Defu."+cols[0]))
                        using(var zip=new DeflateStream(input,CompressionMode.Decompress))
                        using(var output=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            zip.CopyTo(output);
                        if(!Good(partial,cols[1]))throw new InvalidDataException("识别组件校验失败，请重新获取软件。");
                        if(File.Exists(path))File.Replace(partial,path,null);
                        else File.Move(partial,path);
                    } finally {if(File.Exists(partial))File.Delete(partial);}
                }
            }
            return root;
        }
    }
}
