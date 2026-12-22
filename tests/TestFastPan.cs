using System;
using System.Drawing;

namespace DefuSnap
{
    internal static class TestFastPan
    {
        static int checks;
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("Fast capture: "+message);
            checks++;
        }
        static Bitmap Frame(Bitmap map,Point at,Size size){
            var frame=map.Clone(new Rectangle(at,size),map.PixelFormat);
            using(var g=Graphics.FromImage(frame)){
                g.FillRectangle(Brushes.White,16,12,230,42);
                g.FillRectangle(Brushes.RoyalBlue,198,12,48,42);
                for(int i=0;i<3;i++)
                    g.FillRectangle(Brushes.White,size.Width-49,size.Height-180+i*50,38,38);
            }
            return frame;
        }
        static void FastMap(){
            var size=new Size(1176,620);
            using(var map=TestLong210.StreetPlan())
            using(var other=TestLong210.StreetPlan(782))
            using(var first=Frame(map,Point.Empty,size))
            using(var blank=new Bitmap(size.Width,size.Height)){
                using(var g=Graphics.FromImage(blank))g.Clear(Color.LightBlue);
                foreach(var offset in new[]{new Point(0,558),new Point(1058,0),new Point(78,538),new Point(1020,46)}){
                    using(var next=Frame(map,offset,size))
                    using(var unrelated=Frame(other,offset,size))
                    using(var engine=new Stitcher(first,2)){
                        Check(!engine.Add(unrelated) && engine.Position.IsEmpty,"unrelated city "+offset);
                        Check(!engine.Add(blank) && engine.Position.IsEmpty,"loading frame before "+offset);
                        Check(engine.Add(next) && engine.Position==offset,"fast pan "+offset+" "+engine.Status);
                        var bounds=engine.Bounds;
                        Check(!engine.Add(blank) && !engine.Add(blank) && engine.Position==offset &&
                            engine.Bounds==bounds,"repeated loading frame "+offset);
                        Check(engine.Add(first) && engine.Position.IsEmpty && engine.Bounds==bounds,
                            "reverse after loading "+offset+" "+engine.Status);
                    }
                }
                // Return to a previously visited area, beyond usable overlap
                // with the last accepted frame, after a featureless interval.
                using(var loading=Frame(blank,Point.Empty,size))
                using(var engine=new Stitcher(first,2)){
                    foreach(int x in new[]{470,940,1120})
                    using(var next=Frame(map,new Point(x,0),size))
                        Check(engine.Add(next) && engine.Position.X==x,"prior area "+x);
                    Check(!engine.Add(loading) && engine.Position.X==1120,"stationary controls on a loading map");
                    Check(!engine.Add(blank) && engine.Position.X==1120,"no extrapolation");
                    Check(engine.Add(first) && engine.Position.IsEmpty,"return to first map position");
                }
            }
        }
        static void Word(){
            using(var white=new Bitmap(650,420))
            using(var divider=new Bitmap(650,420))
            using(var moved=new Bitmap(650,420)){
                using(var g=Graphics.FromImage(white))g.Clear(Color.White);
                using(var g=Graphics.FromImage(divider)){
                    g.Clear(Color.White);g.FillRectangle(Brushes.LightGray,108,0,16,420);
                }
                using(var g=Graphics.FromImage(moved)){
                    g.Clear(Color.White);g.FillRectangle(Brushes.LightGray,3,0,16,420);
                }
                foreach(int axis in new[]{1,2})
                using(var engine=new Stitcher(white,axis)){
                    engine.WordHorizontal=true;
                    engine.WordPixels=105;
                    for(int i=1;i<=3;i++)
                        Check(engine.Add(white) && engine.Position==new Point(i*105,0),"horizontal blank "+i);
                    engine.WordPixels=0;
                    Check(!engine.Add(white) && engine.Unchanged && engine.Position.X==315,"horizontal stop");
                    engine.WordPixels=-105;
                    Check(engine.Add(white) && engine.Position==new Point(210,0) &&
                        engine.Size==new Size(965,420),"reverse horizontal blank");
                }
                using(var engine=new Stitcher(divider,1)){
                    engine.WordHorizontal=true;
                    Check(engine.Add(moved) && engine.Position.X==105,"manual horizontal divider");
                    engine.WordPixels=-105;
                    Check(engine.Add(divider) && engine.Position.IsEmpty,"measured reverse divider");
                    engine.WordPixels=31;
                    Check(!engine.Add(white) && engine.Position.IsEmpty,"contradictory paper overlap");
                }
                using(var engine=new Stitcher(white,0)){
                    engine.WordHorizontal=true;engine.WordPixels=105;
                    Check(!engine.Add(white) && engine.Position.IsEmpty,"wrong Word axis");
                }
            }
        }
        static void Native(){
            using(var old=new Bitmap(420,290))
            using(var next=new Bitmap(420,290)){
                using(var g=Graphics.FromImage(old))g.Clear(Color.Honeydew);
                using(var g=Graphics.FromImage(next))g.Clear(Color.Honeydew);
                using(var engine=new Stitcher(old,2)){
                    engine.DirectionHint=0;
                    Check(!engine.Add(next) && engine.Position.IsEmpty,"direction cannot move a flat view");
                    engine.DirectionHint=-1;
                    foreach(var offset in new[]{new Point(0,61),new Point(82,0),new Point(0,-61),new Point(-82,0)}){
                        Point prior=engine.Position;
                        engine.NativeHint=offset;
                        Check(engine.Add(next) && engine.Position==new Point(prior.X+offset.X,prior.Y+offset.Y),
                            "native flat view "+offset);
                    }
                }
                using(var g=Graphics.FromImage(old))g.FillRectangle(Brushes.Navy,150,168,8,8);
                using(var g=Graphics.FromImage(next))g.FillRectangle(Brushes.Navy,150,120,8,8);
                using(var engine=new Stitcher(old,2)){
                    engine.NativeHint=new Point(0,48);
                    next.SetPixel(0,0,Color.Red);
                    Check(!engine.Add(next) && engine.Position.IsEmpty,"one bad native border pixel");
                    next.SetPixel(0,0,Color.Honeydew);
                    Check(engine.Add(next) && engine.Position.Y==48,"small native mark");
                }
            }
        }
        internal static int Run(){
            checks=0;
            FastMap();Word();Native();
            return checks;
        }
    }
}
