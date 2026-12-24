using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DefuSnap
{
    internal static class TestTimeWatermark
    {
        static readonly DateTime stamp=new DateTime(2026,12,24,21,54,7);
        static int checks;
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("Time watermark: "+message);
            checks++;
        }
        static void Formats(){
            var mark=new TimeWatermark();
            Check(!mark.Enabled && mark.Backplate && mark.Transparency>0 && mark.Transparency<100,"opt in and translucent");
            Check(mark.Format(stamp)=="2026年12月24日21点54分","Chinese date and minutes");
            mark.Style=1;
            Check(mark.Format(stamp)=="2026.12.24.21:54","dotted date and minutes");
            string[] parts={"2026年","2026年01月","2026年01月04日","2026年01月04日00点03分",
                "2026年01月04日00点03分08秒","00点03分","00点03分08秒"};
            mark.Style=0;
            for(int i=0;i<parts.Length;i++){
                mark.Detail=i;
                Check(mark.Format(new DateTime(2026,1,4,0,3,8))==parts[i],"Chinese detail "+i);
            }
            mark.Enabled=true;mark.TextColor=Color.Red;mark.PlateColor=Color.Coral;
            mark.Pixels=TimeWatermark.MaxPixels;mark.Transparency=100;mark.Backplate=false;
            for(int style=0;style<TimeWatermark.Styles.Length;style++)
                for(int detail=0;detail<TimeWatermark.Details.Length;detail++){
                    mark.Style=style;mark.Detail=detail;
                    string raw=mark.Encode();
                    var read=TimeWatermark.Parse(raw);
                    Check(raw.IndexOfAny(new[]{'\n','\r',';'})<0 && read.Encode()==raw &&
                        read.Format(stamp)==mark.Format(stamp) && read.Format(stamp).Length>=4,"round trip "+style+"/"+detail);
                }
            mark.Detail=4;
            Check(mark.Format(stamp)=="20261224215407","full compact timestamp");
            var copy=mark.Copy();
            copy.Enabled=false;copy.Pixels=TimeWatermark.MinPixels;
            Check(mark.Enabled && mark.Pixels==TimeWatermark.MaxPixels,"copy independent of original");
            foreach(var bad in new[]{null,"","1,0,0","1,-1,0,24,1,30,ffaa11,000000","2,0,1,24,1,30,ffaa11,000000",
                "1,0,1,0,1,30,ffaa11,000000","1,0,1,24,1,101,ffaa11,000000","1,0,1,24,1,30,ffaa11,zzz000"})
                Check(TimeWatermark.Parse(bad).Encode()==new TimeWatermark().Encode(),"ignore damaged record");
        }
        static void Drawing(){
            var mark=new TimeWatermark{PlateColor=Color.FromArgb(45,89,127),Pixels=22,Detail=0};
            var area=new Rectangle(24,12,560,290);
            using(var bitmap=new Bitmap(600,320))
            using(var g=Graphics.FromImage(bitmap)){
                g.SmoothingMode=SmoothingMode.None;
                g.CompositingMode=CompositingMode.SourceCopy;
                Check(mark.Draw(g,area,stamp).IsEmpty,"disabled");
                mark.Enabled=true;
                Rectangle small=mark.Draw(g,area,stamp);
                Check(area.Contains(small) && area.Right-small.Right==area.Bottom-small.Bottom &&
                    small.Left>area.Left+area.Width/2 && small.Top>area.Top+area.Height/2,"bottom-right inset");
                Check(g.SmoothingMode==SmoothingMode.None && g.CompositingMode==CompositingMode.SourceCopy &&
                    !g.IsClipEmpty && g.IsVisible(10,10),"graphics state restored");
                mark.Pixels=44;
                Rectangle large=mark.Draw(g,area,stamp);
                Check(large.Width>small.Width*1.8 && large.Height>small.Height*1.8,"pixel sizing");
                Point pad=new Point(large.Left+4,large.Top+large.Height/2);
                foreach(int level in new[]{0,40,100}){
                    g.Clear(Color.Transparent);mark.Transparency=level;
                    mark.Draw(g,area,stamp);
                    Color c=bitmap.GetPixel(pad.X,pad.Y);
                    Check(c.A==(100-level)*255/100 && (level!=0 || c.ToArgb()==mark.PlateColor.ToArgb()),"plate transparency "+level);
                }
                g.Clear(Color.Transparent);mark.Backplate=false;mark.Transparency=0;
                mark.Draw(g,area,stamp);
                Check(bitmap.GetPixel(pad.X,pad.Y).A==0 && HasInk(bitmap,large),"text only");
                mark.Pixels=96;mark.Detail=4;
                var tiny=new Rectangle(67,7,100,22);
                g.Clear(Color.Transparent);
                var shrunk=mark.Draw(g,tiny,stamp);
                Check(tiny.Contains(shrunk) && HasInk(bitmap,shrunk),"shrink to fit");
                Check(mark.Draw(g,Rectangle.Empty,stamp).IsEmpty,"empty selection");
            }
            using(var bitmap=new Bitmap(72,45000))
            using(var g=Graphics.FromImage(bitmap)){
                mark.Detail=0;mark.Pixels=16;
                var box=mark.Draw(g,new Rectangle(Point.Empty,bitmap.Size),stamp);
                Check(box.Top>44950 && HasInk(bitmap,box),"long screenshot beyond 32767 pixels");
            }
        }
        static bool HasInk(Bitmap bitmap,Rectangle box){
            for(int y=box.Top;y<box.Bottom;y++)
                for(int x=box.Left;x<box.Right;x++)
                    if(bitmap.GetPixel(x,y).A>100)return true;
            return false;
        }
        static void Shapes(){
            var mark=new TimeWatermark{Enabled=true,Transparency=0,Pixels=18};
            var bounds=new Rectangle(22,15,430,286);
            using(var bitmap=new Bitmap(480,320))
            using(var g=Graphics.FromImage(bitmap))
            using(var shape=new GraphicsPath()){
                Check(mark.Draw(g,bounds,stamp,shape).IsEmpty,"empty shape");
                shape.AddEllipse(bounds);
                Rectangle box=mark.Draw(g,bounds,stamp,shape);
                Check(bounds.Contains(box) && box.Bottom<bounds.Bottom && box.Width>170 &&
                    shape.IsVisible(box.Left,box.Bottom) && shape.IsVisible(box.Right,box.Bottom) && HasInk(bitmap,box),"inscribed in ellipse");
                shape.Reset();
                shape.AddPolygon(new[]{new Point(22,15),new Point(452,15),new Point(452,100),
                    new Point(110,100),new Point(110,301),new Point(22,301)});
                g.Clear(Color.Transparent);
                box=mark.Draw(g,bounds,stamp,shape);
                Check(box.Bottom<=100 && box.Width>170 && HasInk(bitmap,box),"full line in concave shape");
                bool outside=false;
                for(int x=0;x<bitmap.Width;x++)
                    for(int y=0;y<bitmap.Height;y++)
                        if(bitmap.GetPixel(x,y).A!=0 && (!box.Contains(x,y) || !shape.IsVisible(x,y)))outside=true;
                Check(!outside,"no pixels outside lasso or returned box");
                shape.Reset();
                var narrow=new Rectangle(11,24,8,175);
                shape.AddEllipse(narrow);mark.Pixels=96;mark.Detail=4;
                box=mark.Draw(g,narrow,stamp,shape);
                Check(!box.IsEmpty && narrow.Contains(box),"single-row fit in a narrow shape");
            }
        }
        internal static int Run(){
            checks=0;Formats();Drawing();Shapes();
            Console.WriteLine("PASS time watermark: "+checks);
            return checks;
        }
    }
}
