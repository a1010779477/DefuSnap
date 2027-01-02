using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;

namespace DefuSnap
{
    internal static partial class TextEngine
    {
        static readonly object Gate=new object();
        // Only OCR needs these two native sessions. Keep them for a quick
        // second recognition, then drop all model handles and the dictionary.
        const int KeepAliveMs=180000;
        static readonly Timer Idle=new Timer(ReleaseIdle,null,Timeout.Infinite,Timeout.Infinite);
        static readonly System.Diagnostics.Stopwatch lastUse=new System.Diagnostics.Stopwatch();
        static void ReleaseIdle(object ignored){
            lock(Gate){
                if(ort==null)return;
                long remaining=KeepAliveMs-lastUse.ElapsedMilliseconds;
                if(remaining>0){Idle.Change((int)remaining,Timeout.Infinite);return;}
                ort.Dispose();ort=null;keys=null;
                lastUse.Reset();
            }
            IdleMemory.ReleaseArrays();
        }
        static LocalOrt ort;
        static string[] keys;
        static void Ready()
        {
            if(ort==null) {
                OcrWorker.Stage(3);
                string dir=ModelBundle.Prepare();
                var dict=new List<string>();
                dict.Add("");dict.AddRange(File.ReadAllLines(Path.Combine(dir,"keys.txt"),Encoding.UTF8));dict.Add(" ");
                if(dict.Count!=18385)throw new InvalidDataException("识别字典版本不匹配。");
                OcrWorker.Stage(4);
                ort=new LocalOrt(dir);keys=dict.ToArray();
            }
        }
        static void Touch(){lastUse.Restart();Idle.Change(KeepAliveMs,Timeout.Infinite);}
        sealed class Region
        {
            public Rectangle Box,RecognizedBox;
            public float Score;
            public double ReadScore;
            public bool Interior;
            public string Text;
            public List<float> Centers;
            public int Mid {get{return Box.Top+Box.Height/2;}}
        }
        static unsafe float[] Pixels(Bitmap image,Rectangle area,int width,int height,bool detect)
        {
            int size=width*height;
            float[] data=new float[size*3];
            using(var b=new Bitmap(width,height,PixelFormat.Format24bppRgb)){
                using(var g=Graphics.FromImage(b))
                using(var attr=new ImageAttributes()){
                    g.Clear(Color.White);
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.InterpolationMode=detect?InterpolationMode.Bilinear:InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image,new Rectangle(0,0,width,height),area.X,area.Y,area.Width,area.Height,GraphicsUnit.Pixel,attr);
                }
                BitmapData bits=b.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,b.PixelFormat);
                try {
                    for(int y=0;y<height;y++) {
                        byte* p=(byte*)bits.Scan0+y*bits.Stride;
                        int j=y*width;
                        for(int i=0;i<width;i++,p+=3,j++){
                            if(detect) {
                                data[j]=(p[0]/255f-.485f)/.229f;
                                data[j+size]=(p[1]/255f-.456f)/.224f;
                                data[j+size*2]=(p[2]/255f-.406f)/.225f;
                            } else {
                                data[j]=p[0]/127.5f-1;
                                data[j+size]=p[1]/127.5f-1;
                                data[j+2*size]=p[2]/127.5f-1;
                            }
                        }
                    }
                } finally {b.UnlockBits(bits);}
            }
            return data;
        }
        static unsafe List<Region> Detect(Bitmap image,Rectangle tile,CancellationToken token)
        {
            int max=Math.Max(tile.Width,tile.Height);
            double scale=Math.Min(1.35, Math.Min(1344.0,Math.Max(824.0,max))/max);
            int w=Math.Max(32,32*(int)Math.Round(tile.Width*scale/32));
            int h=Math.Max(32,32*(int)Math.Round(tile.Height*scale/32));
            var regions=new List<Region>();
            ort.Run(true,Pixels(image,tile,w,h,true),w,h,delegate(float* map,long[] dims){
                if(dims[2]!=h || dims[3]!=w)throw new InvalidDataException("识别区域尺寸异常。");
                int n=w*h;
                // Flood-fill the shrunk DB text map. Expanding each component
                // back into the original pixels keeps punctuation along its edges.
                var mask=new byte[n];var queue=new int[n];
                for(int i=0;i<n;i++)mask[i]=(byte)(map[i]>.31f?1:0);
                for(int start=0;start<n;start++) {
                    if(mask[start]==0)continue;
                    token.ThrowIfCancellationRequested();
                    int head=0,count=1,l=w,r=0,t=h,b=0;
                    queue[0]=start;mask[start]=0;double prob=0;
                    while(head<count){
                        int index=queue[head++],x=index%w,y=index/w;
                        prob+=map[index];
                        if(x<l)l=x;if(x>r)r=x;if(y<t)t=y;if(y>b)b=y;
                        for(int yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1);yy++)
                            for(int k=yy*w+Math.Max(x-1,0);k<=yy*w+Math.Min(w-1,x+1);k++)
                                if(mask[k]!=0){mask[k]=0;queue[count++]=k;}
                    }
                    int bw=r-l+1,bh=b-t+1;
                    if(count<12 || prob/count<.52 || bw<3 || bh<3)continue;
                    float expand=.77f*bw*bh/(bw+bh);
                    float sx=tile.Width/(float)w,sy=tile.Height/(float)h;
                    Rectangle rect=Rectangle.FromLTRB(tile.X+(int)Math.Floor((l-expand)*sx),tile.Y+(int)Math.Floor((t-expand)*sy),
                         tile.X+(int)Math.Ceiling((r+1+expand)*sx),tile.Y+(int)Math.Ceiling((b+1+expand)*sy));
                    rect.Intersect(new Rectangle(Point.Empty,image.Size));
                    if(rect.Width<2 || rect.Height<3)continue;
                    regions.Add(new Region{Box=rect,Score=(float)(prob/count),
                      Interior=(tile.Left==0 || rect.Left>tile.Left+3) && (tile.Top==0 || rect.Top>tile.Top+3) &&
                      (tile.Right==image.Width || rect.Right<tile.Right-3) && (tile.Bottom==image.Height || rect.Bottom<tile.Bottom-3)});
                }
            });
            return regions;
        }
        static List<int> Tiles(int size,int window,int overlap)
        {
            var offsets=new List<int>{0};
            if(size<=window)return offsets;
            int count=(int)Math.Ceiling((size-window)/(double)(window-overlap));
            for(int i=1;i<=count;i++)offsets.Add((int)Math.Round((size-window)*i/(double)count));
            return offsets;
        }
        static List<Region> Locate(Bitmap image,CancellationToken token)
        {
            int width=Math.Min(2200,image.Width),height=Math.Min(1560,image.Height);
            var all=new List<Region>();
            foreach(int top in Tiles(image.Height,height,144))foreach(int left in Tiles(image.Width,width,256)){
                token.ThrowIfCancellationRequested();
                all.AddRange(Detect(image,new Rectangle(left,top,width,height),token));
            }
            all.Sort(delegate(Region a,Region b){
                int cmp=b.Interior.CompareTo(a.Interior);
                return cmp!=0?cmp:b.Score.CompareTo(a.Score);
            });
            var unique=new List<Region>();
            foreach(Region item in all) {
                bool same=false;
                foreach(Region old in unique){
                    if(!item.Box.IntersectsWith(old.Box))continue;
                    Rectangle common=Rectangle.Intersect(item.Box,old.Box);
                    if(common.Width*common.Height>.58*Math.Min(old.Box.Width*old.Box.Height,item.Box.Width*item.Box.Height)){same=true;break;}
                }
                if(!same)unique.Add(item);
            }
            if(unique.Count==0 && image.Height<=250 && image.Width>=image.Height && image.Width<=2200 && HasContrast(image))
                unique.Add(new Region{Box=new Rectangle(Point.Empty,image.Size)});
            unique.Sort((a,b)=>a.Mid.CompareTo(b.Mid));
            return unique;
        }
        static bool HasContrast(Bitmap image)
        {
            int lo=765,hi=0;
            for(int y=0;y<image.Height;y+=Math.Max(1,image.Height/36))
                for(int x=0;x<image.Width;x+=Math.Max(1,image.Width/220)){
                    Color c=image.GetPixel(x,y);int v=c.R+c.G+c.B;lo=Math.Min(lo,v);hi=Math.Max(hi,v);
                    if(hi-lo>72)return true;
                }
            return false;
        }
        static bool MarkInCenter(float[] pixels,int stride,Rectangle glyph,bool lightBackground)
        {
            int hits=0;
            for(int y=glyph.Top+glyph.Height/3;y<glyph.Bottom-glyph.Height/3;y++){
                int p=y*stride+glyph.Left+glyph.Width/2;
                if((pixels[p]<0)==lightBackground)hits++;
            }
            return hits>=2;
        }
        static bool Latin(char c){return c>='a' && c<='z' || c>='A' && c<='Z';}
        struct Glyph
        {
            internal string Symbol;
            internal float Position,Confidence;
        }
        // Only inspect the pixels of ambiguous glyphs. CTC alignment is
        // approximate, so an isolated, high-contrast shape is required.
        static string Refine(List<Glyph> glyphs,float[] image,int width,int stride)
        {
            var output=new StringBuilder();
            bool ambiguous=false,foreign=false,darkInk=false,latinOnly=true;
            int dots=0;
            foreach(var t in glyphs){
                char c=t.Symbol[0];
                ambiguous|="0OＯΟО〇,，".IndexOf(c)>=0;
                if(c>=0x3400 && c<=0x9fff)latinOnly=false;
                foreign|=(c>=0x370 && c<=0x52F && c!='Ο' && c!='О');
            }
            var shapes=new List<Rectangle>();
            if(ambiguous){
                int n=stride*48;
                float lo=1,hi=-1;int light=0;
                for(int y=0;y<48;y++) for(int x=0;x<width;x++){
                    int j=y*stride+x;
                    float v=(image[j]+image[j+n]+image[j+2*n])/3;
                    lo=Math.Min(lo,v);hi=Math.Max(hi,v);if(v>0)light++;
                }
                if(hi-lo>.78f){
                    darkInk=light>width*24;
                    float threshold=(hi+lo)*.5f;
                    int left=-1,top=48,bottom=-1;
                    for(int x=0;x<=width;x++){
                        bool ink=false;
                        if(x<width)for(int y=0;y<48;y++){
                            int j=y*stride+x;
                            float v=(image[j]+image[j+n]+image[j+2*n])/3;
                            if((darkInk && v<threshold)||(!darkInk && v>threshold)){
                                ink=true;
                                if(left==-1)left=x;
                                top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                            }
                        }
                        if(!ink && left!=-1){
                            shapes.Add(Rectangle.FromLTRB(left,top,x,bottom+1));
                            left=-1;top=48;bottom=-1;
                        }
                    }
                }
            }
            foreach(var t in glyphs)if(t.Symbol=="0"){
                foreach(var box in shapes){
                    if(box.Height<18 || box.Width>box.Height || Math.Abs(box.Left+box.Width*.5f-t.Position)>7)continue;
                    if(MarkInCenter(image,stride,box,darkInk))dots++;
                    break;
                }
            }
            for(int k=0;k<glyphs.Count;k++){
                var token=glyphs[k];string symbol=token.Symbol;
                char ch=symbol[0];
                if("0OＯΟО〇,，".IndexOf(ch)>=0){
                    bool comma=ch==',' || ch=='，';
                    int match=-1;float distance=comma?10f:9f;
                    for(int j=0;j<shapes.Count;j++){
                        var s=shapes[j];
                        if(comma ? s.Width>11 || s.Height>16 || s.Top<21 : s.Height<15 || s.Height>46 || s.Width<6)continue;
                        float dx=Math.Abs(s.Left+s.Width*.5f-token.Position);
                        if(dx<distance){match=j;distance=dx;}
                    }
                    if(match>=0){
                        var s=shapes[match];float ratio=s.Width/(float)s.Height;
                        if(comma && match+1<shapes.Count && match>0 && k>0 && k+1<glyphs.Count){
                            float pitch=shapes[match+1].Left-s.Left;
                            float em=Math.Max(shapes[match-1].Height,shapes[match+1].Height);
                            if(em>=16 && (pitch<em*.65f || (pitch<em*.87f && token.Confidence<.975f)))symbol=",";
                            if(symbol=="," && em>=16 && pitch>em*.63f && pitch<em*.9f && glyphs[k+1].Symbol!=" " && !Char.IsDigit(glyphs[k-1].Symbol[0]))symbol=", ";
                            if(em>=16 && pitch>=em*1.09f && token.Confidence<.85 && glyphs[k+1].Symbol!=" ")symbol="，";
                        }else if(!comma && !foreign){
                            bool num=(k>0 && Char.IsDigit(glyphs[k-1].Symbol[0])) ||
                                (k+1<glyphs.Count && Char.IsDigit(glyphs[k+1].Symbol[0]));
                            bool distinct=false;
                            foreach(int near in new int[]{match-1,match+1}){
                                if(near<0 || near>=shapes.Count)continue;
                                var other=shapes[near];
                                if(Math.Abs(other.Height-s.Height)<=2 && Math.Abs(other.Top-s.Top)<=2 &&
                                   other.Width>.47f*s.Height && other.Width<.78f*s.Width)distinct=true;
                            }
                            if(dots>=2 && num && ch=='0' && ratio>=.7f && ratio<=1.0f && !MarkInCenter(image,stride,s,darkInk))symbol="O";
                            else if(ratio>=.81f && ratio<=1.14f && (ch=='0' && (token.Confidence<.965 || (num && distinct && ratio>.87f)) || ch=='Ｏ' || ch=='Ο' || ch=='О' || (ch=='〇' && (token.Confidence<.80 || num))))symbol="O";
                            else if(ratio>.38f && ratio<.72f && num && token.Confidence<.82f)symbol="0";
                        }
                    }
                }
                // Use neighbouring Latin letters to disambiguate a short comma.
                // A Chinese sentence with full-width punctuation is left untouched.
                if(symbol=="，" && k>0 && k<glyphs.Count-1){
                    int j=k+1;
                    while(j<glyphs.Count && glyphs[j].Symbol==" ")j++;
                    if(j<glyphs.Count && ((latinOnly && token.Confidence<.91f) ||
                       (Latin(glyphs[k-1].Symbol[0]) && Latin(glyphs[j].Symbol[0]) && token.Confidence<.999f)))symbol=",";
                }
                output.Append(symbol);
            }
            return output.ToString().Trim();
        }
        static unsafe string Decode(Bitmap image, Rectangle box, out double score,int minimum=144,List<float> centers=null)
        {
            OcrWorker.Stage(6);
            int w=Math.Max(32,Math.Min(2304,(int)Math.Ceiling(48.0*box.Width/box.Height)));
            int pad=Math.Max(minimum,((w+7)/8)*8);
            var pixels=Pixels(image,box,w,48,false);
            if(w<pad){
                var padded=new float[pad*48*3];
                for(int j=0;j<48*3;j++)Array.Copy(pixels,j*w,padded,j*pad,w);
                pixels=padded;
            }
            var glyphs=new List<Glyph>();double confidence=0;int count=0;
            ort.Run(false,pixels,pad,48,delegate(float* values,long[] dims){
                int len=(int)dims[1],classes=(int)dims[2],prev=0;
                if(classes!=keys.Length)throw new InvalidDataException("识别字典尺寸不符。");
                for(int i=0;i<len;i++){
                    float* row=values+i*classes;
                    int best=0;float p=row[0];
                    if(p<.5f) for(int c=1;c<classes;c++)if(row[c]>p){best=c;p=row[c];}
                    if(best!=0 && prev!=best){glyphs.Add(new Glyph {Symbol=keys[best],Position=(i+.5f)*pad/len,Confidence=p});confidence+=p;count++;}
                    prev=best;
                }
            });
            score=confidence/Math.Max(1,count);
            if(centers!=null){
                int start=0,end=glyphs.Count;
                while(start<end && string.IsNullOrWhiteSpace(glyphs[start].Symbol))start++;
                while(end>start && string.IsNullOrWhiteSpace(glyphs[end-1].Symbol))end--;
                for(int i=start;i<end;i++)centers.Add(glyphs[i].Position/w);
            }
            return Refine(glyphs,pixels,w,pad);
        }
        static string Read(Bitmap image, CancellationToken token,OcrLayout layout,bool repairLine)
        {
            token.ThrowIfCancellationRequested();
            string segmented;
            var symbols=new OcrSymbols(layout,repairLine);
            if(TryCells(image,token,out segmented,symbols))return symbols.Finish(image,segmented,token);
            symbols.Clear();
            OcrWorker.Stage(5);
            List<Region> regions=Locate(image,token);
            var rows=new List<List<Region>>();
            foreach(Region item in regions) {
                token.ThrowIfCancellationRequested();
                double quality;
                item.Centers=layout==null?null:new List<float>();
                item.Text=Decode(image,item.Box,out quality,144,item.Centers);
                var box=item.Box;
                if(quality<.85) {
                    Rectangle adjusted=item.Box;
                    adjusted.Inflate(Math.Max(2,adjusted.Height/6),Math.Max(1,adjusted.Height/10));
                    adjusted.Intersect(new Rectangle(Point.Empty,image.Size));
                    if(adjusted!=item.Box){
                        double altQuality;
                        var centers=layout==null?null:new List<float>();
                        string alt=Decode(image,adjusted,out altQuality,144,centers);
                        if(altQuality>quality && alt.Length>=item.Text.Length*.75){
                            item.Text=alt;quality=altQuality;item.Centers=centers;box=adjusted;
                        }
                    }
                }
                if(quality<.40 || string.IsNullOrWhiteSpace(item.Text))continue;
                List<Region> row=rows.Count==0?null:rows[rows.Count-1];
                if(row==null || Math.Abs(item.Mid-row[0].Mid)>.55*Math.Max(item.Box.Height,row[0].Box.Height)){
                    row=new List<Region>();rows.Add(row);
                }
                item.RecognizedBox=box;
                item.ReadScore=quality;
                row.Add(item);
            }
            var result=new StringBuilder();
            foreach(var row in rows){
                row.Sort((a,b)=>a.Box.Left.CompareTo(b.Box.Left));
                if(result.Length>0)result.AppendLine();
                Region last=null;
                foreach(var item in row){
                    if(last!=null) {
                        int gap=item.Box.Left-last.Box.Right;
                        int h=Math.Min(item.Box.Height,last.Box.Height);
                        bool asciiEdge=last.Text[last.Text.Length-1]<128 && item.Text[0]<128;
                        if(gap>h*1.8) result.Append(' ');
                        else if(asciiEdge && gap>-h*.2) result.Append(' ');
                    }
                    symbols.Add(result.Length,item.Text,item.RecognizedBox,item.Centers,item.ReadScore,-1);
                    result.Append(item.Text);
                    last=item;
                }
            }
            return symbols.Finish(image,result.ToString().Trim(),token);
        }
        internal static string Recognize(Bitmap image, CancellationToken token,OcrLayout layout=null,bool repairLine=false)
        {
            if(image==null)throw new ArgumentNullException("image");
            lock(Gate) {
                token.ThrowIfCancellationRequested();
                Ready();
                try{
                    // A repair selection is already a cropped, upright line.
                    // The strokes of a large character can look like cell borders.
                    if(repairLine && layout==null && image.Width<=48*image.Height){
                        double score;
                        string line=Decode(image,new Rectangle(Point.Empty,image.Size),out score);
                        token.ThrowIfCancellationRequested();
                        if(score>=.75 && !String.IsNullOrWhiteSpace(line))return line;
                    }
                    return Read(image,token,layout,repairLine);
                }
                finally {Touch();}
            }
        }
    }
}
