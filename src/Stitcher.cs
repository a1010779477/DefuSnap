using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace DefuSnap
{
    // Translation-only registration.  The last accepted frame remains the
    // reference after an uncertain match: the user can always scroll back.
    internal sealed class Stitcher : IDisposable
    {
        const int Side = 128, SideLimit = 60000, AreaLimit = 64000000;
        readonly int w, h, axis;
        int[] before, after, samples, votes, matches;
        int sampleCount;
        int x0,y0,x1,y1;
        readonly List<Rectangle> gaps = new List<Rectangle>();
        readonly Dictionary<int,Tile> tiles = new Dictionary<int,Tile>();
        sealed class Tile
        {
            public readonly int[] color = new int[Side * Side];
            public readonly ushort[] weight = new ushort[Side * Side];
        }
        public string Status {get; private set;}
        public bool Unchanged {get; private set;}
        public bool LockBounds {get;set;}
        public Point Position {get; private set;}
        public Rectangle Bounds {get; private set;}
        public Size Size {get { return Bounds.Size; }}
        public bool HasHoles { get { return gaps.Count > 0; } }
        public double Coverage {get; private set;}
        public Point? Gap
        {
            get
            {
                int area = 0;
                Point? p = null;
                foreach (Rectangle r in gaps)
                {
                    if (area < r.Width*r.Height)
                    {
                        area = r.Width*r.Height;
                        p = new Point(r.Left + r.Width/2, r.Top + r.Height/2);
                    }
                }
                return p;
            }
        }
        static bool Valid(Rectangle r)
        {
            return r.Width <= SideLimit && r.Height <= SideLimit && (long)r.Width*r.Height <= AreaLimit;
        }
        public Stitcher(Bitmap first, int axis)
        {
            this.axis = axis; w = first.Width; h = first.Height;
            Bounds = new Rectangle(0,0,w,h);
            if (w < 32 || h < 32 || !Valid(Bounds))
                throw new ArgumentException("选区过小或过大，请重新框选。");
            before = new int[w*h]; after = new int[w*h];
            samples = new int[240000];
            votes = new int[2*Math.Max(w,h) + 1]; matches = new int[Math.Max(w,h)];
            Read(first, before);
            Paint(before);
            Coverage = 1;
            Status = "请缓慢滚动，保留重叠区域";
        }
        void Read(Bitmap b, int[] buffer)
        {
            if (b.Width != w || b.Height != h) throw new ArgumentException("截图尺寸发生变化");
            PixelFormat f = b.PixelFormat == PixelFormat.Format32bppRgb ?
                PixelFormat.Format32bppRgb : PixelFormat.Format32bppArgb;
            BitmapData data = b.LockBits(new Rectangle(0,0,w,h), ImageLockMode.ReadOnly, f);
            try
            {
                if (data.Stride == w*4) Marshal.Copy(data.Scan0, buffer, 0, w*h);
                else for(int y=0;y<h;y++) Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),buffer,y*w,w);
            }
            finally { b.UnlockBits(data); }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Dist(int a,int b)
        {
            int r = ((a>>16)&255) - ((b>>16)&255);
            int g = ((a>>8)&255) - ((b>>8)&255);
            int v = (a&255) - (b&255);
            return (r<0?-r:r)+(g<0?-g:g)+(v<0?-v:v);
        }

        // Deterministic, distributed sampling prevents large flat areas from
        // dominating the estimate. Only changed pixels can propose a motion.
        bool Prepare()
        {
            sampleCount = 0;
            int step = Math.Max(1,(int)Math.Ceiling(Math.Sqrt(w*h/180000.0)));
            int l = Math.Min(22,Math.Max(7,w/28)), t = Math.Min(22,Math.Max(7,h/28));
            int changes = 0;
            x0=w; y0=h; x1=y1=0;
            for (int y=t;y<h-t;y++)
            {
                int p = y*w + l, stop = y*w + w-l;
                int offset = (y*53)%step;
                for (;p<stop;p++)
                {
                    if (before[p] == after[p] || Dist(before[p],after[p]) < 20) continue;
                    changes++;
                    if (step>1 && ((y%step)!=0 || (p%step)!=offset)) continue;
                    int x=p-y*w;
                    if(x<x0) x0=x; if(x>=x1) x1=x+1;
                    if(y<y0) y0=y; if(y>=y1) y1=y+1;
                    if (sampleCount < samples.Length) samples[sampleCount++] = p;
                }
            }
            Unchanged = changes < Math.Max(8, w*h/12000);
            x0=Math.Min(x0,w/4); y0=Math.Min(y0,h/4);
            x1=Math.Max(x1,w-w/4); y1=Math.Max(y1,h-h/4);
            if(w<160) {x0=2; x1=w-2;}
            if(h<160) {y0=2; y1=h-2;}
            return sampleCount >= 7 && !Unchanged;
        }
        struct Proposal
        {
            public Point delta;
            public int strength;
            public Proposal(int x,int y,int score) { delta = new Point(x,y); strength = score; }
        }
        readonly List<Proposal> candidates = new List<Proposal>();
        static void KeepBest(List<Proposal> best,Proposal item,int limit)
        {
            int n = best.Count;
            if (item.strength <= 0 || (n >= limit && item.strength <= best[n-1].strength)) return;
            int i = 0;
            while (i<n && best[i].strength >= item.strength) i++;
            best.Insert(i,item);
            if (n >= limit) best.RemoveAt(n);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Edge(int[] data,int p,int stride)
        {
            int c = data[p];
            return Dist(c,data[p-stride]) > 45 || Dist(c,data[p+stride]) > 45 ||
                Dist(c,data[p-stride*3]) > 65 || Dist(c,data[p+stride*3]) > 65;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Compatible(int[] a, int p, int[] b, int q, int s,int cross)
        {
            if (Dist(a[p],b[q]) > 96) return false;
            int error = Dist(a[p-s],b[q-s]) + Dist(a[p+s],b[q+s]);
            if (error > 205) return false;
            error += Dist(a[p-3*s],b[q-3*s]) + Dist(a[p+3*s],b[q+3*s]);
            if (error > 310) return false;
            return error + Dist(a[p-cross],b[q-cross]) + Dist(a[p+cross],b[q+cross]) <= 375;
        }
        void AxisCandidates(bool vertical)
        {
            int length = vertical ? h : w, s = vertical ? w : 1, cross = vertical ? 1 : w;
            int range = length - Math.Max(17,length/7);
            Array.Clear(votes,0,2*length+1);
            int budget = Math.Min(460,Math.Max(70,680000/length));
            for (int reverse=0;reverse<2;reverse++)
            {
                int[] a = reverse==0? before : after, b = reverse==0? after : before;
                int eligible = 0;
                for (int i=0;i<sampleCount;i++) if (Edge(a,samples[i],s)) eligible++;
                if (eligible==0) continue;
                int accumulator = eligible/2;
                for (int i=0;i<sampleCount;i++)
                {
                    int p = samples[i];
                    if (!Edge(a,p,s)) continue;
                    accumulator += budget;
                    if (accumulator < eligible) continue;
                    accumulator -= eligible;
                    int coord = vertical ? p/w : p%w;
                    int n=0, low = Math.Max(coord-range,4), high = Math.Min(length-4,coord+range+1);
                    for (int k=low,q=p+s*(low-coord); k<high;k++,q+=s)
                    {
                        if (k==coord || !Compatible(a,p,b,q,s,cross)) continue;
                        matches[n++] = (reverse==0?coord-k:k-coord);
                    }
                    int value = 256/Math.Max(1,n);
                    for (int j=0;j<n;j++) votes[length+matches[j]] += value;
                }
            }
            List<Proposal> best = new List<Proposal>();
            for (int d=-range;d<=range;d++)
            {
                if (votes[length+d] < 16 || d==0) continue;
                int score = (int)(votes[length+d]*Math.Sqrt((double)length/(length-Math.Abs(d))));
                KeepBest(best,new Proposal(vertical?0:d, vertical?d:0, score),36);
            }
            candidates.AddRange(best);
        }
        // A second search for simultaneous X/Y movement uses two-dimensional
        // patch fingerprints. Common descriptors are dropped before voting.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Mix(int hash,int c)
        {
            return unchecked(hash*16777619 ^ ((c&0xf0f0f0)>>4));
        }
        int Fingerprint(int[] a,int p)
        {
            int v = Mix(37,a[p]);
            v=Mix(v,a[p-1]); v=Mix(v,a[p+1]); v=Mix(v,a[p-w]); v=Mix(v,a[p+w]);
            v=Mix(v,a[p-3*w-3]);v=Mix(v,a[p-3*w+3]);v=Mix(v,a[p+3*w-3]);v=Mix(v,a[p+3*w+3]);
            v=Mix(v,a[p-6*w+1]);v=Mix(v,a[p+6*w-1]);v=Mix(v,a[p+w-6]);v=Mix(v,a[p-w+6]);
            return v^(int)((uint)v>>16);
        }
        readonly int[] heads = new int[65536], links = new int[6500], keys = new int[6500], anchors = new int[6500];
        readonly byte[] frequency = new byte[65536];
        void DiagonalCandidates()
        {
            Array.Clear(heads,0,heads.Length); Array.Clear(frequency,0,frequency.Length);
            int count = 0, skip = Math.Max(1,(sampleCount+6399)/6400);
            for(int i=0;i<sampleCount;i+=skip)
            {
                int p=samples[i];
                if (!Edge(before,p,1) || !Edge(before,p,w)) continue;
                int key=Fingerprint(before,p), index=key&65535;
                if (frequency[index] >= 14) continue;
                frequency[index]++;
                count++;
                keys[count]=key; anchors[count]=p;
                links[count]=heads[index]; heads[index]=count;
            }
            if (count<3) return;
            Dictionary<int,int> bins = new Dictionary<int,int>();
            for (int y=7;y<h-7;y++)
            {
                int p=y*w+7;
                for (int x=7;x<w-7;x++,p++)
                {
                    if (after[p]==before[p] || !Edge(after,p,1) || !Edge(after,p,w)) continue;
                    int key=Fingerprint(after,p), index=key&65535;
                    if (frequency[index]>=14) continue;
                    for(int j=heads[index];j>0;j=links[j])
                    {
                        if (key!=keys[j]) continue;
                        int q=anchors[j];
                        int dy=q/w-y, dx=q%w-x;
                        if (dx==0 || dy==0 || Math.Abs(dy)>h*6/7 || Math.Abs(dx)>w*6/7) continue;
                        int id=(dy+h)*(w*2)+dx+w;
                        int n;
                        if (!bins.TryGetValue(id,out n) && bins.Count>64000) continue;
                        bins[id]=n+1;
                    }
                }
            }
            List<Proposal> best=new List<Proposal>();
            foreach(KeyValuePair<int,int> item in bins)
            {
                if (item.Value>=3) KeepBest(best,new Proposal(item.Key%(2*w)-w,item.Key/(2*w)-h,item.Value),8);
            }
            candidates.AddRange(best);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Energy(int d) { return d<25 ? 0 : (d>260?235:d-25); }

        // Use both forward and reverse evidence. Reject motion that fits only
        // a blank margin, fixed title bar, cursor, or repeated grid.
        double Validate(Point d)
        {
            int dx=d.X,dy=d.Y;
            int left=x0+Math.Max(0,-dx),top=y0+Math.Max(0,-dy);
            int right=x1-Math.Max(0,dx),bottom=y1-Math.Max(0,dy);
            int width=right-left, height=bottom-top;
            if(width<8 || height<8) return 1.0;
            int step=Math.Max(1,(int)Math.Sqrt(width*height/40000.0));
            int stride=dy*w+dx;
            long delta=0,residual=0;
            int textured=0, changed=0;
            int bad=0,firstBadX=right,lastBadX=left,firstBadY=bottom,lastBadY=top;
            int xMin=right,xMax=left,yMin=bottom,yMax=top;
            for(int y=top;y<bottom;y+=step)
            {
                int start=left+(y*37%step);
                for(int x=start,p=y*w+start;x<right;x+=step,p+=step)
                {
                    int q=p+stride;
                    int diff=Dist(before[q],after[p]);
                    int cmp=Energy(diff);
                    if(diff>288)
                    {
                        bad++;
                        if(x<firstBadX) firstBadX=x; if(x>lastBadX) lastBadX=x;
                        if(y<firstBadY) firstBadY=y; if(y>lastBadY) lastBadY=y;
                    }
                    int oldDiff=Energy(Dist(before[q],after[q]));
                    int newDiff=Energy(Dist(before[p],after[p]));
                    int impact=oldDiff+newDiff;
                    if (impact==0 && cmp==0) continue;
                    residual+=cmp*2;
                    delta+=impact;
                    if (impact<60) continue;
                    changed++;
                    if (cmp*3>impact) continue;
                    if (Dist(before[q],before[q+1])<28 && Dist(before[q],before[q+w])<28 &&
                        Dist(before[q],before[q-1])<28 && Dist(before[q],before[q-w])<28) continue;
                    textured++;
                    if(x<xMin)xMin=x; if(x>xMax)xMax=x;
                    if(y<yMin)yMin=y; if(y>yMax)yMax=y;
                }
            }
            if (delta<1200 || changed<10 || textured<6 || xMax-xMin<width/25 || yMax-yMin<height/25)
                return 1.0;
            // A moving highlight may change one band. Strong mismatches
            // throughout the overlap usually mean a jump to a similar page.
            if(bad>Math.Max(2,changed/400))
            {
                if((dy!=0 && (lastBadY-firstBadY)*5>height) ||
                   (dx!=0 && (lastBadX-firstBadX)*5>width)) return 1.0;
            }
            return (double)residual/delta;
        }
        bool Find(out Point delta, out bool ambiguous)
        {
            candidates.Clear();
            if(axis!=1) AxisCandidates(true);
            if(axis!=0) AxisCandidates(false);
            double best=1.0,runner=1.0;
            delta=Point.Empty;
            List<Proposal> extra = new List<Proposal>();
            for (int phase=0;phase<3;phase++)
            {
                if(phase==1)
                {
                    if(axis!=2 || best<0.18) continue;
                    candidates.Clear();
                    DiagonalCandidates();
                }
                if(phase==2)
                {
                    if(best<0.002) break;
                    candidates.Clear();
                    candidates.AddRange(extra);
                }
                int nx=0,ny=0;
                foreach(Proposal prop in candidates)
                {
                    if(phase==0 && ((prop.delta.X==0 && ++ny>8) || (prop.delta.Y==0 && ++nx>8)))
                    { extra.Add(prop); continue; }
                    double score=Validate(prop.delta);
                    if(score<best)
                    {
                        runner=best;
                        best=score;
                        delta=prop.delta;
                    }
                    else if(score<runner) runner=score;
                }
            }
            ambiguous=best<0.49 && runner-best < Math.Max(0.003,best*0.07);
            return best<0.49 && !ambiguous;
        }
        public bool Add(Bitmap frame)
        {
            Read(frame, after);
            if(!Prepare())
            {
                Status=Unchanged ? "画面未变化" : "细节不足，请回滚一点";
                return false;
            }
            Point delta;
            bool ambiguous;
            if (!Find(out delta,out ambiguous))
            {
                Status=ambiguous ? "图案重复，请回滚一点" : "未对齐，请回滚并慢移";
                return false;
            }
            Point next=new Point(Position.X+delta.X,Position.Y+delta.Y);
            Rectangle view = new Rectangle(next.X,next.Y,w,h);
            Rectangle combined = LockBounds ? Bounds : Rectangle.Union(Bounds,view);
            if (!Valid(combined))
            {
                Status="已达尺寸上限，请结束截图";
                return false;
            }
            bool alreadyCovered=combined==Bounds && !HasHoles;
            Cover(combined,view);
            Position=next;
            if(!alreadyCovered) Paint(after);
            int[] buffer=before; before=after; after=buffer;
            Status=HasHoles ? "已对齐，请继续补齐空白" : "已对齐";
            return true;
        }
        void GapRect(int l,int t,int r,int b)
        {
            if (l<r && t<b) gaps.Add(Rectangle.FromLTRB(l,t,r,b));
        }
        void Cover(Rectangle total, Rectangle view)
        {
            Rectangle a=Bounds;
            GapRect(total.Left,total.Top,total.Right,a.Top);
            GapRect(total.Left,a.Bottom,total.Right,total.Bottom);
            GapRect(total.Left,a.Top,a.Left,a.Bottom);
            GapRect(a.Right,a.Top,total.Right,a.Bottom);
            for(int i=gaps.Count-1;i>=0;i--)
            {
                Rectangle r=gaps[i], common=Rectangle.Intersect(r,view);
                if(common.Width<=0 || common.Height<=0) continue;
                gaps.RemoveAt(i);
                GapRect(r.Left,r.Top,r.Right,common.Top);
                GapRect(r.Left,common.Bottom,r.Right,r.Bottom);
                GapRect(r.Left,common.Top,common.Left,common.Bottom);
                GapRect(common.Right,common.Top,r.Right,common.Bottom);
            }
            Bounds=total;
            int missing=0;
            foreach (Rectangle r in gaps) missing+=r.Width*r.Height;
            Coverage=1.0-(double)missing/(Bounds.Width*Bounds.Height);
        }
        static int TileKey(int x,int y) { return (y>>7)*2048+(x>>7); }
        // Keep the pixels furthest from the moving edges. This handles sticky
        // headers and footers without resampling text or keeping every frame.
        void Paint(int[] frame)
        {
            int maxX=Math.Min(w,Bounds.Right-Position.X),maxY=Math.Min(h,Bounds.Bottom-Position.Y);
            for(int y=Math.Max(0,Bounds.Top-Position.Y);y<maxY;y++)
            {
                int sy=Position.Y+y, yOffset=(sy&(Side-1))*Side;
                int wy=axis==1 ? 0 : Math.Min(y,h-1-y);
                for(int x=Math.Max(0,Bounds.Left-Position.X);x<maxX;)
                {
                    int sx=Position.X+x, offset=sx&(Side-1);
                    int id=TileKey(sx,sy);
                    Tile tile;
                    if(!tiles.TryGetValue(id,out tile)) tiles[id]=tile=new Tile();
                    int limit = Math.Min(maxX,x+Side-offset);
                    int[] color=tile.color;
                    ushort[] weight=tile.weight;
                    for(int p=yOffset+offset,i=y*w+x;x<limit;x++,p++,i++)
                    {
                        int v=1+wy+(axis==0?0:Math.Min(x,w-1-x));
                        if(weight[p]>=v) continue;
                        weight[p]=(ushort)v;
                        color[p]=frame[i] | unchecked((int)0xff000000);
                    }
                }
            }
        }
        public Bitmap Render()
        {
            Bitmap result=new Bitmap(Bounds.Width,Bounds.Height,PixelFormat.Format32bppArgb);
            try
            {
                BitmapData data=result.LockBits(new Rectangle(Point.Empty,Size),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                try
                {
                    int[] line=new int[Bounds.Width];
                    for(int y=Bounds.Top;y<Bounds.Bottom;y++)
                    {
                        int row=(y&(Side-1))*Side;
                        for(int x=Bounds.Left;x<Bounds.Right;)
                        {
                            int offset=x&(Side-1);
                            int length=Math.Min(Bounds.Right-x,Side-offset);
                            Tile t;
                            if(!tiles.TryGetValue(TileKey(x,y),out t))
                            {
                                for(int i=0;i<length;i++) line[x-Bounds.Left+i]=-1;
                            }
                            else
                            {
                                Array.Copy(t.color,row+offset,line,x-Bounds.Left,length);
                                if(HasHoles) for(int i=0;i<length;i++)
                                    if(line[x-Bounds.Left+i]==0) line[x-Bounds.Left+i]=-1;
                            }
                            x+=length;
                        }
                        Marshal.Copy(line,0,IntPtr.Add(data.Scan0,(y-Bounds.Top)*data.Stride),line.Length);
                    }
                }
                finally { result.UnlockBits(data); }
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        public Bitmap Preview(int maxW,int maxH)
        {
            double scale=Math.Min(1.0,Math.Min(maxW/(double)Bounds.Width,maxH/(double)Bounds.Height));
            int pw=Math.Max(1,(int)Math.Round(Bounds.Width*scale)),ph=Math.Max(1,(int)Math.Round(Bounds.Height*scale));
            Bitmap result=new Bitmap(pw,ph,PixelFormat.Format32bppArgb);
            BitmapData data=result.LockBits(new Rectangle(0,0,pw,ph),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try
            {
                // Average a small, evenly distributed grid of source samples
                // so scaled-down text remains visible between scroll steps.
                int grid=scale>=0.95 ? 1 : scale>=0.42 ? 2 : 3, n=grid*grid;
                int[] xs=new int[pw*grid], row=new int[pw],rb=new int[pw],green=new int[pw];
                for(int k=0;k<xs.Length;k++) xs[k]=Bounds.Left+(int)((k+0.5)*Bounds.Width/xs.Length);
                for(int y=0;y<ph;y++)
                {
                    Array.Clear(rb,0,pw); Array.Clear(green,0,pw);
                    for(int sub=0;sub<grid;sub++)
                    {
                        int sy=Bounds.Top+(int)((y*grid+sub+0.5)*Bounds.Height/(ph*grid));
                        int iy=(sy&(Side-1))*Side;
                        int last=int.MinValue; Tile tile=null;
                        for(int x=0,k=0;x<pw;x++)
                        {
                            for(int i=0;i<grid;i++,k++)
                            {
                                int sx=xs[k], id=TileKey(sx,sy);
                                if(id!=last) {tiles.TryGetValue(id,out tile);last=id;}
                                int c=tile==null ? 0 : tile.color[iy+(sx&(Side-1))];
                                if(c==0) c=((x+y)%10<5)?0xeaa446:0xffdf9a;
                                rb[x]+=c&0xff00ff;
                                green[x]+=(c>>8)&255;
                            }
                        }
                    }
                    for(int x=0;x<pw;x++)
                        row[x]=unchecked((int)0xff000000)|(((rb[x]>>16)/n)<<16)|((green[x]/n)<<8)|((rb[x]&65535)/n);
                    Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),pw);
                }
            }
            finally {result.UnlockBits(data);}
            using(Graphics g=Graphics.FromImage(result))
            using(Pen pen=new Pen(Color.FromArgb(0,184,156),2))
            {
                g.DrawRectangle(pen,(float)(Position.X-Bounds.Left)*pw/Bounds.Width,
                    (float)(Position.Y-Bounds.Top)*ph/Bounds.Height,
                    Math.Max(1,(float)w*pw/Bounds.Width-1),Math.Max(1,(float)h*ph/Bounds.Height-1));
            }
            return result;
        }
        public void Dispose()
        {
            tiles.Clear(); gaps.Clear(); before=after=samples=matches=votes=null;
        }
    }
}
