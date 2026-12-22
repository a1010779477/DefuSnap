#if TEST_LAYOUT
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestAutoPan
    {
        static int checks;
        internal static void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("Auto scroll: "+label);
            checks++;
        }
        internal static int Run()
        {
            checks=0;
            var scale=SnapUi.TestScale;
            try{SnapUi.TestScale=1;LongForm.TestAutoCapture();}
            finally{SnapUi.TestScale=scale;}
            return checks;
        }
    }

    // No HWND lookup, wheel hook, global hotkeys, screen copy or real input.
    // A posted wheel message can succeed before the target has started moving.
    internal sealed partial class ScrollBridge
    {
        readonly bool testBridge;
        internal bool testCovered=false,testKnown=true;
        internal TestWordPan.Window testWord;
        internal int testDelay,testPosts;
        internal Point testPosition;
        readonly Point testRange;
        internal readonly List<int> testMoves=new List<int>();
        internal ScrollBridge(Rectangle viewport,int mode,Point range,Point initial)
        {
            testBridge=true;area=viewport;axis=mode;Horizontal=mode==1;
            testRange=range;testPosition=initial;
        }
        Metric TestMetric(int page,int range,int position)
        {
            if(!testKnown || range==0)return new Metric();
            return new Metric{window=new IntPtr(1),page=page,min=0,max=range+page-1,unit=1,position=position};
        }
        NativeView TestReadView()
        {
            return new NativeView{
                columns=TestMetric(area.Width,testRange.X,testPosition.X),
                rows=TestMetric(area.Height,testRange.Y,testPosition.Y)
            };
        }
        bool TestStep(bool horizontal,int sign,bool retry,bool fine)
        {
            testPosts++;
            if(testWord!=null){
                lastMethod=-1;word=new WordStep();
                bool ok=word.Move(testWord,horizontal,sign,horizontal?area.Width:area.Height,
                    192,fine || retry,delegate{return true;});
                testPosition=new Point(testWord.x,testWord.y);
                return ok;
            }
            lastMethod=horizontal?(retry?2:0):-1;
            if(testDelay>0){testDelay--;return true;}
            int change=sign*(fine?16:48);
            Point prior=testPosition;
            if(horizontal)testPosition.X=Math.Max(0,Math.Min(testRange.X,prior.X+change));
            else testPosition.Y=Math.Max(0,Math.Min(testRange.Y,prior.Y+change));
            if(prior!=testPosition)testMoves.Add((horizontal?1:0)+(sign<0?2:0));
            return true;
        }
    }

    internal sealed partial class LongForm
    {
        Func<Bitmap> testGrab;

        // Keep OnTick's real background stitch and preview work. Dispatch its
        // continuations on this thread without pumping any desktop messages.
        sealed class TestTicks:SynchronizationContext,IDisposable
        {
            readonly BlockingCollection<Action> callbacks=new BlockingCollection<Action>();
            public override void Post(SendOrPostCallback callback,object state)
            {
                callbacks.Add(delegate{callback(state);});
            }
            internal void Run(LongForm form)
            {
                var prior=Current;
                try{
                    SetSynchronizationContext(this);
                    form.readyAt=form.nextStep=0;
                    form.OnTick(null,EventArgs.Empty);
                    while(form.working || callbacks.Count!=0)callbacks.Take()();
                }finally{SetSynchronizationContext(prior);}
            }
            public void Dispose(){callbacks.Dispose();}
        }

        static LongForm AutoView(int mode,Point range,bool reverse=false,TestWordPan.Window document=null)
        {
            var viewport=document==null?new Rectangle(0,0,240,180):new Rectangle(0,0,440,450);
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"auto-scroll-test.ini");
            var f=new LongForm(viewport,mode,null,path);
            try{
                f.TopLevel=false;
                f.bridge=new ScrollBridge(viewport,mode,range,reverse?range:Point.Empty);
                f.bridge.testWord=document;
                f.preferences.Vertical=reverse?2:0;f.preferences.Horizontal=reverse?3:1;
                f.direction=mode==1?f.preferences.Horizontal:f.preferences.Vertical;
                f.testGrab=delegate{
                    var image=new Bitmap(viewport.Width,viewport.Height,PixelFormat.Format32bppRgb);
                    using(var g=Graphics.FromImage(image)){
                        g.Clear(Color.White);
                        // Only the final partial step exposes this small mark.
                        int x=reverse?4:range.X+viewport.Width-12;
                        int y=reverse?4:range.Y+viewport.Height-12;
                        if(document==null)g.FillRectangle(Brushes.Navy,x-f.bridge.testPosition.X,y-f.bridge.testPosition.Y,8,8);
                    }
                    return image;
                };
                f.nativeView=f.bridge.ReadView();
                f.previous=f.Grab();f.engine=new Stitcher(f.previous,mode);
                f.started=true;f.UpdatePreview();
                return f;
            }catch{f.Dispose();throw;}
        }
        void AutoClick(int index)
        {
            var box=boxes[index];
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,box.Left+box.Width/2,box.Top+box.Height/2,0));
        }
        void AutoUntil(TestTicks ticks,Func<bool> reached,string label)
        {
            for(int i=0;i<250 && !reached() && automation!=0;i++)ticks.Run(this);
            TestAutoPan.Check(reached(),label+" at "+engine.Position+" target "+bridge.testPosition+
                " phase "+phase+" mode "+automation+" steps "+bridge.testPosts+" bounds "+engine.Bounds+
                " gap "+engine.Gap+" coverage "+fill+" moves "+string.Join("",bridge.testMoves)+" "+message+" "+engine.Status);
        }
        void CheckAutoResult(Point range,bool reverse,string label)
        {
            var size=new Size(rect.Width+range.X,rect.Height+range.Y);
            var origin=reverse?new Point(-range.X,-range.Y):Point.Empty;
            TestAutoPan.Check(automation==0 && !holes && fill==1 && total==size && engine.Bounds==new Rectangle(origin,size),
                label+" incomplete coverage "+engine.Bounds+" "+fill);
            using(var result=engine.Render()){
                int x=reverse?7:size.Width-7,y=reverse?7:size.Height-7;
                TestAutoPan.Check(result.GetPixel(x,y).ToArgb()==Color.Navy.ToArgb() &&
                    result.GetPixel(size.Width/2,size.Height/2).ToArgb()==Color.White.ToArgb(),label+" missing last mark or blank area");
            }
        }
        static void TestOneAxis(TestTicks ticks,int direction)
        {
            int mode=direction%2;
            bool reverse=direction>=2;
            var range=mode==0?new Point(0,257):new Point(401,0);
            using(var f=AutoView(mode,range,reverse)){
                f.bridge.testDelay=5;
                f.AutoClick(2);
                f.AutoUntil(ticks,()=>f.automation==0,"stop at real endpoint "+direction);
                TestAutoPan.Check(f.bridge.testPosition==(reverse?Point.Empty:range) &&
                    f.bridge.testMoves.Count>=6 && f.bridge.testMoves.TrueForAll(d=>d==direction),
                    "continue past repeated blank screens "+direction);
                f.CheckAutoResult(range,reverse,"one axis "+direction);
                int count=f.bridge.testPosts;
                ticks.Run(f);ticks.Run(f);
                TestAutoPan.Check(f.bridge.testPosts==count,"no delayed wheel input at endpoint");
            }
        }
        void CheckGapFill(TestTicks ticks,string label,bool confirm=false,bool delayTurn=false)
        {
            var original=engine.Bounds;
            int initialX=engine.Position.X;
            TestAutoPan.Check(holes && fill<1 && phase==2 && automation==0,label+" starts with a missing corner");
            if(confirm)ToggleAuto(true);else AutoClick(2);
            double prior=fill;
            for(int i=0;i<250 && engine.HasHoles && automation!=0;i++){
                ticks.Run(this);
                if(engine.Bounds!=original || total!=original.Size || fill<prior || holes!=engine.HasHoles)
                    throw new InvalidOperationException(label+" changed frame "+i+" from "+original+" to "+engine.Bounds+
                        " coverage "+prior+" to "+fill);
                prior=fill;
                if(delayTurn && engine.Position.X!=initialX){bridge.testDelay=5;delayTurn=false;}
            }
            // Stop on the frame filling the last gap, before another wheel
            // command could extend either edge of the requested rectangle.
            TestAutoPan.Check(!engine.HasHoles && !holes && fill==1 && automation==0,
                label+" must stop on the final frame, coverage "+fill+" mode "+automation);
            int sent=bridge.testPosts;
            Point at=engine.Position;
            for(int i=0;i<5;i++)ticks.Run(this);
            TestAutoPan.Check(bridge.testPosts==sent && engine.Position==at && engine.Bounds==original &&
                !holes && fill==1 && automation==0,label+" no more wheel input after completion");
        }
        static void TestAutoPhases(TestTicks ticks,Point range,bool reverse)
        {
            using(var f=AutoView(2,range,reverse)){
                var edge=reverse?new Point(-range.X,-range.Y):range;
                f.bridge.testDelay=5;
                f.AutoClick(2);
                f.AutoUntil(ticks,()=>f.automation==0,"vertical endpoint in all directions");
                TestAutoPan.Check(f.verticalDone && f.phase==1 && f.engine.Position==new Point(0,edge.Y),
                    "wait for horizontal start at vertical edge");
                f.bridge.testDelay=5;
                f.AutoClick(2);
                f.AutoUntil(ticks,()=>f.automation==0,"horizontal endpoint in all directions");
                TestAutoPan.Check(f.horizontalDone && f.phase==2 && f.engine.Position==edge && f.holes,
                    "enter all directions after the horizontal endpoint");

                f.bridge.testMoves.Clear();f.bridge.testDelay=5;
                f.CheckGapFill(ticks,"automatic stages "+edge,delayTurn:true);
                int[] expected=reverse?new[]{0,1,2,1,0}:new[]{2,3,0,3,2};
                int turn=0;
                foreach(int d in f.bridge.testMoves)if(turn<expected.Length && d==expected[turn])turn++;
                TestAutoPan.Check(turn==expected.Length,"continue across multiple turns "+edge);
                f.CheckAutoResult(range,reverse,"phased capture");
            }
        }
        static void TestPartialAuto(TestTicks ticks,Point range,bool reverse,int stopButton,bool confirm=false,bool stopVertical=false)
        {
            using(var f=AutoView(2,range,reverse)){
                int sign=reverse?-1:1;
                f.AutoClick(2);
                f.AutoUntil(ticks,()=>f.engine.Position.Y==96*sign,"partial vertical capture");
                if(stopVertical){
                    // Stop vertical, select horizontal, then start it manually.
                    f.AutoClick(2);
                    TestAutoPan.Check(f.phase==0 && f.automation==0,"pause vertical mid-page");
                    f.AutoClick(7);f.AutoClick(2);
                    TestAutoPan.Check(f.phase==1 && f.automation==1,"start horizontal after stopping vertical");
                }else{
                    f.AutoClick(6);
                    TestAutoPan.Check(f.phase==1 && f.automation==1 && f.verticalDone,"vertical done continues directly across");
                }
                f.AutoUntil(ticks,()=>f.engine.Position.X==288*sign,"partial horizontal capture");
                f.AutoClick(stopButton);
                TestAutoPan.Check(f.automation==0 && f.phase==2 && f.horizontalDone && f.holes,
                    "manually stopping horizontal enters all directions");
                f.CheckGapFill(ticks,"partial stages "+f.engine.Position+" stop "+stopButton,confirm);
            }
        }
        static void TestManualCorner(TestTicks ticks,Point range,bool reverse)
        {
            using(var f=AutoView(2,range,reverse)){
                int step=reverse?-48:48;
                // Simulate manual scrolling before selecting the all-direction
                // button. Neither phase has a recorded end or a done flag.
                for(int i=0;i<9;i++){
                    f.bridge.testPosition.Offset(i<3?0:step,i<3?step:0);
                    ticks.Run(f);
                }
                f.AutoClick(9);
                TestAutoPan.Check(f.engine.Position==new Point(6*step,3*step) && !f.verticalDone && !f.horizontalDone,
                    "existing manual corner");
                f.CheckGapFill(ticks,"manual corner "+f.engine.Position);
            }
        }
        static void TestWordAuto(TestTicks ticks)
        {
            // No scrollbar metric, visible landmarks or inferred steps. The
            // only evidence is Word's measured displacement along each axis.
            var doc=new TestWordPan.Window();
            using(var f=AutoView(2,Point.Empty,document:doc)){
                f.AutoClick(2);
                f.AutoUntil(ticks,()=>f.automation==0,"Word vertical endpoint");
                TestAutoPan.Check(f.phase==1 && f.verticalDone && doc.y==752 && doc.x==0 &&
                    f.engine.Position==new Point(0,752),"Word blank vertical extent");
                f.AutoClick(2);
                f.AutoUntil(ticks,()=>f.automation==0,"Word horizontal endpoint");
                TestAutoPan.Check(f.phase==2 && f.horizontalDone && f.holes && doc.x==1322 && doc.y==752 &&
                    f.engine.Position==new Point(1322,752),"Word blank horizontal extent");
                var bounds=f.engine.Bounds;
                f.CheckGapFill(ticks,"Word sweep across blank paper");
                TestAutoPan.Check(f.engine.Position==new Point(doc.x,doc.y) && f.engine.NativeHint.IsEmpty &&
                    f.engine.Bounds==bounds && !f.holes && f.fill==1,"Word completes without gaps or canvas drift");
                using(var result=f.engine.Render()){
                    TestAutoPan.Check(result.Size==new Size(1762,1202),"Word output includes clipped final steps");
                    for(int y=0;y<result.Height;y+=23)
                    for(int x=0;x<result.Width;x+=29)
                        if(result.GetPixel(x,y).ToArgb()!=Color.White.ToArgb())
                            throw new InvalidOperationException("Blank Word page mismatch at "+x+","+y);
                }
            }
        }
        internal static void TestAutoCapture()
        {
            using(var ticks=new TestTicks()){
                for(int d=0;d<4;d++)TestOneAxis(ticks,d);
                using(var f=AutoView(0,new Point(0,257))){
                    f.bridge.testKnown=false;f.bridge.testDelay=20;f.AutoClick(2);
                    for(int i=0;i<10;i++)ticks.Run(f);
                    TestAutoPan.Check(f.bridge.testPosts>=5 && f.automation==1 && f.engine.Position.IsEmpty &&
                        f.engine.Bounds==f.rect,"unknown scroll position keeps probing without manufacturing a move");
                    f.AutoClick(2);
                    TestAutoPan.Check(f.automation==0,"stop remains available on unknown blank pages");
                }
                var range=new Point(401,257);
                TestWordAuto(ticks);
                foreach(bool reverse in new[]{false,true}){
                    TestAutoPhases(ticks,range,reverse);
                    TestPartialAuto(ticks,range,reverse,2);
                    TestPartialAuto(ticks,range,reverse,2,stopVertical:true);
                    TestPartialAuto(ticks,range,reverse,8);
                    TestManualCorner(ticks,range,reverse);
                }
                TestPartialAuto(ticks,range,false,2,confirm:true);
                using(var f=AutoView(2,range,true)){
                    f.AutoClick(9);f.AutoClick(2);
                    f.AutoUntil(ticks,()=>f.automation==0,"direct all-direction capture, up and left");
                    TestAutoPan.Check(f.bridge.testMoves.Count>0 && f.bridge.testMoves[0]==2 &&
                        f.bridge.testMoves.Contains(3),"use preferred directions");
                    f.CheckAutoResult(range,true,"direct reverse capture");
                }
            }
        }
    }
}
#endif
