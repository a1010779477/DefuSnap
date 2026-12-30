using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DefuSnap
{
    internal static partial class TextRepair
    {
        // Compare upright individual glyphs, independent of line direction,
        // tracking and font metrics. Only installed families are considered.
        static readonly string[] ChineseFaces={
            "Microsoft YaHei UI","SimSun","SimHei","KaiTi","FangSong","DengXian",
            "Noto Sans SC","Noto Sans SC Black","Noto Serif SC","Noto Serif SC Black",
            "STZhongsong","STKaiti","STXingkai","STHeiti","STXihei","STSong","STFangsong",
            "Microsoft YaHei UI Light","DengXian Light","YouYuan","Microsoft JhengHei UI",
            "Noto Sans SC Light","Noto Sans SC DemiLight","Noto Sans SC Medium",
            "Noto Serif SC Light","Noto Serif SC Medium","Noto Serif SC SemiBold",
            "Source Han Sans CN","Source Han Serif CN","PingFang SC","HarmonyOS Sans SC"
        };
        static readonly string[] WesternFaces={
            "Segoe UI","Arial","Calibri","Times New Roman","Tahoma","Consolas","Microsoft YaHei UI",
            "Georgia","Verdana","Arial Black","Impact","Courier New","Cambria","Segoe UI Black"
        };

        const int MatchGrid=28;

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct LogFont
        {
            public int Height,Width,Escapement,Orientation,Weight;
            public byte Italic,Underline,StrikeOut,Charset,OutPrecision,ClipPrecision,Quality,Pitch;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        }

        delegate int VisitFont([In] ref LogFont face,IntPtr metrics,int type,IntPtr data);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]
        static extern int EnumFontFamiliesEx(IntPtr dc,ref LogFont filter,VisitFont visit,IntPtr data,uint flags);

        // GDI can enumerate families by script without loading every installed
        // face on the UI thread. Skip vertical aliases and non-outline faces.
        static List<string> InstalledFaces(Bitmap canvas,string[] common,bool chinese)
        {
            var names=new HashSet<string>(common,StringComparer.OrdinalIgnoreCase);
            var preferred=new List<string>();
            var other=new List<string>();
            using(var g=Graphics.FromImage(canvas)) {
                var dc=g.GetHdc();
                try {
                    // GB2312_CHARSET / ANSI_CHARSET.
                    var filter=new LogFont {Charset=(byte)(chinese?134:0),Name=""};
                    EnumFontFamiliesEx(dc,ref filter,delegate(ref LogFont face,IntPtr metrics,int type,IntPtr data){
                        var name=face.Name;
                        if((type&4)==0 || String.IsNullOrEmpty(name) || name[0]=='@' || !names.Add(name))return 1;
                        bool cjk=false;
                        foreach(char c in name)if(c>='\u3400' && c<='\u9fff'){cjk=true;break;}
                        (cjk==chinese?preferred:other).Add(name);
                        return 1;
                    },IntPtr.Zero,0);
                } finally {g.ReleaseHdc(dc);}
            }
            // Keep recognition bounded even on machines with thousands of fonts.
            preferred.Sort(StringComparer.OrdinalIgnoreCase);
            other.Sort(StringComparer.OrdinalIgnoreCase);
            preferred.AddRange(other);
            if(preferred.Count>48)preferred.RemoveRange(48,preferred.Count-48);
            return preferred;
        }

        static byte[] SampleInk(byte[] ink,int stride,Rectangle box)
        {
            // Average subpixels instead of decimating thin strokes in large crops.
            const int side=MatchGrid*4;
            var values=new byte[MatchGrid*MatchGrid];
            int total=0;
            for(int y=0;y<MatchGrid;y++)for(int x=0;x<MatchGrid;x++) {
                int sum=0;
                for(int j=y*4;j<y*4+4;j++) {
                    int offset=(box.Top+(2*j+1)*box.Height/(2*side))*stride+box.Left;
                    for(int i=x*4;i<x*4+4;i++)sum+=ink[offset+(2*i+1)*box.Width/(2*side)];
                }
                total+=sum;
                values[y*MatchGrid+x]=(byte)((sum+8)/16);
            }
            return total<side*side*6 || total>side*side*235?null:values;
        }

        static double GlyphDifference(byte[] original,Rectangle box,string letter,FontFamily face,FontStyle style,
            Bitmap canvas,byte[] rgba,StringFormat format,out double massRatio)
        {
            massRatio=1;
            RectangleF bounds;
            using(var path=new GraphicsPath(FillMode.Winding)) {
                path.AddString(letter,face,(int)style,100,PointF.Empty,format);
                if(path.PointCount==0)return 1;
                bounds=path.GetBounds();
                if(bounds.Width<=0 || bounds.Height<=0)return 1;
                float sx=MatchGrid/bounds.Width,sy=MatchGrid/bounds.Height;
                using(var m=new Matrix(sx,0,0,sy,-bounds.Left*sx,-bounds.Top*sy))
                using(var g=Graphics.FromImage(canvas)) {
                    path.Transform(m);
                    g.Clear(Color.Black);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.FillPath(Brushes.White,path);
                }
            }
            var bits=canvas.LockBits(new Rectangle(Point.Empty,canvas.Size),ImageLockMode.ReadOnly,canvas.PixelFormat);
            try { Marshal.Copy(bits.Scan0,rgba,0,rgba.Length); }
            finally { canvas.UnlockBits(bits); }

            // Normalized squared error measures overlap. Compare ink density,
            // aspect ratio and the balance of horizontal and vertical edges too.
            int error=0,energy=0,weightA=0,weightB=0,ax=0,ay=0,bx=0,by=0;
            for(int i=0;i<original.Length;i++) {
                int a=original[i],b=rgba[4*i];
                error+=(a-b)*(a-b);energy+=a*a+b*b;
                weightA+=a;weightB+=b;
                if(i%MatchGrid!=0){ax+=Math.Abs(a-original[i-1]);bx+=Math.Abs(b-rgba[4*(i-1)]);}
                if(i>=MatchGrid){ay+=Math.Abs(a-original[i-MatchGrid]);by+=Math.Abs(b-rgba[4*(i-MatchGrid)]);}
            }
            double ratio=box.Width*bounds.Height/(box.Height*bounds.Width);
            massRatio=(double)weightA/Math.Max(1,weightB);
            return (double)error/energy+.3*Math.Abs(weightA-weightB)/(weightA+weightB)+
                .2*Math.Abs(ax/(1.0+ax+ay)-bx/(1.0+bx+by))+.12*Math.Abs(Math.Log(ratio));
        }

        internal static string MatchFont(byte[] coverage,int stride,Rectangle[] cells,string text,out FontStyle style)
        {
            float unused;
            return MatchFont(coverage,stride,cells,text,out style,out unused);
        }

        static string MatchFont(byte[] coverage,int stride,Rectangle[] cells,string text,out FontStyle style,out float density)
        {
            density=1;
            style=FontStyle.Regular;
            if(coverage==null || stride<=0 || cells==null || String.IsNullOrEmpty(text) ||
                text.Length!=cells.Length)return null;
            bool chinese=false;
            for(int i=0;i<cells.Length;i++) {
                var r=cells[i];
                if(r.X<0 || r.Y<0 || r.Width<=0 || r.Height<=0 || r.X>stride-r.Width ||
                    r.Y>coverage.Length/stride-r.Height || Char.IsSurrogate(text[i]))return null;
                if(text[i]>='\u3400' && text[i]<='\u9fff')chinese=true;
            }
            const int limit=5;
            var samples=new byte[limit][];
            var boxes=new Rectangle[limit];
            var letters=new string[limit];
            int n=0;
            for(int i=0;i<cells.Length && n<limit;i++) {
                char c=text[i];
                if(!Char.IsLetterOrDigit(c) || chinese && (c<'\u3400' || c>'\u9fff') ||
                    cells[i].Width<4 || cells[i].Height<6)continue;
                string letter=c.ToString();
                if(Array.IndexOf(letters,letter)>=0)continue;
                samples[n]=SampleInk(coverage,stride,cells[i]);
                if(samples[n]==null)continue;
                boxes[n]=cells[i];letters[n++]=letter;
            }
            if(n==0)return null;
            string best=null;
            double score=.36*n;
            var rgba=new byte[MatchGrid*MatchGrid*4];
            using(var canvas=new Bitmap(MatchGrid,MatchGrid,PixelFormat.Format32bppArgb))
            using(var format=StringFormat.GenericTypographic) {
                var common=chinese?ChineseFaces:WesternFaces;
                for(int pass=0;pass<2;pass++) {
                    IEnumerable<string> candidates=common;
                    if(pass!=0) {
                        // Keep confident matches. At least two distinct, legible
                        // glyphs must support a materially better installed face.
                        int large=0;
                        for(int i=0;i<n;i++)if(boxes[i].Height>=16)large++;
                        if(large<2 || score<(chinese?.23:.15)*n)break;
                        score=Math.Min(.225*n,.82*score);
                        format.FormatFlags|=StringFormatFlags.NoFontFallback;
                        candidates=InstalledFaces(canvas,common,chinese);
                    }
                    foreach(string name in candidates) {
                        try {
                            using(var face=new FontFamily(name)) {
                                foreach(var weight in new[]{FontStyle.Regular,FontStyle.Bold}) {
                                    if(!face.IsStyleAvailable(weight))continue;
                                    double error=0,raw=0,mass=0;
                                    for(int i=0;i<n && error<score;i++) {
                                        double ratio;
                                        double e=GlyphDifference(samples[i],boxes[i],letters[i],face,weight,canvas,rgba,format,out ratio);
                                        raw+=e;
                                        mass+=Math.Min(1.25,Math.Max(.75,ratio));
                                        // With several Chinese characters, an OCR mistake or a
                                        // clipped radical should not outweigh all the other fits.
                                        if(chinese && n>=3 && e>.21 && e<1)e=.21+.35*(e-.21);
                                        error+=e;
                                    }
                                    if(raw<.36*n && error<score){
                                        score=error;best=name;style=weight;density=(float)(mass/n);
                                    }
                                }
                            }
                        } catch(ArgumentException) { /* unavailable family or glyph */ }
                    }
                }
            }
            return best;
        }
    }
}
