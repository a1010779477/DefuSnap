using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace DefuSnap
{
    internal static class TestTextRepair250
    {
        static void Check(bool ok,string name,ref int count)
        {
            if(!ok)throw new InvalidOperationException("Text repair: "+name);
            count++;
        }

        static bool Near(Color a,Color b,int tolerance)
        {
            return Math.Abs(a.A-b.A)<=tolerance && Math.Abs(a.R-b.R)<=tolerance &&
                Math.Abs(a.G-b.G)<=tolerance && Math.Abs(a.B-b.B)<=tolerance;
        }

        static bool Same(Bitmap patch,Bitmap source,Rectangle area,int tolerance)
        {
            if(patch.Size!=area.Size)return false;
            for(int y=0;y<patch.Height;y++)for(int x=0;x<patch.Width;x++)
                if(!Near(patch.GetPixel(x,y),source.GetPixel(x+area.X,y+area.Y),tolerance))return false;
            return true;
        }

        static Rectangle Ink(Bitmap image,Color color,out int count)
        {
            int l=image.Width,t=image.Height,r=-1,b=-1;
            count=0;
            for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++)
                if(Near(image.GetPixel(x,y),color,25)){
                    l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x);b=Math.Max(b,y);
                    count++;
                }
            return count==0?Rectangle.Empty:Rectangle.FromLTRB(l,t,r+1,b+1);
        }

        static void Lettering(bool outline,ref int count)
        {
            var patch=new Rectangle(0,0,296,102);
            Color ink=outline?Color.FromArgb(20,14,24):Color.FromArgb(245,245,251);
            Color effect=outline?Color.White:Color.FromArgb(10,8,18);
            using(var paper=new Bitmap(patch.Width,patch.Height)) {
                for(int y=0;y<patch.Height;y++)for(int x=0;x<patch.Width;x++)
                    paper.SetPixel(x,y,Color.FromArgb(96+x/14,95+y/10,123-x/15));
                using(var src=(Bitmap)paper.Clone()) {
                    using(var g=Graphics.FromImage(src))
                    using(var path=new GraphicsPath())
                    using(var family=new FontFamily("Segoe UI"))
                    using(var fill=new SolidBrush(ink))
                    using(var shade=new SolidBrush(effect))
                    using(var pen=new Pen(effect,5){LineJoin=LineJoin.Round}){
                        path.AddString("NEW",family,(int)FontStyle.Bold,74,new PointF(45,0),StringFormat.GenericTypographic);
                        g.SmoothingMode=SmoothingMode.AntiAlias;
                        if(outline)g.DrawPath(pen,path);
                        else {
                            g.TranslateTransform(1,7);
                            g.FillPath(shade,path);
                            g.ResetTransform();
                        }
                        g.FillPath(fill,path);
                    }
                    using(var template=new TextRepair.Template(src,patch))
                    using(var clean=template.Render("",null,null,0,null))
                    using(var changed=template.Render("888",null,null,0,null)){
                        int body,secondary;
                        var text=Ink(changed,ink,out body);
                        var edges=Ink(changed,effect,out secondary);
                        Check(Same(clean,paper,patch,4),"erase both tones "+outline,ref count);
                        Check(body>400 && secondary>150,"render secondary color "+outline,ref count);
                        Check(outline?edges.Left<text.Left && edges.Top<text.Top && edges.Right>text.Right:
                            edges.Bottom>=text.Bottom+3,"outline or downward shadow "+outline,ref count);
                    }
                }
            }
        }

        // Draw the specimens and references with Windows font metrics, outside
        // the repair renderer. Latin punctuation keeps its natural side bearings.
        static Bitmap Printed(string text,Size size,string family,int pixels,FontStyle style,int pitch,bool vertical)
        {
            var image=new Bitmap(size.Width,size.Height);
            using(var g=Graphics.FromImage(image))
            using(var path=new GraphicsPath())
            using(var font=new FontFamily(family))
            using(var format=new StringFormat(StringFormat.GenericTypographic)){
                g.Clear(Color.White);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(pitch==0)path.AddString(text,font,(int)style,pixels,new PointF(17,10),format);
                else for(int i=0;i<text.Length;i++)
                    path.AddString(text[i].ToString(),font,(int)style,pixels,
                        new PointF(17+(vertical?0:i*pitch),10+(vertical?i*pitch:0)),format);
                g.FillPath(Brushes.Black,path);
            }
            return image;
        }

        // Count antialiased edges proportionally. A small comma need not have
        // a single fully black pixel, and font hinting may vary across Windows.
        static Rectangle Footprint(Bitmap image,Rectangle area,out double mass)
        {
            int l=area.Right,r=area.Left,t=area.Bottom,b=area.Top;
            mass=0;
            for(int y=area.Top;y<area.Bottom;y++)for(int x=area.Left;x<area.Right;x++){
                int dark=255-image.GetPixel(x,y).R;
                mass+=dark/255d;
                if(dark<70)continue;
                l=Math.Min(l,x);r=Math.Max(r,x+1);t=Math.Min(t,y);b=Math.Max(b,y+1);
            }
            return l<r && t<b?Rectangle.FromLTRB(l,t,r,b):Rectangle.Empty;
        }

        static void SpacedChinese(bool vertical,ref int count)
        {
            const int pitch=52;
            const string before="基础数学",after="函数图像",family="Microsoft YaHei UI";
            var size=vertical?new Size(76,228):new Size(228,76);
            var area=new Rectangle(Point.Empty,size);
            string kind=vertical?"column":"wide row";
            using(var source=Printed(before,size,family,36,FontStyle.Bold,pitch,vertical))
            using(var expected=Printed(after,size,family,36,FontStyle.Bold,pitch,vertical))
            using(var template=new TextRepair.Template(source,area)){
                Check(template.Vertical==vertical,"infer "+kind+" from pixels",ref count);
                using(var strip=template.RecognitionSample(source,null))
                    Check(strip.Width>strip.Height*2,"upright OCR line "+kind,ref count);
                template.SetOriginalText(before);
                using(var patch=template.Render("基础函数",null,null,0,null,null,0,source)){
                    var first=vertical?new Rectangle(0,0,size.Width,pitch*2):new Rectangle(0,0,pitch*2,size.Height);
                    using(var cut=patch.Clone(first,PixelFormat.Format32bppArgb))
                        Check(Same(cut,source,first,0) && !Same(patch,source,area,32),
                            "retain unchanged characters "+kind,ref count);
                }
                using(var changed=template.Render(after,null,null,0,null)){
                    Check(changed.Size==size && !Same(changed,source,area,64),"replace "+kind,ref count);
                    double oldWeight=0,newWeight=0;
                    for(int i=0;i<after.Length;i++){
                        int start=8+i*pitch;
                        var cell=vertical?new Rectangle(0,start,size.Width,pitch):new Rectangle(start,0,pitch,size.Height);
                        double reference,actual;
                        var a=Footprint(expected,cell,out reference);
                        var b=Footprint(changed,cell,out actual);
                        Check(!b.IsEmpty && Math.Abs(a.Left+a.Right-b.Left-b.Right)<=14 &&
                            Math.Abs(a.Top+a.Bottom-b.Top-b.Bottom)<=14 &&
                            b.Width>=a.Width*.7 && b.Height>=a.Height*.7,
                            kind+" glyph placement "+i+" expected "+a+" got "+b,ref count);
                        oldWeight+=reference;newWeight+=actual;
                    }
                    Check(newWeight>oldWeight*.70 && newWeight<oldWeight*1.45,
                        kind+" bold ink coverage "+newWeight+"/"+oldWeight,ref count);
                }
            }
        }

        static void Latin(string before,string after,int pixels,ref int count)
        {
            const string family="Segoe UI";
            var size=new Size(before.Length>6?450:before.Length==1?55:210,pixels+34);
            var area=new Rectangle(Point.Empty,size);
            using(var source=Printed(before,size,family,pixels,FontStyle.Regular,0,false))
            using(var expected=Printed(after,size,family,pixels,FontStyle.Regular,0,false))
            using(var template=new TextRepair.Template(source,area)){
                Check(!template.Vertical,"Latin direction "+before,ref count);
                template.SetOriginalText(before);
                using(var changed=template.Render(after,family,null,0,null)){
                    double reference,actual;
                    var a=Footprint(expected,area,out reference);
                    var b=Footprint(changed,area,out actual);
                    string detail=before+" to "+after+" expected "+a+" got "+b;
                    Check(!b.IsEmpty && Math.Abs(a.Bottom-b.Bottom)<=Math.Max(3,pixels/8),
                        "baseline including punctuation and descenders "+detail,ref count);
                    Check(Math.Abs(a.Width-b.Width)<=Math.Max(2,a.Width*.16) &&
                        Math.Abs(a.Height-b.Height)<=Math.Max(2,a.Height*.22),
                        "natural glyph dimensions "+detail,ref count);
                    if(after.Length==1)Check(actual>=reference*.35 && actual<=reference*2.5,
                        "small punctuation ink "+detail,ref count);
                }
            }
        }

        static void ManualLayout(ref int count)
        {
            var area=new Rectangle(0,0,204,180);
            const string family="Microsoft YaHei UI";
            using(var source=Printed("原文字",area.Size,family,32,FontStyle.Regular,36,false))
            using(var template=new TextRepair.Template(source,area)){
                template.SetOriginalText("原文字");
                using(var column=template.Render("新内容",family,null,32,false,true,0))
                using(var row=template.Render("新内容",family,null,32,false,false,0))
                using(var spread=template.Render("新内容",family,null,32,false,false,6))
                using(var automatic=template.Render("新内容",family,null,32,false,null,0)){
                    double mass;
                    var a=Footprint(column,area,out mass);
                    var b=Footprint(row,area,out mass);
                    var c=Footprint(spread,area,out mass);
                    var d=Footprint(automatic,area,out mass);
                    Check(a.Height>a.Width*2 && b.Width>b.Height*2,"force column and row",ref count);
                    Check(c.Width>=b.Width+6 && Math.Abs(c.Height-b.Height)<=3,
                        "increase spacing without stretching glyphs",ref count);
                    Check(d.Width>d.Height*2 && Math.Abs(d.Width-b.Width)<=4,
                        "automatic layout restored after manual overrides",ref count);
                }
            }
        }

        static void ShopSign(int direction,ref int count)
        {
            // Positive means rising toward a nearer, larger right-hand letter.
            // Shear the strokes as well as moving the centers along the sign.
            const string original="招牌";
            var area=new Rectangle(0,0,180,120);
            var left=new Rectangle(0,0,90,120);
            var right=new Rectangle(90,0,90,120);
            using(var source=new Bitmap(area.Width,area.Height)){
                using(var g=Graphics.FromImage(source))
                using(var family=new FontFamily("Microsoft YaHei UI"))
                using(var format=new StringFormat(StringFormat.GenericTypographic)){
                    g.Clear(Color.FromArgb(255,238,193));
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    for(int i=0;i<2;i++)using(var path=new GraphicsPath()){
                        int side=2*i-1;
                        path.AddString(original[i].ToString(),family,(int)FontStyle.Bold,
                            58+6*side*direction,PointF.Empty,format);
                        var box=path.GetBounds();
                        float x=box.Left+box.Width/2,y=box.Top+box.Height/2;
                        float slope=-9f*direction/39;
                        using(var transform=new Matrix(1,slope,0,1,90+39*side-x,60-9*side*direction-y-slope*x))
                            path.Transform(transform);
                        g.FillPath(Brushes.MidnightBlue,path);
                    }
                }
                using(var template=new TextRepair.Template(source,area)){
                    template.SetOriginalText(original);
                    // Identical replacements isolate projection from differences
                    // in the intrinsic heights and side bearings of the glyphs.
                    using(var changed=template.Render("哈哈",null,null,0,null,null,0,source)){
                        double mass;
                        var a=Footprint(changed,left,out mass);
                        var b=Footprint(changed,right,out mass);
                        double rise=(a.Top+a.Bottom-b.Top-b.Bottom)/2d;
                        int growth=b.Height-a.Height;
                        string detail="sign "+direction+" left "+a+" right "+b;
                        Check(!Same(changed,source,area,60) && Math.Min(a.Height,b.Height)>28 &&
                            Math.Min(a.Width,b.Width)>24,"two visible replacement glyphs "+detail,ref count);
                        Check(direction==0?Math.Abs(rise)<=5:rise*direction>=7 && rise*direction<=32,
                            "preserve centerline direction "+detail,ref count);
                        Check(direction==0?Math.Abs(growth)<=6:growth*direction>=3 && growth*direction<=26,
                            "preserve near/far scale "+detail,ref count);
                    }
                }
            }
        }

        // Build both specimens directly in image pixels. The narrow sign has
        // a sloping baseline and foreshortened letters. On the heavy sign a
        // rounded 3 px stroke is part of each letter's 84 x 100 footprint.
        static Bitmap SignSample(string text,bool narrow)
        {
            const float slope=-.43f;
            int pitch=narrow?30:119;
            var image=new Bitmap(narrow?text.Length*pitch+16:254,narrow?58+13*text.Length:146);
            using(var g=Graphics.FromImage(image))
            using(var family=new FontFamily("Microsoft YaHei UI"))
            using(var format=new StringFormat(StringFormat.GenericTypographic))
            using(var pen=new Pen(Color.Black,3){LineJoin=LineJoin.Round}){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.Clear(narrow?Color.FromArgb(32,35,41):Color.White);
                for(int i=0;i<text.Length;i++)using(var glyph=new GraphicsPath()){
                    glyph.AddString(text[i].ToString(),family,(int)FontStyle.Bold,100,PointF.Empty,format);
                    var box=glyph.GetBounds();
                    float width=narrow?25:81,height=narrow?51:97;
                    float dx=(i-(text.Length-1)*.5f)*pitch;
                    float cx=image.Width*.5f+dx,cy=image.Height*.5f+(narrow?slope*dx:0);
                    float sx=width/box.Width,sy=(narrow?44:height)/box.Height;
                    using(var shape=new Matrix(sx,narrow?slope*sx:0,0,sy,0,0))glyph.Transform(shape);
                    box=glyph.GetBounds();
                    float fit=height/box.Height;
                    using(var place=new Matrix(1,0,0,fit,cx-box.X-box.Width/2,cy-(box.Y+box.Height/2)*fit))
                        glyph.Transform(place);
                    if(!narrow)g.DrawPath(pen,glyph);
                    g.FillPath(narrow?Brushes.White:Brushes.Black,glyph);
                }
                if(narrow){
                    // Reflections in the crop run counter to the real baseline.
                    g.FillRectangle(Brushes.White,2,2,3,2);
                    g.FillRectangle(Brushes.White,image.Width-5,image.Height-4,3,2);
                }
            }
            return image;
        }

        static void NarrowSign(string original,ref int count)
        {
            using(var source=SignSample(original,true))
            using(var template=new TextRepair.Template(source,new Rectangle(Point.Empty,source.Size))){
                template.SetOriginalText(original);
                using(var changed=template.Render("哈哈",null,null,0,null,null,0,source)){
                    // Exclude only the rim from measurement, whether or not
                    // the renderer elected to preserve the original specks.
                    int half=changed.Width/2;
                    var crop=new Rectangle(5,5,half-5,changed.Height-10);
                    using(var left=changed.Clone(crop,PixelFormat.Format32bppArgb))
                    using(var right=changed.Clone(new Rectangle(half,5,crop.Width,crop.Height),PixelFormat.Format32bppArgb)){
                        int pixels;
                        var a=Ink(left,Color.White,out pixels);
                        var b=Ink(right,Color.White,out pixels);
                        b.Offset(crop.Width,0);
                        double rise=(a.Top+a.Bottom-b.Top-b.Bottom)/2d;
                        double pitch=(b.Left+b.Right-a.Left-a.Right)/2d;
                        string detail="compressed "+original+" left "+a+" right "+b;
                        Check(!Same(changed,source,new Rectangle(Point.Empty,source.Size),64) &&
                            Math.Min(a.Width,b.Width)>=17 && Math.Max(a.Width,b.Width)<=33 &&
                            Math.Min(a.Height,b.Height)>=38 && Math.Max(a.Height,b.Height)<=64,
                            "retain narrow glyph proportions "+detail,ref count);
                        Check(Math.Abs(pitch-30)<=7 && Math.Abs(b.Right-a.Left-55)<=12,
                            "retain pitch and two-letter span "+detail,ref count);
                        Check(rise>=7 && rise<=21 && Math.Abs(rise-pitch*.43)<=6,
                            "rise follows letters rather than edge highlights "+detail,ref count);
                    }
                }
            }
        }

        static void HeavySign(ref int count)
        {
            const string original="鲤岛",replacement="哈哈",family="Microsoft YaHei UI";
            using(var source=SignSample(original,false))
            using(var reference=SignSample(replacement,false))
            using(var template=new TextRepair.Template(source,new Rectangle(Point.Empty,source.Size))){
                template.SetOriginalText(original);
                var area=new Rectangle(Point.Empty,source.Size);
                using(var changed=template.Render(replacement,null,null,0,null,null,0,source)){
                    double leftMass,rightMass,expected;
                    var a=Footprint(changed,new Rectangle(0,0,127,area.Height),out leftMass);
                    var b=Footprint(changed,new Rectangle(127,0,127,area.Height),out rightMass);
                    Footprint(reference,area,out expected);
                    double pitch=(b.Left+b.Right-a.Left-a.Right)/2d;
                    string detail="heavy sign left "+a+" right "+b;
                    Check(!Same(changed,source,area,64) && Math.Abs(pitch-119)<=12,
                        "preserve spaced character centers "+detail,ref count);
                    Check(Math.Abs(a.Width-84)<=12 && Math.Abs(b.Width-84)<=12 &&
                        Math.Abs(a.Height-100)<=14 && Math.Abs(b.Height-100)<=14,
                        "retain heavy letter dimensions "+detail,ref count);
                    double actual=leftMass+rightMass;
                    Check(actual>=expected*.76 && actual<=expected*1.35,
                        "retain thick strokes "+actual+"/"+expected,ref count);
                }
                using(var regular=template.Render(replacement,family,null,0,false))
                using(var bold=template.Render(replacement,family,null,0,true)){
                    double light,heavy;
                    Footprint(regular,area,out light);
                    Footprint(bold,area,out heavy);
                    Check(light>0 && heavy>light*1.08,"manual weight overrides heavy source "+light+"/"+heavy,ref count);
                }
                // A stripe of the same colour as the letters should not set
                // their cap height or convert bold strokes to thin serifs.
                using(var g=Graphics.FromImage(source))g.FillRectangle(Brushes.Black,3,3,246,5);
                using(var loose=new TextRepair.Template(source,area)){
                    loose.SetOriginalText("鲤！岛");
                    using(var result=loose.Render(replacement,null,null,0,null)){
                        double observed,expected;
                        var body=new Rectangle(0,12,area.Width,area.Height-12);
                        var a=Footprint(result,body,out observed);
                        var b=Footprint(reference,body,out expected);
                        Check(Math.Abs(a.Top-b.Top)<=5 && Math.Abs(a.Bottom-b.Bottom)<=5 &&
                            Math.Abs(a.Width-b.Width)<=9 && observed>=expected*.75,
                            "ignore upper rail when matching bold sign "+a+" vs "+b,ref count);
                    }
                }
            }
        }

        static void CompressedSign(ref int count)
        {
            // Simulate chroma bleed beside the strokes of a compressed sign.
            // The gray rim must not be used to interpolate the erased letters.
            var red=Color.FromArgb(159,85,75);
            var gray=Color.FromArgb(132,92,86);
            foreach(var ink in new[]{Color.White,Color.FromArgb(244,227,192)}){
                using(var source=new Bitmap(116,226)){
                    using(var g=Graphics.FromImage(source))
                    using(var rim=new SolidBrush(gray))
                    using(var edge=new SolidBrush(Color.FromArgb(ink.R-6,ink.G-4,ink.B-4)))
                    using(var body=new SolidBrush(ink)){
                        g.Clear(red);
                        foreach(int y in new[]{20,128}){
                            g.FillRectangle(rim,19,y-3,78,84);
                            g.FillRectangle(edge,22,y,72,78);
                            g.FillRectangle(body,24,y+2,68,74);
                        }
                        // The last stroke touches a corner in a tight selection.
                        g.FillRectangle(body,88,200,28,26);
                    }
                    source.SetPixel(1,112,gray);
                    using(var template=new TextRepair.Template(source,new Rectangle(Point.Empty,source.Size)))
                    using(var erased=template.Render("",null,null,0,null))
                    using(var changed=template.Render("哈哈",null,null,0,null)){
                        Check(template.Ink.ToArgb()==ink.ToArgb(),"sample exact dominant ink",ref count);
                        int wrong=0,exact=0;
                        for(int y=0;y<source.Height;y++)for(int x=0;x<source.Width;x++){
                            if(erased.GetPixel(x,y).ToArgb()!=(x==1 && y==112?gray:red).ToArgb())wrong++;
                            if(changed.GetPixel(x,y).ToArgb()==ink.ToArgb())exact++;
                        }
                        Check(wrong==0,"no gray stroke residue and unrelated pixels intact",ref count);
                        Check(exact>100,"paint with sampled ink",ref count);
                    }
                }
            }
        }

        static void EnlargedCaption(ref int count)
        {
            var paper=Color.FromArgb(53,167,255);
            using(var source=new Bitmap(210,84))
            using(var jpeg=new System.IO.MemoryStream()){
                using(var g=Graphics.FromImage(source))
                using(var font=new Font("Microsoft YaHei UI",36,FontStyle.Regular,GraphicsUnit.Pixel)){
                    g.Clear(paper);
                    g.TextRenderingHint=TextRenderingHint.AntiAlias;
                    g.DrawString("更多应用",font,Brushes.White,23,20,StringFormat.GenericTypographic);
                }
                source.Save(jpeg,ImageFormat.Jpeg);jpeg.Position=0;
                using(var small=new Bitmap(jpeg))
                using(var first=new Bitmap(small,735,294))
                using(var enlarged=new Bitmap(first,1649,659))
                foreach(var image in new[]{small,enlarged}){
                    int l=image.Width,r=0,t=image.Height,b=0;
                    for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++)
                        if(image.GetPixel(x,y).R>180){
                            l=Math.Min(l,x);r=Math.Max(r,x);
                            t=Math.Min(t,y);b=Math.Max(b,y);
                        }
                    foreach(int pad in new[]{0,image.Width/70}){
                        var area=Rectangle.FromLTRB(l-pad,t-pad,r+1+pad,b+1+pad);
                        using(var template=new TextRepair.Template(image,area))
                        using(var blank=template.Render("",null,null,0,null)){
                            int worst=0;
                            int step=Math.Max(1,image.Width/420);
                            for(int y=0;y<blank.Height;y+=step)for(int x=0;x<blank.Width;x+=step){
                                if(image.GetPixel(x+area.X,y+area.Y).R<=180)continue;
                                var c=blank.GetPixel(x,y);
                                worst=Math.Max(worst,Math.Abs(c.R-paper.R)+Math.Abs(c.G-paper.G)+Math.Abs(c.B-paper.B));
                            }
                            Check(worst<=22,"remove old blue caption strokes "+image.Width+" pad "+pad+" error "+worst,ref count);
                            Check(Near(template.Ink,Color.White,16),"preserve sampled light caption "+template.Ink,ref count);
                        }
                    }
                }
            }
        }

        static void WarmInk(ref int count)
        {
            // The actual body is slightly warm, with scattered brighter JPEG
            // highlights. Automatic colour must not promote them to white.
            using(var src=new Bitmap(192,66)) {
                using(var g=Graphics.FromImage(src))g.Clear(Color.FromArgb(53,167,255));
                for(int x=12;x<180;x++)for(int y=13;y<53;y++) {
                    int jitter=(x*13+y*17)%7;
                    if(x%42<13)continue;
                    src.SetPixel(x,y,(x+y)%23==0?Color.White:Color.FromArgb(249+jitter,246+jitter,233+jitter));
                }
                using(var template=new TextRepair.Template(src,new Rectangle(Point.Empty,src.Size)))
                using(var auto=template.Render("截图应用",null,null,0,null))
                using(var manual=template.Render("截图应用",null,Color.White,0,null)){
                    Check(template.Ink.R-template.Ink.B>=10 && template.Ink.B>=230,
                        "keep warm body despite highlights "+template.Ink,ref count);
                    int warm=0,white=0;
                    for(int x=0;x<src.Width;x++)for(int y=0;y<src.Height;y++){
                        if(auto.GetPixel(x,y).ToArgb()==template.Ink.ToArgb())warm++;
                        if(manual.GetPixel(x,y).ToArgb()==Color.White.ToArgb())white++;
                    }
                    Check(warm>60 && white>60,"manual white bypasses colour matching",ref count);
                }
            }
        }

        static void KeepPaperDetails(ref int count)
        {
            foreach(bool stripes in new[]{false,true})
            using(var paper=new Bitmap(172,64)){
                for(int y=0;y<paper.Height;y++)for(int x=0;x<paper.Width;x++){
                    int tone=stripes?(x/6%2)*22:x/13;
                    paper.SetPixel(x,y,Color.FromArgb(52+tone,154+tone,226+tone));
                }
                var area=new Rectangle(Point.Empty,paper.Size);
                using(var image=(Bitmap)paper.Clone()){
                    using(var g=Graphics.FromImage(image)){
                        g.FillRectangle(Brushes.White,30,11,17,44);
                        g.FillRectangle(Brushes.White,125,11,17,44);
                    }
                    using(var template=new TextRepair.Template(image,area))
                    using(var blank=template.Render("",null,null,0,null)){
                        if(!stripes)Check(Same(blank,paper,area,2),"keep shallow background ramp",ref count);
                        else Check(blank.GetPixel(27,30)==paper.GetPixel(27,30) &&
                            blank.GetPixel(50,30)==paper.GetPixel(50,30),"keep adjacent background pattern",ref count);
                    }
                }
            }
        }

        internal static int Run()
        {
            int count=0,n;
            var area=new Rectangle(11,7,256,52);
            foreach(int test in new[]{0,1,2,3}) {
                var pixel=test==1?PixelFormat.Format24bppRgb:PixelFormat.Format32bppArgb;
                var ink=test==0?Color.FromArgb(34,38,42):test==1?Color.White:
                    test==2?Color.FromArgb(206,17,34):Color.Gold;
                using(var paper=new Bitmap(280,69,pixel)) {
                    using(var g=Graphics.FromImage(paper))g.Clear(Color.Magenta);
                    for(int y=0;y<area.Height;y++)for(int x=0;x<area.Width;x++) {
                        int noise=(x*3+y*7)%5-2;
                        Color c=test==0?Color.White:test==1?Color.FromArgb(23,34,45):
                            test==2?Color.FromArgb(212+x/8,215+y/3,227-x/9):
                            Color.FromArgb(33+noise,55+noise,88+noise);
                        paper.SetPixel(area.X+x,area.Y+y,c);
                    }
                    if(test==0)using(var g=Graphics.FromImage(paper))
                        g.DrawRectangle(Pens.Black,area.X+2,area.Y+2,area.Width-5,area.Height-5);
                    using(var src=(Bitmap)paper.Clone()) {
                        using(var g=Graphics.FromImage(src))
                        using(var brush=new SolidBrush(ink))
                        using(var font=new Font("Microsoft YaHei UI",24,FontStyle.Bold,GraphicsUnit.Pixel)){
                            g.TextRenderingHint=TextRenderingHint.AntiAlias;
                            g.DrawString("初始 123",font,brush,area.X+32,area.Y+8);
                        }
                        using(var before=(Bitmap)src.Clone())
                        using(var template=new TextRepair.Template(src,area))
                        using(var preview=template.Render("替换 456",null,null,0,null))
                        using(var erased=template.Render("",null,null,0,null)){
                            Check(Same(erased,paper,area,6),"remove old ink and preserve paper "+test,ref count);
                            Check(Same(src,before,new Rectangle(Point.Empty,src.Size),0),"source unchanged "+test,ref count);
                            var box=Ink(preview,ink,out n);
                            Check(preview.Size==area.Size && n>60,"auto color and dimensions "+test,ref count);
                            Check(box.Height>=15 && box.Height<=30 && box.Left>16 && box.Right<180,
                                "follow source text size and position "+test,ref count);
                            using(var light=template.Render("888", "Segoe UI",Color.Blue,17,false))
                            using(var heavy=template.Render("888", "Segoe UI",Color.Blue,17,true)) {
                                int a,b;
                                var small=Ink(light,Color.Blue,out a);
                                Ink(heavy,Color.Blue,out b);
                                Check(a>0 && b>a && small.Height<box.Height,"manual size, weight and ink "+test,ref count);
                            }
                            preview.SetPixel(12,12,Color.Fuchsia);
                            using(var blank=template.Render(" ",null,null,0,null))
                                Check(Same(blank,erased,new Rectangle(Point.Empty,area.Size),0),
                                    "preview cannot contaminate template "+test,ref count);
                        }
                    }
                }
            }
            using(var empty=new Bitmap(80,28)) {
                using(var template=new TextRepair.Template(empty,new Rectangle(0,0,80,28)))
                using(var patch=template.Render("新字",null,null,0,null)) {
                    Ink(patch,Color.Black,out n);
                    Check(n>0 && patch.GetPixel(0,0).A==0,"transparent paper and empty original",ref count);
                }
                bool failed=false;
                try { using(var template=new TextRepair.Template(empty,new Rectangle(1,0,80,28))) {} }
                catch(ArgumentOutOfRangeException){failed=true;}
                Check(failed,"reject out-of-bounds selection",ref count);
            }
            Lettering(false,ref count);
            Lettering(true,ref count);
            CompressedSign(ref count);
            EnlargedCaption(ref count);
            WarmInk(ref count);
            KeepPaperDetails(ref count);
            SpacedChinese(true,ref count);
            SpacedChinese(false,ref count);
            Latin("TEST","gypq",40,ref count);
            Latin("Total: $1,250.50!","Value: $9,870.25?",32,ref count);
            Latin("ABC",".",34,ref count);
            Latin(".",",",22,ref count);
            Latin(":",";",36,ref count);
            Latin("i","j",36,ref count);
            ManualLayout(ref count);
            ShopSign(1,ref count);
            ShopSign(-1,ref count);
            ShopSign(0,ref count);
            NarrowSign("天猫",ref count);
            NarrowSign("天猫超市",ref count);
            HeavySign(ref count);
            return count;
        }
    }
}
