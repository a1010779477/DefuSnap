using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DefuSnap
{
    internal static class TestCustomWatermark
    {
        static int checks;
        static void Check(bool pass,string name){
            if(!pass)throw new InvalidOperationException("Custom watermark: "+name);
            checks++;
        }
        static bool Near(float actual,float expected){return Math.Abs(actual-expected)<.01f;}

        static void Preferences(){
            var mark=new CustomWatermark();
            Check(!mark.Enabled && !mark.UseImage && mark.X==500 && mark.Y==500,"default off and centred");
            mark.Enabled=true;
            mark.Text="  周老师，数学 | φ: Ax + By = C, +/=@  ";
            mark.Ink=Color.Tomato;
            mark.ImageKey="WM_202612242154270000000_0123456789abcdef0123456789abcdef_名称.png";
            mark.Angle=-180;mark.X=1000;mark.Y=0;mark.Scale=5;mark.Transparency=100;
            string raw=mark.Encode();
            var restored=CustomWatermark.Parse(raw);
            Check(restored.Encode()==raw && restored.Text==mark.Text && restored.ImageKey==mark.ImageKey &&
                restored.Ink.ToArgb()==mark.Ink.ToArgb() && raw.IndexOfAny(new[]{'\n','\r'})<0,"unicode, punctuation, spaces and picture key");
            restored.Text=new string('字',100);
            restored.UseImage=true;restored.Scale=100;restored.Angle=180;restored.Transparency=0;
            Check(CustomWatermark.Parse(restored.Encode()).Encode()==restored.Encode(),"image mode and upper bounds");
            var copy=mark.Copy();copy.X=125;copy.Angle=45;copy.Text="另一张";
            Check(mark.Encode()==raw,"capture freezes preferences");
            string legacy=String.Join(",",raw.Split(','),0,10);
            var single=CustomWatermark.Parse(legacy);
            Check(single.Columns==1 && single.Rows==1 && single.Encode()==raw,"legacy settings keep one watermark");
            copy.Columns=3;copy.Rows=2;
            var grid=CustomWatermark.Parse(copy.Encode());
            Check(grid.Columns==3 && grid.Rows==2 && grid.Encode()==copy.Encode() && mark.Encode()==raw,
                "grid counts survive restart and are isolated per capture");
            Check(CustomWatermark.Parse(legacy+",20,20").Enabled,"maximum grid counts");
            foreach(var tail in new[]{",2",",0,2",",2,0",",21,1",",1,21",",3,-1",",3,x",",2,3,4"})
                Check(!CustomWatermark.Parse(legacy+tail).Enabled,"invalid grid counts "+tail);
            foreach(var bad in new[]{null,"","1,1",new string('1',2050),raw+",",
                raw.Replace(",-180,",",-181,"),raw.Replace(",1000,",",1001,"),raw.Replace(",5,",",4,"),
                raw.Replace(",100,",",101,"),raw.Replace(",100,",",-1,"),
                "1,1,50,0,0,500,500,FFFFFF,!,","1,1,50,0,0,500,500,FFFFFF,/w==,",
                new CustomWatermark{Enabled=true,ImageKey=@"..\outside.png"}.Encode(),
                new CustomWatermark{Enabled=true,Text="A\nB"}.Encode(),
                new CustomWatermark{Enabled=true,Text=new string('a',101)}.Encode()})
                Check(!CustomWatermark.Parse(bad).Enabled,"invalid row must not enable a watermark");
        }

        static int InkPixels(Bitmap image){
            int count=0;
            for(int y=0;y<image.Height;y+=2)
                for(int x=0;x<image.Width;x+=2)
                    if(image.GetPixel(x,y).A>0)count++;
            return count;
        }

        static void Pictures(){
            using(var image=new Bitmap(80,40,PixelFormat.Format32bppArgb))
            using(var target=new Bitmap(480,320))
            using(var g=Graphics.FromImage(target)){
                using(var src=Graphics.FromImage(image))
                using(var brush=new SolidBrush(Color.FromArgb(128,255,0,0)))
                    src.FillRectangle(brush,0,0,40,40);
                var mark=new CustomWatermark{UseImage=true,Angle=0,Transparency=50,Scale=50};
                var bounds=new Rectangle(40,40,400,240);
                var initial=mark.Placement(bounds,image);
                Check(initial==new RectangleF(140,110,200,100),"placement with offset bounds");
                Check(mark.Draw(g,bounds,image).IsEmpty && InkPixels(target)==0,"disabled is a no-op");
                mark.Enabled=true;
                Check(mark.Draw(g,bounds,null).IsEmpty,"missing image is not replaced by text");
                g.CompositingMode=CompositingMode.SourceCopy;
                var box=mark.Draw(g,bounds,image);
                var left=target.GetPixel(190,160);
                Check(box==initial && Math.Abs(left.A-64)<=1 && left.R>245 && left.G==0 &&
                      target.GetPixel(290,160).A==0,"multiply source alpha, preserve transparent PNG pixels");
                using(var matrix=g.Transform)
                    Check(g.CompositingMode==CompositingMode.SourceCopy && g.IsVisible(10,10) &&
                        matrix.IsIdentity && image.GetPixel(15,20).A==128,"caller state and source pixels preserved");
                mark.Transparency=0;
                mark.Angle=90;
                g.Clear(Color.Transparent);
                box=mark.Draw(g,bounds,image);
                Check(Near(box.Width,60) && Near(box.Height,120) &&
                      Near(box.X,210) && Near(box.Y,100) && target.GetPixel(240,130).A==128 &&
                      target.GetPixel(240,190).A==0,"quarter turn keeps aspect and centre");
                mark.Angle=-45;
                box=mark.Placement(bounds,image);
                Check(Near(box.Width,120) && Near(box.Height,120),"diagonal fit");
                mark.Transparency=100;g.Clear(Color.Transparent);
                Check(mark.Draw(g,bounds,image).IsEmpty && InkPixels(target)==0,"fully transparent image");
                mark.Transparency=25;
                mark.X=0;mark.Y=1000;
                mark.Scale=100;
                foreach(int angle in new[]{-180,-123,-90,-30,0,30,90,123,180}){
                    mark.Angle=angle;box=mark.Placement(bounds,image);
                    Check(Near(box.Left,bounds.Left) && Near(box.Bottom,bounds.Bottom) &&
                        box.Right<=bounds.Right+.01f && box.Top>=bounds.Top-.01f,"fit at edges "+angle);
                }
                g.Clear(Color.White);mark.Angle=0;mark.Scale=50;mark.X=mark.Y=500;
                g.TranslateTransform(8,6);g.ScaleTransform(.5f,.5f);
                mark.Draw(g,bounds,image);
                var painted=target.GetPixel(103,86);
                Check(painted.A==255 && painted.R==255 && Math.Abs(painted.B-159)<=1 &&
                    target.GetPixel(153,86).ToArgb()==Color.White.ToArgb(),"translated translucent overlay on opaque paper");
            }
        }

        // Sample the raster rather than relying solely on the group's bounding box.
        // Integral cell sizes let us compare each copy to the first at the same offset.
        static void Grid(){
            var area=new Rectangle(12,18,600,320);
            var mark=new CustomWatermark{Enabled=true,UseImage=true,Columns=3,Rows=2,Scale=100,
                Angle=-35,Transparency=50,Text="仅供学习"};
            using(var logo=new Bitmap(96,32))
            using(var target=new Bitmap(624,356))
            using(var g=Graphics.FromImage(target)){
                using(var src=Graphics.FromImage(logo))src.Clear(Color.FromArgb(128,255,0,0));
                foreach(bool picture in new[]{true,false}){
                    mark.UseImage=picture;
                    g.Clear(Color.Transparent);
                    var box=mark.Draw(g,area,logo);
                    Check(box==mark.Placement(area,logo) && Near(box.Left+box.Width/2,312) &&
                        Near(box.Top+box.Height/2,178),"grid placement and drawing agree");
                    int peak=0,count=0,mismatches=0;
                    bool gap=true;
                    for(int y=0;y<area.Height;y+=2)for(int x=0;x<area.Width;x+=2){
                        int alpha=target.GetPixel(area.Left+x,area.Top+y).A;
                        peak=Math.Max(peak,alpha);
                        if(alpha>0){
                            count++;
                            if(x%200==0 || y%160==0)gap=false;
                        }
                        int first=target.GetPixel(area.Left+x%200,area.Top+y%160).A;
                        if(Math.Abs(alpha-first)>4)mismatches++;
                    }
                    Check(count>120 && mismatches<count/20 && gap,"six equally spaced matching stamps, rotated without overlap");
                    Check(Math.Abs(peak-(picture?64:128))<=2,"opacity applied once per stamp");
                    mark.X=1000;mark.Y=0;
                    foreach(var size in new[]{new Size(70,1700),new Size(1900,61),new Size(17,9)}){
                        var narrow=new Rectangle(area.Location,size);
                        var fit=mark.Placement(narrow,logo);
                        Check(!fit.IsEmpty && fit.Left>=narrow.Left-.01f && fit.Top>=narrow.Top-.01f &&
                            fit.Right<=narrow.Right+.01f && fit.Bottom<=narrow.Bottom+.01f,
                            "entire grid fits after dragging and resizing");
                    }
                    mark.X=mark.Y=500;
                }
                mark.UseImage=true;mark.Columns=mark.Rows=CustomWatermark.MaxCount;
                mark.Angle=45;
                var dense=new Rectangle(12,18,600,320);
                g.Clear(Color.Transparent);
                mark.Draw(g,dense,logo);
                int copies=0;
                for(int y=8;y<dense.Height;y+=16)for(int x=15;x<dense.Width;x+=30)
                    if(target.GetPixel(dense.Left+x,dense.Top+y).A>0)copies++;
                Check(copies==400 && mark.Scale==100,"dense grid fits without rewriting chosen size");
                using(var cache=new CustomWatermark.Tile())
                using(var shape=new GraphicsPath()){
                    mark.Columns=3;mark.Rows=2;mark.Angle=0;
                    shape.AddEllipse(area);
                    g.Clear(Color.Transparent);
                    var ellipse=mark.Draw(g,area,logo,shape,cache);
                    Check(!ellipse.IsEmpty && ellipse==mark.Placement(area,logo,shape) &&
                        shape.IsVisible(ellipse.Left+2,ellipse.Top+2) && InkPixels(target)>100,"one layout inside the ellipse");
                    g.Clear(Color.Transparent);
                    var state=g.Save();
                    g.TranslateTransform(24,32);g.ScaleTransform(.5f,.5f);
                    mark.Draw(g,area,logo,null,cache);
                    g.Restore(state);
                    int visible=0;
                    for(int y=81;y<241;y+=80)for(int x=80;x<380;x+=100)
                        if(Math.Abs(target.GetPixel(x,y).A-64)<=2)visible++;
                    Check(visible==6 && target.GetPixel(512,258).A==0,"scaled image preview draws the entire group");
                    g.Clear(Color.Transparent);
                    mark.Transparency=75;
                    mark.Draw(g,area,logo,null,cache);
                    Check(Math.Abs(target.GetPixel(112,98).A-32)<=2,"refresh opacity without changing layout");
                    mark.UseImage=false;mark.Angle=27;mark.Transparency=0;mark.Ink=Color.Red;
                    g.Clear(Color.Transparent);mark.Draw(g,area,null,null,cache);
                    mark.Ink=Color.Blue;
                    g.Clear(Color.Transparent);mark.Draw(g,area,null,null,cache);
                    bool blue=false;
                    for(int y=18;y<178;y+=2)for(int x=12;x<212;x+=2)
                        blue|=target.GetPixel(x,y).B>200;
                    Check(blue,"refresh text colour without changing layout");
                    g.Clear(Color.Transparent);mark.UseImage=true;mark.Columns=mark.Rows=20;
                    mark.Draw(g,new Rectangle(50,30,13,11),logo,null,cache);
                    int peak=0;
                    for(int y=30;y<41;y++)for(int x=50;x<63;x++)
                        peak=Math.Max(peak,target.GetPixel(x,y).A);
                    Check(peak<=130 && mark.Columns==20 && mark.Rows==20,"no duplicate overdraw on a sub-grid crop");
                }
            }
            using(var target=new Bitmap(120,44000))
            using(var g=Graphics.FromImage(target)){
                mark.UseImage=false;mark.Text="仅供学习";mark.Columns=2;mark.Rows=4;
                mark.Angle=-30;mark.Transparency=28;
                mark.Draw(g,new Rectangle(Point.Empty,target.Size),null);
                int occupied=0;
                for(int row=0;row<4;row++)for(int col=0;col<2;col++){
                    bool present=false;
                    for(int y=5470+row*11000;y<5530+row*11000;y+=2)for(int x=col*60;x<col*60+60;x+=2)
                        present|=target.GetPixel(x,y).A>0;
                    if(present)occupied++;
                }
                Check(occupied==8,"grid reaches last row of stitched long image");
            }
        }

        static void TextAndShapes(){
            var mark=new CustomWatermark{Enabled=true,Angle=-30,Ink=Color.Blue,Text="数学",Transparency=60};
            using(var target=new Bitmap(360,256))
            using(var g=Graphics.FromImage(target))
            using(var shape=new GraphicsPath()){
                var area=new Rectangle(16,16,320,224);
                var small=mark.Draw(g,area,null);
                Check(Near(small.Left+small.Width/2,176) && Near(small.Top+small.Height/2,128) &&
                    InkPixels(target)>20,"slanted text centred");
                int max=0;
                for(int y=0;y<target.Height;y+=2)
                    for(int x=0;x<target.Width;x+=2){
                        var pixel=target.GetPixel(x,y);
                        if(pixel.A>max && pixel.B>245)max=pixel.A;
                    }
                Check(Math.Abs(max-102)<=1,"translucent text colour");
                mark.Scale*=2;
                var large=mark.Placement(area,null);
                Check(Near(large.Width,small.Width*2) && Near(large.Height,small.Height*2),"zoom");
                g.Clear(Color.Transparent);mark.Scale=40;mark.X=mark.Y=1000;
                shape.AddPolygon(new[]{new Point(16,16),new Point(336,16),new Point(336,100),new Point(120,100),
                    new Point(120,240),new Point(16,240)});
                var inside=mark.Draw(g,area,null,shape);
                Check(!inside.IsEmpty && InkPixels(target)>15 && shape.IsVisible(inside.Left+inside.Width/2,inside.Top+inside.Height/2) &&
                    target.GetPixel(312,220).A==0,"move into concave selection");
                mark.Text="   ";g.Clear(Color.Transparent);
                Check(mark.Draw(g,area,null).IsEmpty && InkPixels(target)==0,"whitespace only");
            }
            using(var tall=new Bitmap(96,44000))
            using(var g=Graphics.FromImage(tall)){
                mark.Text="A";mark.Angle=0;mark.Scale=50;mark.X=500;
                var result=mark.Draw(g,new Rectangle(Point.Empty,tall.Size),null);
                bool visible=false;
                for(int y=43900;y<44000;y++)for(int x=0;x<tall.Width;x++)visible|=tall.GetPixel(x,y).A>0;
                Check(result.Top>43900 && Near(result.Bottom,44000) && visible,"single watermark on a long image");
            }
        }
        internal static int Run(){
            checks=0;
            Preferences();Pictures();Grid();TextAndShapes();
            Console.WriteLine("PASS custom watermark: "+checks);
            return checks;
        }
    }
}
