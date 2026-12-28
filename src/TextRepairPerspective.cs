using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DefuSnap
{
    internal static partial class TextRepair
    {
        // A row seen obliquely has two distinct edges. Their common slope
        // sets the baseline and their difference sets the change in height.
        sealed class TextPlane
        {
            internal readonly Rectangle[] Boxes;
            internal readonly Rectangle Bounds;
            internal readonly float Height;
            internal readonly float MeanWidth;
            readonly float anchorX,anchorY,slope,growth;
            internal bool IsLevel { get { return slope==0 && growth==0; } }

            // Parts finds the solid cores, which shrink as an image becomes
            // softer. Use the half-contrast outline when comparing fonts.
            internal Rectangle[] Outlines(byte[] mask,int stride)
            {
                var result=new Rectangle[Boxes.Length];
                for(int i=0;i<Boxes.Length;i++) {
                    var b=Boxes[i];
                    int reach=Math.Max(2,b.Height/12);
                    int x0=Math.Max(i==0?0:(Boxes[i-1].Right+b.Left)/2,b.Left-reach);
                    int x1=Math.Min(i==Boxes.Length-1?stride:(b.Right+Boxes[i+1].Left)/2,b.Right+reach);
                    int y0=Math.Max(0,b.Top-reach),y1=Math.Min(mask.Length/stride,b.Bottom+reach);
                    int l=b.Left,r=b.Right,t=b.Top,d=b.Bottom;
                    for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++) {
                        if(mask[y*stride+x]<128)continue;
                        l=Math.Min(l,x);r=Math.Max(r,x+1);t=Math.Min(t,y);d=Math.Max(d,y+1);
                    }
                    result[i]=Rectangle.FromLTRB(l,t,r,d);
                }
                return result;
            }

            TextPlane(Rectangle[] boxes,Rectangle bounds,float x,float y,float height,float rise,float scale)
            {
                Boxes=boxes;Bounds=bounds;anchorX=x;anchorY=y;
                Height=height;slope=rise;growth=scale;
                foreach(var box in boxes)MeanWidth+=box.Width/(float)boxes.Length;
            }

            internal TextPlane CheckSpacing(Rectangle[] row)
            {
                if(row.Length<2 || row.Length>=Boxes.Length)return this;
                float first=row[0].Left+row[0].Width*.5f;
                var last=row[row.Length-1];
                float pitch=(last.Left+last.Width*.5f-first)/(row.Length-1);
                if(pitch<Height*.9f || pitch>Height*1.55f)return this;
                var bounds=row[0];
                for(int i=0;i<row.Length;i++) {
                    var box=row[i];
                    if(box.Width<Height*.68f || box.Width>Height*1.2f ||
                        box.Height<Height*.72f || box.Height>Height*1.25f ||
                        Math.Abs(box.Top+box.Height*.5f-anchorY)>Height*.16f ||
                        Math.Abs(box.Left+box.Width*.5f-first-i*pitch)>pitch*.13f)return this;
                    bounds=Rectangle.Union(bounds,box);
                }
                return new TextPlane(row,bounds,anchorX,anchorY,Height,0,0);
            }

            // Bright rims and tiny highlights often enter a loose selection.
            // Estimate the row from pixels close to the ink itself, independent
            // of the shadow/background model used to remove the old lettering.
            static List<Rectangle> Parts(int[] data,int stride,int color,int tolerance)
            {
                int h=data.Length/stride;
                var rows=new int[h];
                for(int p=0;p<data.Length;p++)
                    if(Distance(data[p],color)<=tolerance)rows[p/stride]++;
                int top=0,bottom=0,largest=0;
                for(int y=0;y<h;) {
                    if(rows[y]<2){y++;continue;}
                    int start=y;
                    while(y<h && rows[y]>=2)y++;
                    if(y-start>largest){largest=y-start;top=start;bottom=y;}
                }
                if(largest<12 || largest<h*.42f)return null;
                // A separate horizontal stripe does not define the cap line.
                // Keep narrow tips still connected to that line.
                while(top>0 && rows[top-1]>0)top--;
                while(bottom<h && rows[bottom]>0)bottom++;
                var parts=new List<Rectangle>();
                int left=0,first=bottom,last=-1;
                for(int x=0;x<=stride;x++) {
                    int a=bottom,b=-1,count=0;
                    if(x<stride)for(int y=top;y<bottom;y++) {
                        if(Distance(data[y*stride+x],color)>tolerance)continue;
                        a=Math.Min(a,y);b=y;count++;
                    }
                    if(count>=Math.Max(2,largest/48)) {
                        first=Math.Min(first,a);last=Math.Max(last,b);continue;
                    }
                    if(x-left>=2 && last-first+1>=Math.Max(4,largest/12))
                        parts.Add(Rectangle.FromLTRB(left,first,x,last+1));
                    left=x+1;first=bottom;last=-1;
                }
                return parts;
            }

            // Merge narrow radicals with the best-fitting neighbour. For a
            // foreshortened sign a complete glyph can be only 0.4 em wide;
            // merging left to right on a square grid can swallow both letters.
            static void Group(List<Rectangle> parts)
            {
                while(parts.Count>2) {
                    int join=-1;
                    float best=float.MaxValue;
                    for(int i=1;i<parts.Count;i++) {
                        Rectangle a=parts[i-1],b=parts[i],pair=Rectangle.Union(a,b);
                        float narrow=Math.Min(a.Width,b.Width)/(float)Math.Max(a.Height,b.Height);
                        int gap=b.Left-a.Right;
                        if(narrow>.30f || pair.Width>pair.Height*1.08f || gap>pair.Height*.16f)continue;
                        float cost=(gap*2+pair.Width)/(float)pair.Height+narrow;
                        if(cost<best){join=i;best=cost;}
                    }
                    if(join<0)break;
                    parts[join-1]=Rectangle.Union(parts[join-1],parts[join]);
                    parts.RemoveAt(join);
                }
            }

            // Tops of different glyphs are rarely identical. Refine the tilt
            // by looking for horizontal strokes that line up after shearing.
            // Sample a bounded grid so large captures do not block the editor.
            static float StrokeSlope(byte[] mask,int stride,Rectangle box,float estimate)
            {
                int step=1+Math.Max(box.Width,box.Height)/360;
                var projection=new float[(box.Height+2*box.Width)/step+4];
                double best=0;
                float result=estimate;
                for(int k=-7;k<=7;k++) {
                    float tilt=estimate+k*.02f;
                    Array.Clear(projection,0,projection.Length);
                    for(int x=0;x<box.Width;x+=step) {
                        float offset=(box.Width-x*tilt)/step;
                        int row=(int)offset;
                        float fraction=offset-row;
                        for(int y=0;y<box.Height;y+=step,row++) {
                            float ink=mask[(box.Y+y)*stride+box.X+x];
                            projection[row]+=ink*(1-fraction);
                            projection[row+1]+=ink*fraction;
                        }
                    }
                    double score=0;
                    foreach(float sum in projection)score+=sum*sum;
                    if(score>best){best=score;result=tilt;}
                }
                return .25f*estimate+.75f*result;
            }

            internal static TextPlane Measure(int[] data,int stride,byte[] coverage,Rectangle ink,int color,int peak)
            {
                if(ink.Height<12 || ink.Width<ink.Height*.48f || peak<24)return null;
                int tolerance=Math.Max(6,Math.Min(28,peak/3));
                var boxes=Parts(data,stride,color,tolerance);
                if(boxes==null || boxes.Count<2 || boxes.Count>320)return null;
                Group(boxes);
                if(boxes.Count>160)return null;
                Rectangle bounds=boxes[0];
                float cx=0,cy=0,mean=0;
                foreach(var box in boxes) {
                    bounds=Rectangle.Union(bounds,box);
                    cx+=box.X+box.Width*.5f;cy+=box.Y+box.Height*.5f;mean+=box.Height;
                }
                if(bounds.Width<ink.Width*.68f || bounds.Height<ink.Height*.52f)return null;
                cx/=boxes.Count;cy/=boxes.Count;mean/=boxes.Count;
                float xx=0,xy=0,xh=0;
                foreach(var box in boxes) {
                    if(box.Height<mean*.60f || box.Height>mean*1.5f ||
                        box.Width<box.Height*.30f || box.Width>box.Height*1.65f)return null;
                    float dx=box.X+box.Width*.5f-cx;
                    xx+=dx*dx;xy+=dx*(box.Y+box.Height*.5f-cy);xh+=dx*(box.Height-mean);
                }
                if(xx<=0)return null;
                float slope=xy/xx,growth=xh/xx;
                Rectangle first=boxes[0],lastBox=boxes[boxes.Count-1];
                float span=lastBox.X-first.X+(lastBox.Width-first.Width)*.5f;
                if(Math.Abs(slope)>.82f || span<mean*.32f)return null;
                if(Math.Abs(slope)*span<Math.Max(1.85f,mean*.039f))slope=growth=0;
                if(Math.Abs(growth)*span<Math.Max(2,mean*.06f))growth=0;
                if(Math.Abs(growth)*span>mean*.75f)return null;
                if(boxes.Count==2 && growth!=0 && (lastBox.Width-first.Width)*Math.Sign(growth)<-mean*.05f)
                    return null;
                foreach(var box in boxes) {
                    float dx=box.X+box.Width*.5f-cx;
                    if(Math.Abs(box.Y+box.Height*.5f-cy-dx*slope)>mean*.085f ||
                        Math.Abs(box.Height-mean-dx*growth)>mean*.16f)return null;
                    if(Math.Abs(slope)<.2f && box.Width<box.Height*.53f)return null;
                }
                if(slope==0 && (mean<18 || bounds.Width<mean*1.25f))return null;
                // De-skew before measuring the height. Otherwise the bounding
                // box includes the rise of the baseline across each glyph.
                if(Math.Abs(slope)>.16f) {
                    if(Math.Abs(slope)>.28f)slope=StrokeSlope(coverage,stride,bounds,slope);
                    float total=0,mid=0,change=0;
                    foreach(var box in boxes) {
                        float lo=float.MaxValue,hi=float.MinValue;
                        for(int x=box.Left;x<box.Right;x++)for(int y=box.Top;y<box.Bottom;y++) {
                            if(Distance(data[y*stride+x],color)>tolerance)continue;
                            float v=y+.5f-slope*(x+.5f-cx);
                            lo=Math.Min(lo,v);hi=Math.Max(hi,v);
                        }
                        total+=hi-lo+1;mid+=(hi+lo)*.5f;
                        change+=(box.X+box.Width*.5f-cx)*(hi-lo+1);
                    }
                    mean=total/boxes.Count;cy=mid/boxes.Count;
                    growth=change/xx;
                    if(Math.Abs(growth)*span<mean*.08f)growth=0;
                    if(Math.Abs(growth)*span>mean*.75f)return null;
                }
                return new TextPlane(boxes.ToArray(),bounds,cx,cy,mean,slope,growth);
            }

            // A rail at the rim or the sign's own background can be mistaken
            // for an outline. Neither is a useful measure of stroke weight.
            internal bool HasStrokeColor(int[] data,int stride,Color shade)
            {
                int samples=0,total=Bounds.Width*Bounds.Height,c=shade.ToArgb();
                for(int y=Bounds.Top;y<Bounds.Bottom;y++)
                    for(int x=Bounds.Left;x<Bounds.Right;x++)
                        if(Distance(data[y*stride+x],c)<17)samples++;
                return samples>=Math.Max(3,total/500) && samples<total*.28f;
            }

            // Recover the antialiased edge from its distance to the foreground
            // when a tight crop has no reliable background at the corners.
            internal void MeasureInk(int[] data,int stride,int ink,byte[] coverage,byte[] footprint)
            {
                var hist=new int[256];
                for(int y=Bounds.Top;y<Bounds.Bottom;y++)
                    for(int x=Bounds.Left;x<Bounds.Right;x++)hist[Distance(data[y*stride+x],ink)]++;
                int contrast=Peak(hist,Bounds.Width*Bounds.Height/5);
                if(contrast<24)return;
                int solid=Math.Min(10,contrast/8);
                // Keep the full stroke plus its fringe, not the unrelated
                // horizontal strip which inflated the old character bounds.
                for(int p=0;p<footprint.Length;p++)if(footprint[p]!=2)footprint[p]=0;
                for(int y=Bounds.Top;y<Bounds.Bottom;y++)
                    for(int x=Bounds.Left;x<Bounds.Right;x++) {
                        int p=y*stride+x;
                        int diff=Distance(data[p],ink);
                        coverage[p]=(byte)Math.Max(0,Math.Min(255,(contrast-diff)*255/(contrast-solid)));
                        if(coverage[p]>=85)MarkStroke(footprint,stride,data.Length/stride,x,y);
                    }
            }

            // Use the inverse of the display transform when comparing type.
            // A squeezed rectangular glyph is not evidence of a narrow font.
            internal string CompareLetters(byte[] coverage,int stride,string letters,out FontStyle style)
            {
                const int side=MatchGrid*4;
                int line=side*Boxes.Length;
                var square=new byte[line*side];
                var samples=new Rectangle[Boxes.Length];
                for(int i=0;i<Boxes.Length;i++) {
                    var box=Boxes[i];
                    samples[i]=new Rectangle(i*side,0,side,side);
                    for(int x=0;x<side;x++) {
                        float sourceX=box.Left+(x+.5f)*box.Width/side;
                        float dx=sourceX-anchorX;
                        float mid=anchorY+slope*dx,h=Height+growth*dx;
                        for(int y=0;y<side;y++) {
                            int sy=(int)Math.Floor(mid+((y+.5f)/side-.5f)*h);
                            if(sy>=0 && sy<coverage.Length/stride)
                                square[y*line+i*side+x]=coverage[sy*stride+(int)sourceX];
                        }
                    }
                }
                return MatchFont(square,line,samples,letters,out style);
            }

            internal void Project(GraphicsPath path,float center)
            {
                // Map the actual Bezier outlines, including the strokes inside
                // each letter. A mere offset of each glyph leaves its bars flat.
                var points=path.PathPoints;
                for(int i=0;i<points.Length;i++) {
                    float dx=points[i].X-anchorX;
                    float scale=Math.Max(.55f,Math.Min(1.55f,1+dx*growth/Height));
                    points[i].Y=anchorY+dx*slope+(points[i].Y-center)*scale;
                }
                using(var mapped=new GraphicsPath(points,path.PathTypes,path.FillMode)) {
                    path.Reset();
                    path.FillMode=mapped.FillMode;
                    path.AddPath(mapped,false);
                }
            }
        }
    }
}
