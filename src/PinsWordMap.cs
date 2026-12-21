using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;

namespace DefuSnap
{
    // A pin must respond to the first press before the OCR process starts.
    // Use local contrast to find the line, then refine its stops with the
    // recognized text. No desktop capture or OCR on the UI thread.
    internal sealed class PinWordMap
    {
        readonly Size size,source;
        readonly byte[] grey;
        internal unsafe PinWordMap(Bitmap view,Size original)
        {
            source=original;
            double k=Math.Min(1,Math.Sqrt(1400000d/((long)view.Width*view.Height)));
            size=new Size(Math.Max(1,(int)(view.Width*k)),Math.Max(1,(int)(view.Height*k)));
            grey=new byte[size.Width*size.Height];
            int w=view.Width,h=view.Height;
            BitmapData data=view.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try{
                int[] columns=new int[size.Width];
                for(int x=0;x<size.Width;x++)columns[x]=4*(int)((x+.5)*w/size.Width);
                for(int y=0;y<size.Height;y++){
                    byte* row=(byte*)data.Scan0+(int)((y+.5)*h/size.Height)*data.Stride;
                    for(int x=0;x<size.Width;x++){
                        byte* p=row+columns[x];
                        grey[y*size.Width+x]=(byte)((p[0]+p[1]*2+p[2])/4+255-p[3]);
                    }
                }
            }finally{view.UnlockBits(data);}
        }

        internal PinTextLine At(Point position)
        {
            int w=size.Width,h=size.Height;
            if(w<4 || h<5 || !new Rectangle(Point.Empty,source).Contains(position))return null;
            int cx=(int)((long)position.X*w/source.Width),cy=(int)((long)position.Y*h/source.Height);
            int top=Math.Max(0,cy-100),bottom=Math.Min(h,cy+101);
            int a=Math.Max(0,cx-38),b=Math.Min(w,cx+39);
            var rows=new bool[bottom-top];
            int near=-1;
            for(int y=top;y<bottom;y++){
                int edges=0,offset=y*w;
                for(int x=a+1;x<b;x++){
                    if(Math.Abs(grey[offset+x]-grey[offset+x-1])>=32 && ++edges==3){
                        rows[y-top]=true;
                        if(near<0 || Math.Abs(y-cy)<Math.Abs(near-cy))near=y;
                        break;
                    }
                }
            }
            if(near<0 || Math.Abs(near-cy)>3)return null;
            int first=near,last=near;
            for(int y=near-1;y>=top && first-y<=2;y--)if(rows[y-top])first=y;
            for(int y=near+1;y<bottom && y-last<=2;y++)if(rows[y-top])last=y;
            int height=last-first+1;
            if(height<5 || height>112)return null;

            // Project ink onto columns; leave gaps between separate labels,
            // table cells or buttons draggable even when they share a row.
            int[] bins=new int[32];
            for(int y=first;y<=last;y++)
                for(int x=a;x<b;x++)bins[grey[y*w+x]>>3]++;
            int bg=0;
            for(int i=1;i<bins.Length;i++)if(bins[i]>bins[bg])bg=i;
            if(bins[bg]*7<(b-a)*height)return null;
            bg=bg*8+4;
            int lo=Math.Max(0,cx-2048),hi=Math.Min(w,cx+2049);
            var ink=new int[hi-lo];
            int anchor=-1;
            for(int x=lo;x<hi;x++){
                int count=0;
                for(int y=first;y<=last;y++)if(Math.Abs(grey[y*w+x]-bg)>=40)count++;
                ink[x-lo]=count;
                if(count!=0 && (anchor<0 || Math.Abs(cx-x)<Math.Abs(cx-anchor)))anchor=x;
            }
            if(anchor<0 || Math.Abs(cx-anchor)>Math.Max(2,height/4))return null;
            int left=anchor,right=anchor,gap=Math.Max(4,(int)(height*.78));
            for(int x=anchor-1;x>=lo && left-x<=gap;x--)if(ink[x-lo]>0)left=x;
            for(int x=anchor+1;x<hi && x-right<=gap;x++)if(ink[x-lo]>0)right=x;
            int total=0,changes=0;
            for(int x=left;x<=right;x++){
                total+=ink[x-lo];
                if(x>left && ink[x-lo]!=ink[x-lo-1])changes++;
            }
            int length=right-left+1;
            if(length<height/2 || changes<2 || total>length*height*.73 || total<length*height*.035)return null;
            int margin=Math.Max(1,height/8);
            var box=Rectangle.FromLTRB(left,Math.Max(0,first-margin),right+1,Math.Min(h,last+1+margin));
            var profile=new int[length];Array.Copy(ink,left-lo,profile,0,length);
            return new PinTextLine(PinWindow.ToSource(box,size,source),profile,height);
        }
    }

    internal sealed class PinTextLine
    {
        internal readonly Rectangle Bounds;
        readonly int[] profile;
        readonly int height;
        int[] stops,letters;
        string text;
        internal bool Checked;
        internal bool Empty {get{return text!=null && text.Length==0;}}

        internal PinTextLine(Rectangle bounds,int[] columns,int inkHeight){
            Bounds=bounds;profile=columns;height=inkHeight;
            var edges=new List<int>{bounds.Left};
            for(int x=1;x<columns.Length;x++){
                if(columns[x]!=0)continue;
                int start=x;
                while(x+1<columns.Length && columns[x+1]==0)x++;
                int pos=Scale((start+x+1)/2);
                if(pos-edges[edges.Count-1]>=Math.Max(1,bounds.Height/5) && pos<bounds.Right)edges.Add(pos);
            }
            edges.Add(bounds.Right);
            stops=edges.ToArray();
            // Anti-aliased CJK glyphs often touch, especially at 12-18 px.
            // Never let the first drag snap to a long run of joined glyphs.
            if(columns.Length>height*1.6 && (edges.Count-1)*height<columns.Length*.72){
                int count=Math.Max(2,(int)Math.Round(columns.Length/(height*1.05)));
                double best=double.MaxValue;
                int guess=count;
                for(int n=Math.Max(2,guess-2);n<=guess+2;n++){
                    if(columns.Length/(double)n<height*.7)break;
                    double sum=0;
                    for(int i=1;i<n;i++){
                        double cost;Valley(i*(double)columns.Length/n,out cost);sum+=cost;
                    }
                    double score=sum/((n-1)*height)+Math.Abs(1-columns.Length/(height*1.05*n));
                    if(score<best){best=score;count=n;}
                }
                stops=new int[count+1];stops[0]=bounds.Left;stops[count]=bounds.Right;
                for(int i=1;i<count;i++)stops[i]=Valley(i*(double)columns.Length/count);
            }
        }
        int Scale(int x){return Bounds.Left+(int)Math.Round(x*(double)Bounds.Width/profile.Length);}
        int Valley(double center){double cost;return Valley(center,out cost);}
        int Valley(double center,out double score){
            int mid=(int)Math.Round(center),radius=Math.Max(1,height/5),best=mid;
            score=double.MaxValue;
            for(int x=Math.Max(1,mid-radius);x<=Math.Min(profile.Length-1,mid+radius);x++){
                double cost=profile[x-1]+profile[x]+Math.Abs(x-center)*.7;
                if(cost<score){score=cost;best=x;}
            }
            return Scale(best);
        }
        static double Weight(char c){
            if(c>255)return 1;
            if(" ilIjtfr!.,:;'|".IndexOf(c)>=0)return .29;
            return "mwMW@".IndexOf(c)>=0?.86:.56;
        }
        internal void Recognized(string result){
            if(string.IsNullOrWhiteSpace(result)){text="";letters=null;return;}
            result=result.Trim();
            if(result.IndexOfAny(new[]{'\r','\n','\t'})>=0)return;
            var starts=StringInfo.ParseCombiningCharacters(result);
            if(starts.Length>profile.Length || starts.Length>Bounds.Width)return;
            double sum=0;
            foreach(int i in starts)sum+=Weight(result[i]);
            // For unusual spacing or poor recognition use the actual cropped
            // selection instead of mapping dubious indices back to the image.
            double ratio=profile.Length/(height*sum);
            if(ratio<.55 || ratio>1.9)return;
            var cuts=new int[starts.Length+1];
            cuts[0]=Bounds.Left;cuts[starts.Length]=Bounds.Right;
            double progress=0;
            for(int i=1;i<starts.Length;i++){
                progress+=Weight(result[starts[i-1]]);
                cuts[i]=Math.Max(cuts[i-1]+1,Math.Min(Bounds.Right-(starts.Length-i),Valley(profile.Length*progress/sum)));
            }
            text=result;letters=starts;stops=cuts;
        }
        int Index(int x){
            int i=Array.BinarySearch(stops,x);
            return Math.Max(0,Math.Min(stops.Length-2,i>=0?i:~i-1));
        }
        internal Rectangle Span(int start,int end){
            int l=stops[Index(Math.Min(start,end))],r=stops[Index(Math.Max(start,end))+1];
            return Rectangle.FromLTRB(l,Bounds.Top,r,Bounds.Bottom);
        }
        internal string Within(Rectangle box){
            if(letters==null || box.Top!=Bounds.Top || box.Bottom!=Bounds.Bottom)return null;
            int first=Index(box.Left),next=Index(box.Right-1)+1;
            if(stops[first]!=box.Left || stops[next]!=box.Right)return null;
            int end=next==letters.Length?text.Length:letters[next];
            return text.Substring(letters[first],end-letters[first]);
        }
    }
}
