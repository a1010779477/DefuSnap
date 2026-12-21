using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DefuSnap
{
    // Caller owns the IDataObject, including any Bitmap or stream it contains.
    // The returned bitmap has its own storage and never keeps a file open.
    internal static class ClipboardPinContent
    {
        const int MaxBytes=64*1024*1024;
        const int MaxChars=16000, MaxLines=400, LineWidth=760;
        const string Oversized="图片过大，请先缩小图片或只复制需要的区域。";
        const string BadImage="无法读取剪贴板中的图片，请重新复制图片后再试。";
        const string BadPath="请复制本机已下载的单张图片，或打开图片后复制画面。";
        const string LongText="文字过长，一张钉图无法完整显示。请分段复制。";

        internal static Bitmap Read(IDataObject data,out string plainText)
        {
            plainText=null;
            if(data==null)return null;
            try {
                // WinForms commonly exposes both an opaque bitmap and a PNG
                // stream for one screenshot. Always try the lossless data first.
                InvalidDataException failed=null;
                foreach(string format in new[]{"PNG","image/png",DataFormats.Bitmap}){
                    bool convert=format==DataFormats.Bitmap;
                    if(!data.GetDataPresent(format,convert))continue;
                    object value=data.GetData(format,convert);
                    if(value==null)continue;
                    try{
                        var bitmap=value as Bitmap;
                        if(bitmap!=null)return CopyBitmap(bitmap);
                        var bytes=value as byte[];
                        if(bytes!=null)using(var s=new MemoryStream(bytes,false))return Decode(s,true);
                        var stream=value as Stream;
                        if(stream!=null && stream.CanSeek && stream.CanRead){
                            long prior=stream.Position;
                            try{return Decode(stream,true);}
                            finally{stream.Position=prior;}
                        }
                        failed=new InvalidDataException(BadImage);
                    }catch(InvalidDataException e){failed=e;}
                }
                if(failed!=null)throw failed;
                foreach(string format in new[]{DataFormats.UnicodeText,DataFormats.Text}){
                    if(!data.GetDataPresent(format,false))continue;
                    string value=data.GetData(format,false) as string;
                    if(String.IsNullOrWhiteSpace(value))continue;
                    var card=TextCard(value);
                    plainText=value;
                    return card;
                }
                if(!data.GetDataPresent(DataFormats.FileDrop,false))return null;
                var files=data.GetData(DataFormats.FileDrop,false) as string[];
                if(files==null || files.Length==0)return null;
                if(files.Length!=1)throw new InvalidDataException("请每次只复制一张图片文件。");
                return ReadFile(files[0]);
            }catch(COMException){throw;}
            catch(OutOfMemoryException){throw new InvalidDataException(Oversized);}
            catch(ArgumentException){throw new InvalidDataException(BadImage);}
            catch(ExternalException){throw new InvalidDataException(BadImage);}
            catch(IOException){throw new InvalidDataException("读取剪贴板内容失败，请重新复制后再试。");}
            catch(UnauthorizedAccessException){throw new InvalidDataException(BadPath);}
        }

        static void CheckSize(int width,int height)
        {
            long limit=Environment.Is64BitProcess?40000000:20000000;
            if(width<1 || height<1)throw new InvalidDataException(BadImage);
            if(width>32767 || height>32767 || (long)width*height>limit)throw new InvalidDataException(Oversized);
        }
        static Bitmap CopyBitmap(Image source)
        {
            int w=source.Width,h=source.Height;
            CheckSize(w,h);
            var b=new Bitmap(w,h,PixelFormat.Format32bppArgb);
            try{
                using(var g=Graphics.FromImage(b)){
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.InterpolationMode=InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.DrawImage(source,new Rectangle(0,0,w,h),0,0,w,h,GraphicsUnit.Pixel);
                }
                return b;
            }catch{b.Dispose();throw;}
        }

        // Inspect dimensions before asking GDI+ to decode a compressed image.
        static int Big16(BinaryReader r){return r.ReadByte()*256+r.ReadByte();}
        static int Big32(BinaryReader r){return (Big16(r)<<16)|Big16(r);}
        static void CheckHeader(Stream stream,bool pngOnly)
        {
            if(stream.Length>MaxBytes)throw new InvalidDataException(Oversized);
            stream.Position=0;
            using(var r=new BinaryReader(stream,Encoding.UTF8,true)){
                int signature=Big16(r);
                if(signature==0x8950 && Big16(r)==0x4e47 && Big32(r)==0x0d0a1a0a &&
                    Big32(r)==13 && Big32(r)==0x49484452){
                    CheckSize(Big32(r),Big32(r));return;
                }
                if(pngOnly)throw new InvalidDataException(BadImage);
                if(signature==0x424d){
                    stream.Position=14;
                    if(r.ReadUInt32()<40)throw new InvalidDataException(BadImage);
                    int w=r.ReadInt32(),h=r.ReadInt32();
                    if(h==Int32.MinValue)throw new InvalidDataException(BadImage);
                    CheckSize(w,Math.Abs(h));return;
                }
                if(signature==0xffd8){
                    // Skip EXIF, quantization and other segments up to Start of Frame.
                    while(stream.Position<stream.Length && r.ReadByte()==255){
                        int marker=r.ReadByte();
                        while(marker==255)marker=r.ReadByte();
                        if(marker==0xda || marker==0xd9)break;
                        int length=Big16(r);
                        if(length<2 || stream.Position+length-2>stream.Length)break;
                        if(marker>=0xc0 && marker<=0xc3 && length>=8){
                            r.ReadByte();int h=Big16(r),w=Big16(r);CheckSize(w,h);return;
                        }
                        stream.Position+=length-2;
                    }
                }
                throw new InvalidDataException(BadImage);
            }
        }
        static Bitmap Decode(Stream source,bool pngOnly)
        {
            try{
                CheckHeader(source,pngOnly);
                source.Position=0;
                using(var image=Image.FromStream(source,false,false)){
                    CheckSize(image.Width,image.Height);
                    if(!pngOnly && image.RawFormat.Guid==ImageFormat.Jpeg.Guid && Array.IndexOf(image.PropertyIdList,0x112)>=0){
                        var value=image.GetPropertyItem(0x112).Value;
                        if(value.Length>=2){
                            int angle=BitConverter.ToUInt16(value,0);
                            int[] fixes={0,0,4,2,6,5,1,7,3};
                            if(angle>1 && angle<fixes.Length)image.RotateFlip((RotateFlipType)fixes[angle]);
                        }
                    }
                    return CopyBitmap(image);
                }
            }catch(EndOfStreamException){throw new InvalidDataException(BadImage);}
            catch(ArgumentException){throw new InvalidDataException(BadImage);}
            catch(OutOfMemoryException){throw new InvalidDataException(BadImage);}
            catch(COMException){throw;}
            catch(ExternalException){throw new InvalidDataException(BadImage);}
        }

        // A path copied as text remains text. Only an explicit shell file drop
        // can request local file I/O. Reject network drives and links en route.
        static Bitmap ReadFile(string path)
        {
            if(String.IsNullOrEmpty(path) || path.Length<4 || path[1]!=':' || path[2]!='\\' ||
                path.IndexOf(':',2)>=0 || !Char.IsLetter(path[0]))throw new InvalidDataException(BadPath);
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext!=".png" && ext!=".jpg" && ext!=".jpeg" && ext!=".bmp")
                throw new InvalidDataException("请选择 PNG、JPG 或 BMP 图片文件。");
            path=Path.GetFullPath(path);
            string root=Path.GetPathRoot(path);
            var type=new DriveInfo(root).DriveType;
            if(type!=DriveType.Fixed && type!=DriveType.Removable && type!=DriveType.Ram)throw new InvalidDataException(BadPath);
            string part=root;
            foreach(string component in path.Substring(root.Length).Split('\\')){
                part=Path.Combine(part,component);
                if((File.GetAttributes(part)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
                    throw new InvalidDataException(BadPath);
            }
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                return Decode(file,false);
        }

        static bool Word(char c){return c<=127 && (Char.IsLetterOrDigit(c)||c=='_');}
        static Bitmap TextCard(string text)
        {
            if(text.Length>MaxChars)throw new InvalidDataException(LongText);
            if(text.IndexOf('\0')>=0)throw new InvalidDataException("这段文字含有无法显示的控制字符，请复制纯文本。");
            string normalized=text.Replace("\r\n","\n").Replace('\r','\n').Replace('\u2028','\n').Replace('\u2029','\n');
            using(var font=new Font("Microsoft YaHei UI",22,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var fmt=new StringFormat(StringFormat.GenericTypographic))
            using(var sample=new Bitmap(1,1))
            using(var measure=Graphics.FromImage(sample)){
                measure.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                fmt.FormatFlags|=StringFormatFlags.NoWrap|StringFormatFlags.NoClip|StringFormatFlags.MeasureTrailingSpaces;
                fmt.Trimming=StringTrimming.None;
                fmt.SetTabStops(0,new[]{Math.Max(24f,measure.MeasureString("    ",font,PointF.Empty,fmt).Width)});
                int lineHeight=(int)Math.Ceiling(font.GetHeight(measure))+6;
                var lines=new List<string>();
                float width=0;
                foreach(string paragraph in normalized.Split('\n')){
                    if(lines.Count>=MaxLines)throw new InvalidDataException(LongText);
                    if(paragraph.Length==0){lines.Add("");continue;}
                    var starts=StringInfo.ParseCombiningCharacters(paragraph);
                    // Wrap on text elements, never in the middle of a surrogate
                    // pair. Only display lines change; the original text survives.
                    for(int pos=0;pos<starts.Length;){
                        if(lines.Count>=MaxLines)throw new InvalidDataException(LongText);
                        int lo=pos,hi=Math.Min(starts.Length,pos+512),start=starts[pos];
                        while(lo<hi){
                            int end=(lo+hi+1)/2;
                            int stop=end==starts.Length?paragraph.Length:starts[end];
                            string prefix=paragraph.Substring(start,stop-start);
                            if(measure.MeasureString(prefix,font,PointF.Empty,fmt).Width<=LineWidth)lo=end;
                            else hi=end-1;
                        }
                        if(lo==pos)throw new InvalidDataException(LongText);
                        int next=lo;
                        if(next<starts.Length && Word(paragraph[starts[next]])){
                            while(next>pos && Word(paragraph[starts[next-1]]))next--;
                            if(next==pos)next=lo;
                        }
                        int finish=next==starts.Length?paragraph.Length:starts[next];
                        string line=paragraph.Substring(start,finish-start);
                        width=Math.Max(width,measure.MeasureString(line,font,PointF.Empty,fmt).Width);
                        lines.Add(line);pos=next;
                    }
                }
                var image=new Bitmap(Math.Max(134,(int)Math.Ceiling(width)+54),lines.Count*lineHeight+34,PixelFormat.Format32bppArgb);
                try{
                    using(var g=Graphics.FromImage(image))
                    using(var ink=new SolidBrush(Color.FromArgb(31,46,61)))
                    using(var stripe=new SolidBrush(Color.FromArgb(11,169,130))){
                        g.Clear(Color.White);g.FillRectangle(stripe,0,0,4,image.Height);
                        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                        for(int i=0;i<lines.Count;i++)
                            g.DrawString(lines[i],font,ink,new PointF(28,17+i*lineHeight),fmt);
                    }
                    return image;
                }catch{image.Dispose();throw;}
            }
        }
    }
}
