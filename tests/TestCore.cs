using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace DefuSnap
{
    // The test executable and every file it writes live in one fresh directory.
    internal static class TestCore
    {
        static readonly string Folder = AppDomain.CurrentDomain.BaseDirectory;
        static int checks;

        static void Check(bool passed, string description)
        {
            if (!passed) throw new InvalidOperationException(description);
            checks++;
        }

        static void Preferences()
        {
            var prefs = new QuickPreferences(Folder);
            Check(prefs.Seconds == 3 && !prefs.DelayHotkey, "First run countdown");
            Check(string.Join(",", prefs.Slots) == "snap,delay,history", "Default shortcuts");
            foreach (int seconds in new[]{1,2,3,4,5,6,7,8,9,10,11,37,60,100,600,999}) {
                var slots = new[]{"images", "pins", seconds % 2 == 1 ? "delay" : "settings"};
                bool useKey = seconds % 2 == 0;
                Check(prefs.Save(seconds, useKey, slots), "Save delay " + seconds);
                prefs = new QuickPreferences(Folder);
                Check(prefs.Seconds == seconds && prefs.DelayHotkey == useKey, "Restore delay and key");
                Check(string.Join(",", prefs.Slots) == string.Join(",", slots), "Restore shortcuts");
                int duration = seconds * 1000;
                Check(CountdownBadge.SecondsLeft(duration, 0) == seconds &&
                      CountdownBadge.SecondsLeft(duration, duration - 1) == 1 &&
                      CountdownBadge.SecondsLeft(duration, duration) == 0 &&
                      CountdownBadge.SecondsLeft(duration, duration + 37) == 0, "Countdown boundary");
            }
            Check(!prefs.Save(0, false, null) && !prefs.Save(1000, true, null), "Out-of-range delay");
            Check(new QuickPreferences(Folder).Seconds == 999, "Invalid change must not overwrite stored delay");
            File.WriteAllLines(Path.Combine(Folder,"quick.ini"), new[]{"-1","0","pins,pins,unknown"});
            prefs = new QuickPreferences(Folder);
            Check(prefs.Seconds == 3 && string.Join(",", prefs.Slots) == "pins,snap,delay", "Repair damaged settings");
            var screen = new Rectangle(-1080, -200, 1080, 1800);
            foreach (int x in new[]{screen.Left, screen.Right-90})
            foreach (int y in new[]{screen.Top, screen.Bottom-90}) {
                var ball = new Rectangle(x,y,90,90);
                float scale;
                var panel = QuickBall.Place(ball, screen, new Size(392,362), 1.5f, out scale);
                Check(screen.Contains(panel) && !panel.IntersectsWith(ball), "Shortcut panel at screen edge");
            }
        }

        static void Migration()
        {
            string root = Path.Combine(Folder,"migration");
            string trial = Directory.CreateDirectory(Path.Combine(root,"preview210")).FullName;
            string options = Path.Combine(root,"options.ini");
            foreach(string name in new[]{"options.ini","drawing.ini","quick.ini"})
                File.WriteAllText(Path.Combine(trial,name),"trial");
            ReleasePreferences.ImportNewSettings(root,options);
            foreach(string name in new[]{"options.ini","drawing.ini","quick.ini"})
                Check(!File.Exists(Path.Combine(root,name))&&File.ReadAllText(Path.Combine(trial,name))=="trial",
                    "2.1 trial files must remain isolated: "+name);
            string old = Directory.CreateDirectory(Path.Combine(root,"preview130")).FullName;
            string preview = Path.Combine(root,"preview-130.ini");
            string quick = Path.Combine(root,"quick.ini");
            string drawing = Path.Combine(root,"drawing.ini");
            string history = Path.Combine(root,"history");
            var stable = new[]{"119","15","2","1","3","42","87","0"};
            var beta = new[]{"120","60","0","0","2","18","95","1","1","0","1",history};

            File.WriteAllLines(options,stable);
            File.WriteAllLines(preview,beta);
            File.WriteAllLines(Path.Combine(old,"quick.ini"),new[]{"4","1","snap,images,delay"});
            File.WriteAllLines(Path.Combine(old,"drawing.ini"),new[]{"6","-1","-1","0","-1"});
            ReleasePreferences.ImportNewSettings(root,options);
            string[] merged = File.ReadAllLines(options);
            Check(merged.Length == 12,"Upgrade settings length");
            for (int i = 0; i < merged.Length; i++)
                Check(merged[i] == (i < stable.Length ? stable[i] : beta[i]),"Wrong source for option " + i);
            Check(File.ReadAllText(quick) == File.ReadAllText(Path.Combine(old,"quick.ini")), "Seed missing shortcuts");
            Check(File.ReadAllText(drawing) == File.ReadAllText(Path.Combine(old,"drawing.ini")), "Seed missing pen settings");

            merged[10] = "0";
            File.WriteAllLines(options,merged);
            File.WriteAllLines(quick,new[]{"9","0","settings,help,pins"});
            File.WriteAllLines(drawing,new[]{"8","-1","-1","0","-1"});
            string[] files = {options,quick,drawing,preview};
            string[] saved = Array.ConvertAll(files,File.ReadAllText);
            ReleasePreferences.ImportNewSettings(root,options);
            for (int i = 0; i < files.Length; i++)
                Check(File.ReadAllText(files[i]) == saved[i], "Unexpected overwrite of " + Path.GetFileName(files[i]));

            string fresh = Path.Combine(root,"fresh.ini");
            ReleasePreferences.ImportNewSettings(root,fresh);
            Check(File.ReadAllText(fresh) == File.ReadAllText(preview), "First stable install from preview");
            beta[11] = "relative";
            File.WriteAllLines(preview,beta);
            File.WriteAllLines(options,stable);
            ReleasePreferences.ImportNewSettings(root,options);
            Check(File.ReadAllLines(options).Length == 8, "Invalid preview history path must be ignored");
        }

        // Repeated cells with unique blocks exercise registration without a
        // native scroll offset, a spreadsheet application, fonts or user files.
        static Bitmap Grid(int width, int height)
        {
            var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var random = new Random(130);
            using (var g = Graphics.FromImage(image)) {
                g.Clear(Color.White);
                for (int y = 0; y < height; y += 27)
                for (int x = 0; x < width; x += 93) {
                    g.DrawRectangle(Pens.SlateGray,x,y,93,27);
                    for (int i = 0; i < 7; i++)
                        g.FillRectangle(Brushes.DarkBlue,x+4+i*12,y+6,random.Next(3,10),random.Next(4,16));
                }
            }
            return image;
        }

        static void CheckImage(Bitmap expected, Bitmap actual)
        {
            Check(expected.Size == actual.Size, "Lost image extent");
            for (int y = 0; y < actual.Height; y += 7)
            for (int x = 0; x < actual.Width; x += 11)
                if (expected.GetPixel(x,y) != actual.GetPixel(x,y))
                    throw new InvalidOperationException("Pixel mismatch at " + x + "," + y);
            int lastX = actual.Width-1, lastY = actual.Height-1;
            Check(expected.GetPixel(lastX,lastY) == actual.GetPixel(lastX,lastY), "Final pixel");
        }

        static void Scroll(int dx, int dy)
        {
            const int width = 512, height = 320, moves = 8;
            int x = Math.Max(0,-dx*moves), y = Math.Max(0,-dy*moves);
            using (var sheet = Grid(width+Math.Abs(dx)*moves, height+Math.Abs(dy)*moves))
            using (var first = sheet.Clone(new Rectangle(x,y,width,height), sheet.PixelFormat))
            using (var engine = new Stitcher(first, dx == 0 ? 0 : 1)) {
                for (int i = 1; i <= moves; i++) {
                    var rect = new Rectangle(x+i*dx,y+i*dy,width,height);
                    using (var frame = sheet.Clone(rect,sheet.PixelFormat)) {
                        Check(engine.Add(frame), "Register frame " + (i+1) + " " + engine.Status);
                        Check(engine.Position == new Point(i*dx,i*dy), "Registration drift");
                    }
                }
                Check(!engine.HasHoles && !engine.AtLimit, "Missing span");
                using (var result = engine.Render()) CheckImage(sheet,result);
            }
        }

        static void FillGap()
        {
            using (var sheet = Grid(480,320))
            using (var first = sheet.Clone(new Rectangle(0,0,320,200),sheet.PixelFormat))
            using (var engine = new Stitcher(first,2)) {
                foreach (var location in new[]{new Point(0,120),new Point(160,120),new Point(160,0)}) {
                    Point step = Point.Subtract(location, (Size)engine.Position);
                    using (var frame = sheet.Clone(new Rectangle(location,first.Size),sheet.PixelFormat))
                        Check(engine.AddAt(frame,step), "Panorama step");
                    if (location == new Point(160,120)) {
                        Check(engine.HasHoles && engine.Gap.HasValue, "Uncaptured corner");
                        engine.LockBounds = true;
                    }
                }
                Check(!engine.HasHoles && engine.Coverage == 1, "Panorama coverage");
                using (var result = engine.Render()) CheckImage(sheet,result);
            }
        }

        static void Dimensions()
        {
            var thirdFrame = new Size(7680,8640); // 8K viewport, two half-height scrolls
            Check(Stitcher.FitsCanvas(thirdFrame), "Third frame should fit");
            Check(Stitcher.OutputSize(thirdFrame) == new Size(7542,8485), "Scale oversized output");
            Check(Stitcher.OutputSize(new Size(8000,8000)) == new Size(8000,8000), "Keep native detail");
            Check(Stitcher.OutputSize(new Size(180000,600)) == new Size(60000,200), "Longest edge");
            Check(Stitcher.FitsCanvas(new Size(480000,128)) && !Stitcher.FitsCanvas(new Size(480001,128)), "Canvas edge");
            int maxHeight = Environment.Is64BitProcess ? 64000 : 8000;
            Check(Stitcher.FitsCanvas(new Size(16000,maxHeight)) &&
                !Stitcher.FitsCanvas(new Size(16000,maxHeight+1)), "Architecture-specific area budget");
            if(Environment.Is64BitProcess){
                Check(Stitcher.FitsCanvas(new Size(32000,32000)) &&
                      Stitcher.OutputSize(new Size(32000,32000))==new Size(8000,8000),"large square map");
            }
            // Traverse two edges of the largest supported rectangle without
            // allocating the untouched interior or rendering a huge bitmap.
            int width=Environment.Is64BitProcess?32000:16000;
            int height=Environment.Is64BitProcess?32000:8000;
            using(var tile=new Bitmap(256,256))
            using(var g=Graphics.FromImage(tile)){
                g.Clear(Color.RoyalBlue);
                using(var engine=new Stitcher(tile,2)){
                    bool ok=true;
                    while(ok && engine.Size.Height<height)ok=engine.AddAt(tile,new Point(0,-Math.Min(208,height-engine.Size.Height)));
                    while(ok && engine.Size.Width<width)ok=engine.AddAt(tile,new Point(Math.Min(208,width-engine.Size.Width),0));
                    Check(ok && engine.Size==new Size(width,height) && engine.HasHoles,"sparse map large perimeter");
                    double missing=(double)(width-tile.Width)*(height-tile.Height)/(width*height);
                    Check(Math.Abs(1-engine.Coverage-missing)<1e-9,"large map coverage");
                    var position=engine.Position;
                    Check(!engine.AddAt(tile,new Point(1,0)) && engine.AtLimit && engine.Position==position,
                        "preserve accepted tiles after capacity warning");
                    using(var small=engine.Preview(256,256,false)){
                        Check(small.GetPixel(0,0).ToArgb()==Color.RoyalBlue.ToArgb() &&
                            small.GetPixel(small.Width-1,small.Height-1).ToArgb()==Color.White.ToArgb(),"large map preview");
                    }
                }
            }

            // Exercise the resampler with a reduced output budget so x86 CI
            // does not need to allocate a full 8K canvas.
            using (var tile = new Bitmap(128,128))
            using (var g = Graphics.FromImage(tile)) {
                g.Clear(Color.Blue);
                using (var engine = new Stitcher(tile,0)) {
                    g.Clear(Color.Red);
                    Check(engine.AddAt(tile,new Point(0,128)), "Stack color blocks");
                    using (var small = engine.Render(64*128)) {
                        Check(small.Size == new Size(64,128), "Scaled dimensions");
                        Check(small.GetPixel(0,0).ToArgb() == Color.Blue.ToArgb() &&
                              small.GetPixel(63,127).ToArgb() == Color.Red.ToArgb(), "Scaled output must include both ends");
                    }
                }
            }
        }

        static void Collage()
        {
            string[] paths = { Path.Combine(Folder,"one.png"), Path.Combine(Folder,"two.png") };
            using (var first = Grid(256,96)) first.Save(paths[0],ImageFormat.Png);
            using (var second = Grid(96,192)) second.Save(paths[1],ImageFormat.Png);
            var sources = CollageSource.Load(paths,CancellationToken.None);
            try {
                var sheet = new CollageSheet(sources);
                sheet.Pieces[0].BorderWidth = 5;
                sheet.Pieces[1].BorderWidth = 2;
                sheet.Pieces[0].BorderColor = Color.Red;
                foreach (var mode in new[]{CollageMode.Horizontal,CollageMode.Vertical}) {
                    sheet.Mode = mode;
                    var layout = sheet.Layout();
                    var a = layout.Blocks[0];
                    var b = layout.Blocks[1];
                    Check(sheet.Horizontal ? a.OuterHeight == b.OuterHeight : a.OuterWidth == b.OuterWidth, "Align framed edges");
                    using (var output = layout.Render(CancellationToken.None))
                        Check(output.GetPixel(1,1).ToArgb() == Color.Red.ToArgb(), "Individual border");
                }
            } finally {
                foreach (var source in sources) source.Dispose();
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try {
                string arch = Environment.Is64BitProcess ? "x64" : "x86";
                if(args.Length==2 && args[0]==arch && args[1]=="--tray-collage"){
                    TestTrayCollage280.Run();
                    return 0;
                }
                Check(args.Length == 1 && args[0] == arch, "Unexpected process architecture");
                var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Program).Assembly.Location);
                Check(version.ProductVersion=="2.8.0" && version.FileVersion=="2.8.0.0" &&
                    version.Comments==AppLog.Product && AppLog.Product=="一得截图工具 2.8.0 正式版","release metadata");
                LocalCodeReader.Register();
                checks+=TestOpen280.Run();
                TestWindowImageDrop280.Run();
                checks+=TestTaskbarDrop280.Run();
                checks+=TestCollageEdit280.Run();
                checks+=TestShelfOcr280.Run();
                checks+=EditorForm.TestHighlighter280();
                checks+=EditorForm.TestEditor270();
                checks+=EditorForm.TestMosaic270();
                checks+=TestRepair270.Run();
                checks+=EditorForm.TestCapture230();
                TestTransforms230.Run();
                checks+=TestMarkDialog230.Run();
                checks+=TestQuickSetting240.Run();
                checks+=EditorForm.TestQuickCapture240();
                checks+=TestHotkeyUi250.Run();
                checks+=TestRack250.Run();
                checks+=TestTextRepair250.Run();
                checks+=TestTextRepair260.Run();
                checks+=EditorForm.TestCodeDots250();
                checks+=BarcodeRegression270.Run();
                checks+=EditorForm.TestRepair250();
                checks+=EditorForm.TestRepairZoom260();
                checks+=EditorForm.TestRepairLasso260();
                checks+=EditorForm.TestArrow250();
                checks+=EditorForm.TestArrowHistory250();
                checks+=EditorForm.TestNumber250();
                checks+=EditorForm.TestNumberHistory250();
                checks+=EditorForm.TestDistanceArrow250();
                checks+=TestFineRotate250.Run();
                checks+=TestHotGestures250.Run();
                checks+=TestBall260.Run();
                checks+=TestOcr260.Run();
                checks+=EditorForm.TestEditor260();
                checks+=TestPins230.Run();
                checks+=TestHotkeys230.Run();
                Migration();
                Preferences();
                Scroll(0,117); Scroll(0,-117); Scroll(201,0); Scroll(-201,0);
                FillGap();
                Dimensions();
                Collage();
                checks+=EditorForm.TestEditing();
                checks+=EditorForm.TestToolPreferences();
                checks+=TestV140.Run();
                checks+=TestPinStack.Run();
                checks+=TestClipboardPin.Run();
                checks+=TestGlobalHotkeys.Run();
                checks+=TestEditor210.Run();
                checks+=TestLong210.Run();
                checks+=TestAutoPan.Run();
                checks+=TestWordPan.Run();
                checks+=TestFastPan.Run();
                checks+=TestPins210.Run();
                checks+=TestHistory210.Run();
                TestLens220.Run();
                TestLong220.Run();
                TestTheme220.Run();
                checks+=TestPreferences220.Run();
                checks+=TestTimeWatermark.Run();
                checks+=SettingsForm.TestWatermarkSettings();
                checks+=EditorForm.TestWatermarkCapture();
                checks+=TestWatermarkImages.Run();
                checks+=TestCustomWatermark.Run();
                checks+=SettingsForm.TestOtherWatermarkSettings();
                checks+=EditorForm.TestOtherWatermarkCapture();
                checks+=TestLayout.Run();
                if(TestHistory.Main(new[]{"ui","stress"})!=0)throw new InvalidOperationException("History checks");
                Console.WriteLine("PASS {0} ({1} checks): core, editor, shortcuts, HDR, plus separate history checks",arch,checks);
                return 0;
            } catch (Exception error) {
                Console.Error.WriteLine(error);
                return 1;
            }
        }
    }
}
