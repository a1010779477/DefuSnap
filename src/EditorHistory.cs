using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal Rectangle? DesktopOrigin {
            get {
                if(panoramic)return null;
                var r=selection;r.Offset(area.Location);
                if(!straightenedSize.IsEmpty){
                    r.Offset((r.Width-straightenedSize.Width)/2,(r.Height-straightenedSize.Height)/2);
                    r.Size=straightenedSize;
                    if(!area.Contains(r))return null;
                }else if(outputTransform.SwapsAxes){
                    r.Size=new Size(r.Height,r.Width);
                    if(!area.Contains(r))return null; // Fit tall rotated pins using the normal placement rule.
                }
                return r;
            }
        }

        // Only this selection's redacted background and editable overlays can leave
        // the session. Never persist the desktop, undo chain or original mask source.
        internal void SaveProject(string file,byte[] flat)
        {
            // A straightened image has a smaller, oblique crop. Never save the
            // discarded margins or untrimmed annotations in an edit archive.
            if(decals.Count==0 || !straightenedSize.IsEmpty)return;
            using(var background=IsShaped?new Bitmap(selection.Width,selection.Height,PixelFormat.Format32bppArgb):source.Clone(selection,PixelFormat.Format32bppArgb)){
                if(IsShaped)using(var g=Graphics.FromImage(background)){
                    g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImageUnscaled(source,-selection.X,-selection.Y);
                }
                if(!BakeForHistory(background,selection))return;
                if(!outputTransform.Identity)TransformHistory(background);
                byte[] png=Exporter.Png(background);
                using(var buffer=new MemoryStream())
                using(var w=new BinaryWriter(buffer,Encoding.UTF8)){
                    w.Write(0x31454644);w.Write(Lossless);
                    w.Write(png.Length);w.Write(png);
                    WriteLayers(w,selection);w.Flush();
                    EditArchive.Save(file,flat,buffer);
                }
            }
        }
        internal void RestoreProject(EditArchive item)
        {
            if(item==null)return;
            ReadLayers(item.Layers);
            if(item.Layers.BaseStream.Position!=item.Layers.BaseStream.Length)throw new InvalidDataException("图层数据不完整。");
            active=-1;mode=Mode.Select;LayoutTools();
        }
    }

    internal sealed class EditArchive:IDisposable
    {
        internal Bitmap Base;
        internal bool Lossless;
        internal BinaryReader Layers;
        internal static string FileFor(string file){return Path.Combine(Path.GetDirectoryName(file),".defu-edits",Path.GetFileName(file)+".dfe");}
        internal static bool LocalFile(string path){
            string dir=Path.GetDirectoryName(path);
            return Directory.Exists(dir) && (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0 &&
                File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
        }
        const int Segment=1024*1024;
        const int Limit=400*1024*1024;
        static byte[] Bind(byte[] digest,int index,int length){
            byte[] meta=new byte[digest.Length+8];
            Buffer.BlockCopy(digest,0,meta,0,digest.Length);
            Buffer.BlockCopy(BitConverter.GetBytes(index),0,meta,digest.Length,4);
            Buffer.BlockCopy(BitConverter.GetBytes(length),0,meta,digest.Length+4,4);
            return meta;
        }
        internal static void Save(string file,byte[] flat,MemoryStream raw)
        {
            var path=FileFor(file);
            if(raw.Length>Limit)throw new InvalidDataException("图层过大。");
            if((Directory.CreateDirectory(Path.GetDirectoryName(path)).Attributes&FileAttributes.ReparsePoint)!=0)
                throw new IOException("标注目录不能是重定向链接。");
            byte[] hash;using(var sha=SHA256.Create())hash=sha.ComputeHash(flat);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".part";
            try {
                raw.Position=0;
                using(var w=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))){
                    int len=(int)raw.Length;w.Write(len);
                    for(int i=0;raw.Position<len;i++){
                        byte[] part=new byte[Math.Min(Segment,len-(int)raw.Position)];
                        if(raw.Read(part,0,part.Length)!=part.Length)throw new EndOfStreamException();
                        var data=ProtectedData.Protect(part,Bind(hash,i,len),DataProtectionScope.CurrentUser);
                        w.Write(data.Length);w.Write(data);
                    }
                }
                if(File.Exists(file))File.Move(temp,path);
            }finally{ if(File.Exists(temp))File.Delete(temp); }
        }
        internal static EditArchive Load(string file,Size size)
        {
            if(string.IsNullOrEmpty(file) || !LocalFile(FileFor(file)) || !File.Exists(file))return null;
            var result=new EditArchive();
            try{
                byte[] hash;using(var sha=SHA256.Create())using(var f=File.OpenRead(file))hash=sha.ComputeHash(f);
                using(var r=new BinaryReader(File.OpenRead(FileFor(file)))){
                    int len=r.ReadInt32();
                    if(len<=0||len>Limit||r.BaseStream.Length<len)throw new InvalidDataException();
                    var raw=new MemoryStream(len);
                    result.Layers=new BinaryReader(raw,Encoding.UTF8);
                    for(int i=0;raw.Position<len;i++){
                        int bytes=r.ReadInt32();if(bytes<1||bytes>Segment+32768)throw new InvalidDataException();
                        var part=ProtectedData.Unprotect(r.ReadBytes(bytes),Bind(hash,i,len),DataProtectionScope.CurrentUser);
                        if(part.Length!=Math.Min(Segment,len-(int)raw.Position))throw new InvalidDataException();
                        raw.Write(part,0,part.Length);
                    }
                    raw.Position=0;
                }
                var layers=result.Layers;
                if(layers.ReadInt32()!=0x31454644)throw new InvalidDataException();
                result.Lossless=layers.ReadBoolean();
                int n=layers.ReadInt32();if(n<=0||n>layers.BaseStream.Length-layers.BaseStream.Position)throw new InvalidDataException();
                using(var data=new MemoryStream(layers.ReadBytes(n),false))
                using(var bitmap=new Bitmap(data)){
                    if(bitmap.Size!=size)throw new InvalidDataException();
                    // GDI+ may keep a lazily decoded PNG attached to its stream,
                    // even after Clone. Materialize writable pixels before disposal.
                    result.Base=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb);
                    using(var g=Graphics.FromImage(result.Base)){
                        g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g.DrawImageUnscaled(bitmap,0,0);
                    }
                }
                return result;
            }catch{result.Dispose();throw;}
        }
        internal Bitmap Take(){var b=Base;Base=null;return b;}
        public void Dispose(){if(Layers!=null)Layers.Dispose();if(Base!=null)Base.Dispose();}
    }
}
