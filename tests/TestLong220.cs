#if TEST_LAYOUT
using System;
using System.Drawing;

namespace DefuSnap
{
    internal static class TestLong220
    {
        internal static void Check(bool ok,string description){
            if(!ok)throw new InvalidOperationException("Long capture 2.2: "+description);
        }
        internal static Bitmap Solid(Size size,Color color){
            var image=new Bitmap(size.Width,size.Height);
            using(var graphics=Graphics.FromImage(image))graphics.Clear(color);
            return image;
        }
        static void Straighten(Bitmap page,int axis,int skew){
            var source=new Rectangle(125,100,440,340);
            Point move=axis==0?new Point(skew,116):new Point(157,skew);
            var shifted=source;shifted.Offset(move);
            using(var first=page.Clone(source,page.PixelFormat))
            using(var next=page.Clone(shifted,page.PixelFormat))
            using(var engine=new Stitcher(first,axis)){
                Check(engine.AddCapture(next,Point.Empty,true),"straighten "+move+" "+engine.Status);
                var size=new Size(source.Width+(axis==1?move.X:0),source.Height+(axis==0?move.Y:0));
                Check(engine.Size==size && engine.HasHoles,"fixed cross-axis width "+move);
                using(var output=engine.Render()){
                    for(int y=0;y<size.Height;y+=3)
                    for(int x=0;x<size.Width;x+=3){
                        var p=new Point(source.X+x,source.Y+y);
                        var expected=source.Contains(p)||shifted.Contains(p)?page.GetPixel(p.X,p.Y):Color.White;
                        if(output.GetPixel(x,y).ToArgb()!=expected.ToArgb())
                            throw new InvalidOperationException("Drift or stretched edge at "+p+" "+move);
                    }
                }
                var aligned=source;aligned.Offset(axis==1?209:0,axis==0?159:0);
                using(var last=page.Clone(aligned,page.PixelFormat))
                    Check(engine.AddCapture(last,Point.Empty,true) && !engine.HasHoles,
                        "corrected view replaces uncovered strip "+move);
            }
        }
        public static void Run(){
            using(var page=TestLong210.StreetPlan()){
                foreach(int axis in new[]{0,1})
                foreach(int skew in new[]{-17,12})Straighten(page,axis,skew);
            }
            var size=new Size(240,180);
            using(var blue=Solid(size,Color.LightBlue))
            using(var red=Solid(size,Color.Red)){
                using(var engine=new Stitcher(blue,2)){
                    var drag=new Point(-48,39);
                    Check(!engine.AddCapture(blue,Point.Empty,true),"no invented motion over blank water");
                    Check(!engine.AddCapture(red,drag,true),"contradictory drag rejected");
                    Check(engine.AddCapture(blue,drag,false) && engine.Position==drag,"assisted map drag");
                    using(var output=engine.Render()){
                        Check(output.GetPixel(0,0).ToArgb()==Color.White.ToArgb() &&
                            output.GetPixel(0,40).ToArgb()==Color.LightBlue.ToArgb(),"negative origin white corner");
                    }
                }
                using(var engine=new Stitcher(blue,1)){
                    engine.ExpectedOffset=new Point(480,0);
                    Check(!engine.AddCapture(red,Point.Empty,false),"wait for normal sheet repair");
                    Check(engine.AddCapture(red,Point.Empty,true) && engine.HasHoles,"measured sheet jump");
                    using(var small=engine.Render(360*90)){
                        Check(small.Width==360 && small.GetPixel(0,0).ToArgb()==Color.LightBlue.ToArgb() &&
                              small.GetPixel(180,0).ToArgb()==Color.White.ToArgb() &&
                              small.GetPixel(359,0).ToArgb()==Color.Red.ToArgb(),"scaled output keeps both endpoints");
                    }
                }
                using(var engine=new Stitcher(blue,0)){
                    engine.NativeHint=new Point(0,48);
                    Check(!engine.AddCapture(red,Point.Empty,true) && engine.Size==size,
                        "do not append contradictory pixels on Finish");
                    using(var altered=(Bitmap)blue.Clone()){
                        altered.SetPixel(0,0,Color.Red);
                        Check(engine.AddCapture(altered,Point.Empty,true) && engine.Position.Y==48,
                            "native endpoint tolerates small redraw");
                    }
                }
            }
            LongForm.TestDirectFinish();
        }
    }

    internal sealed partial class LongForm
    {
        internal static void TestDirectFinish(){
            using(var ticks=new TestTicks()){
                using(var f=AutoView(2,new Point(401,257)))
                using(var block=TestLong220.Solid(f.total,Color.Navy)){
                    f.engine.AddAt(block,new Point(0,85));
                    f.engine.AddAt(block,new Point(112,0));
                    f.UpdatePreview();
                    f.incomplete="未接入";
                    f.bridge.testCovered=true;
                    int count=0;
                    f.Finished+=delegate(Bitmap image){
                        using(image){
                            count++;
                            TestLong220.Check(image.Size==new Size(352,265) &&
                                image.GetPixel(351,0).ToArgb()==Color.White.ToArgb() &&
                                image.GetPixel(351,264).ToArgb()==Color.Navy.ToArgb(),"white corner on Finish");
                        }
                    };
                    f.AutoClick(3);f.Finish();f.finalAt=0;ticks.Run(f);
                    TestLong220.Check(count==1 && f.bridge.testPosts==0,"one result, no automatic fill");
                }
                var jump=new Point(0,340);
                using(var f=AutoView(0,jump)){
                    f.bridge.testPosition=jump;
                    Bitmap result=null;
                    f.Finished+=delegate(Bitmap image){result=image;};
                    f.Finish();ticks.Run(f);
                    if(result==null){f.finalAt=0;ticks.Run(f);}
                    using(result)TestLong220.Check(result!=null && result.Height==520 &&
                        result.GetPixel(233,513).ToArgb()==Color.Navy.ToArgb() &&
                        result.GetPixel(233,250).ToArgb()==Color.White.ToArgb(),"measured final native jump");
                }
                using(var f=AutoView(0,jump)){
                    f.AutoClick(2);ticks.Run(f);
                    TestLong220.Check(f.automation==1 && f.bridge.testPosts==1,"scroll in flight");
                    Size result=Size.Empty;
                    f.Finished+=delegate(Bitmap image){result=image.Size;image.Dispose();};
                    f.AutoClick(3);f.finalAt=0;ticks.Run(f);
                    TestLong220.Check(result.Height==228 && f.bridge.testPosts==1,
                        "accept posted step without issuing another");
                }
                using(var f=AutoView(2,jump)){
                    f.testGrab=delegate{return TestLong220.Solid(f.total,Color.Red);};
                    Size result=Size.Empty;
                    f.Finished+=delegate(Bitmap image){
                        using(image){
                            result=image.Size;
                            TestLong220.Check(image.GetPixel(0,0).ToArgb()==Color.White.ToArgb(),
                                "unmatched final pixels must not overwrite a good frame");
                        }
                    };
                    f.AutoClick(3);f.finalAt=0;ticks.Run(f);
                    TestLong220.Check(result==new Size(240,180),"unknown final displacement keeps accepted canvas");
                }
                using(var f=AutoView(0,jump)){
                    f.testGrab=delegate{throw new System.ComponentModel.Win32Exception(6);};
                    bool done=false;
                    f.Finished+=delegate(Bitmap image){done=true;image.Dispose();};
                    f.AutoClick(3);ticks.Run(f);
                    TestLong220.Check(done,"lost display on Finish preserves existing canvas");
                }
                using(var f=AutoView(0,jump)){
                    f.paused=true;
                    f.testGrab=delegate{throw new InvalidOperationException("paused Finish must not capture again");};
                    bool done=false;
                    f.Finished+=delegate(Bitmap image){done=true;image.Dispose();};
                    f.AutoClick(3);ticks.Run(f);
                    TestLong220.Check(done,"finish from paused preview");
                }
            }
        }
    }
}
#endif
