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
                            // Excel's light grid may have only 10-13 levels of
                            // contrast. Split still requires near-continuous edges.
                            if(x>0 && Math.Abs(v-plane[i-1])>=10)vertical[x]++;
                            if(y>0 && Math.Abs(v-plane[i-width])>=10)horizontal[y]++;
                        }
                    }
                }finally{bitmap.UnlockBits(bits);}
            }
            // Repeated letters and parentheses can cross the edge threshold
            // in many rows. A real separator has a consistent light/dark side.
            bool AlignedEdge(int[] edges,int i,int length)
            {
                if(edges[i]*100<length*72)return false;
                if(edges[i]*100>=length*90)return true;
                bool column=edges==vertical;
                int stride=column?width:1,offset=column?1:width;
                int lighter=0,darker=0;
                for(int p=i*offset,k=0;k<length;k++,p+=stride){
                    int delta=plane[p]-plane[p-offset];
                    if(delta>=10)lighter++;
                    if(delta<=-10)darker++;
                }
                return Math.Max(lighter,darker)*100>=length*62;
            }
            List<Interval> Split(int[] edges,int length,int min)
            {
                var spans=new List<Interval>();
                int start=0;
                for(int i=1;i<edges.Length;i++){
                    if(!AlignedEdge(edges,i,length))continue;
                    int limit=i;
                    while(limit+1<edges.Length && AlignedEdge(edges,limit+1,length))limit++;
                    if(i-start>=min)spans.Add(new Interval(start,i));
                    start=limit;i=limit;
                }
                if(edges.Length-start>=min)spans.Add(new Interval(start,edges.Length));
                return spans;
            }
            // Locate the actual printed pixels, independently of left / centre /
            // right alignment. Decline photographs, wrapped cells and noisy fills.
            bool Ink(Rectangle cell,out Rectangle ink,bool ruled=false)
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
                int background=histogram[bg];
                // Scaling a shaded header spreads its fill across several
                // luminance levels. Only pool them inside a ruled table.
                if(ruled && background*3<cell.Width*cell.Height){
                    for(int v=Math.Max(0,bg-8);v<=Math.Min(255,bg+8);v++)
                        if(v!=bg)background+=histogram[v];
                }
                if(background*3<cell.Width*cell.Height)return false;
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
                // A scaled border may bleed one or two pixels into a cell.
                // Require a detected rule and clear space before the text.
                if(ruled && left==cell.Left && right-left>cell.Height && cell.Height>=12 &&
                   vertical[left]*100>=height*72 && xInk[left]*2>=cell.Height && xInk[left+1]<=1){
                    int x=left+2;
                    while(x<right && xInk[x]==0)x++;
                    if(x-left>=cell.Height/2)
                        return Ink(Rectangle.FromLTRB(left+2,cell.Top,cell.Right,cell.Bottom),out ink,true);
                }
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
            // An unbounded sliver above or below the grid is often a piece
            // of the next row. Never discard a bounded or populated row.
            bool PartialBlankRow(List<Interval> rows,int i)
            {
                if(rows.Count<3)return false;
                var row=rows[i];
                int step;
                if(i==0 && row.Start==0)step=1;
                else if(i==rows.Count-1 && row.End==height)step=-1;
                else return false;
                var a=rows[i+step];var b=rows[i+2*step];
                return 2*(row.End-row.Start)<Math.Min(a.End-a.Start,b.End-b.Start);
            }
            static void CheckPercent(Bitmap image,Rectangle ink,double score,ref string value,
                ref Rectangle box,ref List<float> centers)
            {
                int last=value.Length-1;
                if(centers.Count!=value.Length || !char.IsDigit(value[last]))return;
                // A confident numeric prefix can still omit a narrow percent
                // sign, or read its lower loop as an extra digit at the edge.
                float gap=(1-centers[last])*box.Width/box.Height;
                bool extra=last>=2 && (value[last-1]=='%' || value[last-1]=='％') && gap<.2f;
                if(!extra && gap<=.60f)return;
                for(int pass=1;pass<=2;pass++){
                    var tighter=box;
                    tighter.Inflate(0,-Math.Max(1,box.Height/20)*pass);
                    if(!tighter.Contains(ink))break;
                    var peaks=new List<float>();
                    double confidence;
                    string retry=Decode(image,tighter,out confidence,80,peaks);
                    // Never fill from neighbouring cells. Require identical
                    // digits before the percent sign on a fresh reading.
                    if(confidence>=.9 && (extra ? confidence>score && retry==value.Substring(0,last)
                                                : retry==value+"%" || retry==value+"％")){
                        value=retry;centers=peaks;box=tighter;break;
                    }
                }
            }
            // Only reconsider mixed labels. Keep each run of digits intact
            // and exclude prices, signs, decimals and percentage values.
            static string LabelNumbers(string value)
            {
                bool han=false,number=false;
                var digits=new StringBuilder();
                foreach(char c in value){
                    if(char.IsDigit(c)){
                        if(!number)digits.Append('|');
                        digits.Append(c);number=true;
                    }else{
                        number=false;
                        if(c>=0x3400 && c<=0x9fff)han=true;
                        else if("—（）()".IndexOf(c)<0)return null;
                    }
                }
                return han && digits.Length>0?digits.ToString():null;
            }
            static string LabelForm(string value)
            {
                return value.Replace('—','一').Replace('(','（').Replace(')','）');
            }
            static string ColumnLetter(string value,Rectangle ink,string[] labels,int index,int columns)
            {
                // Only resolve a single ambiguous glyph if its aspect ratio
                // and five consecutive labels above it agree. Keep IDs intact.
                char expected;
                if(value=="1" && ink.Width*2<ink.Height)expected='I';
                else if(value=="0" && ink.Width*5>=ink.Height*4)expected='O';
                else return value;
                for(int k=1;k<=5;k++){
                    if(index<columns*k)return value;
                    string previous=labels[index-columns*k];
                    if(previous==null || previous.Length!=1 || previous[0]!=expected-k)return value;
                }
                return expected.ToString();
            }
            static void CheckLabel(Bitmap image,Rectangle ink,string numbers,string repeated,
                ref string content,ref Rectangle box,ref List<float> centers,double score)
            {
                // A repeated spelling may disambiguate brackets or a horizontal
                // stroke. A missing character still needs a fresh reading.
                if(repeated!=null && LabelForm(content)==LabelForm(repeated)){
                    content=repeated;
                    return;
                }
                var tighter=box;
                tighter.Inflate(-Math.Max(2,box.Height/10),-Math.Max(1,box.Height/20));
                tighter=Rectangle.Union(tighter,ink);
                var peaks=new List<float>();
                double confidence;
                string retry=Decode(image,tighter,out confidence,80,peaks);
                if(confidence>score && confidence>=.8 && retry.Length>=content.Length && LabelNumbers(retry)==numbers){
                    content=retry;centers=peaks;box=tighter;
                }else if(repeated!=null && repeated.Length==content.Length+1 && LabelNumbers(repeated)==numbers){
                    tighter=box;
                    tighter.Inflate(-1,0);
                    if(!tighter.Contains(ink))return;
                    peaks.Clear();
                    retry=Decode(image,tighter,out confidence,80,peaks);
                    if(confidence>=.75 && LabelForm(retry)==LabelForm(repeated)){
                        content=repeated;centers=peaks;box=tighter;
                    }
                }
            }
            internal bool Read(Bitmap image,out string text,OcrSymbols symbols)
            {
                text=null;
                var cols=Split(vertical,height,8);
                var rows=Split(horizontal,width,7);
                if(cols.Count==0 || rows.Count==0)return false;
                bool grid=cols.Count>1 || rows.Count>1;
                bool ruled=cols.Count>1 && rows.Count>1;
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
                var inks=new Rectangle[count];
                int first=0,limit=count,nonempty=0;
                for(int row=0;row<rows.Count;row++){
                    var y=rows[row];
                    token.ThrowIfCancellationRequested();
                    if(y.End-y.Start>240)return false;
                    int em=0;
                    for(int n=0;n<cols.Count;n++){
                        var x=cols[n];
                        var cell=Rectangle.FromLTRB(x.Start,y.Start,x.End,y.End);
                        Rectangle ink;
                        if(!Ink(cell,out ink,ruled))return false;
                        if(ink.IsEmpty)continue;
                        if(count==1 && (ink.Height<5 || ink.Height<cell.Height/5))return false;
                        if(ink.Height>120 || (ink.Height>23 && Runs(yInk,ink.Top,ink.Bottom,Math.Max(5,ink.Height/6)).Count>1))return false;
                        em=Math.Max(em,ink.Height);
                        inks[row*cols.Count+n]=ink;nonempty++;
                    }
                    if(ruled && em==0 && PartialBlankRow(rows,row)){
                        if(row==0)first+=cols.Count;
                        else limit-=cols.Count;
                        continue;
                    }
                    if(em<5)em=Math.Min(30,(y.End-y.Start)*2/3);
                    for(int n=0;n<cols.Count;n++){
                        int index=row*cols.Count+n;
                        if(inks[index].IsEmpty)continue;
                        var x=cols[n];
                        var box=Pad(inks[index],Rectangle.FromLTRB(x.Start,y.Start,x.End,y.End),em);
                        if(box.Width>39*box.Height)return false;
                        boxes[index]=box;
                    }
                }
                if(nonempty==0)return false;
                var output=new StringBuilder();
                var labels=ruled?new string[count]:null;
                int decoded=0;
                for(int j=first;j<limit;j++){
                    if(j>first){if(j%cols.Count==0)output.AppendLine();else output.Append('\t');}
                    var box=boxes[j];
                    if(box.IsEmpty)continue;
                    token.ThrowIfCancellationRequested();
                    double score;
                    var centers=!symbols.WithLayout && !ruled?null:new List<float>();
                    string content=Decode(image,box,out score,80,centers);
                    if(!grid && count==1 && (score<.88 || content.Length<=1 && box.Width>box.Height*2))return false;
                    if(score<.72){
                        double alternate;
                        var x=cols[j%cols.Count];var y=rows[j/cols.Count];
                        var adjusted=box;
                        adjusted.Inflate(2,2);adjusted.Intersect(Rectangle.FromLTRB(x.Start,y.Start,x.End,y.End));
                        var altCenters=!symbols.WithLayout && !ruled?null:new List<float>();
                        string fallback=Decode(image,adjusted,out alternate,144,altCenters);
                        if(alternate>score){content=fallback;score=alternate;centers=altCenters;box=adjusted;}
                    }
                    if(score<.4 || string.IsNullOrWhiteSpace(content))continue;
                    string digits=ruled && score<.9 && box.Height>=12?LabelNumbers(content):null;
                    if(digits!=null){
                        string previous=j>=cols.Count*2 && labels[j-cols.Count]==labels[j-cols.Count*2]?labels[j-cols.Count]:null;
                        CheckLabel(image,inks[j],digits,previous,ref content,ref box,ref centers,score);
                    }
                    if(ruled){
                        if(digits==null && box.Height>=12)CheckPercent(image,inks[j],score,ref content,ref box,ref centers);
                        if(content.Length==1)content=ColumnLetter(content,inks[j],labels,j,cols.Count);
                        labels[j]=content;
                    }
                    symbols.Add(output.Length,content,box,centers,score,ruled?j%cols.Count:-1);
                    output.Append(content);decoded++;
                }
                if(decoded==0 || decoded*2<nonempty)return false;
                text=output.ToString();
                return true;
            }
        }
        static bool TryCells(Bitmap image,CancellationToken token,out string text,OcrSymbols symbols)
        {
            text=null;
            if(image.Width<14 || image.Height<10 || image.Width>6000 || image.Height>4096 ||
                image.Width*(long)image.Height>12000000)return false;
            CellGrid grid;
            try{grid=new CellGrid(image,token);}
            catch(ArgumentException){return false;}
            return grid.Read(image,out text,symbols);
        }
    }
}
