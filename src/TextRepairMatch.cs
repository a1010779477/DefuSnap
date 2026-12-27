using System;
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
            "STZhongsong","STKaiti","STXingkai"
        };
        static readonly string[] WesternFaces={
            "Segoe UI","Arial","Calibri","Times New Roman","Tahoma","Consolas","Microsoft YaHei UI",
            "Georgia","Verdana","Arial Black","Impact","Courier New","Cambria","Segoe UI Black"
        };

        const int MatchGrid=20;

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
            Bitmap canvas,byte[] rgba,StringFormat format)
        {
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
            return (double)error/energy+.3*Math.Abs(weightA-weightB)/(weightA+weightB)+
                .2*Math.Abs(ax/(1.0+ax+ay)-bx/(1.0+bx+by))+.12*Math.Abs(Math.Log(ratio));
        }

        internal static string MatchFont(byte[] coverage,int stride,Rectangle[] cells,string text,out FontStyle style)
        {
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
            var samples=new byte[3][];
            var boxes=new Rectangle[3];
            var letters=new string[3];
            int n=0;
            for(int i=0;i<cells.Length && n<3;i++) {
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
                foreach(string name in chinese?ChineseFaces:WesternFaces) {
                    try {
                        using(var face=new FontFamily(name)) {
                            foreach(var weight in new[]{FontStyle.Regular,FontStyle.Bold}) {
                                if(!face.IsStyleAvailable(weight))continue;
                                double error=0;
                                for(int i=0;i<n && error<score;i++)
                                    error+=GlyphDifference(samples[i],boxes[i],letters[i],face,weight,canvas,rgba,format);
                                if(error<score){score=error;best=name;style=weight;}
                            }
                        }
                    } catch(ArgumentException) { /* unavailable family or glyph */ }
                }
            }
            return best;
        }
    }
}
