using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Threading;

namespace DefuSnap
{
    internal static partial class TextEngine
    {
        // Thin separators in a spreadsheet are useful layout information.
        // Find them before the page detector shrinks the image (a single
        // character, especially 一 or 二, may be smaller than a detector box).
        sealed class CellGrid
        {
            struct Interval
            {
                public int Start,End;
                public Interval(int a,int b){Start=a;End=b;}
            }
            readonly int width,height;
            readonly byte[] plane;
            readonly int[] vertical,horizontal;
            readonly CancellationToken token;
            readonly int[] histogram=new int[256];
            readonly int[] xInk,yInk;
            internal unsafe CellGrid(Bitmap bitmap,CancellationToken stop)
            {
                token=stop;width=bitmap.Width;height=bitmap.Height;
                plane=new byte[width*height];vertical=new int[width];horizontal=new int[height];
                xInk=new int[width];yInk=new int[height];
                var bits=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try{
                    for(int y=0;y<height;y++){
                        if(y%64==0)stop.ThrowIfCancellationRequested();
                        byte* p=(byte*)bits.Scan0+y*bits.Stride;
                        for(int x=0,i=y*width;x<width;x++,i++,p+=4){
                            int v=(p[2]*77+p[1]*150+p[0]*29)>>8;
                            if(p[3]!=255)v=255-(255-v)*p[3]/255;
                            plane[i]=(byte)v;
                            if(x>0 && Math.Abs(v-plane[i-1])>=14)vertical[x]++;
                            if(y>0 && Math.Abs(v-plane[i-width])>=14)horizontal[y]++;
                        }
                    }
                }finally{bitmap.UnlockBits(bits);}
            }
            static List<Interval> Split(int[] edges,int length,int min)
            {
                var spans=new List<Interval>();
                int start=0;
                for(int i=1;i<edges.Length;i++){
                    if(edges[i]*100<length*72)continue;
                    int limit=i;
                    while(limit+1<edges.Length && edges[limit+1]*100>=length*72)limit++;
                    if(i-start>=min)spans.Add(new Interval(start,i));
                    start=limit;i=limit;
                }
                if(edges.Length-start>=min)spans.Add(new Interval(start,edges.Length));
                return spans;
            }
            // Locate the actual printed pixels, independently of left / centre /
            // right alignment. Decline photographs, wrapped cells and noisy fills.
            bool Ink(Rectangle cell,out Rectangle ink)
            {
                ink=Rectangle.Empty;
                if(cell.Width<1 || cell.Height<1)return false;
                Array.Clear(histogram,0,256);
                int bg=0;
                for(int y=cell.Top;y<cell.Bottom;y++){
                    for(int x=cell.Left,j=cell.Left+y*width;x<cell.Right;x++,j++){
                        int v=plane[j];
                        if(++histogram[v]>histogram[bg])bg=v;
                    }
                }
                if(histogram[bg]*3<cell.Width*cell.Height)return false;
                Array.Clear(xInk,cell.Left,cell.Width);Array.Clear(yInk,cell.Top,cell.Height);
                int left=cell.Right,right=cell.Left,top=cell.Bottom,bottom=cell.Top,n=0;
                for(int y=cell.Top;y<cell.Bottom;y++){
                    for(int x=cell.Left,j=cell.Left+y*width;x<cell.Right;x++,j++){
                        if(Math.Abs(plane[j]-bg)<38)continue;
                        n++;xInk[x]++;yInk[y]++;
                        if(left>x)left=x;if(right<x)right=x;
                        if(top>y)top=y;if(bottom<y)bottom=y;
                    }
                }
                if(n<4)return true;
                if(n*2>cell.Width*cell.Height)return false;
                ink=Rectangle.FromLTRB(left,top,right+1,bottom+1);
                return true;
            }
            static List<Interval> Runs(int[] counts,int start,int end,int gap)
            {
                var result=new List<Interval>();
                int a=-1,b=-1;
                for(int i=start;i<end;i++){
                    if(counts[i]==0)continue;
                    if(a>=0 && i-b>gap){result.Add(new Interval(a,b+1));a=-1;}
                    if(a<0)a=i;
                    b=i;
                }
                if(a>=0)result.Add(new Interval(a,b+1));
                return result;
            }
            List<Interval> Lines(List<Interval> cols)
            {
                int[] used=new int[height];
                foreach(var col in cols){
                    Rectangle ink;
                    if(!Ink(Rectangle.FromLTRB(col.Start,0,col.End,height),out ink))return null;
                    for(int y=0;y<height;y++)if(yInk[y]>0)used[y]++;
                }
                var printed=Runs(used,0,height,5);
                var rows=new List<Interval>();
                int start=0;
                for(int i=0;i<printed.Count;i++){
                    var line=printed[i];
                    int end=(i==printed.Count-1)?height:(line.End+printed[i+1].Start)/2;
                    rows.Add(new Interval(start,end));start=end;
                }
                return rows;
            }
            // Borderless grids can have vertical strips of whitespace shared
            // by every row. Only infer a division wider than a normal word gap.
            List<Interval> SharedColumns(Interval span,List<Interval> rows)
            {
                var projected=new int[width];int maxHeight=0;
                foreach(var row in rows){
                    Rectangle ink;
                    var line=Rectangle.FromLTRB(span.Start,row.Start,span.End,row.End);
                    if(!Ink(line,out ink))return null;
                    if(ink.IsEmpty)continue;
                    maxHeight=Math.Max(maxHeight,ink.Height);
                    for(int i=ink.Left;i<ink.Right;i++)if(xInk[i]>0)projected[i]++;
                }
                if(maxHeight<5)return null;
                var parts=Runs(projected,span.Start,span.End,Math.Max(18,maxHeight*2));
                if(parts.Count<2)return null;
                var inferred=new List<Interval>();
                int start=span.Start;
                for(int i=0;i<parts.Count;i++){
                    int end=i+1<parts.Count?(parts[i].End+parts[i+1].Start)/2:span.End;
                    inferred.Add(new Interval(start,end));start=end;
                }
                return inferred;
            }
            static Rectangle Pad(Rectangle ink,Rectangle cell,int em)
            {
                int pad=Math.Max(2,em/6);
                int vertical=Math.Max(pad,(em+2*pad-ink.Height)/2);
                ink.Inflate(pad,vertical);
                return Rectangle.Intersect(cell,ink);
            }
            internal bool Read(Bitmap image,out string text)
            {
                text=null;
                var cols=Split(vertical,height,8);
                var rows=Split(horizontal,width,7);
                if(cols.Count==0 || rows.Count==0)return false;
                bool grid=cols.Count>1 || rows.Count>1;
                if(!grid && (height>640 || width<height || width>3600))return false;
                if(rows.Count==1 && height>32){
                    var lines=Lines(cols);
                    if(lines==null || lines.Count==0)return false;
                    if(lines.Count>1)rows=lines;
                }
                if(cols.Count==1){
                    var inferred=SharedColumns(cols[0],rows);
                    if(inferred!=null)cols=inferred;
                    else if(!grid && (rows.Count>1 || height>132))return false;
                }
                if(cols.Count*rows.Count>3500 || cols.Count>128 || rows.Count>550)return false;
                int count=rows.Count*cols.Count;
                var boxes=new Rectangle[count];
                int index=0,nonempty=0;
                foreach(var y in rows){
                    token.ThrowIfCancellationRequested();
                    if(y.End-y.Start>240)return false;
                    var inks=new Rectangle[cols.Count];
                    int em=0;
                    for(int n=0;n<cols.Count;n++){
                        var x=cols[n];
                        var cell=Rectangle.FromLTRB(x.Start,y.Start,x.End,y.End);
                        Rectangle ink;
                        if(!Ink(cell,out ink))return false;
                        if(ink.IsEmpty)continue;
                        if(count==1 && (ink.Height<5 || ink.Height<cell.Height/5))return false;
                        if(ink.Height>120 || (ink.Height>23 && Runs(yInk,ink.Top,ink.Bottom,Math.Max(5,ink.Height/6)).Count>1))return false;
                        em=Math.Max(em,ink.Height);
                        inks[n]=ink;nonempty++;
                    }
                    if(em<5)em=Math.Min(30,(y.End-y.Start)*2/3);
                    for(int n=0;n<cols.Count;n++,index++){
                        if(inks[n].IsEmpty)continue;
                        var x=cols[n];
                        var box=Pad(inks[n],Rectangle.FromLTRB(x.Start,y.Start,x.End,y.End),em);
                        if(box.Width>39*box.Height)return false;
                        boxes[index]=box;
                    }
                }
                if(nonempty==0)return false;
                var output=new StringBuilder();
                int decoded=0;
                for(int j=0;j<boxes.Length;j++){
                    if(j>0){if(j%cols.Count==0)output.AppendLine();else output.Append('\t');}
                    var box=boxes[j];
                    if(box.IsEmpty)continue;
                    token.ThrowIfCancellationRequested();
                    double score;
                    string content=Decode(image,box,out score,80);
                    if(!grid && count==1 && (score<.88 || content.Length<=1 && box.Width>box.Height*2))return false;
                    if(score<.72){
                        double alternate;
                        var x=cols[j%cols.Count];var y=rows[j/cols.Count];
                        box.Inflate(2,2);box.Intersect(Rectangle.FromLTRB(x.Start,y.Start,x.End,y.End));
                        string fallback=Decode(image,box,out alternate);
                        if(alternate>score){content=fallback;score=alternate;}
                    }
                    if(score<.4 || string.IsNullOrWhiteSpace(content))continue;
                    output.Append(content);decoded++;
                }
                if(decoded==0 || decoded*2<nonempty)return false;
                text=output.ToString();
                return true;
            }
        }
        static bool TryCells(Bitmap image,CancellationToken token,out string text)
        {
            text=null;
            if(image.Width<14 || image.Height<10 || image.Width>6000 || image.Height>4096 ||
                image.Width*(long)image.Height>12000000)return false;
            CellGrid grid;
            try{grid=new CellGrid(image,token);}
            catch(ArgumentException){return false;}
            return grid.Read(image,out text);
        }
    }
}
