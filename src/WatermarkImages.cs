using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace DefuSnap
{
    // Only the generated filename travels with the portable settings.
    internal static class WatermarkImages
    {
        const int MaxSide=2048,MaxName=36;
        const string BadFile="无法读取水印图片，请确认文件完整，或重新导入。";
        const string BadPath="请选择本机磁盘上的普通图片文件，不能使用链接或重定向目录。";
        static readonly string folder=Path.Combine(Program.DataFolder,"Watermarks");
        static readonly Regex pattern=new Regex(@"\AWM_[0-9]{21}_[a-f0-9]{32}_(.{1,"+MaxName+@"})\.png\z",RegexOptions.CultureInvariant);
        static readonly char[] invalid=Path.GetInvalidFileNameChars();

        internal static bool ValidKey(string key)
        {
            if(String.IsNullOrEmpty(key) || key.Length>100 || key.IndexOfAny(invalid)>=0)return false;
            foreach(char c in key)if(Char.IsControl(c))return false;
            return pattern.IsMatch(key);
        }
        internal static string LabelFor(string key)
        {
            return ValidKey(key)?pattern.Match(key).Groups[1].Value:"";
        }
        static string MakeKey(string path)
        {
            var name=Path.GetFileNameWithoutExtension(path).Trim();
            if(name.Length>MaxName)name=name.Substring(0,Char.IsHighSurrogate(name[MaxName-1])?MaxName-1:MaxName).TrimEnd();
            if(name.Length==0 || Array.Exists(name.ToCharArray(),Char.IsControl))name="水印";
            return "WM_"+DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff",CultureInfo.InvariantCulture)
                +"_"+Guid.NewGuid().ToString("N")+"_"+name+".png";
        }

        static void CheckDirectory(string path)
        {
            var root=Path.GetPathRoot(path);
            if(root.Length!=3 || root[1]!=':' || new DriveInfo(root).DriveType==DriveType.Network)
                throw new IOException(BadPath);
            var parent=root;
            foreach(string part in path.Substring(root.Length).Split('\\')){
                parent=Path.Combine(parent,part);
                try{
                    if((File.GetAttributes(parent)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=FileAttributes.Directory)
                        throw new IOException(BadPath);
                }catch(FileNotFoundException){return;}
                catch(DirectoryNotFoundException){return;}
            }
        }
        static bool RegularFile(string path)
        {
            return (File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.Offline))==0;
        }
        static string Managed(string key)
        {
            if(!ValidKey(key))throw new InvalidDataException("无效的水印素材名称。");
            CheckDirectory(folder);
            string path=Path.Combine(folder,key);
            if(!File.Exists(path))throw new FileNotFoundException("水印图片已移走或删除，请重新导入。");
            if(!RegularFile(path))throw new IOException(BadPath);
            return path;
        }
        internal static string[] List()
        {
            CheckDirectory(folder);
            var files=new List<string>();
            if(Directory.Exists(folder)){
                foreach(var path in Directory.EnumerateFiles(folder,"WM_*.png",SearchOption.TopDirectoryOnly)){
                    string key=Path.GetFileName(path);
                    if(ValidKey(key) && RegularFile(path))files.Add(key);
                }
                files.Sort(StringComparer.Ordinal);
                files.Reverse();
            }
            return files.ToArray();
        }
        internal static void Remove(string key){File.Delete(Managed(key));}
        internal static Bitmap Load(string key){return Read(Managed(key),ImageFormat.Png,true);}
        internal static string Import(string path)
        {
            if(String.IsNullOrWhiteSpace(path))throw new InvalidDataException(BadPath);
            path=Path.GetFullPath(path);
            if(path.Length<4 || path.IndexOf(':',2)>=0)throw new InvalidDataException(BadPath);
            CheckDirectory(Path.GetDirectoryName(path));
            if(!RegularFile(path))throw new IOException(BadPath);
            ImageFormat format;
            switch(Path.GetExtension(path).ToLowerInvariant()){
                case ".png":format=ImageFormat.Png;break;
                case ".jpeg":case ".jpg":format=ImageFormat.Jpeg;break;
                case ".bmp":format=ImageFormat.Bmp;break;
                case ".gif":format=ImageFormat.Gif;break;
                case ".tif":case ".tiff":format=ImageFormat.Tiff;break;
                default:throw new InvalidDataException("请选择 PNG、JPG、BMP、GIF 或 TIFF 图片。");
            }
            using(var bitmap=Read(path,format,false)){
                CheckDirectory(folder);
                Directory.CreateDirectory(folder);
                CheckDirectory(folder);
                string key=MakeKey(path),target=Path.Combine(folder,key),part=target+".part";
                bool created=false;
                try{
                    using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        created=true;
                        bitmap.Save(output,ImageFormat.Png);
                    }
                    File.Move(part,target);
                    return key;
                }finally{
                    if(created && File.Exists(part))File.Delete(part);
                }
            }
        }

        // Unscaled transparent logos should not lose a colour level on each
        // trip through GDI+'s premultiplied drawing pipeline.
        static void CopyArgb(Bitmap image,Bitmap target)
        {
            var box=new Rectangle(Point.Empty,image.Size);
            var dest=target.LockBits(box,ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try{
                var buffer=new BitmapData{Scan0=dest.Scan0,Stride=dest.Stride,Width=box.Width,Height=box.Height,
                    PixelFormat=PixelFormat.Format32bppArgb};
                image.UnlockBits(image.LockBits(box,ImageLockMode.ReadOnly|ImageLockMode.UserInputBuffer,
                    PixelFormat.Format32bppArgb,buffer));
            }finally{target.UnlockBits(dest);}
        }
        // Decode only the first frame and copy its pixels to a fresh surface.
        // This drops metadata, releases the input file and retains PNG alpha.
        static Bitmap Read(string path,ImageFormat expected,bool stored)
        {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(stream.Length>32L*1024*1024)throw new InvalidDataException("单张水印图片不能超过 32 MB。");
                try{
                    using(var image=Image.FromStream(stream,false,false)){
                        if(image.RawFormat.Guid!=expected.Guid)throw new InvalidDataException(BadFile);
                        int side=Math.Max(image.Width,image.Height);
                        if(side>8192 || (long)image.Width*image.Height>16000000)
                            throw new InvalidDataException("水印图片最长边不能超过 8192 像素，总计不超过 1600 万像素。");
                        if(stored && side>MaxSide)throw new InvalidDataException(BadFile);
                        PictureIO.Orient(image);
                        var size=side>MaxSide?PinnedPage.Fit(image.Size,new Size(MaxSide,MaxSide)):image.Size;
                        var bitmap=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppArgb);
                        try{
                            if(size==image.Size && image.PixelFormat==PixelFormat.Format32bppArgb){
                                CopyArgb((Bitmap)image,bitmap);
                                return bitmap;
                            }
                            using(var g=Graphics.FromImage(bitmap))
                            using(var attr=new ImageAttributes()){
                                g.CompositingMode=CompositingMode.SourceCopy;
                                g.PixelOffsetMode=PixelOffsetMode.Half;
                                g.InterpolationMode=side>MaxSide?InterpolationMode.HighQualityBicubic:InterpolationMode.NearestNeighbor;
                                attr.SetWrapMode(WrapMode.TileFlipXY);
                                g.DrawImage(image,new Rectangle(Point.Empty,size),0,0,image.Width,image.Height,GraphicsUnit.Pixel,attr);
                            }
                            return bitmap;
                        }catch{bitmap.Dispose();throw;}
                    }
                }catch(ArgumentException){throw new InvalidDataException(BadFile);}
                catch(OutOfMemoryException){throw new InvalidDataException(BadFile);}
                catch(ExternalException){throw new InvalidDataException(BadFile);}
            }
        }
    }
}
