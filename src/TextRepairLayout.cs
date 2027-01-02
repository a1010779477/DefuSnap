using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace DefuSnap
{
    internal static partial class TextRepair
    {
        // The direction, bearings and pen widths are properties of the source,
        // independent of what the user types into the preview.
        sealed class Layout
        {
            readonly int width,height;
            readonly byte[] coverage;
            readonly Rectangle ink;
            readonly Rectangle[] runs,cells;
            readonly TextPlane plane;
            Rectangle[] levelOutlines;
            Rectangle[] LevelOutlines
            {
                get { return levelOutlines ?? (levelOutlines=plane.Outlines(coverage,width)); }
            }
            readonly Heading heading;
            readonly float stem,bar;
            internal readonly bool Vertical;
            internal readonly float Softness;
            internal readonly int SmallInkContrast;
            string original,matched;
            FontStyle matchedStyle;
            float matchedDensity=1;

            internal Layout(int w,int h,byte[] mask,Rectangle bounds,TextPlane perspective=null,Heading title=null)
            {
                width=w;height=h;coverage=mask;
                plane=perspective;
                heading=title;
                ink=plane!=null?plane.Bounds:bounds.IsEmpty?new Rectangle(0,0,w,h):bounds;
                if(mask==null) { runs=cells=new Rectangle[0]; return; }
                if(plane!=null && plane.IsLevel && plane.Boxes.Length>2 &&
                    Array.Exists(plane.Boxes,b=>b.Width<plane.Height*.75f)) {
                    // The high-contrast cores can split two adjacent characters
                    // into three plausible boxes. Validate their spacing against
                    // the visible ink before OCR, matching and placement diverge.
                    var visible=Islands(false,bounds,128);
                    plane=plane.CheckSpacing(JoinParts(visible,false));
                    if(plane!=perspective){
                        ink=plane.Bounds;
                        runs=visible;
                        levelOutlines=plane.Boxes;
                    }
                }
                // A narrow I, a colon or an exclamation point is not a column.
                if(plane==null && heading==null && ink.Height>ink.Width*1.38f) {
                    var rows=Islands(true);
                    int large=0;
                    foreach(Rectangle r in rows)
                        if(r.Height>=ink.Width*.46f && r.Width>=ink.Width*.44f)large++;
                    // The dot and stem of i, ! and : are two compact solid
                    // islands even in a very tall crop. Look inside the boxes.
                    bool dotted=rows.Length==2 && Dense(rows[0]) && Dense(rows[1]);
                    Vertical=large>=2 && !dotted && (ink.Width>=6 || ink.Height>ink.Width*2.7f);
                    if(Vertical)runs=rows;
                }
                if(runs==null)runs=Islands(false);
                cells=heading!=null?heading.Cells:plane==null?JoinParts(runs,Vertical):plane.Boxes;
                float sharpX,sharpY;
                stem=Thickness(false,out sharpX);
                bar=Thickness(true,out sharpY);
                float contrast=(sharpX+sharpY)*.5f;
                Softness=Math.Max(0,Math.Min(1,(.77f-contrast)*4));
                // A magnified screenshot can have a transition several pixels
                // wide. Estimate its width from the two-sided edge gradient,
                // capped by the thinner stroke so counters stay open.
                if(contrast>0 && contrast<.38f && Math.Min(stem,bar)>=5)
                    Softness=Math.Max(1,Math.Min(Math.Min(stem,bar)*.25f,Math.Min(10,.51f/contrast)));
                // With one- or two-pixel strokes the two edges overlap. Their
                // small gradient is often just antialiasing, not optical blur.
                // Measure mean opacity weighted by ink, ignoring empty margins.
                if(heading==null && (plane==null || plane.IsLevel) &&
                    (Vertical?ink.Width:ink.Height)<=26 && Math.Min(stem,bar)<=2.5f) {
                    long mass=0,energy=0;
                    var sample=Rectangle.Intersect(new Rectangle(0,0,w,h),Rectangle.Inflate(ink,1,1));
                    for(int y=sample.Top;y<sample.Bottom;y++)for(int x=sample.Left;x<sample.Right;x++) {
                        int a=mask[y*w+x];
                        if(a<8)continue;
                        mass+=a;energy+=a*a;
                    }
                    if(mass>0)SmallInkContrast=(int)(energy/mass);
                }
            }

            bool Dense(Rectangle box)
            {
                int count=0;
                for(int y=box.Top;y<box.Bottom;y++)for(int x=box.Left;x<box.Right;x++)
                    if(coverage[y*width+x]>=128)count++;
                return count>=box.Width*box.Height*.66f;
            }

            // Project the foreground on an axis, retaining the actual ink box
            // on the other axis (periods and letter descenders have a baseline).
            Rectangle[] Islands(bool column,Rectangle? area=null,int threshold=124)
            {
                var result=new List<Rectangle>();
                var region=area??ink;
                int start=column?region.Top:region.Left,end=column?region.Bottom:region.Right;
                int lo=column?region.Left:region.Top,hi=column?region.Right:region.Bottom;
                int first=start,min=hi,max=-1;
                for(int i=start;i<=end;i++) {
                    bool any=false;
                    if(i<end)for(int j=lo;j<hi;j++) {
                        if(coverage[column?i*width+j:j*width+i]<threshold)continue;
                        any=true;min=Math.Min(min,j);max=Math.Max(max,j);
                    }
                    if(any)continue;
                    if(max>=0)result.Add(column?Rectangle.FromLTRB(min,first,max+1,i):
                        Rectangle.FromLTRB(first,min,i,max+1));
                    first=i+1;min=hi;max=-1;
                }
                return result.ToArray();
            }

            Rectangle[] JoinParts(Rectangle[] pieces,bool column)
            {
                var joined=new List<Rectangle>();
                float cross=column?ink.Width:ink.Height;
                foreach(Rectangle part in pieces) {
                    if(joined.Count>0) {
                        Rectangle last=joined[joined.Count-1];
                        Rectangle both=Rectangle.Union(part,last);
                        int gap=column?part.Top-last.Bottom:part.Left-last.Right;
                        // Merge separated radicals, not the gap between glyphs.
                        if((column?both.Height:both.Width)<=cross*1.15f && gap<=Math.Max(2,cross*.16f)) {
                            joined[joined.Count-1]=both;continue;
                        }
                    }
                    joined.Add(part);
                }
                return joined.ToArray();
            }

            // Estimate the modal width of short strokes in both directions.
            // At each edge the contrast across two pixels also measures blur.
            float Thickness(bool down,out float sharp)
            {
                int cap=Math.Max(3,(Vertical?ink.Width:ink.Height)/4);
                var histogram=new int[cap+1];
                int length=down?ink.Height:ink.Width,lines=down?ink.Width:ink.Height;
                int step=down?width:1;
                long edges=0,contrast=0;
                for(int j=0;j<lines;j++) {
                    int pos=ink.Top*width+ink.Left+j*(down?1:width);
                    int start=0;
                    for(int i=0;i<length;i++,pos+=step) {
                        if(coverage[pos]<128)continue;
                        start=i;
                        while(i<length && coverage[pos]>=128){i++;pos+=step;}
                        int n=i-start;
                        if(n<=cap)histogram[n]++;
                        if(n<2)continue;
                        int p=pos-step*n;
                        if(start>=2) {contrast+=Math.Max(0,coverage[p]+coverage[p+step]-coverage[p-step]-coverage[p-2*step]);edges++;}
                        if(i+1<length) {contrast+=Math.Max(0,coverage[pos-step]+coverage[pos-2*step]-coverage[pos]-coverage[pos+step]);edges++;}
                    }
                }
                sharp=edges==0?1:contrast/(510f*edges);
                int best=1,peak=0;
                for(int i=1;i<=cap;i++) {
                    int score=histogram[i]*3+histogram[i-1]+(i<cap?histogram[i+1]:0);
                    if(score>peak){peak=score;best=i;}
                }
                float total=0,count=0;
                for(int i=Math.Max(1,best-1);i<=Math.Min(best+1,cap);i++){
                    total+=i*histogram[i];count+=histogram[i];
                }
                return count==0?0:total/count;
            }

            // OCR expects a single horizontal line. Reassemble upright glyphs
            // on a high-contrast canvas, without rotating or rewriting the input.
            internal Bitmap Sample(Bitmap source,bool column)
            {
                if(coverage==null)return (Bitmap)source.Clone();
                var boxes=column?(Vertical?cells:JoinParts(Islands(true),true)):new[]{ink};
                if(boxes.Length==0 || boxes.Length>160)return (Bitmap)source.Clone();
                int gap=Math.Max(2,Math.Min(16,(column?ink.Width:ink.Height)/10));
                int w=gap,h=0;
                foreach(var box in boxes){w+=box.Width+gap;h=Math.Max(h,box.Height);}
                h+=2*gap;
                if(w>16384 || (long)w*h>5000000)return (Bitmap)source.Clone();
                var data=new int[w*h];
                for(int i=0;i<data.Length;i++)data[i]=-1;
                int left=gap;
                foreach(var box in boxes) {
                    int top=(h-box.Height)/2;
                    for(int y=0;y<box.Height;y++)for(int x=0;x<box.Width;x++)
                        data[(top+y)*w+left+x]=-1-coverage[(y+box.Top)*width+box.Left+x]*0x010101;
                    left+=box.Width+gap;
                }
                var result=new Bitmap(w,h,PixelFormat.Format32bppArgb);
                try { Copy(result,new Rectangle(0,0,w,h),data,false);return result; }
                catch {result.Dispose();throw;}
            }

            internal void Identify(string text)
            {
                if(original==text)return;
                original=text;matched=null;matchedDensity=1;
                if(coverage==null || string.IsNullOrWhiteSpace(text))return;
                string letters=WithoutSpaces(text);
                if(plane!=null && HasWide(letters)) {
                    // A reflected edge may have been transcribed as a mark.
                    // Ignore it only for matching complete letter boxes.
                    if(letters.Length>plane.Boxes.Length) {
                        var glyphs=new List<char>();
                        foreach(char c in letters)if(Char.IsLetterOrDigit(c))glyphs.Add(c);
                        if(glyphs.Count==plane.Boxes.Length)letters=new string(glyphs.ToArray());
                    }
                    if(letters.Length==plane.Boxes.Length) {
                        // Use each character's own cap line on a straight row.
                        // Squaring the entire line penalizes shorter glyphs.
                        matched=plane.IsLevel?MatchFont(coverage,width,LevelOutlines,letters,out matchedStyle,out matchedDensity):
                            plane.CompareLetters(coverage,width,letters,out matchedStyle);
                    }
                    return;
                }
                var boxes=heading==null && letters.Length==runs.Length?runs:cells;
                if(boxes.Length==letters.Length)
                    matched=MatchFont(coverage,width,boxes,letters,out matchedStyle,out matchedDensity);
            }

            // For an in-place CJK correction we can keep untouched characters
            // exactly as photographed, including their texture and highlights.
            // Never splice proportional text or a selection with ambiguous cuts.
            internal void KeepOriginalLetters(Bitmap source,Bitmap result,string text)
            {
                if(original==null || original.Length!=text.Length)return;
                if(text==original) {
                    using(var g=Graphics.FromImage(result)) {
                        g.CompositingMode=CompositingMode.SourceCopy;
                        g.DrawImageUnscaled(source,0,0);
                    }
                    return;
                }
                string before=original;
                if(HasMeasuredSpaces(text)) {
                    before=WithoutSpaces(before);
                    text=WithoutSpaces(text);
                }
                if(text.Length!=cells.Length || text.Length<2)return;
                if(heading!=null) {
                    heading.Keep(source,result,original,text);
                    return;
                }
                float cross=plane!=null?plane.MeanWidth:Vertical?ink.Width:ink.Height;
                for(int i=0;i<text.Length;i++) {
                    int length=Vertical?cells[i].Height:cells[i].Width;
                    if(length<cross*.65f || length>cross*1.4f ||
                        !FullWidth(before[i]) || !FullWidth(text[i]) ||
                        !Char.IsLetter(before[i]) || !Char.IsLetter(text[i]))return;
                    if(i>0 && (plane==null ? Center(cells[i],Vertical)-Center(cells[i-1],Vertical)<cross :
                        cells[i].Left<=cells[i-1].Right))return;
                }
                using(var g=Graphics.FromImage(result)) {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    int start=0;
                    for(int i=0;i<cells.Length;i++) {
                        int end=i+1==cells.Length?(Vertical?height:width):
                            (Vertical?cells[i].Bottom+cells[i+1].Top:cells[i].Right+cells[i+1].Left)/2;
                        if(text[i]==before[i]) {
                            var rect=Vertical?new Rectangle(0,start,width,end-start):new Rectangle(start,0,end-start,height);
                            g.DrawImage(source,rect,rect,GraphicsUnit.Pixel);
                        }
                        start=end;
                    }
                }
            }

            static bool FullWidth(char c)
            {
                return (c>=0x2e80 && c<=0x9fff) || (c>=0xac00 && c<=0xd7af) ||
                    (c>=0xf900 && c<=0xfaff) || (c>=0xff01 && c<=0xff60);
            }

            static bool HasWide(string text)
            {
                if(text!=null)foreach(char c in text)if(FullWidth(c))return true;
                return false;
            }

            // A gap already present between measured glyphs must not consume
            // another character cell. Preserve newly typed or moved spaces.
            bool HasMeasuredSpaces(string text)
            {
                if(text.Length<=cells.Length || cells.Length<2 || heading!=null || Vertical ||
                    (plane!=null && !plane.IsLevel) || (original!=null && original.Length!=text.Length))return false;
                int next=0;
                for(int i=0;i<text.Length;i++){
                    bool space=Char.IsWhiteSpace(text[i]);
                    if(original!=null && space!=Char.IsWhiteSpace(original[i]))return false;
                    if(space){
                        if(next==0 || next>=cells.Length || cells[next].Left-cells[next-1].Right<ink.Height*.35f)return false;
                    }else{
                        if(!FullWidth(text[i]) || !Char.IsLetter(text[i]) || next>=cells.Length)return false;
                        next++;
                    }
                }
                return next==cells.Length;
            }

            static string WithoutSpaces(string text)
            {
                return String.Concat(text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries));
            }

            Font FindFace(bool wide,string family,bool? bold,out float extra)
            {
                extra=0;
                bool measured=wide && plane!=null;
                float cross=measured?plane.Height:Vertical?ink.Width:ink.Height;
                float upright=measured?stem*cross/plane.MeanWidth:stem;
                float weight=(upright*.55f+bar*.45f)/cross;
                bool serif=bar>0 && bar<upright*.64f && cross>=16;
                // On small screen text (10-21px), even Regular strokes are at least ~1.1px wide,
                // so a fixed 0.101 ratio falsely classifies tiny regular text (e.g. "11分钟前") as Bold.
                float wideHeavy=cross<22f?Math.Max(.101f,1.38f/cross+.022f):.101f;
                float narrowHeavy=cross<22f?Math.Max(.152f,1.55f/cross+.035f):.152f;
                bool heavy=weight>(wide?wideHeavy:narrowHeavy) && cross>=10;
                bool auto=String.IsNullOrEmpty(family);
                bool similar=matched!=null && HasWide(original)==wide;
                if(heading!=null && wide && weight>.12f && !serif && !bold.HasValue && auto) {
                    extra=Math.Max(0,Math.Min(.027f,Math.Min(stem,bar)/cross-.128f))*cross;
                    return new Font(similar && matchedStyle==FontStyle.Bold?matched:"Microsoft YaHei UI",
                        100,FontStyle.Bold,GraphicsUnit.Pixel);
                }
                if(measured && !serif && weight>.105f && matchedStyle!=FontStyle.Bold &&
                    matched!="Noto Sans SC Black")similar=false;
                FontStyle style=(bold ?? (similar?matchedStyle==FontStyle.Bold:heavy))?FontStyle.Bold:FontStyle.Regular;
                if(auto && similar)family=matched;
                if(String.IsNullOrEmpty(family)) {
                    if(wide) {
                        family=serif?"SimSun":"Microsoft YaHei UI";
                        if(!bold.HasValue && !serif && weight>=.119f && cross>=34) {
                            using(var test=new Font("Noto Sans SC Black",100,GraphicsUnit.Pixel))
                                if(test.Name=="Noto Sans SC Black") {family=test.Name;style=FontStyle.Regular;}
                        }
                    } else family=serif?"Times New Roman":"Segoe UI";
                }
                var font=new Font(family,100,style,GraphicsUnit.Pixel);
                if(auto && !bold.HasValue && cross>=34 && !serif && ink.Width>=cross*.45f) {
                    // Compensate for a missing heavy face without filling the
                    // counters. A substituted GDI font may only have two weights.
                    float native=wide?(font.Name=="Noto Sans SC Black"?.14f:font.Bold?.112f:.074f):
                        (font.Bold?.19f:.12f);
                    if(!similar || (wide && weight>.135f))
                        extra=Math.Max(0,Math.Min(measured?.019f:wide?.036f:.06f,weight-native-.008f))*
                            (measured?Math.Min(cross,plane.MeanWidth):cross);
                    else if(measured && matchedDensity>1.04f)
                        extra=Math.Min(.14f,(matchedDensity-1)*.85f)*Math.Min(stem,bar);
                }
                return font;
            }

            static GraphicsPath Outline(Font font,StringFormat format,string text)
            {
                var path=new GraphicsPath();
                try {
                    path.AddString(text,font.FontFamily,(int)font.Style,100,PointF.Empty,format);
                    return path;
                } catch {path.Dispose();throw;}
            }

            static RectangleF Extent(Font font,StringFormat format,string text)
            {
                using(var path=Outline(font,format,text))return path.GetBounds();
            }

            static float Center(Rectangle box,bool vertical)
            {
                return vertical?box.Top+box.Height*.5f:box.Left+box.Width*.5f;
            }

            static string[] Elements(string text)
            {
                var result=new List<string>();
                var it=StringInfo.GetTextElementEnumerator(text);
                while(it.MoveNext())result.Add(it.GetTextElement());
                return result.ToArray();
            }

            // Use the source character centers rather than fitting a whole
            // word into one bounding rectangle. This preserves tracking even
            // when the user types a replacement without first running OCR.
            void PlaceCells(GraphicsPath path,Font font,StringFormat format,string text,bool column,int pixels,int spacing,Rectangle[] row)
            {
                string[] items=Elements(text);
                int n=items.Length;
                float cross=plane!=null && !column?plane.Height:Vertical?ink.Width:ink.Height;
                var boxes=row??cells;
                float centerX=Center(ink,false),centerY=Center(ink,true);
                if(row!=null) {
                    // A lighter stroke may have no solid pixels on the cap line.
                    // Anchor both edges to half-contrast outlines. For two
                    // characters use their shared envelope, for longer rows
                    // discard outliers such as an unusually low radical.
                    int[] tops=new int[n],bottoms=new int[n];
                    for(int i=0;i<n;i++){tops[i]=row[i].Top;bottoms[i]=row[i].Bottom;}
                    Array.Sort(tops);Array.Sort(bottoms);
                    int trim=n/4;
                    int top=tops[trim],bottom=bottoms[n-1-trim];
                    cross=bottom-top;
                    // Bounds are half-open. GDI+ samples pixel centres at integer
                    // coordinates, so centre the path between the covered pixels.
                    centerY=(top+bottom-1)*.5f;
                }
                bool latin=!HasWide(text);
                bool sameScript=string.IsNullOrWhiteSpace(original) || HasWide(original)==!latin;
                // When replacing Latin text (e.g. "IndexedDB") with CJK characters,
                // Latin cap-height is ~18% shorter than CJK full-body height at the same font size.
                if(!sameScript && !latin && !column) cross*=1.18f;
                float body=cross;
                bool align=sameScript && column==Vertical && cells.Length>1;
                float advance=cross*1.06f;
                if(align) {
                    int[] lengths=new int[boxes.Length];
                    for(int i=0;i<boxes.Length;i++)lengths[i]=column?boxes[i].Height:boxes[i].Width;
                    Array.Sort(lengths);
                    body=lengths[lengths.Length/2];
                    advance=(Center(boxes[boxes.Length-1],column)-Center(boxes[0],column))/(boxes.Length-1);
                    // Guard against fragmented CJK radicals or narrow Latin boxes shrinking replacement glyphs
                    float minBody=latin?cross*.45f:cross*.72f;
                    float maxBody=cross*1.45f;
                    if(body<minBody || body>maxBody || (!latin && (advance<cross*.82f || advance>cross*2.4f))) {
                        align=false;body=cross;advance=cross*1.06f;
                    }
                }
                bool fit=align && n==cells.Length;
                string refChar=latin?"H":"哈";
                if(!latin && !string.IsNullOrWhiteSpace(original) && original.Length<=4 && HasWide(original)) {
                    // Use the actual recognized original character(s) as the reference height
                    // so replacing a tall glyph (e.g. "蓝") with a shorter one (e.g. "红") keeps exact font size
                    RectangleF origBox=Extent(font,format,original);
                    if(origBox.Height>20) refChar=original;
                }
                RectangleF refBox=Extent(font,format,refChar);
                float sx=(column?cross:body)/Math.Max(1,refBox.Width);
                float sy=(column?body:cross)/Math.Max(1,refBox.Height);
                if(!latin && refChar==original && original.Length>1) {
                    // Multi-char original width is wider than one glyph; keep square aspect from height
                    sx=sy;
                }
                if(!latin && sx<sy*.78f) sx=sy;
                if(!latin && sx>sy*1.15f) sx=sy;
                if(pixels>0) {
                    if(!align)advance=pixels;
                    sx=sy=pixels/100f;
                }
                float delta=Math.Max(-advance*.45f,spacing);
                for(int i=0;i<n;i++) {
                    if(String.IsNullOrWhiteSpace(items[i]))continue;
                    using(var glyph=Outline(font,format,items[i])) {
                        if(glyph.PointCount==0)continue;
                        var bounds=glyph.GetBounds();
                        float offset=(i-(n-1)*.5f);
                        float along=fit?Center(boxes[i],column):Center(ink,column)+offset*advance;
                        if(row!=null)along-=.5f;
                        along+=offset*delta;
                        float x=column?centerX:along,y=column?along:centerY;
                        bool mark=Char.IsPunctuation(items[i],0);
                        float mx=mark?refBox.X+refBox.Width*.5f:bounds.X+bounds.Width*.5f;
                        float my=mark?refBox.Y+refBox.Height*.5f:bounds.Y+bounds.Height*.5f;
                        if(!FullWidth(items[i][0])) {
                            // Upright Latin letters share the same cap line.
                            var caps=latin?refBox:Extent(font,format,"H");
                            mx=bounds.X+bounds.Width*.5f;my=caps.Y+caps.Height*.5f;
                        }
                        float localWidth=fit && plane!=null && row==null && pixels==0?cells[i].Width/refBox.Width:sx;
                        if(row!=null && boxes[i].Width>=body*.92f)
                            localWidth=Math.Min(localWidth,boxes[i].Width/Math.Max(1,bounds.Width));
                        float localHeight=sy;
                        if(heading!=null && fit && !column && pixels==0) {
                            var old=original!=null && original.Length==n && FullWidth(original[i])?
                                Extent(font,format,original[i].ToString()):refBox;
                            if(old.Width>45 && old.Height>45) {
                                float inset=font.Bold?Math.Min(2,cells[i].Height*.027f):0;
                                localWidth=(cells[i].Width-inset)/old.Width;
                                localHeight=(cells[i].Height-inset)/old.Height;
                                y=Center(cells[i],true);
                            }
                        }
                        using(var transform=new Matrix(localWidth,0,0,localHeight,x-mx*localWidth,y-my*localHeight))glyph.Transform(transform);
                        path.AddPath(glyph,false);
                    }
                }
            }

            // Keep GDI's kerning for normal Latin text. For a tracked line
            // retain natural character advances and add the measured extra gap.
            static void Tracked(GraphicsPath path,Font font,StringFormat format,string text,float gap)
            {
                if(Math.Abs(gap)<.25f || text.Length==1) {
                    path.AddString(text,font.FontFamily,(int)font.Style,100,PointF.Empty,format);return;
                }
                using(var bitmap=new Bitmap(1,1))
                using(var g=Graphics.FromImage(bitmap)) {
                    format.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces;
                    float left=0;
                    foreach(string s in Elements(text)) {
                        path.AddString(s,font.FontFamily,(int)font.Style,100,new PointF(left,0),format);
                        float advance=g.MeasureString(s,font,PointF.Empty,format).Width;
                        left+=Math.Max(advance*.35f,advance+gap);
                    }
                }
            }

            void PlaceLine(GraphicsPath path,Font font,StringFormat format,string text,int pixels,int spacing)
            {
                bool known=!Vertical && !string.IsNullOrWhiteSpace(original);
                bool wide=HasWide(text);
                var sample=Extent(font,format,known?original:wide?"哈":"H");
                if(sample.IsEmpty)return;
                float scale=(plane==null?ink.Height:plane.Height)/sample.Height;
                if(!known && !wide && text.Length==1 && Char.IsPunctuation(text,0) && coverage!=null) {
                    // A single period and a colon have no cap-height reference.
                    // Use the old mark's footprint, not the crop's empty margins.
                    if(ink.Height<height*.38f && ink.Width<=ink.Height*1.6f && Dense(ink))
                        sample=Extent(font,format,".");
                    else if(ink.Width<ink.Height*.42f && Islands(true).Length==2)
                        sample=Extent(font,format,":");
                    scale=ink.Height/sample.Height;
                }
                if(pixels>0)scale=pixels/100f;
                float gap=0;
                if(known && original.Length>1 && sample.Height>22 && pixels==0) {
                    float measured=(ink.Width/scale-sample.Width)/(original.Length-1);
                    if(measured>3 && measured<90)gap=measured;
                } else if(!known && !wide && runs.Length>=2 && runs.Length==text.Length) {
                    int[] gaps=new int[runs.Length-1];
                    for(int i=1;i<runs.Length;i++)gaps[i-1]=runs[i].Left-runs[i-1].Right;
                    Array.Sort(gaps);
                    gap=Math.Max(0,gaps[gaps.Length/3]/scale-10);
                }
                Tracked(path,font,format,text,gap+spacing/scale);
                if(path.PointCount==0)return;
                var bounds=path.GetBounds();
                float left=Center(ink,false)-bounds.Width*scale/2;
                float top=Center(ink,true)-sample.Height*scale/2;
                using(var transform=new Matrix(scale,0,0,scale,left-bounds.Left*scale,top-sample.Top*scale))
                    path.Transform(transform);
            }

            internal void Compose(GraphicsPath path,string text,string family,int pixels,bool? bold,bool column,int spacing,out float extra)
            {
                bool measuredGap=!column && pixels==0 && spacing==0 && HasMeasuredSpaces(text);
                if(measuredGap)text=WithoutSpaces(text);
                bool wide=HasWide(text),square=wide;
                foreach(char c in text)
                    if(!FullWidth(c) && !Char.IsWhiteSpace(c)){square=false;break;}
                // Perspective measurement needs solid cores, whereas a straight
                // CJK line has one common type size, including its softer edges.
                Rectangle[] row=measuredGap?cells:null;
                if(square && pixels==0 && !column && heading==null && plane!=null &&
                    plane.IsLevel && text.Length==cells.Length && ink.Width>ink.Height*.55f) {
                    row=LevelOutlines;
                    foreach(char c in text)if(!Char.IsLetter(c) && !FullWidth(c)){row=null;break;}
                }
                using(var font=FindFace(wide,family,bold,out extra))
                using(var format=new StringFormat(StringFormat.GenericTypographic)) {
                    format.FormatFlags|=StringFormatFlags.NoWrap;
                    if(column || (square && (Vertical || ink.Width>ink.Height*.55f)))
                        PlaceCells(path,font,format,text,column,pixels,spacing,row);
                    else PlaceLine(path,font,format,text,pixels,spacing);
                }
                if(path.PointCount==0)return;
                if(heading!=null && !column){heading.Map(path);return;}
                if(plane!=null && !column && row==null)plane.Project(path,Center(ink,true));
                var bounds=path.GetBounds();
                float factor=Math.Min(1,Math.Min(width/(bounds.Width+extra),height/(bounds.Height+extra)));
                extra*=factor;
                float x=(bounds.Left+bounds.Width/2)*(1-factor);
                float y=(bounds.Top+bounds.Height/2)*(1-factor);
                // Straight rows are centred on integer pixels. Their outer
                // edges lie half a pixel beyond the first and last centres.
                float edge=row==null?0:-.5f;
                x=Math.Max(edge+extra/2-bounds.Left*factor,Math.Min(width+edge-extra/2-bounds.Right*factor,x));
                y=Math.Max(edge+extra/2-bounds.Top*factor,Math.Min(height+edge-extra/2-bounds.Bottom*factor,y));
                using(var matrix=new Matrix(factor,0,0,factor,x,y))path.Transform(matrix);
            }
        }
    }
}
