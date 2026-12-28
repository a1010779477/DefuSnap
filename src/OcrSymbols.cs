using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DefuSnap
{
    // Second pass over the original pixels, after choosing the final OCR
    // crop. The two copy modes use exactly the same recognition decisions.
    internal sealed class OcrSymbols
    {
        const string Stems="Il1", Rounds="Oo0";
        const string Alphabet="Il10OoB8S5AHMe2479";
        static readonly string line=string.Join("\t",Array.ConvertAll(Alphabet.ToCharArray(),c=>c.ToString()));
        static string Alternatives(char c)
        {
            if(Stems.IndexOf(c)>=0)return Stems;
            if(Rounds.IndexOf(c)>=0)return Rounds;
            if(c=='B'||c=='8')return "B8";
            if(c=='S'||c=='5')return "S5";
            return null;
        }

        sealed class Run
        {
            internal int Start,Column,Length;
            internal string Text;
            internal Rectangle Box;
            internal List<float> Centers;
            internal double Confidence;
            internal bool Candidate,Number;
            internal List<Shape> Parts;
            internal bool[] Uncertain;
        }
        readonly List<Run> runs=new List<Run>();
        readonly OcrLayout layout;
        readonly bool repairLine;
        bool needed;
        internal bool WithLayout {get{return layout!=null;}}
        internal OcrSymbols(OcrLayout positions,bool repair){layout=positions;repairLine=repair;}
        internal void Clear(){runs.Clear();needed=false;}
        internal void Add(int start,string text,Rectangle box,List<float> centers,double score,int column)
        {
            bool ambiguous=false,numeric=true,stable=false,han=false,latin=false;
            foreach(char c in text){
                if(Alternatives(c)!=null)ambiguous=true;
                if(c>=0x3400 && c<=0x9fff)han=true;
                if(c>='A' && c<='Z' || c>='a' && c<='z')latin=true;
                if(c>='0' && c<='9'){if(Alternatives(c)==null)stable=true;}
                else if(".,%％ +-/¥￥".IndexOf(c)<0)numeric=false;
            }
            bool number=numeric && (stable || text.IndexOf('.')>=0 || text.IndexOf('%')>=0 || text.IndexOf('％')>=0 || text.IndexOf(',')>=0 ||
                text.Length>1 && text.Trim('1').Length!=0 && text.IndexOf(' ')<0);
            // Skip high-confidence ordinary numbers. A vertical stroke may
            // occasionally be returned as the horizontal Chinese character.
            bool candidate=!repairLine && (!han || latin || text=="一" || text.StartsWith("川",StringComparison.Ordinal) && text.Trim('川','1').Length==0)
                && box.Height>=7 && box.Height<=160 && box.Width<=3600 &&
                ((ambiguous && !number) || (text=="|" && box.Width<box.Height) || (text=="一" && box.Width<box.Height));
            needed|=candidate;
            runs.Add(new Run{Start=start,Length=text.Length,Text=text,Box=box,Centers=centers,Confidence=score,
                Column=column,Candidate=candidate,Number=number});
        }

        // Compare fixed-size ink masks while retaining the original dimensions:
        // lower-case ascenders, capitals and digits often have different heights.
        sealed class Shape
        {
            internal int X,Y,W,H;
            internal const int NX=9,NY=13;
            internal readonly byte[] Mask=new byte[NX*NY];
            internal unsafe void Sample(byte* origin,int stride,int step,bool invert)
            {
                // Sample the area covered by each bin. A single-pixel phase
                // shift should not turn a serif or a dot into a missing one.
                for(int y=0;y<NY;y++)for(int x=0;x<NX;x++){
                    int x0=x*W/NX,x1=((x+1)*W+NX-1)/NX;
                    int y0=y*H/NY,y1=((y+1)*H+NY-1)/NY;
                    int sum=0;
                    for(int j=y0;j<y1;j++)
                        for(int k=x0;k<x1;k++)sum+=origin[j*stride+k*step];
                    int v=sum/((y1-y0)*(x1-x0));
                    Mask[y*NX+x]=(byte)(invert?255-v:v);
                }
            }
            // Weight the two ends of the cap separately: a full serif,
            // a one-sided hook and a sloping flag have very similar stems.
            double Head(int side)
            {
                int total=0;
                for(int x=side;x<side+3;x++)total+=Math.Max(Mask[x],Mask[NX+x]);
                return total/(3.0*255);
            }
            internal bool FullCap {get{return Head(0)>.55 && Head(6)>.55;}}
            internal double Difference(Shape other)
            {
                if(other==null)return 1;
                int sum=0;
                for(int i=0;i<Mask.Length;i++)sum+=Math.Abs(Mask[i]-other.Mask[i]);
                return .15*(Math.Abs(Head(0)-other.Head(0))+Math.Abs(Head(6)-other.Head(6)))
                    +sum/(255.0*Mask.Length)+.35*Math.Abs(W-other.W)/(double)Math.Max(H,other.H)
                    +.50*Math.Abs(H-other.H)/(double)Math.Max(H,other.H);
            }
        }

        // A single lock for the whole screenshot. Only selected line/cell
        // rectangles are sampled. Never keep source pixels in the font cache.
        sealed class Reader : IDisposable
        {
            readonly Bitmap source;
            readonly BitmapData bits;
            byte[] ink=new byte[0];
            int[] projection=new int[0];
            internal Reader(Bitmap source)
            {
                this.source=source;
                bits=source.LockBits(new Rectangle(Point.Empty,source.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            }
            public void Dispose(){source.UnlockBits(bits);}
            // Our own reference strip is opaque black on white. It needs
            // neither background estimation nor connected-component analysis.
            internal unsafe Shape Template(int x,int cell)
            {
                int left=cell,top=cell,right=-1,bottom=-1;
                byte* first=(byte*)bits.Scan0+4*x;
                for(int y=0;y<cell;y++){
                    byte* p=first+y*bits.Stride;
                    for(int a=0;a<cell;a++,p+=4){
                        if(p[0]>169)continue;
                        if(a<left)left=a;if(a>right)right=a;
                        if(y<top)top=y;bottom=y;
                    }
                }
                if(right<left)return null;
                var shape=new Shape{W=right-left+1,H=bottom-top+1};
                shape.Sample(first+top*bits.Stride+left*4,bits.Stride,4,true);
                return shape;
            }
            internal unsafe List<Shape> Read(Rectangle box)
            {
                int w=box.Width,h=box.Height;
                if(ink.Length<w*h)ink=new byte[w*h];
                if(projection.Length<w)projection=new int[w];
                Array.Clear(projection,0,w);
                int background=0,lo=255,hi=0;
                for(int y=0;y<h;y++){
                    byte* p=(byte*)bits.Scan0+(box.Y+y)*bits.Stride+4*box.X;
                    for(int x=0;x<w;x++,p+=4){
                        int v=(77*p[2]+150*p[1]+29*p[0])>>8;
                        if(p[3]!=255)v=255-(255-v)*p[3]/255;
                        ink[y*w+x]=(byte)v;
                        if(y==0||y==h-1)background+=v;
                        lo=Math.Min(lo,v);hi=Math.Max(hi,v);
                    }
                }
                if(hi-lo<48)return null;
                bool darkInk=background>w*(hi+lo);
                for(int i=0;i<w*h;i++){
                    int v=255*(darkInk?hi-ink[i]:ink[i]-lo)/(hi-lo);
                    ink[i]=(byte)v;
                    if(v>projection[i%w])projection[i%w]=v;
                }
                var parts=new List<Shape>();
                int start=-1,last=0;
                for(int x=0;x<=w;x++){
                    if(x<w && projection[x]>=86){if(start<0)start=x;last=x;continue;}
                    if(start<0)continue;
                    int top=h,bottom=-1;
                    for(int y=0;y<h;y++)for(int a=start;a<=last;a++)
                        if(ink[y*w+a]>=86){top=Math.Min(top,y);bottom=y;break;}
                    var part=new Shape{X=start,Y=top,W=last-start+1,H=bottom-top+1};
                    fixed(byte* origin=ink)part.Sample(origin+top*w+start,w,1,false);
                    parts.Add(part);start=-1;
                    if(parts.Count>160)return null;
                }
                return parts;
            }
        }

        // A small bounded cache of locally rendered reference alphabets.
        // TextEngine serializes access. No font download or second OCR model.
        sealed class Face
        {
            internal readonly Shape[] Glyphs=new Shape[128];
        }
        static readonly Dictionary<int,List<Face>> cache=new Dictionary<int,List<Face>>();
        static readonly Queue<int> order=new Queue<int>();
        static readonly string[] names={"Arial","Calibri","Microsoft YaHei UI","Segoe UI","Consolas","Times New Roman","Tahoma","SimSun"};
        static readonly double[] capRatio={.72,.63,.77,.72,.63,.66,.73,.70};
        static List<Face> References(int cap,CancellationToken token)
        {
            List<Face> result;
            if(cache.TryGetValue(cap,out result))return result;
            result=new List<Face>();
            int cell=cap*2+10;
            using(var sheet=new Bitmap(cell*Alphabet.Length,cell,PixelFormat.Format32bppArgb))
            using(var format=StringFormat.GenericTypographic){
                format.SetTabStops(0,new float[]{cell});
                for(int f=0;f<names.Length;f++){
                    token.ThrowIfCancellationRequested();
                    try{
                        using(var family=new FontFamily(names[f])){
                            foreach(FontStyle weight in new[]{FontStyle.Regular,FontStyle.Bold}){
                                if(!family.IsStyleAvailable(weight))continue;
                                int em=(int)Math.Round(cap/capRatio[f]);
                                int range=weight==FontStyle.Regular?1:0;
                                for(int shift=-range;shift<=range;shift++){
                                    using(var font=new Font(family,em+shift,weight,GraphicsUnit.Pixel))
                                    using(var g=Graphics.FromImage(sheet)){
                                        g.Clear(Color.White);g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                                        g.DrawString(line,font,Brushes.Black,new PointF(2,3),format);
                                    }
                                    var face=new Face();
                                    using(var reader=new Reader(sheet)){
                                        for(int i=0;i<Alphabet.Length;i++)
                                            face.Glyphs[Alphabet[i]]=reader.Template(i*cell,cell);
                                    }
                                    result.Add(face);
                                }
                            }
                        }
                    }catch(ArgumentException){ /* This family is unavailable. */ }
                }
            }
            if(cache.Count>=6)cache.Remove(order.Dequeue());
            cache[cap]=result;order.Enqueue(cap);
            return result;
        }

        static bool UpperOrDigit(char c){return c>='A' && c<='Z' || c>='0' && c<='9';}

        // Align components only when every extra stroke is itself a plausible
        // narrow character. A split logo, price or Chinese word must not grow.
        static string Align(Run r)
        {
            string text=r.Text.Replace(" ","");
            int count=r.Parts.Count;
            if(text=="一" || text=="|")
                return count==1 && r.Parts[0].W*3<r.Parts[0].H?"I":null;
            if(text.Length==count)return text;
            if(count<text.Length || count-text.Length>3 || text.Length<2 || r.Number)return null;
            int start=-1,end=0;
            for(int i=0;i<text.Length;i++){
                if(Stems.IndexOf(text[i])>=0 || text[i]=='川'){
                    if(start<0)start=i;
                    end=i+1;
                }else if(start>=0 && i+1<text.Length && Stems.IndexOf(text[i+1])>=0)return null;
            }
            if(start<0 || end-start<2 || text.IndexOfAny(new[]{'.',',','%','/'})>=0)return null;
            int length=end-start+count-text.Length;
            for(int j=start;j<start+length;j++){
                var p=r.Parts[j];
                if(p.W>p.H*.8 || p.H<8 || Math.Abs(p.H-r.Parts[start].H)>p.H*.22)return null;
            }
            return text.Substring(0,start)+new string('1',length)+text.Substring(end);
        }

        static double Fit(Face face,string text,List<Shape> parts)
        {
            double sum=0,total=0;
            for(int i=0;i<text.Length;i++){
                char c=text[i];
                var family=Alternatives(c);
                double weight=family==null?2:1;
                if(family==null && (c>127 || face.Glyphs[c]==null))continue;
                double best=1;
                if(family==null)best=parts[i].Difference(face.Glyphs[c]);
                else foreach(char alt in family)best=Math.Min(best,parts[i].Difference(face.Glyphs[alt]));
                sum+=Math.Min(.35,best)*weight;total+=weight;
            }
            return sum/Math.Max(1,total);
        }
        static int Height(Run run,string text)
        {
            int h=0,capital=0,shortest=int.MaxValue;
            for(int i=0;i<text.Length;i++){
                int height=run.Parts[i].H;h=Math.Max(h,height);
                if(Alternatives(text[i])==Stems)shortest=Math.Min(shortest,height);
                if(UpperOrDigit(text[i]) && Alternatives(text[i])==null)capital=Math.Max(capital,height);
            }
            return capital>0?capital:shortest<h && shortest>=h*.8?shortest:h;
        }
        static bool KeepContext(string text,int i)
        {
            int left=i,right=i;
            if(char.IsDigit(text[i])){
                while(left>0 && char.IsDigit(text[left-1]))left--;
                while(right+1<text.Length && char.IsDigit(text[right+1]))right++;
                if(right-left<2)return false;
                for(int j=left;j<=right;j++)if(text[j]!='1')return true;
            }else if(char.IsLetter(text[i])){
                while(left>0 && char.IsLetter(text[left-1]))left--;
                while(right+1<text.Length && char.IsLetter(text[right+1]))right++;
                for(int j=left;j<=right;j++)
                    if(text[j]>='a' && text[j]<='z' && Alternatives(text[j])==null)return true;
            }
            return false;
        }
        static bool NumericColumn(List<Run> values,Run item)
        {
            if(item.Column<0)return false;
            int numeric=0,letters=0;
            foreach(var r in values){
                if(r==item || r.Column!=item.Column)continue;
                if(r.Number || r.Text.Length==1 && char.IsDigit(r.Text[0]))numeric++;
                else if(r.Text.Length==1 && char.IsLetter(r.Text[0]))letters++;
            }
            return numeric>=3 && numeric>=letters*3;
        }
        static bool Sequence(List<Run> values,int index)
        {
            Run item=values[index];
            if(item.Column<0 || item.Text.Length!=1)return false;
            char c=item.Text[0];
            if(c<'A' || c>'Z')return false;
            int matches=0;
            foreach(int direction in new[]{-1,1}){
                int delta=0;
                for(int j=index+direction;j>=0 && j<values.Count;j+=direction){
                    var other=values[j];
                    if(other.Column!=item.Column)continue;
                    delta+=direction;
                    if(other.Text.Length!=1 || other.Text[0]!=c+delta)break;
                    if(++matches>=2)return true;
                }
            }
            return false;
        }

        static void Flag(Run run,int offset)
        {
            if(run.Uncertain==null)run.Uncertain=new bool[run.Text.Length];
            run.Uncertain[offset]=true;
        }
        static void FlagOriginal(Run run)
        {
            for(int i=0;i<run.Text.Length;i++)
                if(Alternatives(run.Text[i])!=null)Flag(run,i);
        }

        void Review(Run run,string text,List<Face> faces,double[] common)
        {
            int n=text.Length;
            var parts=run.Parts;
            double bestFit=1;
            var penalty=new double[faces.Count];
            for(int j=0;j<faces.Count;j++){
                double fit=Fit(faces[j],text,parts);
                penalty[j]=fit*1.8+common[j];
                bestFit=Math.Min(bestFit,fit);
            }
            bool expanded=run.Text.Replace(" ","").Length!=n;
            var result=new StringBuilder();
            var peaks=new List<float>();
            var flags=new List<bool>();
            int source=0;
            for(int i=0;i<n;i++){
                var part=parts[i];char c=text[i];
                while(!expanded && source<run.Text.Length && run.Text[source]==' '){
                    result.Append(' ');flags.Add(false);source++;
                }
                string group=Alternatives(c);
                char choice=c;
                bool unsure=false;
                if(group!=null){
                    double best=10,next=10,actual=1;
                    foreach(char alt in group){
                        double score=10,distance=1;
                        for(int j=0;j<faces.Count;j++){
                            double d=part.Difference(faces[j].Glyphs[alt]);
                            if(d+penalty[j]<score){score=d+penalty[j];distance=d;}
                        }
                        if(score<best){next=best;best=score;choice=alt;actual=distance;}
                        else if(score<next)next=score;
                    }
                    double margin=next-best;
                    bool strong=actual<.18 && margin>.025 && bestFit<.19;
                    if(run.Length==0 && (actual>.045 || choice=='1'))return;
                    if((run.Text=="|" || run.Text=="一") && !strong){Flag(run,0);return;}
                    if(expanded && (!strong || actual>.12 || bestFit>.13)){FlagOriginal(run);return;}
                    bool clearStem=c=='1' && strong && margin>.06 &&
                        (actual<.06 || (choice=='I' && part.FullCap && part.W>.4*part.H));
                    if(!expanded && !clearStem && KeepContext(run.Text,source))choice=c;
                    else if(!strong){
                        unsure=true;choice=c;
                    }
                    if(group==Stems && n==1 && part.W*3<part.H){
                        if(run.Length!=0 && (run.Text=="I" || run.Text=="l"))choice=c;
                        unsure=true;
                    }
                }
                if(!expanded){
                    source++;
                }else if(i>0 && part.X-parts[i-1].X-parts[i-1].W>part.H*.43){
                    result.Append(' ');flags.Add(false);
                    peaks.Add((parts[i-1].X+parts[i-1].W+part.X)*.5f/run.Box.Width);
                }
                result.Append(choice);flags.Add(unsure);
                peaks.Add((part.X+part.W*.5f)/run.Box.Width);
            }
            run.Text=result.ToString();run.Uncertain=flags.ToArray();
            if(expanded || (result.Length==peaks.Count && result.Length==n))
                run.Centers=peaks;
        }

        void Analyze(Bitmap image,CancellationToken token)
        {
            var ready=new List<Run>();
            var aligned=new List<string>();
            var heights=new Dictionary<int,int>();
            int samples=0;
            using(var reader=new Reader(image)){
                for(int i=0;i<runs.Count;i++){
                    var r=runs[i];
                    if(!r.Candidate)continue;
                    token.ThrowIfCancellationRequested();
                    if(Sequence(runs,i) || (r.Confidence>.9 && r.Text.Length<=3 &&
                        r.Text.Trim('0','1','5','8').Length==0 && NumericColumn(runs,r)))continue;
                    if(r.Text.Length>160 || samples>2400 || r.Box.Width<1 ||
                       !new Rectangle(Point.Empty,image.Size).Contains(r.Box)){FlagOriginal(r);continue;}
                    r.Parts=reader.Read(r.Box);
                    if(r.Parts==null || r.Parts.Count==0){FlagOriginal(r);continue;}
                    string text=Align(r);
                    if(text==null || text.Length==0){FlagOriginal(r);continue;}
                    int h=Height(r,text);
                    if(h<7 || h>54){FlagOriginal(r);continue;}
                    int seen;
                    heights.TryGetValue(h,out seen);heights[h]=seen+1;
                    ready.Add(r);aligned.Add(text);samples+=text.Length;
                }
            }
            if(ready.Count==0)return;
            int cap=0,most=0;
            foreach(var pair in heights)if(pair.Value>most){cap=pair.Key;most=pair.Value;}
            var faces=References(cap,token);
            if(faces.Count==0){foreach(var r in ready)FlagOriginal(r);return;}
            double[] common=new double[faces.Count];
            // Keep font evidence local to the current image. Reward faces
            // matching multiple cells, but let a different style override it.
            int votes=0;
            for(int i=0;i<ready.Count && votes<16;i++){
                var r=ready[i];
                if(Math.Abs(Height(r,aligned[i])-cap)>2)continue;
                for(int j=0;j<faces.Count;j++)common[j]+=Fit(faces[j],aligned[i],r.Parts);
                votes++;
            }
            for(int j=0;j<common.Length;j++)common[j]/=Math.Max(1,votes);
            for(int i=0;i<ready.Count;i++){
                token.ThrowIfCancellationRequested();
                if(Math.Abs(Height(ready[i],aligned[i])-cap)>Math.Max(2,cap/5)){
                    FlagOriginal(ready[i]);continue;
                }
                Review(ready[i],aligned[i],faces,common);
            }
        }
        // A lone sans-serif stem is sometimes ignored by the detector.
        // Consider only a small, centred, antialiased stroke with open margins.
        // Never synthesize a character for an empty table cell or a grid line.
        void CheckIsolated(Bitmap image)
        {
            if(image.Width<12 || image.Height<16 || image.Height>160 ||
               image.Width>image.Height || image.Width*3<image.Height)return;
            List<Shape> parts;
            using(var reader=new Reader(image))
                parts=reader.Read(new Rectangle(Point.Empty,image.Size));
            if(parts==null || parts.Count!=1)return;
            Shape p=parts[0];
            if(p.H<9 || p.H>54 || p.W<2 || p.W*3>=p.H || p.H*4<image.Height ||
               Math.Abs(2*p.X+p.W-image.Width)>image.Width/4 ||
               Math.Abs(2*p.Y+p.H-image.Height)>image.Height/4 ||
               p.Y<3 || p.Y+p.H>image.Height-3)return;
            int gray=0;
            foreach(byte v in p.Mask)if(v>50 && v<240)gray++;
            if(gray<Shape.NY)return;
            var box=new Rectangle(p.X-1,p.Y-1,p.W+2,p.H+2);
            runs.Add(new Run{Start=0,Length=0,Text="I",Column=-1,Candidate=true,Box=box,
                Centers=new List<float>{.5f}});
            needed=true;
        }
        internal string Finish(Bitmap image,string text,CancellationToken token)
        {
            if(!repairLine && text.Length==0 && runs.Count==0)CheckIsolated(image);
            if(needed){
                try{Analyze(image,token);}
                catch(ExternalException){ /* Keep OCR if the local font renderer is unavailable. */ }
            }
            if(!needed && layout==null)return text;
            if(text.Length==0 && (runs.Count!=1 || runs[0].Uncertain==null || !runs[0].Uncertain[0]))return text;
            int pos=0;
            var output=new StringBuilder(text.Length);
            foreach(var r in runs){
                output.Append(text,pos,r.Start-pos);
                if(layout!=null)layout.Add(output.Length,r.Text,r.Box,r.Centers,r.Uncertain);
                output.Append(r.Text);
                pos=r.Start+r.Length;
            }
            return output.Append(text,pos,text.Length-pos).ToString();
        }
    }
}
