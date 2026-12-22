using System;
using System.Drawing;
using System.IO;

namespace DefuSnap
{
    internal static class TestLong210
    {
        static int checks;
        internal static void Check(bool ok,string reason){
            checks++;
            if(!ok)throw new InvalidOperationException("Long capture: "+reason);
        }
        static void Preferences(){
            string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".ini");
            try{
                var p=LongPreferences.Load(path);
                Check(p.Speed==0 && p.Method==ScrollBridge.Automatic && p.Pace && !p.Large && p.Excel,"defaults");
                p.Large=true;p.Excel=false;
                int prior=-1;
                for(int speed=0;speed<LongPreferences.Speeds.Length;speed++){
                    p.Speed=speed;p.Method=1;p.Horizontal=3;p.Vertical=2;p.Pace=false;
                    Check(p.Save(path),"write preferences");
                    p=LongPreferences.Load(path);
                    Check(p.Speed==speed && p.Method==1 && p.Horizontal==3 && p.Vertical==2 && !p.Pace,"restore preferences");
                    Check(p.Large && !p.Excel,"restore preview and spreadsheet preferences");
                    int ms=p.WaitAfterMatch(false,true);
                    Check(ms>prior && p.WaitAfterMatch(false,false)<=ms,"speed order");
                    prior=ms;
                }
                File.WriteAllText(path,"speed=999\r\nmethod=-1\r\nhorizontal=0\r\nvertical=1\r\npace=2");
                p=LongPreferences.Load(path);
                Check(p.Speed==0 && p.Horizontal==1 && p.Vertical==0 && p.Method==ScrollBridge.Automatic && p.Pace,"bad preferences");
            }finally{File.Delete(path);}
        }
        static void Wheel(){
            var mapView=new Size(1572,704);
            var down=new Point(800,420);
            Check(ScrollBridge.MapOffset(down,new Point(730,325),mapView)==new Point(70,95),"map drag sign and distance");
            Check(ScrollBridge.MapOffset(down,new Point(940,600),mapView)==new Point(-140,-180),"reverse map drag");
            Check(ScrollBridge.MapOffset(down,new Point(801,417),mapView).IsEmpty,"ignore clicks");
            Check(ScrollBridge.MapOffset(down,new Point(800,65),mapView)==new Point(0,355),"map drag past half a screen");
            Check(ScrollBridge.MapOffset(down,new Point(800,420-mapView.Height*91/100),mapView).IsEmpty,"reject a drag without enough overlap");
            using(var a=new Bitmap(620,374))
            using(var b=new Bitmap(620,374))
            using(var dlg=new AlignDialog(a,b,2,0,new Point(-93,117))){
                Check(dlg.Offset==new Point(-93,117) && dlg.DialogResult==System.Windows.Forms.DialogResult.None,
                    "estimated drag waits for confirmation");
            }
            Check(ScrollBridge.MapWheel(1,false,false,false,-120)==1,"down to right");
            Check(ScrollBridge.MapWheel(1,true,false,true,120)==3,"up to left");
            Check(ScrollBridge.MapWheel(2,false,false,true,-120)==1,"shift to horizontal");
            Check(ScrollBridge.MapWheel(2,true,false,true,-120)==0,"shift to vertical");
            Check(ScrollBridge.MapWheel(2,true,true,false,120)==1 && ScrollBridge.MapWheel(0,false,true,false,120)<0,"native horizontal wheel");
            var q=new ScrollBridge.WheelBuffer();
            Point where=Point.Empty;
            q.Push(1,40,new Point(1,1),1);q.Push(1,80,new Point(2,2),2);
            Check(q.Count==1 && q.Pop(ref where)==1 && where==new Point(2,2),"precision wheel");
            q.Push(0,1200,Point.Empty,3);
            Check(q.ChangedDirection(1) && !q.ChangedDirection(0),"drop backlog on turn");
        }
        static void Outside(){
            var work=new Rectangle(-1920,0,1920,1080);
            foreach(var region in new[]{new Rectangle(-1920,0,850,1080),new Rectangle(-890,0,890,1080),
                                        new Rectangle(-1900,300,1820,690),new Rectangle(-1900,0,1820,690)}){
                var bar=LongForm.PlaceBar(region,work,764,108,7);
                Check(work.Contains(bar) && !bar.IntersectsWith(region),"preview outside capture");
            }
        }
        static Bitmap Page(int width,int height,int seed){
            var result=new Bitmap(width,height);
            var random=new Random(seed);
            using(var g=Graphics.FromImage(result)){
                g.Clear(Color.White);
                for(int y=12;y<height-16;y+=28){
                    int stop=width-random.Next(24,124);
                    for(int x=24;x<stop;x+=9){
                        g.FillRectangle(Brushes.Black,x,y,random.Next(1,6),random.Next(5,14));
                        g.FillRectangle(Brushes.Black,x,y+11,random.Next(1,8),2);
                    }
                }
            }
            return result;
        }
        static void Turns(){
            using(var page=Page(870,910,3))
            using(var start=page.Clone(new Rectangle(0,0,500,400),page.PixelFormat))
            using(var s=new Stitcher(start,2)){
                foreach(Point at in new[]{new Point(0,110),new Point(0,230),new Point(140,230),new Point(230,230),
                                           new Point(230,110),new Point(230,0),Point.Empty}){
                    using(var frame=page.Clone(new Rectangle(at,start.Size),page.PixelFormat)){
                        Check(s.Add(frame) && s.Position==at,"pan at "+at+" "+s.Status);
                        if(at==new Point(140,230))Check(s.HasHoles && s.Gap.HasValue,"missing corner after turn");
                    }
                }
                Check(!s.HasHoles && s.Coverage==1 && s.Size==new Size(730,630),"covered rectangle");
                using(var other=Page(500,400,92))Check(!s.Add(other) && s.Position.IsEmpty && !s.Unchanged,"unrelated page rejected");
            }
        }
        internal static bool Orange(Bitmap image){
            int dark=Color.FromArgb(240,157,43).ToArgb(),light=Color.FromArgb(255,214,131).ToArgb();
            for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++){
                int pixel=image.GetPixel(x,y).ToArgb();
                if(pixel==dark || pixel==light)return true;
            }
            return false;
        }
        static void Gap(){
            using(var first=Page(504,410,22))
            using(var engine=new Stitcher(first,2)){
                Check(engine.AddAt(first,new Point(0,1)) && engine.AddAt(first,new Point(1,0)) && engine.HasHoles,"one pixel gap");
                using(var mini=engine.Preview(36,24))Check(Orange(mini),"one pixel gap highlighted");
                engine.LockBounds=true;
                var accepted=engine.Position;
                engine.DirectionHint=1;
                Check(!engine.AddAt(first,new Point(-20,0)) && engine.Position==accepted,"fill ignores opposite jump");
                Check(!engine.AddAt(first,new Point(first.Width,0)) && engine.Position==accepted,"fill remains visible");
                engine.DirectionHint=2;
                Check(engine.AddAt(first,new Point(0,-1)) && !engine.HasHoles,"gap filled");
                using(var mini=engine.Preview(36,24))Check(!Orange(mini),"highlight goes away");
                using(var result=engine.Render())Check(!Orange(result),"annotation excluded from export");
            }
        }
        static void Document(){
            using(var page=Page(650,1030,100))
            using(var first=page.Clone(new Rectangle(0,0,650,430),page.PixelFormat))
            using(var engine=new Stitcher(first,0)){
                engine.DirectionHint=0;
                for(int i=1;i<=5;i++){
                    using(var next=page.Clone(new Rectangle(0,77*i,650,430),page.PixelFormat)){
                        using(var g=Graphics.FromImage(next)){
                            g.FillRectangle(Brushes.Black,580,32,8,27);
                            g.FillRectangle(Brushes.Red,320,301,70,4);
                        }
                        Check(engine.Add(next) && engine.Position==new Point(0,77*i),"caret and proofing overlay "+i+" "+engine.Status);
                        Check(!engine.Add(next) && engine.Unchanged,"unchanged frame");
                    }
                }
            }
        }
        static void SparseDocument(){
            using(var page=new Bitmap(1200,840))
            using(var g=Graphics.FromImage(page))
            using(var font=new Font("Microsoft YaHei UI",19,FontStyle.Regular,GraphicsUnit.Pixel)){
                g.Clear(Color.White);
                g.DrawString("三角函数公式 (123)",font,Brushes.Black,new PointF(400,340));
                foreach(int axis in new[]{0,1,2}){
                    Point shift=axis==1?new Point(79,0):new Point(0,79);
                    using(var first=page.Clone(new Rectangle(0,0,1010,640),page.PixelFormat))
                    using(var next=page.Clone(new Rectangle(shift,first.Size),page.PixelFormat))
                    using(var engine=new Stitcher(first,axis)){
                        Check(!engine.Add(next) && engine.Unchanged,"ignore uncommanded floating text");
                        engine.DirectionHint=axis==1?1:0;
                        Check(engine.Add(next) && engine.Position==shift,"sparse paragraph "+axis+" "+engine.Status);
                    }
                }
            }
        }
        static void WordPageBreaks(){
            // At step 19 only the last few lines are visible. The next
            // viewport contains the page divider but no paragraph to match.
            const int step=159,steps=24,margin=340,band=50,top=19*step+385;
            string failures="";
            foreach(var size in new[]{new Size(1398,528),new Size(1377,556)})
            using(var page=Page(size.Width,size.Height+steps*step,512)){
                using(var g=Graphics.FromImage(page))
                using(var grey=new SolidBrush(Color.FromArgb(232,237,242))){
                    g.FillRectangle(Brushes.White,0,0,148,page.Height);
                    g.FillRectangle(Brushes.White,page.Width-148,0,148,page.Height);
                    g.FillRectangle(Brushes.White,0,top-margin,page.Width,2*margin+band);
                    g.FillRectangle(grey,0,top,page.Width,band);
                    foreach(int side in new[]{-1,1}){
                        int x=side<0?148:page.Width-149;
                        foreach(int end in new[]{-1,1}){
                            int y=end<0?top-margin:top+band+margin;
                            g.DrawLine(Pens.DarkGray,x,y,x+side*28,y);
                            g.DrawLine(Pens.DarkGray,x,y,x,y-end*28);
                        }
                    }
                }
                foreach(int direction in new[]{0,-1})
                using(var first=page.Clone(new Rectangle(Point.Empty,size),page.PixelFormat))
                using(var engine=new Stitcher(first,0)){
                    engine.DirectionHint=direction;
                    string label=size+(direction==0?" automatic":" manual");
                    int y=0;
                    for(int i=1;i<=steps;i++){
                        int target=i*step;
                        using(var frame=page.Clone(new Rectangle(0,target,size.Width,size.Height),page.PixelFormat)){
                            if(!engine.Add(frame) || engine.Position!=new Point(0,target)){
                                failures+=" "+label+" "+y+" -> "+target+" got "+engine.Position+" "+engine.Status;
                                break;
                            }
                            if(i==20)Check(!engine.Add(frame) && engine.Unchanged && engine.Position.Y==target,
                                label+" stationary divider must not extend the page");
                        }
                        y=target;
                    }
                    if(y!=steps*step)continue;
                    Check(!engine.HasHoles && engine.Size==page.Size,label+" extent after page break");
                    using(var result=engine.Render()){
                        // Include every row of the gap and of the recovered text.
                        for(int row=top-margin-80;row<page.Height;row++)
                        for(int x=0;x<page.Width;x+=17)
                            if(result.GetPixel(x,row)!=page.GetPixel(x,row))
                                throw new InvalidOperationException(label+" page break mismatch at "+x+","+row);
                    }
                }
            }
            Check(failures.Length==0,"Word page break"+failures);
        }
        static void WordPixelOffsets(){
            const int step=159,moves=4;
            using(var blank=new Bitmap(1398,528)){
                using(var g=Graphics.FromImage(blank))g.Clear(Color.White);
                using(var engine=new Stitcher(blank,0)){
                    // Each blank viewport is visually identical. Only the
                    // measured displacement distinguishes a move from a stop.
                    for(int i=1;i<=moves;i++){
                        engine.WordPixels=step;
                        Check(engine.Add(blank) && engine.Position==new Point(0,i*step) &&
                            engine.Size==new Size(blank.Width,blank.Height+i*step) && !engine.HasHoles,
                            "blank Word page, forward step "+i+" "+engine.Status);
                    }
                    var extent=engine.Bounds;
                    engine.WordPixels=0;
                    Check(!engine.Add(blank) && engine.Unchanged && engine.Position==new Point(0,moves*step) &&
                        engine.Bounds==extent,"stationary blank Word page");
                    engine.WordPixels=-53;
                    Check(engine.Add(blank) && engine.Position==new Point(0,moves*step-53) &&
                        engine.Bounds==extent && !engine.HasHoles,"reverse across blank Word page");
                }
            }
            using(var first=Page(650,430,100))
            using(var unrelated=Page(650,430,617))
            using(var engine=new Stitcher(first,0)){
                engine.WordPixels=step;
                Check(!engine.Add(unrelated) && engine.Position.IsEmpty && engine.Size==first.Size,
                    "Word pixel displacement cannot force unrelated text to join");
            }
        }
        // Paint directly into one viewport, never allocate a full-size lake.
        // Sparse shore geometry is anchored in world pixels. No fonts, map
        // service, desktop capture or native scroll offsets are involved.
        static readonly Color lake=Color.FromArgb(161,205,241);
        static void Shore(Graphics g,Random random,int edge,bool vertical){
            var path=new Point[(vertical?5118:4392)/47+4];
            for(int i=1;i<path.Length-1;i++){
                int along=(i-1)*47;
                int width=62+random.Next(94);
                int across=edge==0?width:edge-width;
                path[i]=vertical?new Point(across,along):new Point(along,across);
            }
            path[0]=vertical?new Point(edge,0):new Point(0,edge);
            path[path.Length-1]=vertical?new Point(edge,5165):new Point(4439,edge);
            g.FillPolygon(Brushes.Beige,path);
            g.DrawLines(Pens.DarkSeaGreen,path);
            for(int i=1;i<path.Length-1;i++){
                if(vertical)path[i].X+=edge==0?-35:35;
                else path[i].Y+=35;
            }
            using(var road=new Pen(Color.White,5))g.DrawLines(road,path);
        }
        static void LakeLabel(Graphics g,int x,int y,int seed){
            var random=new Random(seed);
            g.FillEllipse(Brushes.RoyalBlue,x,y+2,10,10);
            for(int i=0;i<6;i++){
                int left=x+14+i*13;
                g.DrawRectangle(Pens.SlateGray,left,y,10,12);
                for(int j=0;j<3;j++)
                    g.FillRectangle(Brushes.DarkSlateGray,left+random.Next(2,8),y+random.Next(1,9),2,4);
            }
        }
        static void LakeFrame(Bitmap frame,Point at,bool redraw){
            using(var g=Graphics.FromImage(frame)){
                g.Clear(lake);
                g.TranslateTransform(-at.X,-at.Y);
                var random=new Random(379);
                Shore(g,random,0,true);
                Shore(g,random,4392,true);
                Shore(g,random,5118,false);
                for(int y=120;y<5100;y+=431){
                    foreach(int x in new[]{random.Next(360,1260),random.Next(3060,4040)}){
                        int top=y+random.Next(120);
                        g.FillEllipse(Brushes.DarkSeaGreen,x,top,random.Next(15,38),random.Next(8,22));
                        LakeLabel(g,x-22,top+27,x);
                    }
                }
                // The same tile may choose another label placement as it loads.
                LakeLabel(g,redraw?3558:3546,2118,48);
                if(redraw)LakeLabel(g,3890,2231,180);
            }
        }
        static void WeakWater(){
            using(var frame=new Bitmap(1572,704)){
                using(var g=Graphics.FromImage(frame))g.Clear(lake);
                using(var blank=new Stitcher(frame,2)){
                    Check(!blank.Add(frame) && blank.Unchanged && blank.Position.IsEmpty,"flat lake cannot establish movement");
                    blank.DirectionHint=0;
                    Check(!blank.Add(frame) && blank.Position.IsEmpty && blank.Size==frame.Size,"direction alone cannot move flat water");
                }
                LakeFrame(frame,Point.Empty,false);
                using(var engine=new Stitcher(frame,2)){
                    Action<Point,bool> pan=delegate(Point p,bool redraw){
                        LakeFrame(frame,p,redraw);
                        Point from=engine.Position;
                        bool ok=engine.Add(frame);
                        Check(ok && engine.Position==p,"lake "+from+" -> "+p+" redraw="+redraw+" got "+engine.Position+" "+engine.Status);
                    };
                    // Match the distances of a full keyboard sweep in 112–118 px increments.
                    for(int i=1;i<=39;i++)pan(new Point(0,4414*i/39),false);
                    for(int i=1;i<=24;i++)pan(new Point(2820*i/24,4414),false);
                    for(int i=1;i<=23;i++)pan(new Point(2820,4414-2588*i/23),false);
                    pan(new Point(2820,1721),true);
                    var bounds=engine.Bounds;
                    double fill=engine.Coverage;
                    double expected=(1572*5118+2820*704+1572*(4414-1721))/(4392.0*5118);
                    Check(bounds==new Rectangle(0,0,4392,5118) && engine.HasHoles && engine.Gap.HasValue &&
                        Math.Abs(fill-expected)<1e-9,"lake sweep extent and covered area");
                    pan(new Point(2820,1826),false);
                    pan(new Point(2820,1939),false);
                    Check(engine.Bounds==bounds && engine.Coverage==fill,"revisiting water must not expand coverage");
                    using(var g=Graphics.FromImage(frame))g.Clear(lake);
                    Check(!engine.Add(frame) && engine.Position==new Point(2820,1939) && engine.Bounds==bounds,
                        "do not extrapolate a previous stride into a blank frame");
                }
            }
        }
        internal sealed class WordWindow {
            public WordWindow View {get{return this;}}
            public WordWindow Zoom {get{return this;}}
            public int Percentage {get;set;}
            public int HorizontalPercentScrolled {get;set;}
            internal Point delta;
            public void SmallScroll(int down,int up,int right,int left){delta=new Point(right-left,down-up);}
        }
        static void WordSteps(){
            var window=new WordWindow{Percentage=250};
            Check(ScrollBridge.MoveWord(window,true,1,440,192) && window.HorizontalPercentScrolled==3,"Word narrow scroll");
            Check(ScrollBridge.MoveWord(window,true,-1,440,192) && window.HorizontalPercentScrolled==0,"Word narrow reverse");
            Check(ScrollBridge.MoveWord(window,false,1,440,192) && window.delta==new Point(0,1),"Word down");
            Check(ScrollBridge.MoveWord(window,true,-1,1100,192) && window.delta==new Point(-1,0),"Word left");
            Check(!ScrollBridge.MoveWord(window,false,1,64,192),"Word tiny selection");
        }
        internal static int Run(){
            checks=0;
            WeakWater();
            Preferences();Wheel();Outside();Turns();Gap();Document();SparseDocument();WordSteps();WordPageBreaks();WordPixelOffsets();
#if TEST_LAYOUT
            SnapUi.TestScale=1;
            try{
                // Same page, starting pixel and scroll deltas. Only the selection
                // changes. Read no desktop pixels, user preferences or input.
                var large=new Size(1920,1080);
                using(var page=Page(1920+125+257,1080+191,210)){
                    LongForm.TestPanPreview(page,new Size(648,420));
                    LongForm.TestPanPreview(page,large);
                }
                using(var map=StreetPlan()){
                    LongForm.TestKeyPan(map,new Size(2017,1077));
                    LongForm.TestKeyPan(map,new Size(1788,538));
                    LongForm.TestStationaryTile(map,large);
                    LongForm.TestPanPreview(map,large,map:true);
                    LongForm.TestPanPreview(map,large,map:true,refresh:true);
                }
            }finally{SnapUi.TestScale=0;}
            using(var image=Page(486,340,12)){
                try{
                    foreach(float scale in new[]{.85f,1f,1.25f,1.5f,1.75f,2f,2.5f}){
                        SnapUi.TestScale=scale;
                        for(int axis=0;axis<3;axis++)
                            Check(LongForm.TestCaptureBar(image,axis),"toolbar geometry "+axis+" at "+scale);
                    }
                }finally{SnapUi.TestScale=0;}
            }
#endif
            return checks;
        }
#if TEST_LAYOUT
        // A synthetic street map with repeated blocks, landmarks and labels.
        // The seed and vector geometry do not depend on fonts or network tiles.
        internal static Bitmap StreetPlan(int seed=510){
            var page=new Bitmap(1920+125+257,1080+191);
            var random=new Random(seed);
            using(var g=Graphics.FromImage(page))
            using(var building=new SolidBrush(Color.FromArgb(224,228,232)))
            using(var park=new SolidBrush(Color.FromArgb(186,228,196)))
            using(var river=new Pen(Color.FromArgb(143,200,241),50))
            using(var road=new Pen(Color.FromArgb(255,239,166),10)){
                g.Clear(Color.FromArgb(247,248,249));
                for(int y=0;y<page.Height;y+=86)
                for(int x=0;x<page.Width;x+=116){
                    if(random.Next(8)==0)g.FillRectangle(park,x+6,y+6,101,73);
                    else for(int k=0;k<12;k++)
                        g.FillRectangle(building,x+6+k%4*26,y+6+k/4*25,random.Next(10,24),random.Next(8,23));
                }
                g.DrawBezier(river,-10,500,680,1060,1300,-60,2340,900);
                for(int y=0;y<page.Height;y+=260)g.DrawBezier(road,0,y,720,y+60,950,y-70,2320,y+80);
                for(int i=0;i<410;i++){
                    int x=random.Next(page.Width),y=random.Next(page.Height);
                    g.FillEllipse(i%4==0?Brushes.SteelBlue:Brushes.DarkSeaGreen,x,y,10,10);
                    for(int k=0;k<random.Next(2,7);k++)
                        g.FillRectangle(Brushes.SlateGray,x+13+k*7,y+1,random.Next(2,6),random.Next(4,9));
                }
            }
            return page;
        }
#endif
    }
#if TEST_LAYOUT
    internal sealed partial class LongForm
    {
        static Rectangle MissingMapTile(int step){
            switch(step){
                case 2:return new Rectangle(1024,512,256,256);
                case 3:return new Rectangle(2048,512,256,256);
                case 6:return new Rectangle(1536,256,256,256);
                case 9:return new Rectangle(768,768,256,256);
                default:return Rectangle.Empty;
            }
        }
        static void MapControls(Bitmap frame,Point at,int step){
            using(var g=Graphics.FromImage(frame)){
                // A temporarily missing world tile is replaced on the next frame.
                var tile=MissingMapTile(step);
                if(!tile.IsEmpty){
                    tile.Offset(-at.X-125,-at.Y);
                    g.FillRectangle(Brushes.Gainsboro,tile);
                }
                g.FillRectangle(Brushes.White,15,14,364,58);
                g.DrawRectangle(Pens.Gray,15,14,364,58);
                g.FillRectangle(Brushes.RoyalBlue,312,14,67,58);
                g.DrawEllipse(Pens.White,335,31,17,17);
                for(int x=42;x<211;x+=10)g.FillRectangle(Brushes.SlateGray,x,36,5,14);
                for(int i=0;i<5;i++){
                    int x=frame.Width-62,y=frame.Height-328+i*55;
                    g.FillRectangle(Brushes.White,x,y,43,44);
                    g.DrawRectangle(Pens.Gray,x,y,43,44);
                    g.DrawEllipse(Pens.SlateGray,x+12,y+12,17,17);
                }
                g.FillRectangle(Brushes.White,14,frame.Height-26,221,22);
                g.FillRectangle(Brushes.Black,28,frame.Height-14,147,3);
            }
        }
        static void CheckLoadedTiles(Bitmap map,Bitmap output){
            // The rightmost tile first appears empty as the viewport moves.
            // Exclude the fixed button strip starting at world y=752.
            int blank=0,different=0,placeholder=Color.Gainsboro.ToArgb();
            string details="";
            foreach(int step in new[]{2,3,6,9}){
                var tile=MissingMapTile(step);
                if(step==3)tile=Rectangle.Intersect(tile,new Rectangle(0,0,map.Width,752));
                int prior=blank;
                for(int y=tile.Top;y<tile.Bottom;y++)
                for(int x=tile.Left;x<tile.Right;x++){
                    int actual=output.GetPixel(x,y).ToArgb();
                    if(actual==placeholder)blank++;
                    if(actual!=map.GetPixel(x,y).ToArgb())different++;
                }
                if(blank!=prior)details+=" "+tile.Location+"="+(blank-prior);
            }
            TestLong210.Check(blank==0 && different==0,"reloaded map tiles: "+blank+
                " placeholder pixels, "+different+" different from original"+details);
        }
        internal static void TestKeyPan(Bitmap map,Size size){
            // Arrow-key animation does not go through the wheel bridge. Test
            // tiny taps, then continuous motion and a turn mid-animation.
            using(var first=map.Clone(new Rectangle(new Point(125,0),size),map.PixelFormat)){
                MapControls(first,Point.Empty,-1);
                using(var engine=new Stitcher(first,2)){
                    foreach(var p in new[]{new Point(0,1),new Point(4,1),new Point(0,10),new Point(0,65),new Point(0,191),
                            new Point(38,191),new Point(112,191),new Point(112,88),
                            new Point(50,88),new Point(-50,88),new Point(-125,0),Point.Empty}){
                        using(var frame=map.Clone(new Rectangle(p.X+125,p.Y,size.Width,size.Height),map.PixelFormat)){
                            MapControls(frame,p,-1);
                            TestLong210.Check(engine.Add(frame) && engine.Position==p,"arrow pan "+size+" "+p+" "+engine.Status);
                        }
                    }
                }
            }
        }
        internal static void TestStationaryTile(Bitmap map,Size size){
            // The first view ends at world x=2045. Pan right once, then
            // allow the newly exposed tile to finish loading in place.
            Point shift=new Point(257,0);
            var world=new Rectangle(382,0,size.Width,size.Height);
            using(var first=map.Clone(new Rectangle(new Point(125,0),size),map.PixelFormat))
            using(var ready=map.Clone(world,map.PixelFormat)){
                MapControls(first,Point.Empty,-1);MapControls(ready,shift,-1);
                var tile=Rectangle.Intersect(world,new Rectangle(2048,256,256,256));
                using(var engine=new Stitcher(first,2))
                using(var loading=(Bitmap)ready.Clone()){
                    using(var g=Graphics.FromImage(loading))
                        g.FillRectangle(Brushes.Gainsboro,tile.X-world.X,tile.Y,tile.Width,tile.Height);
                    TestLong210.Check(engine.Add(loading) && engine.Position==shift,"right pan with new tile "+engine.Status);
                    var bounds=engine.Bounds;
                    bool updated=engine.Add(ready);
                    TestLong210.Check(updated && engine.Position==shift && engine.Bounds==bounds && !engine.HasHoles,"stationary refresh drift");
                    TestLong210.Check(!engine.Add(ready) && engine.Unchanged,"stationary refresh should not repeat");
                    int different=0;
                    using(var output=engine.Render()){
                        for(int y=tile.Top;y<tile.Bottom;y++)
                        for(int x=tile.Left;x<tile.Right;x++)
                            if(output.GetPixel(x-bounds.Left-125,y)!=map.GetPixel(x,y))different++;
                    }
                    TestLong210.Check(different==0,"stationary tile "+tile+" changed pixels "+different+
                        " updated="+updated+" "+engine.Status);
                }
            }
        }
        internal static void TestPanPreview(Bitmap page,Size size,bool map=false,bool refresh=false){
            // Down, turn right, return along the top, then cross the starting
            // column and turn left/down. Each turn opens a different corner.
            var route=new[]{
                new Point(0,95),new Point(0,191),new Point(127,191),new Point(257,191),
                new Point(257,97),new Point(257,0),new Point(116,0),new Point(-125,0),
                new Point(-125,96),new Point(-125,191),new Point(0,191),Point.Empty
            };
            int[] missing={0,0,127*191,257*191,257*97,0,0,125*191,125*95,0,0,0};
            var extent=new Rectangle(Point.Empty,size);
            string settings=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"long-test.ini");
            using(var form=new LongForm(extent,2,null,settings)){
                form.TopLevel=false;
                using(var first=page.Clone(new Rectangle(new Point(125,0),size),page.PixelFormat)){
                    if(map)MapControls(first,Point.Empty,-1);
                    form.engine=new Stitcher(first,2);
                }
                TestLong210.Check(form.engine.DirectionHint<0,"no direction hint");
                form.started=true;
                form.UpdatePreview();
                Rectangle anchor=form.Bounds;
                for(int i=0;i<route.Length;i++){
                    Point at=route[i];
                    string step=(refresh?"refreshing map ":map?"fixed map ":"page ")+size+" step "+i+" at "+at;
                    extent=Rectangle.Union(extent,new Rectangle(at,size));
                    var frame=page.Clone(new Rectangle(at.X+125,at.Y,size.Width,size.Height),page.PixelFormat);
                    try{
                        if(map)MapControls(frame,at,refresh?i:-1);
                        // Exercise registration without supplying the expected
                        // move. Record owns accepted frames and updates the UI.
                        bool ok=form.engine.Add(frame);
                        TestLong210.Check(ok && form.engine.Position==at && form.engine.Bounds==extent,
                            step+" registered "+form.engine.Position+" "+form.engine.Status);
                        var ready=form.BuildPreview(form.PreviewSize());
                        form.Record(frame,new SheetView(),ready);frame=null;
                        TestLong210.Check(form.preview==ready && form.total==extent.Size &&
                            form.lastPreview==at && form.Bounds==anchor,step+" preview or window drift");
                    }finally{if(frame!=null)frame.Dispose();}
                    double expected=1.0-(double)missing[i]/(extent.Width*extent.Height);
                    TestLong210.Check(Math.Abs(form.fill-expected)<1e-9 && form.holes==(missing[i]>0),step+" coverage");
                    form.CheckPanPicture(new Rectangle(at,size),extent,missing[i]>0,step);
                }
                if(refresh){
                    // Same controls, river and main roads, but unrelated city
                    // blocks and points of interest. A few matching landmarks
                    // must not let a bad frame overwrite the accepted panorama.
                    using(var other=TestLong210.StreetPlan(916))
                    using(var frame=other.Clone(new Rectangle(new Point(252,95),size),other.PixelFormat)){
                        MapControls(frame,Point.Empty,-1);
                        TestLong210.Check(!form.engine.Add(frame) && !form.engine.Unchanged &&
                            form.engine.Position.IsEmpty && form.engine.Bounds==extent,"reject unrelated shifted map");
                    }
                }
                using(var output=form.engine.Render()){
                    TestLong210.Check(output.Size==extent.Size,"completed extent "+size);
                    if(map){CheckLoadedTiles(page,output);return;}
                    for(int y=0;y<output.Height;y+=13)
                    for(int x=0;x<output.Width;x+=17)
                        if(output.GetPixel(x,y)!=page.GetPixel(x,y))
                            throw new InvalidOperationException("Panorama "+size+" pixel mismatch at "+x+","+y);
                }
            }
        }
        void CheckPanPicture(Rectangle view,Rectangle extent,bool gap,string step){
            // Picture uses a three-pixel inset. Keep the thumbnail at native
            // size and probe the middle of each edge, away from corner gaps.
            int w=preview.Width,h=preview.Height;
            using(var image=new Bitmap(w+6,h+6)){
                using(var g=Graphics.FromImage(image))Picture(g,new Rectangle(Point.Empty,image.Size));
                int l=3+(view.Left-extent.Left)*w/extent.Width,t=3+(view.Top-extent.Top)*h/extent.Height;
                int r=3+((view.Right-extent.Left)*w-1)/extent.Width,b=3+((view.Bottom-extent.Top)*h-1)/extent.Height;
                int x=(l+r)/2,y=(t+b)/2,blue=SnapUi.Accent.ToArgb();
                // A 2 px stroke can straddle the rounded projection by a pixel.
                int left=w+6,top=h+6,right=0,bottom=0;
                for(int i=0;i<image.Width;i++)if(image.GetPixel(i,y).ToArgb()==blue){left=Math.Min(left,i);right=i;}
                for(int j=0;j<image.Height;j++)if(image.GetPixel(x,j).ToArgb()==blue){top=Math.Min(top,j);bottom=j;}
                TestLong210.Check(Math.Abs(l-left)<=2 && Math.Abs(r-right)<=2 && Math.Abs(t-top)<=2 && Math.Abs(b-bottom)<=2,
                    step+" blue viewport expected "+l+","+t+","+r+","+b+" found "+left+","+top+","+right+","+bottom);
                TestLong210.Check(TestLong210.Orange(image)==gap,step+" orange gap");
            }
        }
        // Paint an offscreen synthetic frame. Never show the form or arm the
        // capture timer, native hooks or system-wide shortcut registrations.
        internal static bool TestCaptureBar(Bitmap page,int mode){
            var bounds=new Rectangle(0,0,page.Width,page.Height);
            string root=AppDomain.CurrentDomain.BaseDirectory;
            using(var form=new LongForm(bounds,mode,null,Path.Combine(root,"long-test.ini"))){
                form.TopLevel=false;
                form.ClientSize=form.u.R(0,0,764,form.BarHeight).Size;
                form.engine=new Stitcher(page,mode);form.started=true;
                if(mode==2){
                    form.engine.AddAt(page,new Point(0,158));
                    form.engine.AddAt(page,new Point(186,0));
                    form.phase=form.direction=1;
                }
                form.UpdatePreview();
                form.message=mode==0?"滚动滚轮或拖动滚动条":"在选区内滚轮向下即向右";
                for(int i=0;i<form.boxes.Length;i++){
                    if(mode!=2 && i>=5 && i<10)continue;
                    var b=form.boxes[i];
                    if(!form.ClientRectangle.Contains(b) || form.Hit(new Point(b.Left+b.Width/2,b.Top+b.Height/2))!=i)return false;
                    for(int j=0;j<i;j++){
                        if(mode!=2 && j>=5 && j<10)continue;
                        if(form.boxes[j].IntersectsWith(b))return false;
                    }
                }
                using(var bitmap=new Bitmap(form.Width,form.Height)){
                    using(var g=Graphics.FromImage(bitmap))form.PaintToolbar(g);
                    if(SnapUi.TestScale==1 && Environment.GetEnvironmentVariable("YIDE_LAYOUT_PREVIEW")=="1")
                        bitmap.Save(Path.Combine(root,"long-"+mode+".png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            return true;
        }
    }
#endif
}
