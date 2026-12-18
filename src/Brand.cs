using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace DefuSnap
{
    internal static class Brand
    {
        // Render the same mark from tray size to high-DPI Explorer tiles.
        static Color C(int hex) {return Color.FromArgb(255,(hex>>16)&255,(hex>>8)&255,hex&255);}
        static GraphicsPath Tile(float edge)
        {
            // Smooth superellipse, with the curvature gradually tapering into the straight sides.
            float r=64-edge;
            var p=new GraphicsPath();
            p.StartFigure();
            for(int n=0;n<4;n++){
                using(var side=new GraphicsPath())
                using(var m=new Matrix()){
                    side.AddBezier(64,edge,64+r*.834f,edge,64+r,64-r*.834f,64+r,64);
                    m.RotateAt(n*90,new PointF(64,64));side.Transform(m);p.AddPath(side,true);
                }
            }
            p.CloseFigure();return p;
        }
        static void Glow(Graphics g,float x,float y,float radius,int color, int opacity)
        {
            using(var path=new GraphicsPath()){
                path.AddEllipse(x-radius,y-radius,2*radius,2*radius);
                using(var light=new PathGradientBrush(path)){
                    light.CenterColor=Color.FromArgb(opacity,C(color));light.SurroundColors=new Color[]{Color.FromArgb(0,C(color))};
                    light.CenterPoint=new PointF(x,y);
                    g.FillPath(light,path);
                }
            }
        }
        static PointF Polar(float degrees,float radius)
        {
            double t=degrees*Math.PI/180.0;
            return new PointF(64+(float)Math.Cos(t)*radius,64+(float)Math.Sin(t)*radius);
        }
        internal static Bitmap DrawIcon(int n)
        {
            int s=Math.Max(384,n*4);
            bool mini=n<=24;
            using(var master=new Bitmap(s,s))
            using(Graphics g=Graphics.FromImage(master))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(s/128f,s/128f);
                using(var baseTile=Tile(2))
                using(var face=Tile(3.8f))
                using(var rim=new LinearGradientBrush(new Point(16,0),new Point(92,126),C(0x89c8ea),C(0x041935)))
                using(var field=new LinearGradientBrush(new Point(28,0),new Point(104,129),C(0x284d75),C(0x040c24))){
                    g.FillPath(rim,baseTile);
                    g.FillPath(field,face);
                    g.SetClip(face);
                    Glow(g,8,3,97,0x47d3fe,169);
                    Glow(g,118,91,96,0x4056fe,127);
                    Glow(g,33,127,65,0x00d7c1,109);
                    Glow(g,62,60,62,0x010c21,255);
                    g.ResetClip();
                    using(var hairline=new Pen(Color.FromArgb(75,255,255,255),.72f))g.DrawPath(hairline,face);
                }
                // The frame has four open corners so it reads independently of the lens.
                using(var bracket=new GraphicsPath()){
                    bracket.AddLine(44,25,36,25);
                    bracket.AddBezier(36,25,28,25,25,28,25,36);bracket.AddLine(25,36,25,44);
                    for(int i=0;i<4;i++){
                        using(var white=new Pen(C(i==0?0xffffff:i==1?0xe4feff:i==2?0xc5e3ff:0xcbfff8),mini?9.5f:7f)){
                            white.StartCap=white.EndCap=LineCap.Round;white.LineJoin=LineJoin.Round;
                            g.DrawPath(white,bracket);
                        }
                        g.TranslateTransform(64,64);g.RotateTransform(90);g.TranslateTransform(-64,-64);
                    }
                    g.ResetTransform();g.ScaleTransform(s/128f,s/128f);
                }
                float outer=mini?32:30.8f, inner=mini?13.6f:11.8f;
                Glow(g,64,65,49,0x02edd4,60);
                using(var dark=new SolidBrush(C(0x061a31)))g.FillEllipse(dark,64-outer,64-outer,outer*2,outer*2);
                int[] light={0xb9ffed,0x53fff4,0x5dcdff,0x7595ff,0x38defb,0x64ffcb};
                int[] deep={0x06d7bc,0x09adf2,0x4060ff,0x234ac4,0x008db7,0x00bb95};
                for(int i=0;i<6;i++){
                    float a=i*60-112;
                    var v1=Polar(a,outer);var v2=Polar(a+60,outer);
                    var h1=Polar(a+41,inner);var h2=Polar(a+101,inner);
                    using(var blade=new GraphicsPath()){
                        blade.AddArc(64-outer,64-outer,outer*2,outer*2,a,60);
                        blade.AddLine(v2,h2);blade.AddLine(h2,h1);blade.CloseFigure();
                        using(var color=new LinearGradientBrush(v1,h2,C(light[i]),C(deep[i]))){
                            color.WrapMode=WrapMode.TileFlipXY;g.FillPath(color,blade);
                        }
                        if(!mini)using(var p=new Pen(Color.FromArgb(145,255,255,255),.75f))g.DrawLine(p,v1,h1);
                    }
                }
                Glow(g,60,57,15,0x2185a4,130);
                if(n>=32)using(var specular=new SolidBrush(Color.FromArgb(226,220,255,255)))g.FillEllipse(specular,58.2f,57.5f,4.4f,4.4f);
                var result=new Bitmap(n,n);
                using(var final=Graphics.FromImage(result)){
                    final.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    final.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    final.DrawImage(master,new Rectangle(0,0,n,n),0,0,s,s,GraphicsUnit.Pixel);
                }
                return result;
            }
        }
#if ICONBUILD
        public static void Main(string[] args)
        {
            int[] sizes={16,20,24,32,40,48,64,128,256};
            using(var w=new BinaryWriter(File.Create(args[0])))
            {
                w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
                MemoryStream images=new MemoryStream();
                foreach(int n in sizes)
                using(var b=DrawIcon(n))
                {
                    using(var m=new MemoryStream()){
                        b.Save(m,System.Drawing.Imaging.ImageFormat.Png);
                        w.Write((byte)n);w.Write((byte)n);w.Write((short)0);w.Write((short)1);w.Write((short)32);
                        w.Write((int)m.Length);w.Write((int)(6+sizes.Length*16+images.Length));m.WriteTo(images);
                    }
                }
                w.Write(images.ToArray());
            }
        }
#endif
    }
}
