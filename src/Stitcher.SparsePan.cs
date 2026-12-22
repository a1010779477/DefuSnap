using System;
using System.Collections.Generic;
using System.Drawing;

namespace DefuSnap
{
    internal sealed partial class Stitcher
    {
        // At high speed the common strip can lie almost entirely outside
        // Prepare's sampling margins. Verify it directly, counting changed
        // corners in both images. Do not count stationary map controls.
        double FastPanScore(Point d,int left,int top,int width,int height)
        {
            if(width<32 || height<32 || width*height<12000 ||
               Math.Abs(d.X)*10>w*9 || Math.Abs(d.Y)*10>h*9)return 2;
            int shift=d.X+d.Y*w;
            int step=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(width*height/64000.0)));
            var cells=new int[48];
            var shapes=new HashSet<int>();
            int agree=0,total=0,regions=0,active=0;
            for(int y=0;y<height;y+=step){
                for(int x=y/step*37%step;x<width;x+=step){
                    int p=(top+y)*w+left+x,q=p+shift;
                    if(Dist(before[p],after[p])<30 || Dist(before[q],after[q])<30)continue;
                    if(!(Edge(after,p,1) && Edge(after,p,w)) &&
                       !(Edge(before,q,1) && Edge(before,q,w)))continue;
                    total++;
                    if(Dist(after[p],before[q])>45 ||
                       Dist(after[p-3],before[q-3])+Dist(after[p+3],before[q+3])+
                       Dist(after[p-3*w],before[q-3*w])+Dist(after[p+3*w],before[q+3*w])>115)continue;
                    agree++;
                    if(shapes.Count<32)shapes.Add(Fingerprint(after,p));
                    int cx=x*8/width,cy=y*6/height;
                    if(++cells[cy*8+cx]!=3)continue;
                    active++;
                    regions|=1<<((cy/3)*2+cx/4);
                }
            }
            // A fixed search bar can cover one corner of a thin strip.
            // Compensate for that missing region with stronger agreement.
            bool three=regions==7 || regions==11 || regions==13 || regions==14;
            if(agree<60 || agree*5<total*4 || shapes.Count<24 || active<9)return 2;
            if((active<12 || regions!=15) && ((!three && regions!=15) ||
               agree<96 || agree*20<total*19 || shapes.Count<32))return 2;
            return 0.20+0.8*(total-agree)/total;
        }

        // A lake or an empty part of a map can put all useful features on
        // one shore. Look for the same local shapes in both frames without
        // requiring every quadrant to contain a label or a road.
        bool SparsePan(out Point delta)
        {
            delta=Point.Empty;
            if(axis!=2 || ExpectedOffset.HasValue || !NativeHint.IsEmpty ||
               w<400 || h<260 || sampleCount<24 || sampleCount>40000)return false;
            int step=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(w*h/160000.0)));
            int span=Math.Min(5,step),half=span/2;
            var old=new Dictionary<int,int>();
            var current=new Dictionary<int,int>();
            // Expand each changed sample to its local cell. The cells are
            // disjoint, so one pixel never contributes two votes. Limit work
            // on dense animation, where this fallback is inappropriate.
            for(int i=0;i<sampleCount;i++){
                int x=samples[i]%w,y=samples[i]/w;
                if(x<10 || y<10 || x>=w-10 || y>=h-10)continue;
                for(int j=0;j<span;j++){
                    int p=(y-half+j)*w+x-half;
                    for(int k=0;k<span;k++,p++){
                        if(Dist(before[p],after[p])<25)continue;
                        PanAnchor(old,before,p);
                        PanAnchor(current,after,p);
                    }
                }
                if(old.Count>32000 || current.Count>32000)return false;
            }
            var votes=new Dictionary<int,int>();
            int best=0,winner=0;
            foreach(var entry in old){
                int p,q=entry.Value;
                if(q<0 || !current.TryGetValue(entry.Key,out p) || p<0)continue;
                int dx=q%w-p%w,dy=q/w-p/w;
                if((dx==0 && dy==0) || Math.Abs(dx)*10>w*9 || Math.Abs(dy)*10>h*9 ||
                   !AlignedWithHint(new Point(dx,dy)) || Dist(before[q],after[p])>45)continue;
                int key=(dy+h)*(2*w)+dx+w,n;
                votes.TryGetValue(key,out n);
                votes[key]=++n;
                if(n>best){winner=key;best=n;}
            }
            if(best<8)return false;
            foreach(var vote in votes)
                if(vote.Key!=winner && vote.Value*2>=best)return false;
            var move=new Point(winner%(2*w)-w,winner/(2*w)-h);
            int left=w,right=0,top=h,bottom=0,verified=0;
            var cells=new Dictionary<int,int>();
            foreach(var entry in old){
                int p,q=entry.Value;
                if(q<0 || !current.TryGetValue(entry.Key,out p) || p<0 ||
                   q%w-p%w!=move.X || q/w-p/w!=move.Y || !PanPatch(q,p))continue;
                int x=p%w,y=p/w;
                left=Math.Min(left,x);right=Math.Max(right,x);
                top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                int cell=(y/48)*2048+x/48,n;
                cells.TryGetValue(cell,out n);cells[cell]=n+1;
                verified++;
            }
            int regions=0;
            foreach(int count in cells.Values)if(count>=2)regions++;
            // A changing tooltip or a single moving marker is not a pan.
            if(verified<8 || verified*2<best || regions<3 ||
               (right-left<w/4 && bottom-top<h/4) || right-left<14 || bottom-top<14)return false;
            if(PanBorder(left,right,top,bottom,true) && PanBorder(top,bottom,left,right,false))return false;
            if(!PanOverlap(move) || PanStationary(move))return false;
            delta=move;
            return true;
        }

        // A dragged dialog can itself contain many unique text fragments.
        // Look for straight enclosing edges near the extremal matched points.
        bool PanBorder(int start,int end,int crossStart,int crossEnd,bool vertical)
        {
            int limit=vertical?w:h,step=vertical?1:w;
            for(int side=0;side<2;side++){
                int edge=side==0?start:end;
                int lo=Math.Max(2,edge-48),hi=Math.Min(limit-3,edge+48);
                for(int v=lo;v<=hi;v++){
                    int count=0;
                    for(int i=0;i<32;i++){
                        int cross=crossStart+(crossEnd-crossStart)*i/31;
                        int p=vertical?cross*w+v:v*w+cross;
                        if(Dist(after[p-2*step],after[p+2*step])>38 || Dist(after[p],after[p+2*step])>38)count++;
                    }
                    if(count>=26)return true;
                }
            }
            return false;
        }

        // Reject a matching local decal pasted onto unrelated textures.
        // Compare changed detail in the whole overlap in both directions;
        // uniform backgrounds and fixed controls add no positive evidence.
        bool PanOverlap(Point d)
        {
            int total=0,agree=0;
            for(int i=0;i<sampleCount;i++){
                int p=samples[i];
                if(Dist(before[p],after[p])<30)continue;
                for(int pass=0;pass<2;pass++){
                    int[] a=pass==0?after:before,b=pass==0?before:after;
                    int x=p%w+(pass==0?d.X:-d.X),y=p/w+(pass==0?d.Y:-d.Y);
                    if(x<3 || y<3 || x>=w-3 || y>=h-3)continue;
                    if(!Edge(a,p,1) && !Edge(a,p,w))continue;
                    int q=y*w+x;
                    total++;
                    if(Dist(a[p],b[q])<=45 && Dist(a[p-2],b[q-2])+Dist(a[p+2],b[q+2])+
                       Dist(a[p-2*w],b[q-2*w])+Dist(a[p+2*w],b[q+2*w])<148)agree++;
                }
            }
            return agree>=8 && agree*3>=total;
        }

        // A moving card can supply all the changed points on a stationary
        // map. Check for unchanged detail which the proposed shift would
        // displace. Ignore fixed tools at the margins and isolated icons.
        bool PanStationary(Point d)
        {
            int mx=w/10,my=h/9;
            int left=Math.Max(mx,3-d.X),right=Math.Min(w-mx,w-3-d.X);
            int top=Math.Max(my,3-d.Y),bottom=Math.Min(h-my,h-3-d.Y);
            int step=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(w*h/60000.0)));
            int offset=d.Y*w+d.X;
            int[] cells=new int[8*6];
            int count=0,xMin=8,xMax=0,yMin=6,yMax=0;
            for(int y=top;y<bottom;y+=step){
                for(int x=left+(y/step*37%step);x<right;x+=step){
                    int p=y*w+x,q=p+offset;
                    if(Dist(before[p],after[p])>12 || (!Edge(after,p,1) && !Edge(after,p,w)))continue;
                    if(Dist(before[p-2],after[p-2])+Dist(before[p+2],after[p+2])+
                       Dist(before[p-2*w],after[p-2*w])+Dist(before[p+2*w],after[p+2*w])>36)continue;
                    if(Dist(after[p],before[q])<=48 && Dist(after[p-2],before[q-2])+Dist(after[p+2],before[q+2])+
                       Dist(after[p-2*w],before[q-2*w])+Dist(after[p+2*w],before[q+2*w])<160)continue;
                    int cx=x*8/w,cy=y*6/h;
                    if(++cells[cy*8+cx]!=4)continue;
                    xMin=Math.Min(xMin,cx);xMax=Math.Max(xMax,cx);
                    yMin=Math.Min(yMin,cy);yMax=Math.Max(yMax,cy);
                    if(++count>=4 && (xMax-xMin>=2 || yMax-yMin>=2))return true;
                }
            }
            return false;
        }

        void PanAnchor(Dictionary<int,int> index,int[] frame,int p)
        {
            int c=frame[p];
            if((Dist(c,frame[p-2])<26 && Dist(c,frame[p+2])<26) ||
               (Dist(c,frame[p-2*w])<26 && Dist(c,frame[p+2*w])<26))return;
            int key=Fingerprint(frame,p);
            // Repeated glyphs, grid intersections and straight lines must
            // not be matched to an arbitrary copy on the other side.
            index[key]=index.ContainsKey(key)?-1:p;
        }

        bool PanPatch(int q,int p)
        {
            // Verify a wider neighbourhood than the fingerprint, including
            // changes at both ends. Unchanged water cannot justify a match.
            int energy=0,error=0,detail=0;
            for(int y=-6;y<=6;y+=2)
            for(int x=-6;x<=6;x+=2){
                int a=q+y*w+x,b=p+y*w+x;
                int diff=Dist(before[a],after[b]);
                int change=Dist(before[a],after[a])+Dist(before[b],after[b]);
                error+=diff;energy+=change;
                if(diff<28 && change>55)detail++;
            }
            return detail>=4 && energy>420 && error*6<energy;
        }
    }
}
