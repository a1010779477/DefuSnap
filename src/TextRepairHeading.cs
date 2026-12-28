using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DefuSnap
{
    internal static partial class TextRepair
    {
        // Flat poster lettering may be surrounded by lines or fragments of
        // other rows. Separate the dominant ink BEFORE looking at contrast.
        sealed class Heading
        {
            internal readonly Rectangle[] Cells;
            readonly int width,height;
            readonly float cos,sin,left,top;
            readonly byte[] owners;

            Heading(int w,int h,float angle,float x,float y,Rectangle[] cells,byte[] labels)
            {
                width=w;height=h;left=x;top=y;Cells=cells;owners=labels;
                cos=(float)Math.Cos(angle);sin=(float)Math.Sin(angle);
            }

            static int MostFrequent(int[] pixels,int stride,bool rim,int except,int separation)
            {
                int best=0,answer=except,h=pixels.Length/stride;
                var bins=new Dictionary<int,int>();
                int step=rim?1:(pixels.Length/24000)|1;
                int n=rim?2*(stride+h):pixels.Length;
                for(int i=0;i<n;i+=step) {
                    int p=!rim?i:i<stride?i:i<2*stride?pixels.Length+i-2*stride:
                        i<2*stride+h?(i-2*stride)*stride:(i-2*stride-h)*stride+stride-1;
                    int c=pixels[p];
                    if((uint)c>>24!=255 || (separation!=0 && Distance(c,except)<separation))continue;
                    int k;
                    bins.TryGetValue(c,out k);bins[c]=++k;
                    if(k>best){best=k;answer=c;}
                }
                return best*100*step<n*2?except:answer;
            }

            // Ignore narrow debris cut by the boundaries of the selection.
            // Retain separate radicals even if a character is disconnected.
            static List<int[]> Components(byte[] mask,int w,int h)
            {
                var result=new List<int[]>();
                int min=Math.Max(9,(int)(Math.Min(h,w)*.12));
                var queue=new int[mask.Length];
                for(int p=0;p<mask.Length;p++) {
                    if(mask[p]!=1)continue;
                    int n=1,l=w,r=-1,t=p/w,b=0;
                    queue[0]=p;mask[p]=2;
                    for(int i=0;i<n;i++) {
                        int q=queue[i],x=q%w,y=q/w;
                        l=Math.Min(l,x);r=Math.Max(r,x);b=Math.Max(b,y);
                        for(int yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1);yy++)
                            for(int xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++) {
                                int z=yy*w+xx;
                                if(mask[z]==1){queue[n++]=z;mask[z]=2;}
                            }
                    }
                    bool side=(l<=1 || r>=w-2) && r-l+1<h*.26 && b-t+1<h*.76;
                    bool edge=(t<=1 || b>=h-2) && b-t+1<h*.36;
                    bool outer=b<h*.15 || t>h*.81;
                    if(n<min || side || edge || outer)continue;
                    var part=new int[n];
                    Array.Copy(queue,part,n);
                    result.Add(part);
                    if(result.Count>96)return null;
                }
                return result;
            }

            // Compare the alignment of real top/bottom stroke edges. Total
            // row brightness alone favours the diagonal strokes of a glyph.
            static float Angle(byte[] mask,int w,int h)
            {
                var edges=new List<int>();
                for(int p=w;p<mask.Length-w;p++) {
                    if(mask[p]!=3)continue;
                    if(mask[p-w]!=3)edges.Add(p);
                    if(mask[p+w]!=3)edges.Add(-p);
                }
                if(edges.Count<25)return 0;
                int span=h+w+4;
                var rows=new float[2*span];
                double best=0,zero=0;
                int result=0,step=1+edges.Count/10000;
                for(int k=-44;k<=44;k++) {
                    double a=k*Math.PI/360;
                    float c=(float)Math.Cos(a),s=(float)Math.Sin(a);
                    Array.Clear(rows,0,rows.Length);
                    for(int i=0;i<edges.Count;i+=step) {
                        int p=Math.Abs(edges[i]);
                        // Keep a horizontal edge in a single bin even for an
                        // odd-width crop. Splitting its vote can mimic a tilt.
                        float v=(p/w)*c-(p%w)*s+w/2+1;
                        int y=(int)v;
                        float f=v-y;
                        if(edges[i]<0)y+=span;
                        rows[y]+=1-f;rows[y+1]+=f;
                    }
                    double score=0;
                    for(int i=1;i<rows.Length;i++)score+=rows[i]*(rows[i]+rows[i-1]);
                    if(k==0)zero=score;
                    if(score>best){best=score;result=k;}
                }
                return Math.Abs(result)<6 || best<zero*1.18?0:(float)(result*Math.PI/360);
            }

            sealed class Piece
            {
                internal Rectangle Box;
                internal List<int> Points;
            }

            static List<Piece> Group(List<int[]> parts,int w,float c,float s)
            {
                var sorted=new List<Piece>();
                int t=Int32.MaxValue,b=Int32.MinValue;
                foreach(var part in parts) {
                    int x0=Int32.MaxValue,y0=x0,x1=Int32.MinValue,y1=x1;
                    foreach(int p in part) {
                        int x=(int)Math.Round((p%w)*c+(p/w)*s),y=(int)Math.Round((p/w)*c-(p%w)*s);
                        x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=Math.Max(y1,y);
                    }
                    sorted.Add(new Piece{Box=Rectangle.FromLTRB(x0,y0,x1+1,y1+1),Points=new List<int>(part)});
                    t=Math.Min(t,y0);b=Math.Max(b,y1);
                }
                sorted.Sort((a,d)=>a.Box.Left.CompareTo(d.Box.Left));
                int cross=b-t+1;
                for(int i=1;i<sorted.Count;) {
                    var a=sorted[i-1];var d=sorted[i];
                    Rectangle pair=Rectangle.Union(a.Box,d.Box);
                    if(pair.Width<=cross*1.13f && d.Box.Left-a.Box.Right<cross*.2f) {
                        a.Box=pair;a.Points.AddRange(d.Points);sorted.RemoveAt(i);
                    } else i++;
                }
                return sorted;
            }
            internal static Layout TryRead(int[] data,int w,int h,out Color ink)
            {
                ink=Color.Empty;
                if(h<26 || w<h*.5 || w>h*14 || data.Length>1600000)return null;
                int paper=MostFrequent(data,w,true,0,0);
                if(paper==0)return null;
                int fg=MostFrequent(data,w,false,paper,32);
                int contrast=Distance(fg,paper);
                if(contrast<32)return null;
                int near=Math.Min(20,contrast/4),n=0,plain=0;
                var mask=new byte[data.Length];
                for(int i=0;i<data.Length;i++) {
                    if(Distance(data[i],fg)<=near){mask[i]=1;n++;}
                    else if(Distance(data[i],paper)<=10)plain++;
                }
                if(n<data.Length*.14 || plain<data.Length*.15 || n+plain<data.Length*.68)return null;
                var parts=Components(mask,w,h);
                if(parts==null || parts.Count==0)return null;
                foreach(var part in parts)foreach(int p in part)mask[p]=3;
                float angle=Angle(mask,w,h);
                if(angle==0)return null;
                float c=(float)Math.Cos(angle),s=(float)Math.Sin(angle);
                var groups=Group(parts,w,c,s);
                var all=groups[0].Box;
                foreach(var group in groups)all=Rectangle.Union(all,group.Box);
                if(all.Height<h*.42f || all.Height>h*1.16f || groups.Count>24)return null;
                int rw=all.Width+4,rh=all.Height+4;
                int ox=all.Left-2,oy=all.Top-2;
                var cells=new Rectangle[groups.Count];
                var owner=new byte[mask.Length];
                for(int i=0;i<groups.Count;i++) {
                    var b=groups[i].Box;
                    if(b.Height<all.Height*.56f || b.Width<all.Height*.42f || b.Width>all.Height*1.38f)return null;
                    if(i>0 && groups[i-1].Box.Right-b.Left>all.Height*.16f)return null;
                    b.Offset(-ox,-oy);cells[i]=b;
                    foreach(int p in groups[i].Points)owner[p]=(byte)(i+1);
                }
                // Inverse sample the mask once, never resample the photograph.
                var coverage=new byte[rw*rh];
                for(int y=0;y<rh;y++)for(int x=0;x<rw;x++) {
                    int a=(int)Math.Round((x+ox)*c-(y+oy)*s);
                    int d=(int)Math.Round((x+ox)*s+(y+oy)*c);
                    if(a>=0 && a<w && d>=0 && d<h && owner[d*w+a]!=0)coverage[y*rw+x]=255;
                }
                // Clear only the selected strokes and their antialias fringe.
                // Colour outliers such as a neighbouring rule remain intact.
                for(int p=0;p<mask.Length;p++) {
                    if(mask[p]!=3)continue;
                    int x=p%w,y=p/w;
                    for(int yy=Math.Max(0,y-2);yy<=Math.Min(h-1,y+2);yy++)
                        for(int xx=Math.Max(0,x-2);xx<=Math.Min(w-1,x+2);xx++){
                            int z=yy*w+xx;
                            if(mask[z]==2 || owner[z]!=0)continue;
                            if(Distance(data[z],paper)<=contrast+5)owner[z]=owner[p];
                        }
                }
                for(int i=0;i<data.Length;i++)if(owner[i]!=0)data[i]=paper;
                var heading=new Heading(w,h,angle,ox,oy,cells,owner);
                ink=Color.FromArgb(fg);
                return new Layout(rw,rh,coverage,new Rectangle(2,2,all.Width,all.Height),null,heading);
            }

            internal void Map(GraphicsPath path)
            {
                using(var m=new Matrix(cos,sin,-sin,cos,left*cos-top*sin,left*sin+top*cos))
                    path.Transform(m);
            }

            internal void Keep(Bitmap source,Bitmap result,string before,string after)
            {
                if(before.Length!=Cells.Length)return;
                var rect=new Rectangle(0,0,width,height);
                var old=new int[width*height];var pixels=new int[old.Length];
                Copy(source,rect,old,true);Copy(result,rect,pixels,true);
                for(int p=0;p<old.Length;p++) {
                    int i=owners[p]-1;
                    if(i<0) {
                        float u=p%width*cos+p/width*sin-left;
                        i=0;
                        while(i+1<Cells.Length && u>=(Cells[i].Right+Cells[i+1].Left)*.5f)i++;
                    }
                    if(before[i]==after[i])pixels[p]=old[p];
                }
                Copy(result,rect,pixels,false);
            }
        }
    }
}
