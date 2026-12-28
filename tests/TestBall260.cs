using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestBall260
    {
        const BindingFlags Local=BindingFlags.NonPublic|BindingFlags.Instance;
        static int checks;
        static void Check(bool value,string reason){
            if(!value)throw new InvalidOperationException("Quick ball: "+reason);
            checks++;
        }
        static QuickBall Open(QuickPreferences prefs){
            return new QuickBall(delegate{},delegate{return true;},prefs.Slots,prefs);
        }
        static void Call(QuickBall ball,string name,object arg){
            typeof(QuickBall).GetMethod(name,Local).Invoke(ball,new[]{arg});
        }
        static Bitmap Draw(QuickBall ball){
            var image=new Bitmap(60,60);
            using(var g=Graphics.FromImage(image)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                Call(ball,"PaintBall",g);
            }
            return image;
        }
        static void Edge(QuickPreferences prefs,DockStyle side){
            var work=Screen.PrimaryScreen.WorkingArea;
            var target=new Point(work.Left+work.Width/2,work.Top+work.Height/2);
            using(var ball=Open(prefs)){
                Point p=QuickBall.AnchorAt(target,ball.Size,work,side);
                ball.Location=p;
                Call(ball,"FinishMove",new Point(p.X+ball.Width/2,p.Y+ball.Height/2));
                Check(prefs.BallEdge==side && prefs.BallPosition==p && work.Contains(ball.Bounds),"edge snap "+side);
            }
            using(var ball=Open(new QuickPreferences(folder))){
                Check(ball.Location==prefs.BallPosition.Value,"restore "+side);
                int x=side==DockStyle.Left?0:side==DockStyle.Right?59:30;
                int y=side==DockStyle.Top?0:side==DockStyle.Bottom?59:30;
                using(var image=Draw(ball)){
                    int visible=0;
                    for(int i=0;i<60;i++)
                        if(image.GetPixel(x==30?30:i,y==30?30:i).A>=128)visible++;
                    Check(visible>=10 && visible<=12 && image.GetPixel(x,y).A>128 &&
                        image.GetPixel(30,30).A==0,"quarter of resting circle "+side);
                }
                Call(ball,"OnMouseEnter",EventArgs.Empty);
                using(var image=Draw(ball))
                    Check(image.GetPixel(30,30).A>128 && image.GetPixel(x,y).A>0,"expand without losing pointer "+side);
                Call(ball,"OnMouseLeave",EventArgs.Empty);
                using(var image=Draw(ball))
                    Check(image.GetPixel(30,30).A==0 && image.GetPixel(x,y).A>128,"tuck again "+side);
            }
        }
        static string folder;
        internal static int Run(){
            checks=0;
            folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ball-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"quick.ini");
            File.WriteAllLines(file,new[]{"25","1","images,history,ocr"});
            var prefs=new QuickPreferences(folder);
            Check(!prefs.BallPosition.HasValue && prefs.BallEdge==DockStyle.None,"legacy quick settings");
            foreach(var edge in new[]{DockStyle.Left,DockStyle.Right,DockStyle.Top,DockStyle.Bottom})Edge(prefs,edge);
            var reloaded=new QuickPreferences(folder);
            Check(reloaded.DelayHotkey && reloaded.Seconds==25 && reloaded.Slots[0]=="images","position preserves other quick settings");
            var work=Screen.PrimaryScreen.WorkingArea;
            var centre=new Point(work.Left+work.Width/2,work.Top+work.Height/2);
            using(var ball=Open(reloaded)){
                ball.Location=centre;
                Call(ball,"FinishMove",centre);
            }
            Check(reloaded.BallEdge==DockStyle.None && reloaded.Save(7,false,null),"drag away undocks");
            using(var ball=Open(new QuickPreferences(folder))){
                Check(ball.Location==centre,"other settings preserve free position");
                ball.ResetPosition();
            }
            Check(!new QuickPreferences(folder).BallPosition.HasValue,"reset clears remembered edge and coordinates");
            var left=new Rectangle(-1600,-240,1600,1080);
            var box=new Rectangle(-89,-60,90,90);
            Check(QuickBall.NearEdge(box,left)==DockStyle.Right &&
                QuickBall.AnchorAt(box.Location,box.Size,left,DockStyle.Right)==new Point(-90,-60),"negative coordinates on adjacent monitor");
            Check(work.Contains(new Rectangle(QuickBall.AnchorAt(box.Location,box.Size,work,DockStyle.Right),box.Size)),
                "disconnected monitor keeps the ball reachable");
            Check(prefs.SaveBall(new Point(-90,-60),DockStyle.Right) &&
                new QuickPreferences(folder).BallPosition==new Point(-90,-60),"signed coordinates persist");
            File.WriteAllLines(file,new[]{"8","0","pin,ocr,history","-2147483648,0,2"});
            prefs=new QuickPreferences(folder);
            Check(!prefs.BallPosition.HasValue && prefs.Seconds==8 && prefs.Slots[0]=="pin","ignore a corrupt location only");
            return checks;
        }
    }
}
