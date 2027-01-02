using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DefuSnap
{
    // A small, single text region. All sampling and painting is local to the
    // patch so preview, cancel and undo never have to modify the source.
    internal static partial class TextRepair
    {
        // Preparing the patch is independent of the replacement. Reuse it as
        // the user types, changes fonts or temporarily clears the input.
        internal sealed class Template : IDisposable
        {
            readonly Bitmap background;
            readonly Color color;
            readonly Layout layout;
            readonly Relief relief;

            readonly Cutout cutout;
            internal Template(Bitmap source,Rectangle area,Point[] contour=null)
            {
                int w=area.Width,h=area.Height;
                if(w<=0 || h<=0 || area.Left<0 || area.Top<0 ||
                    area.Left>source.Width-w || area.Top>source.Height-h)
                    throw new ArgumentOutOfRangeException("area");
                var data=new int[checked(w*h)];
                Copy(source,area,data,true);
                if(contour!=null)cutout=new Cutout(data,w,h,contour);
                layout=Clean(data,w,h,out color,out relief,out palette);
                background=new Bitmap(w,h,PixelFormat.Format32bppArgb);
                try { Copy(background,new Rectangle(0,0,w,h),data,false); }
                catch { background.Dispose(); throw; }
            }

            readonly int[] palette;
            internal bool Vertical { get { return layout.Vertical; } }
            internal Color Ink { get { return color; } }

            internal Bitmap RecognitionSample(Bitmap source,bool? vertical)
            {
                if(cutout!=null) {
                    using(var selected=cutout.Selected())return layout.Sample(selected,vertical ?? Vertical);
                }
                return layout.Sample(source,vertical ?? Vertical);
            }

            internal void SetOriginalText(string text) { layout.Identify(text); }

            internal Bitmap Render(string text,string family,Color? ink,int pixels,bool? bold,
                bool? vertical=null,int spacing=0,Bitmap source=null)
            {
                var result=(Bitmap)background.Clone();
                try {
                    if(!String.IsNullOrWhiteSpace(text)) {
                        Paint(result,layout,text,family,ink ?? color,pixels,bold,vertical ?? Vertical,spacing,relief,
                            ink.HasValue?null:palette);
                        if(source!=null && source.Size==result.Size && (vertical ?? Vertical)==Vertical &&
                            family==null && ink==null && pixels==0 && bold==null && spacing==0)
                            layout.KeepOriginalLetters(source,result,text);
                        if(source!=null && source.Size==result.Size)
                            MatchGrain(result,source,layout);
                    }
                    if(cutout!=null)cutout.Restore(result);
                    return result;
                } catch { result.Dispose(); throw; }
            }

            public void Dispose() { background.Dispose(); }
        }

        static void Copy(Bitmap bitmap,Rectangle rect,int[] data,bool read)
        {
            var bits=bitmap.LockBits(rect,read?ImageLockMode.ReadOnly:ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try {
                for(int y=0;y<rect.Height;y++) {
                    var row=IntPtr.Add(bits.Scan0,y*bits.Stride);
                    if(read)Marshal.Copy(row,data,y*rect.Width,rect.Width);
                    else Marshal.Copy(data,y*rect.Width,row,rect.Width);
                }
            } finally { bitmap.UnlockBits(bits); }
        }

        static int Distance(int a,int b)
        {
            int d=Math.Abs((a&255)-(b&255))+Math.Abs(((a>>8)&255)-((b>>8)&255))+
                Math.Abs(((a>>16)&255)-((b>>16)&255));
            return Math.Max((d+1)/3,Math.Abs((int)((uint)a>>24)-(int)((uint)b>>24)));
        }

        static int Blend(int a,int b,int i,int length)
        {
            if(a==b || length==0)return a;
            int value=0;
            for(int shift=0;shift<32;shift+=8)
                value|=((((a>>shift)&255)*(length-i)+((b>>shift)&255)*i+length/2)/length)<<shift;
            return value;
        }

        // A solid background can be found even in a tight crop with text
        // touching most of the corners. Avoid a dictionary for large images.
        static bool Solid(int[] data,int w,out int paper)
        {
            int step=(data.Length/8192)|1,votes=0;
            paper=0;
            for(int i=0;i<data.Length;i+=step) {
                if(votes==0)paper=data[i];
                votes+=data[i]==paper?1:-1;
            }
            int count=0;
            for(int i=0;i<data.Length;i+=step)if(data[i]==paper)count++;
            if(count*2<=data.Length/step)return false;
            // A heavy headline may cover most pixels inside the box. Only
            // trust a flat color that also appears along the rim.
            for(int y=0;y<Math.Min(3,data.Length/w);y++) {
                int rim=0;
                for(int x=0;x<w;x++) {
                    if(data[y*w+x]==paper)rim++;
                    if(data[data.Length-(y+1)*w+x]==paper)rim++;
                }
                if(rim*4>=w)return true;
            }
            return false;
        }

        // Use medians so one or two stray strokes touching a corner don't
        // become the background. Interpolating the four colors follows ramps.
        static int Corner(int[] data,int w,int h,bool right,bool bottom)
        {
            int sx=Math.Min(w,Math.Min(48,Math.Max(5,w/8)));
            int sy=Math.Min(h,Math.Min(16,Math.Max(2,h/8)));
            int value=0;
            var samples=new byte[sx*sy];
            for(int shift=0;shift<32;shift+=8) {
                int n=0;
                for(int y=0;y<sy;y++)
                    for(int x=0;x<sx;x++)
                        samples[n++]=(byte)(data[(bottom?h-1-y:y)*w+(right?w-1-x:x)]>>shift);
                Array.Sort(samples);
                value|=samples[n/2]<<shift;
            }
            return value;
        }

        // In a tight crop a stroke may cover a whole corner. If the other
        // three agree, do not spread that stroke across the background ramp.
        static int CheckCorner(int c,int a,int b,int opposite)
        {
            int reference=Blend(a,b,1,2);
            return Distance(a,b)<=6 && Distance(reference,opposite)<=6 && Distance(c,reference)>18
                ?reference:c;
        }

        // Enlarging a compressed screenshot also enlarges the tinted halos
        // around the strokes. Sample the whole rim, since a tight selection
        // can have text in all four corners. Require the same background tone
        // to occur across the interior before treating it as a flat surface.
        static bool FlatRim(int[] data,int w,int h,int tl,int tr,int bl,int br,out int paper)
        {
            int n=Math.Min(512,2*(w+h));
            var rim=new int[n];
            int ramp=0;
            for(int i=0;i<n;i++){
                int q=(int)((long)i*2*(w+h)/n);
                int x,y;
                if(q<2*w){x=q%w;y=q<w?0:h-1;}
                else{x=q<2*w+h?0:w-1;y=(q-2*w)%h;}
                rim[i]=data[y*w+x];
                int predicted=Blend(Blend(tl,tr,x,w-1),Blend(bl,br,x,w-1),y,h-1);
                if(Distance(rim[i],predicted)<=2)ramp++;
            }
            int best=0;
            paper=0;
            foreach(int candidate in rim){
                int count=0;
                foreach(int c in rim)if(Distance(c,candidate)<=5)count++;
                if(count>best){best=count;paper=candidate;}
            }
            if(best*4<n)return false;
            var channel=new byte[best];
            int center=0;
            for(int shift=0;shift<32;shift+=8){
                int j=0;
                foreach(int c in rim)if(Distance(c,paper)<=5)channel[j++]=(byte)(c>>shift);
                Array.Sort(channel);
                center|=channel[best/2]<<shift;
            }
            paper=center;
            int uniform=0;
            foreach(int c in rim)if(Distance(c,paper)<=2)uniform++;
            if(ramp>uniform+n/8)return false;
            int sx=Math.Max(1,w/100),sy=Math.Max(1,h/100);
            for(int row=0;row<2;row++)for(int col=0;col<2;col++){
                int close=0,total=0;
                for(int y=row*h/2;y<(row+1)*h/2;y+=sy)
                    for(int x=col*w/2;x<(col+1)*w/2;x+=sx){
                        if(Distance(data[y*w+x],paper)<=5)close++;
                        total++;
                    }
                if(close*20<total)return false;
            }
            return true;
        }

        // A table border along a side should neither disappear nor count as ink.
        static bool Rule(int[] data,int index,int step,int length,int background,int cross)
        {
            int first=data[index+step*(length/2)],matches=0;
            if(length<8 || Distance(first,background)<24)return false;
            int begin=length,end=0;
            for(int i=0;i<length;i++)
                if(Distance(data[index+step*i],first)<20) {
                    matches++;begin=Math.Min(i,begin);end=i;
                }
            return matches==length || (matches>=length-Math.Min(8,length/4) &&
                Distance(data[cross+step*begin],first)<20 && Distance(data[cross+step*end],first)<20);
        }

        // Look for a second tone on the opposite side of the background,
        // adjacent to the lettering. Compare its thickness on each side of
        // the strokes to distinguish a drop shadow from a symmetric outline.
        sealed class Relief
        {
            internal Color Shade;
            internal int X,Y,Border;

            static int Thickness(byte[] tones,int w,int h,int dx,int dy,out int count)
            {
                count=0;
                int sum=0,limit=Math.Min(32,Math.Max(3,h/6));
                int step=dy*w+dx;
                for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
                    int p=y*w+x;
                    if(tones[p]!=1)continue;
                    int stop=Math.Min(limit,dx>0?w-1-x:dx<0?x:dy>0?h-1-y:y);
                    if(stop==0 || tones[p+step]==1)continue;
                    int j=1;
                    while(j<=stop && j<=3 && tones[p+step*j]==0)j++;
                    if(j>stop || j>3 || tones[p+step*j]!=2)continue;
                    int start=j;
                    while(j<=stop && tones[p+step*j]==2)j++;
                    count++;
                    sum+=j-start;
                }
                return count<4?0:(int)Math.Round(sum/(double)count);
            }

            internal static Relief Detect(int[] data,int w,int h,byte[] distances,int paper,int peak)
            {
                int mid=Light(paper),cut=Math.Max(18,peak/5);
                if(mid<cut || mid>255-cut)return null;
                int bright=0,dark=0,plain=0;
                for(int p=0;p<data.Length;p++) {
                    if(distances[p]<cut){plain++;continue;}
                    int d=Light(data[p])-mid;
                    if(d>cut)bright++;
                    if(d<-cut)dark++;
                }
                if(plain<data.Length/6 || Math.Min(bright,dark)<Math.Max(10,data.Length/100))return null;
                var tones=new byte[data.Length];
                int direction=bright>=dark?1:-1,n=0;
                var shadeHistogram=new int[256];
                for(int p=0;p<data.Length;p++) {
                    if(distances[p]<cut)continue;
                    int d=direction*(Light(data[p])-mid);
                    if(d>cut)tones[p]=1;
                    if(d>=-cut)continue;
                    tones[p]=2;
                    n++;shadeHistogram[distances[p]]++;
                }
                int nl,nr,nt,nb;
                int l=Thickness(tones,w,h,-1,0,out nl),right=Thickness(tones,w,h,1,0,out nr);
                int top=Thickness(tones,w,h,0,-1,out nt),bottom=Thickness(tones,w,h,0,1,out nb);
                if(l+right+top+bottom==0 || nl+nr+nt+nb<Math.Sqrt(n))return null;
                // Sample the solid part, not the antialiased edge.
                int cutoff=Peak(shadeHistogram,n/20)*4/5;
                n=0;
                long r=0,g=0,b=0;
                for(int p=0;p<data.Length;p++)if(tones[p]==2) {
                    if(distances[p]>=cutoff) {
                        var c=Color.FromArgb(data[p]);
                        n++;r+=c.R;g+=c.G;b+=c.B;
                    }
                    distances[p]=0;
                }
                var effect=new Relief{Shade=Color.FromArgb((int)(r/n),(int)(g/n),(int)(b/n))};
                int dx=nr-nl,dy=nb-nt;
                double strongest=Math.Max(Math.Abs(dx),Math.Abs(dy));
                if(strongest<=(nl+nr+nt+nb)*.08)
                    effect.Border=Math.Max(1,Math.Min(h/18,(l+right+top+bottom)/4));
                else {
                    // Side-to-side imbalance is more reliable than length
                    // alone when the shadow falls inside a closed letter.
                    effect.X=(int)Math.Round((dx>0?right:-l)*Math.Pow(dx/strongest,2));
                    effect.Y=(int)Math.Round((dy>0?bottom:-top)*Math.Pow(dy/strongest,2));
                }
                return effect;
            }

            static int Light(int c){return ((c&255)+((c>>8)&255)+((c>>16)&255))/3;}
        }

        static int Peak(int[] histogram,int skip)
        {
            int peak=255;
            while(peak>0 && (skip-=histogram[peak])>=0)peak--;
            return peak;
        }

        // Include the faint anti-aliased fringe, but keep table rules.
        static void MarkStroke(byte[] mask,int w,int h,int x,int y)
        {
            for(int yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1);yy++)
                for(int xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++)
                    if(mask[yy*w+xx]==0)mask[yy*w+xx]=1;
        }

        // A solid colour is reliable when it repeats. For softened or compressed
        // type average the dense part of the ink, not an isolated highlight.
        static Color StrokeColor(int[] data,byte[] distances,int peak,int samples,Color estimate,int paper)
        {
            var colors=new Dictionary<int,int>();
            int best=0,value=estimate.ToArgb();
            var hist=new int[256];
            int bg=Luma(paper);
            for(int p=0;p<data.Length;p++){
                if(distances[p]<peak*.92)continue;
                hist[Math.Abs(Luma(data[p])-bg)]++;
                int count;
                if(!colors.TryGetValue(data[p],out count) && colors.Count>=16384)continue;
                colors[data[p]]=++count;
                if(count>best){value=data[p];best=count;}
            }
            if(best>=Math.Max(2,samples/4))return Color.FromArgb(value);
            int cut=Peak(hist,samples/3);
            if(cut<48 || samples<8 || estimate.A!=255)return estimate;
            long r=0,g=0,b=0;
            int n=0;
            for(int p=0;p<data.Length;p++) {
                if(distances[p]<peak*.92 || Math.Abs(Luma(data[p])-bg)<cut)continue;
                int c=data[p];
                r+=(c>>16)&255;g+=(c>>8)&255;b+=c&255;n++;
            }
            return n==0?estimate:Color.FromArgb((int)(r/n),(int)(g/n),(int)(b/n));
        }

        // Compressed lettering can leave a dark or desaturated rim several
        // pixels wide. A rim is not a clean sample for filling a whole stroke.
        // Extend only into off-color neighbors, never into protected rules.
        static void MarkFringe(byte[] mask,int start,int step,int length,int radius,bool vertical)
        {
            int reach=0;
            for(int i=0,p=start;i<length;i++,p+=step){
                if(mask[p]==1 || (vertical && mask[p]==4))reach=radius;
                else if(mask[p]==2)reach=0;
                else if(reach>0){
                    reach--;
                    if(mask[p]==0)mask[p]=vertical?(byte)5:(byte)4;
                }
            }
        }

        static bool SmoothPaper(int[] hist,int peak)
        {
            int close=0,total=0;
            for(int d=0;d<peak/3;d++){
                total+=hist[d];
                if(d<=Math.Min(10,peak/12))close+=hist[d];
            }
            return peak>=32 && total>0 && close>=.65*total;
        }

        // Chroma bleed changes RGB much more than luminance. A second
        // recurring background tone or a wide brightness range is texture,
        // so keep the existing neighbor-based interpolation in that case.
        static bool CompressedPaper(int[] data,byte[] distances,int[] hist,int paper,int peak)
        {
            int cut=peak/3,second=0,total=0;
            for(int d=0;d<cut;d++){
                total+=hist[d];
                if(d>7)second=Math.Max(second,hist[d]);
            }
            if(peak<32 || second*5>total)return false;
            int close=0,samples=0,baseLight=Luma(paper);
            for(int i=0,step=(data.Length/8192)|1;i<data.Length;i+=step){
                if(distances[i]>=cut)continue;
                if(Math.Abs(Luma(data[i])-baseLight)<=8)close++;
                samples++;
            }
            return samples>0 && close>=.72*samples;
        }

        static Layout Clean(int[] data,int w,int h,out Color color,out Relief relief,out int[] palette)
        {
            palette=null;
            relief=null;
            var heading=Heading.TryRead(data,w,h,out color);
            if(heading!=null)return heading;
            int paper;
            bool solid=Solid(data,w,out paper);
            bool flat=solid;
            int tl=paper,tr=paper,bl=paper,br=paper;
            if(!solid) {
                tl=Corner(data,w,h,false,false);tr=Corner(data,w,h,true,false);
                bl=Corner(data,w,h,false,true);br=Corner(data,w,h,true,true);
                tl=CheckCorner(tl,tr,bl,br);tr=CheckCorner(tr,tl,br,bl);
                bl=CheckCorner(bl,tl,br,tr);br=CheckCorner(br,tr,bl,tl);
                flat=FlatRim(data,w,h,tl,tr,bl,br,out paper);
                if(flat)tl=tr=bl=br=paper;
                else paper=Blend(Blend(tl,tr,1,2),Blend(bl,br,1,2),1,2);
            }
            var bg=Color.FromArgb(paper);
            color=bg.A>=128 && bg.GetBrightness()<.5f?Color.White:Color.Black;
            var lineX=new bool[w];
            int edgeX=Math.Min(4,w/5),edgeY=Math.Min(4,h/5);
            for(int x=0;x<w;x++)
                if(x<edgeX || x>=w-edgeX)lineX[x]=Rule(data,x,w,h,Blend(tl,tr,x,w-1),w/2);
            var distances=new byte[data.Length];
            // 0: source paper, 1: repair, 2: protected rule, 3: repair with
            // vertical neighbors only (no paper samples in the entire row),
            // 4 / 5: check for horizontal / vertical compression fringe.
            var mask=new byte[data.Length];
            var hist=new int[256];
            for(int y=0;y<h;y++) {
                int l=Blend(tl,bl,y,h-1),r=Blend(tr,br,y,h-1);
                bool lineY=(y<edgeY || y>=h-edgeY) && Rule(data,y*w,1,w,l,(h/2)*w);
                for(int x=0;x<w;x++) {
                    int p=y*w+x;
                    if(lineY || lineX[x]){ mask[p]=2; continue; }
                    int delta=Distance(data[p],Blend(l,r,x,w-1));
                    distances[p]=(byte)delta;
                    hist[delta]++;
                }
            }

            // Ignore isolated compression noise in the estimate of ink color.
            int peak=Peak(hist,data.Length/400);
            if(peak<10 && solid)peak=Peak(hist,0);
            if(peak<10)return new Layout(w,h,null,Rectangle.Empty);
            relief=Relief.Detect(data,w,h,distances,paper,peak);
            if(relief!=null) {
                Array.Clear(hist,0,hist.Length);
                foreach(byte d in distances)hist[d]++;
                peak=Peak(hist,data.Length/400);
            }
            int threshold=Math.Max(5,peak/3),core=peak/2;
            int left=w,right=-1,top=h,bottom=-1;
            long red=0,green=0,blue=0,alpha=0;
            int samples=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
                int p=y*w+x,d=distances[p];
                if(d<threshold)continue;
                MarkStroke(mask,w,h,x,y);
                if(d<core)continue;
                left=Math.Min(left,x);right=Math.Max(right,x);
                top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                if(d>=peak*.92) {
                    var c=Color.FromArgb(data[p]);
                    red+=c.R;green+=c.G;blue+=c.B;alpha+=c.A;samples++;
                }
            }
            if(samples==0)return new Layout(w,h,null,Rectangle.Empty);
            color=Color.FromArgb((int)(alpha/samples),(int)(red/samples),(int)(green/samples),(int)(blue/samples));
            color=StrokeColor(data,distances,peak,samples,color,paper);
            if(flat && !CompressedPaper(data,distances,hist,paper,peak))flat=false;
            bool smooth=relief==null && (flat || SmoothPaper(hist,peak));
            // Keep subpixel coverage separate from the expanded erase mask.
            for(int p=0;p<distances.Length;p++)
                distances[p]=(byte)Math.Min(255,(distances[p]*255+peak/2)/peak);
            if(flat && relief==null)palette=SampleEdges(data,distances,mask,paper,color);
            var bounds=Rectangle.FromLTRB(left,top,right+1,bottom+1);
            // Measure the sign before filling the background. The erase mask
            // includes shadows and ornaments that should not define the plane.
            var plane=TextPlane.Measure(data,w,distances,bounds,color.ToArgb(),peak);
            if(plane!=null && relief!=null && !plane.HasStrokeColor(data,w,relief.Shade)) {
                relief=null;
                plane.MeasureInk(data,w,color.ToArgb(),distances,mask);
            }
            if(relief!=null) {
                // Shadows pollute even the close neighbors of each stroke.
                // Follow the background ramp, fading into intact texture.
                for(int y=0;y<h;y++) {
                    int l=Blend(tl,bl,y,h-1),r=Blend(tr,br,y,h-1);
                    for(int x=0;x<w;x++) {
                        int p=y*w+x;
                        if(mask[p]==2)continue;
                        int c=Blend(l,r,x,w-1);
                        data[p]=Blend(data[p],c,Math.Min(5,Distance(data[p],c)),5);
                    }
                }
            } else if(smooth) {
                int radius=flat?Math.Max(3,Math.Min(40,Math.Min(bounds.Width,bounds.Height)/8)):
                    Math.Max(2,Math.Min(12,Math.Min(bounds.Width,bounds.Height)/14));
                for(int y=0;y<h;y++){
                    MarkFringe(mask,w*y,1,w,radius,false);
                    MarkFringe(mask,w*y+w-1,-1,w,radius,false);
                }
                for(int x=0;x<w;x++){
                    MarkFringe(mask,x,w,h,radius,true);
                    MarkFringe(mask,x+w*(h-1),-w,h,radius,true);
                }
                for(int y=0;y<h;y++){
                    int l=Blend(tl,bl,y,h-1),r=Blend(tr,br,y,h-1);
                    for(int x=0;x<w;x++){
                        int p=y*w+x;
                        if(mask[p]!=1 && mask[p]<4)continue;
                        int c=Blend(l,r,x,w-1);
                        if(mask[p]==1 || Distance(data[p],c)>Math.Min(3,peak/24))data[p]=c;
                    }
                }
            } else {
                for(int y=0;y<h;y++)Fill(data,mask,w*y,1,w,paper,false);
                for(int x=0;x<w;x++)Fill(data,mask,x,w,h,paper,true);
            }
            return new Layout(w,h,distances,bounds,plane);
        }

        // Interpolate only masked runs using the nearest clean neighbors in
        // both directions. An unmasked pixel is always read in its original state.
        static void Fill(int[] data,byte[] mask,int start,int step,int length,int paper,bool vertical)
        {
            int left=-1;
            for(int i=0;i<length;) {
                if(mask[start+i*step]==0){ left=i++; continue; }
                int end=i+1;
                while(end<length && mask[start+end*step]!=0)end++;
                bool missing=left<0 && end==length;
                int a=left>=0?data[start+left*step]:missing?paper:data[start+end*step];
                int b=end<length?data[start+end*step]:a;
                for(;i<end;i++) {
                    int p=start+i*step;
                    if(mask[p]==2)continue;
                    if(!vertical && missing)mask[p]=3;
                    if(vertical && missing)continue;
                    int c=Blend(a,b,i-left,end-left);
                    data[p]=vertical && mask[p]!=3?Blend(data[p],c,1,2):c;
                }
            }
        }

        static void Paint(Bitmap patch,Layout layout,string text,string family,Color color,
            int pixels,bool? bold,bool column,int spacing,Relief relief,int[] palette)
        {
            // Variable fonts can use overlapping contours for a single stem.
            using(var path=new GraphicsPath(FillMode.Winding))
            using(var g=Graphics.FromImage(patch)) {
                float extra;
                layout.Compose(path,text,family,pixels,bold,column,spacing,out extra);
                if(path.PointCount==0)return;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(relief!=null) {
                    if(relief.Border>0) {
                        using(var pen=new Pen(relief.Shade,2*relief.Border){LineJoin=LineJoin.Round})
                            g.DrawPath(pen,path);
                    } else using(var shade=new SolidBrush(Color.FromArgb(205,relief.Shade))) {
                        int steps=Math.Max(Math.Abs(relief.X),Math.Abs(relief.Y));
                        var state=g.Save();
                        for(int i=0;i<steps;i++) {
                            g.TranslateTransform((float)relief.X/steps,(float)relief.Y/steps);
                            g.FillPath(shade,path);
                        }
                        if(steps>3)using(var pen=new Pen(Color.FromArgb(65,relief.Shade),steps*.4f){LineJoin=LineJoin.Round})
                            g.DrawPath(pen,path);
                        g.Restore(state);
                    }
                }
                if((layout.Softness>.12f || palette!=null) && relief==null) {
                    using(var layer=new Bitmap(patch.Width,patch.Height,PixelFormat.Format32bppArgb)) {
                        using(var mask=Graphics.FromImage(layer)) {
                            mask.SmoothingMode=SmoothingMode.AntiAlias;
                            FillLetters(mask,path,Color.White,extra);
                        }
                        Soften(layer,palette==null?layout.Softness:Math.Max(.22f,layout.Softness),color,palette,
                            pixels==0?layout.SmallInkContrast:0);
                        g.DrawImageUnscaled(layer,0,0);
                    }
                } else FillLetters(g,path,color,extra);
            }
        }

        static void FillLetters(Graphics g,GraphicsPath path,Color ink,float extra)
        {
            using(var brush=new SolidBrush(ink))g.FillPath(brush,path);
            if(extra>.15f) {
                // GDI+ snaps subpixel pen widths to a whole pixel. Adjust
                // opacity instead so a small correction stays fractional.
                Color outline=extra<1?Color.FromArgb((int)(ink.A*extra),ink):ink;
                using(var pen=new Pen(outline,Math.Max(1,extra)){LineJoin=LineJoin.Round})
                    g.DrawPath(pen,path);
            }
        }

        // Two moving averages approximate the wider transition on an enlarged
        // screenshot. Each pass costs the same regardless of the blur radius.
        static void BlurInk(byte[] src,byte[] dst,int w,int h,int radius,bool down)
        {
            int lines=down?w:h,length=down?h:w,step=down?w:1,span=2*radius+1;
            for(int line=0;line<lines;line++) {
                int pos=down?line:line*w,sum=0;
                for(int i=0;i<radius && i<length;i++)sum+=src[pos+i*step];
                for(int i=0;i<length;i++,pos+=step) {
                    if(i+radius<length)sum+=src[pos+radius*step];
                    if(i>radius)sum-=src[pos-(radius+1)*step];
                    dst[pos]=(byte)((sum+radius)/span);
                }
            }
        }

        // Only diffuse the new coverage, never the photograph behind it.
        static void Soften(Bitmap layer,float amount,Color ink,int[] palette,int smallInkContrast)
        {
            int w=layer.Width,h=layer.Height,k=(int)(amount*80);
            var r=new Rectangle(0,0,w,h);
            var data=new int[w*h];
            var alpha=new byte[w*h];
            Copy(layer,r,data,true);
            int rgb=ink.ToArgb()&0xffffff;
            if(amount>1) {
                var temp=new byte[alpha.Length];
                for(int i=0;i<data.Length;i++)alpha[i]=(byte)((uint)data[i]>>24);
                int radius=Math.Max(1,(int)(amount*1.225f));
                for(int pass=0;pass<2;pass++) {
                    BlurInk(alpha,temp,w,h,radius,false);
                    BlurInk(temp,alpha,w,h,radius,true);
                }
                for(int i=0;i<data.Length;i++)
                    data[i]=palette!=null?palette[alpha[i]]:rgb|(((alpha[i]*ink.A+127)/255)<<24);
                Copy(layer,r,data,false);
                return;
            }
            if(smallInkContrast>0) {
                // The antialiased path already has soft edges. Limit the second
                // filter to the excess contrast of this particular replacement.
                long mass=0,energy=0;
                foreach(int pixel in data) {
                    int a=(int)((uint)pixel>>24);
                    if(a<8)continue;
                    mass+=a;energy+=a*a;
                }
                if(mass>0)k=Math.Min(k,Math.Max(0,((int)(energy/mass)-smallInkContrast)*(amount>0.25f?3:2)/4));
            }
            for(int i=0;i<data.Length;i++) {
                int a=i%w==0?0:(int)((uint)data[i-1]>>24);
                int b=i%w==w-1?0:(int)((uint)data[i+1]>>24);
                alpha[i]=(byte)((((uint)data[i]>>24)*(256-2*k)+(a+b)*k+128)/256);
            }
            for(int i=0;i<data.Length;i++) {
                int a=i<w?0:alpha[i-w],b=i>=data.Length-w?0:alpha[i+w];
                int value=(alpha[i]*(256-2*k)+(a+b)*k+128)/256;
                data[i]=palette!=null?palette[value]:rgb|(((value*ink.A+127)/255)<<24);
            }
            Copy(layer,r,data,false);
        }

        // Measure subtle compression grain / sensor noise on intact areas of the
        // source crop and reproduce the same micro-texture on modified pixels.
        static void MatchGrain(Bitmap result,Bitmap source,Layout layout)
        {
            int w=result.Width,h=result.Height;
            if(w<8 || h<8)return;
            var rect=new Rectangle(0,0,w,h);
            var src=new int[w*h];
            var dst=new int[w*h];
            Copy(source,rect,src,true);
            Copy(result,rect,dst,true);

            // Estimate high-frequency noise on border/background pixels where source == result
            double diffSum=0;
            int samples=0;
            for(int y=1;y<h-1;y++) {
                int row=y*w;
                for(int x=1;x<w-1;x++) {
                    int p=row+x;
                    if(src[p]!=dst[p])continue;
                    int c=src[p];
                    int l=src[p-1],r=src[p+1],u=src[p-w],d=src[p+w];
                    int lumC=((c>>16)&255)*77+((c>>8)&255)*150+(c&255)*29;
                    int lumAvg=((((l>>16)&255)+((r>>16)&255)+((u>>16)&255)+((d>>16)&255))*77+
                                (((l>>8)&255)+((r>>8)&255)+((u>>8)&255)+((d>>8)&255))*150+
                                ((l&255)+(r&255)+(u&255)+(d&255))*29)>>2;
                    int delta=Math.Abs(lumC-lumAvg)>>8;
                    if(delta<=24) { diffSum+=delta; samples++; }
                }
            }
            if(samples<20)return;
            double meanNoise=diffSum/samples;
            if(meanNoise<0.9 && layout.Softness<0.22f)return;
            double amp=Math.Min(10.0,Math.Max(meanNoise*1.35,layout.Softness>0.22f?2.2:0));
            if(amp<0.8)return;

            bool changed=false;
            for(int y=0;y<h;y++) {
                int row=y*w;
                for(int x=0;x<w;x++) {
                    int p=row+x;
                    if(src[p]==dst[p])continue;
                    // Combine fine pixel grain and 2x2 block grain to mimic JPEG/resize texture
                    uint h1=(uint)(x*374761393+y*668265263);
                    h1=(h1^(h1>>13))*1274126177u;
                    double fine=((int)(h1>>24)-127.5)/127.5;
                    uint h2=(uint)((x>>1)*2246822519u+(y>>1)*3266489917u);
                    h2=(h2^(h2>>15))*668265263u;
                    double block=((int)(h2>>24)-127.5)/127.5;
                    int n=(int)Math.Round((fine*0.55+block*0.45)*amp);
                    if(n==0)continue;
                    int c=dst[p];
                    int a=(int)((uint)c>>24);
                    int rr=Math.Max(0,Math.Min(255,((c>>16)&255)+n));
                    int gg=Math.Max(0,Math.Min(255,((c>>8)&255)+n));
                    int bb=Math.Max(0,Math.Min(255,(c&255)+n));
                    dst[p]=(a<<24)|(rr<<16)|(gg<<8)|bb;
                    changed=true;
                }
            }
            if(changed)Copy(result,rect,dst,false);
        }
    }
}
