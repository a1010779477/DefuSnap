using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Collections.Generic;
using ZXing;
using ZXing.Common;

namespace DefuSnap
{
    internal static class LocalCodeReader
    {
        // Both architectures carry the same managed decoder. Load it on first
        // use without installing a runtime, writing a DLL or calling a service.
        static readonly Lazy<Assembly> decoder=new Lazy<Assembly>(delegate{
            using(var stream=typeof(LocalCodeReader).Assembly.GetManifestResourceStream("Defu.zxing.dll"))
            using(var reader=new BinaryReader(stream))
                return Assembly.Load(reader.ReadBytes(checked((int)stream.Length)));
        });
        internal static void Register()
        {
            AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs args){
                return args.Name=="zxing, Version=0.16.11.0, Culture=neutral, PublicKeyToken=4e88037ac681fe60"
                    ?decoder.Value:null;
            };
        }

        internal sealed class Hit
        {
            internal string Value, Format;
            internal Point Center;
        }
        static bool HasText(Result r)
        {
            return r!=null && !String.IsNullOrWhiteSpace(r.Text) && r.Text.IndexOf('\0')<0 &&
                r.ResultPoints!=null && r.ResultPoints.Length>=2;
        }

        static bool MatrixCode(BarcodeFormat format)
        {
            return format==BarcodeFormat.QR_CODE || format==BarcodeFormat.DATA_MATRIX ||
                format==BarcodeFormat.AZTEC || format==BarcodeFormat.PDF_417;
        }

        // A decoded matrix must have a two-dimensional footprint. A pair of
        // points on a single text baseline cannot locate a matrix symbol.
        static bool HasArea(ResultPoint[] points)
        {
            ResultPoint a=null,b=null;
            if(points==null)return false;
            foreach(var p in points){
                if(p==null || Single.IsNaN(p.X) || Single.IsNaN(p.Y) ||
                    Single.IsInfinity(p.X) || Single.IsInfinity(p.Y))continue;
                if(a==null){a=p;continue;}
                if(b==null){
                    if(Math.Abs(p.X-a.X)+Math.Abs(p.Y-a.Y)>1)b=p;
                    continue;
                }
                if(Math.Abs((b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X))>=9)return true;
            }
            return false;
        }

        internal static List<Hit> Scan(Bitmap image,CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            var results=new List<Hit>();
            var source=new BitmapLuminanceSource(image);
            // QR's multi-reader preserves repeated payloads at different positions.
            var matrices=new BarcodeReaderGeneric();
            matrices.Options.TryHarder=true;
            matrices.Options.TryInverted=true;
            foreach(var formats in new[]{new[]{BarcodeFormat.QR_CODE},
                new[]{BarcodeFormat.DATA_MATRIX,BarcodeFormat.PDF_417,BarcodeFormat.AZTEC}}){
                stop.ThrowIfCancellationRequested();
                matrices.Options.PossibleFormats=formats;
                var codes=matrices.DecodeMultiple(source);
                if(codes==null)continue;
                foreach(var code in codes){
                    if(!HasText(code) || !MatrixCode(code.BarcodeFormat) || !HasArea(code.ResultPoints))continue;
                    var center=CenterOf(code,image.Size);
                    if(center.X<0 || center.Y<0 || center.X>=image.Width || center.Y>=image.Height)continue;
                    if(!results.Exists(h=>Math.Abs(h.Center.X-center.X)<5 && Math.Abs(h.Center.Y-center.Y)<5))
                        results.Add(new Hit{Center=center,Value=code.Text,Format=code.BarcodeFormat.ToString().Replace('_',' ')});
                }
            }
            ScanBars(source,false,results,stop);
            stop.ThrowIfCancellationRequested();
            ScanBars(source.rotateCounterClockwise(),true,results,stop);
            var boxes=RemainingLabels(source,results,stop);
            SmallQr(source,results,stop);
            BlurredQr(source,boxes,results,stop);
            return results;
        }

        sealed class QrPatch
        {
            internal int X,Y,Level,Score;
        }
        // Low-contrast codes in a photo may only have one or two pixels per
        // module. Estimate the two tones locally, ignoring the surrounding page.
        static int SplitLevel(int[] hist,int count)
        {
            long total=0,sum=0;
            int n=0,level=0;
            double best=0;
            for(int i=0;i<256;i++)total+=i*hist[i];
            for(int i=0;i<255;i++){
                n+=hist[i];sum+=hist[i]*i;
                if(n==0 || n==count)continue;
                double d=(double)(total*n-sum*count);
                double score=d*d/(n*(count-n));
                if(score>best){best=score;level=i;}
            }
            if(best<9d*count*count)return 0;
            int next=level+1;
            while(next<255 && hist[next]==0)next++;
            return (level+next+1)/2;
        }
        static void SmallQr(LuminanceSource source,List<Hit> results,CancellationToken stop)
        {
            int w=source.Width,h=source.Height,side=Math.Min(32,Math.Min(w,h));
            if(side<21)return;
            var pixels=source.Matrix;
            var patches=new List<QrPatch>();
            var hist=new int[256];
            // Rank small tiles by transitions along BOTH axes. Only enlarge
            // a bounded number of promising neighborhoods, never a full screen.
            for(int top=0;top<h;top+=side){
                stop.ThrowIfCancellationRequested();
                int y=Math.Min(top,h-side);
                for(int left=0;left<w;left+=side){
                    int x=Math.Min(left,w-side);
                    Array.Clear(hist,0,hist.Length);
                    for(int j=0;j<side;j++){
                        int p=(y+j)*w+x;
                        for(int i=0;i<side;i++)hist[pixels[p+i]]++;
                    }
                    int cut=SplitLevel(hist,side*side);
                    // A small, tinted label on a white page can occupy less
                    // than one tile. Exclude the page if two tones remain.
                    int white=hist[255];
                    if(white>0 && side*side-white>=side*side/5){
                        hist[255]=0;
                        int inner=SplitLevel(hist,side*side-white);
                        if(inner!=0)cut=inner;
                    }
                    if(cut==0)continue;
                    int horizontal=0,vertical=0;
                    for(int j=1;j<side;j++){
                        int row=(y+j)*w+x;
                        for(int i=1;i<side;i++){
                            int p=row+i;
                            bool dark=pixels[p]<cut;
                            if(dark!=(pixels[p-1]<cut))horizontal++;
                            if(dark!=(pixels[p-w]<cut))vertical++;
                        }
                    }
                    int score=Math.Min(horizontal,vertical);
                    if(score*10>=side*side)patches.Add(new QrPatch{X=x+side/2,Y=y+side/2,Level=cut,Score=score});
                }
            }
            patches.Sort((a,b)=>b.Score.CompareTo(a.Score));
            var hints=new Dictionary<DecodeHintType,object>{{DecodeHintType.TRY_HARDER,true}};
            var decoder=new ZXing.QrCode.Internal.Decoder();
            int attempts=0;
            // Retry nearby cuts when the logo or JPEG noise skews a tile's
            // histogram. Bound total work across all passes combined.
            foreach(int bias in new[]{0,4,-4})foreach(var patch in patches){
                stop.ThrowIfCancellationRequested();
                if(results.Exists(r=>r.Format=="QR CODE" && Math.Abs(r.Center.X-patch.X)<24 && Math.Abs(r.Center.Y-patch.Y)<24))continue;
                if(++attempts>24)return;
                int l=Math.Max(0,patch.X-72),t=Math.Max(0,patch.Y-72);
                int width=Math.Min(w,patch.X+72)-l,height=Math.Min(h,patch.Y+72)-t;
                // Interpolate before thresholding. A white border provides a
                // quiet zone even for selections touching the finder rings.
                const int border=8;
                var bits=new BitMatrix(2*width+2*border,2*height+2*border);
                for(int y=0;y<height*2;y++){
                    int p=(t+y/2)*w+l;
                    int q=y==0 || y==height*2-1?p:p+((y&1)==0?-w:w);
                    for(int x=0;x<width*2;x++){
                        int value=EnlargedQrPixel(pixels,p,q,x,width);
                        if(value<(patch.Level+bias)*16)bits[x+border,y+border]=true;
                    }
                }
                DecodeQrPatch(bits,decoder,hints,new Rectangle(l,t,width,height),border,.5,results);
            }
        }

        // Bilinear interpolation at 2x resolution, with four fractional bits.
        static int EnlargedQrPixel(byte[] pixels,int p,int q,int x,int width)
        {
            int a=x/2,b=x==0 || x==width*2-1?a:a+((x&1)==0?-1:1);
            return 9*pixels[p+a]+3*pixels[p+b]+3*pixels[q+a]+pixels[q+b];
        }

        static bool DecodeQrPatch(BitMatrix bits,ZXing.QrCode.Internal.Decoder decoder,
            IDictionary<DecodeHintType,object> hints,Rectangle box,int border,double scale,List<Hit> results)
        {
            var found=new ZXing.QrCode.Internal.Detector(bits).detect(hints);
            if(found==null || !HasArea(found.Points))return false;
            var result=decoder.decode(found.Bits,hints);
            if(result==null || String.IsNullOrWhiteSpace(result.Text) || result.Text.IndexOf('\0')>=0)return false;
            var pts=found.Points;
            var center=new Point(box.Left+(int)Math.Round((pts[0].X+pts[2].X-2*border)*scale/2),
                box.Top+(int)Math.Round((pts[0].Y+pts[2].Y-2*border)*scale/2));
            if(!box.Contains(center))return false;
            if(!results.Exists(r=>Math.Abs(r.Center.X-center.X)<8 && Math.Abs(r.Center.Y-center.Y)<8))
                results.Add(new Hit{Value=result.Text,Center=center,Format="QR CODE"});
            return true;
        }

        static double QrMean(int[] sum,int stride,int height,int x,int y,int radius)
        {
            int l=Math.Max(0,x-radius),r=Math.Min(stride-1,x+radius+1);
            int t=Math.Max(0,y-radius),b=Math.Min(height,y+radius+1);
            int total=sum[b*stride+r]-sum[b*stride+l]-sum[t*stride+r]+sum[t*stride+l];
            return (double)total/((r-l)*(b-t));
        }

        // Retry only unresolved labels. Cap the total sample count, including
        // interpolation, so a full monitor cannot trigger full-size retries.
        static void BlurredQr(LuminanceSource source,List<Rectangle> boxes,List<Hit> results,CancellationToken stop)
        {
            const int limit=640,border=12;
            int budget=limit*limit;
            if(boxes.Count==0)boxes.Add(new Rectangle(0,0,source.Width,source.Height));
            var hints=new Dictionary<DecodeHintType,object>{{DecodeHintType.TRY_HARDER,true}};
            var decoder=new ZXing.QrCode.Internal.Decoder();
            var data=source.Matrix;
            foreach(var box in boxes){
                stop.ThrowIfCancellationRequested();
                int small=Math.Min(box.Width,box.Height),large=Math.Max(box.Width,box.Height);
                if(small<21 || large>small*4 || results.Exists(r=>box.Contains(r.Center)))continue;
                int step=(large+limit-1)/limit,zoom=large<=200 && 4*box.Width*box.Height<=budget?2:1;
                int w=box.Width*zoom/step,h=box.Height*zoom/step,stride=w+1;
                if(w*h>budget)continue;
                budget-=w*h;
                var sum=new int[stride*(h+1)];
                var pixels=new byte[w*h];
                int min=255,max=0;
                for(int y=0;y<h;y++){
                    stop.ThrowIfCancellationRequested();
                    int p=(box.Y+y*step/zoom)*source.Width+box.X;
                    int q=y==0 || y==h-1?p:p+((y&1)==0?-source.Width:source.Width);
                    int row=0;
                    for(int x=0;x<w;x++){
                        int value=zoom==1?data[p+x*step]:(EnlargedQrPixel(data,p,q,x,box.Width)+8)/16;
                        pixels[y*w+x]=(byte)value;
                        row+=value;
                        sum[(y+1)*stride+x+1]=row+sum[y*stride+x+1];
                        min=Math.Min(min,value);max=Math.Max(max,value);
                    }
                }
                if(max-min<8)continue;
                int lastRadius=0;
                foreach(int modules in new[]{40,56,120}){
                    // Sharpen at the estimated module pitch, then threshold
                    // against a wider local mean to tolerate light gradients.
                    int radius=Math.Max(1,(int)Math.Round((double)Math.Min(w,h)/modules));
                    if(radius==lastRadius)continue;
                    lastRadius=radius;
                    var dark=new BitMatrix(w+2*border,h+2*border);
                    var light=new BitMatrix(w+2*border,h+2*border);
                    for(int y=0;y<h;y++){
                        stop.ThrowIfCancellationRequested();
                        for(int x=0;x<w;x++){
                            double mid=radius<5?pixels[y*w+x]:QrMean(sum,stride,h,x,y,radius/5);
                            double v=3*mid-2*QrMean(sum,stride,h,x,y,radius)-QrMean(sum,stride,h,x,y,4*radius);
                            if(v<0)dark[x+border,y+border]=true;
                            if(v>0)light[x+border,y+border]=true;
                        }
                    }
                    double scale=(double)step/zoom;
                    if(DecodeQrPatch(dark,decoder,hints,box,border,scale,results) ||
                       DecodeQrPatch(light,decoder,hints,box,border,scale,results))break;
                }
            }
        }

        // Decoders for small matrix symbols and some retail codes return just
        // one match per value. Split on white gutters and retry unmarked labels.
        static void LabelAreas(byte[] pixels,int stride,Rectangle box,int depth,List<Rectangle> areas)
        {
            if(box.Width<16 || box.Height<16 || areas.Count>=32)return;
            int[] cols=new int[box.Width],rows=new int[box.Height];
            int ink=0;
            for(int y=0;y<box.Height;y++){
                int offset=(box.Y+y)*stride+box.X;
                for(int x=0;x<box.Width;x++){
                    if(pixels[offset+x]>184)continue;
                    cols[x]++;rows[y]++;ink++;
                }
            }
            if(ink<70 || ink>box.Width*box.Height*.92)return;
            int cut=0,longest=10;
            bool vertical=false;
            if(depth<6)foreach(var lines in new[]{rows,cols}){
                int start=-1;
                for(int i=0;i<lines.Length;i++){
                    if(lines[i]==0)continue;
                    if(start>=16 && i-start>longest && lines.Length-i>=16){
                        longest=i-start;cut=(start+i)/2;vertical=lines==cols;
                    }
                    start=i+1;
                }
            }
            if(cut==0){
                // A few readers seed their search at the image center.
                int l=0,t=0,r=cols.Length,b=rows.Length;
                while(cols[l]==0)l++;
                while(rows[t]==0)t++;
                while(cols[r-1]==0)r--;
                while(rows[b-1]==0)b--;
                if(r-l>=12 && b-t>=12)
                    areas.Add(Rectangle.Intersect(box,Rectangle.FromLTRB(box.X+l-32,box.Y+t-32,box.X+r+32,box.Y+b+32)));
                return;
            }
            var second=box;
            if(vertical){box.Width=cut;second.X+=cut;second.Width-=cut;}
            else{box.Height=cut;second.Y+=cut;second.Height-=cut;}
            LabelAreas(pixels,stride,box,depth+1,areas);
            LabelAreas(pixels,stride,second,depth+1,areas);
        }
        static List<Rectangle> RemainingLabels(LuminanceSource source,List<Hit> results,CancellationToken stop)
        {
            var whole=new Rectangle(0,0,source.Width,source.Height);
            var areas=new List<Rectangle>();
            LabelAreas(source.Matrix,source.Width,whole,0,areas);
            var reader=new BarcodeReaderGeneric();
            reader.Options.TryHarder=true;
            reader.Options.TryInverted=true;
            reader.Options.PossibleFormats=new[]{BarcodeFormat.QR_CODE,BarcodeFormat.AZTEC,BarcodeFormat.DATA_MATRIX,
                BarcodeFormat.PDF_417,BarcodeFormat.ITF,BarcodeFormat.UPC_E,BarcodeFormat.EAN_13,BarcodeFormat.EAN_8,
                BarcodeFormat.CODE_39,BarcodeFormat.CODE_93,BarcodeFormat.CODE_128,BarcodeFormat.CODABAR};
            foreach(var box in areas){
                stop.ThrowIfCancellationRequested();
                if(box==whole || results.Exists(h=>box.Contains(h.Center)))continue;
                var tile=source.crop(box.X,box.Y,box.Width,box.Height);
                var item=reader.Decode(tile);
                if(!HasText(item))continue;
                if(!MatrixCode(item.BarcodeFormat)){
                    // A crop can improve contrast, but a single generic
                    // decoder hit must never bypass the multi-row check.
                    var local=new List<Hit>();
                    ScanBars(tile,false,local,stop);
                    ScanBars(tile.rotateCounterClockwise(),true,local,stop);
                    foreach(var hit in local){
                        hit.Center.Offset(box.Location);
                        if(box.Contains(hit.Center) && !results.Exists(h=>
                            Math.Abs(h.Center.X-hit.Center.X)<5 && Math.Abs(h.Center.Y-hit.Center.Y)<5))
                            results.Add(hit);
                    }
                    continue;
                }
                if(!HasArea(item.ResultPoints))continue;
                var center=CenterOf(item,box.Size);
                center.Offset(box.Location);
                if(box.Contains(center))results.Add(new Hit{Value=item.Text,Center=center,Format=item.BarcodeFormat.ToString().Replace('_',' ')});
            }
            return areas;
        }
        static Point CenterOf(Result code,Size size)
        {
            float l=Single.MaxValue,r=0,t=Single.MaxValue,b=0;
            foreach(var p in code.ResultPoints)if(p!=null){
                l=Math.Min(l,p.X);r=Math.Max(r,p.X);t=Math.Min(t,p.Y);b=Math.Max(b,p.Y);
            }
            int x=(int)Math.Round((l+r)/2),y=(int)Math.Round((t+b)/2);
            if(code.BarcodeFormat==BarcodeFormat.PDF_417 && (x>=size.Width || y>=size.Height))
                return new Point(size.Width-1-y,x);
            return new Point(x,y);
        }

        sealed class Stripe
        {
            internal string Value;
            internal BarcodeFormat Format;
            internal int Left,Right,Top,Bottom,Rows;

            // Verify the pattern against the original grayscale pixels, not
            // the inverted or partially cleared row passed to the decoder.
            // Normalizing both rows allows for a light or shadow gradient.
            internal bool Aligned(byte[] data,int width,int y,int left,int right)
            {
                int n=Math.Min(Right-Left,right-left)+1;
                int i=Top*width+Left,j=y*width+left;
                double a=0,b=0,aa=0,bb=0,ab=0;
                for(int k=0;k<n;k++){
                    int x=data[i+k],z=data[j+k];
                    a+=x;b+=z;aa+=x*x;bb+=z*z;ab+=x*z;
                }
                double va=n*aa-a*a,vb=n*bb-b*b,cov=n*ab-a*b;
                return va>=36d*n*n && vb>=36d*n*n && cov>0 && cov*cov>=.55*va*vb;
            }
        }
        // A 1D result only identifies one scan line, often right on an edge.
        // Group consecutive matching rows by location, not by text alone.
        static void ScanBars(LuminanceSource source,bool rotated,List<Hit> results,CancellationToken stop)
        {
            if(source.Width<32 || source.Height<3)return;
            var hints=new Dictionary<DecodeHintType,object>{{DecodeHintType.POSSIBLE_FORMATS,new[]{
                BarcodeFormat.CODE_128,BarcodeFormat.CODE_39,BarcodeFormat.CODE_93,BarcodeFormat.ITF,
                BarcodeFormat.EAN_13,BarcodeFormat.EAN_8,BarcodeFormat.UPC_E,BarcodeFormat.CODABAR}}};
            var reader=new ZXing.OneD.MultiFormatOneDReader(hints);
            var binary=new HybridBinarizer(source);
            var stripes=new List<Stripe>();
            int step=Math.Min(6,Math.Max(1,source.Height/800));
            var data=source.Matrix;
            BitArray row=null;
            for(int y=0;y<source.Height;y+=step){
                stop.ThrowIfCancellationRequested();
                row=binary.getBlackRow(y,row);
                if(row==null)continue;
                // Reverse the line for upside-down labels. Remove each match
                // from this temporary row so adjacent labels remain discoverable.
                for(int pass=0;pass<4;pass++){
                    if(pass==2)for(int j=0;j<row.Size;j++)row.flip(j);
                    if((pass&1)!=0)row.reverse();
                    while(true){
                        var code=reader.decodeRow(y,row,hints);
                        if(!HasText(code))break;
                        var pts=code.ResultPoints;
                        int left=(int)Math.Min(pts[0].X,pts[1].X);
                        int right=(int)Math.Max(pts[0].X,pts[1].X);
                        if(right-left<15 || left<0 || right>=row.Size || row.isRange(left,right+1,false))break;
                        int l=(pass&1)==0?left:row.Size-1-right;
                        int r=l+right-left;
                        var band=stripes.FindLast(s=>s.Bottom+step*2>=y &&
                            Math.Abs(s.Left-l)<5 && Math.Abs(s.Right-r)<5 &&
                            s.Format==code.BarcodeFormat && s.Value==code.Text);
                        if(band==null){
                            band=new Stripe{Value=code.Text,Format=code.BarcodeFormat,Left=l,Right=r,
                                Top=y,Bottom=y,Rows=1};
                            stripes.Add(band);
                        }else if(y>band.Bottom && band.Aligned(data,source.Width,y,l,r)){
                            // Attempts in the opposite direction or polarity
                            // on this same row do not constitute a second vote.
                            band.Bottom=y;band.Rows++;
                        }
                        for(int j=left;j<=right;j++)if(row[j])row.flip(j);
                    }
                    if((pass&1)!=0)row.reverse();
                }
            }
            foreach(var band in stripes){
                int height=band.Bottom-band.Top+1;
                int minimum=Math.Max(5,Math.Min(12,(band.Right-band.Left+24)/25));
                if(band.Rows<3 || height<minimum || band.Rows*step*2<height)continue;
                int mid=(band.Top+band.Bottom)/2;
                int x=(band.Left+band.Right)/2;
                results.Add(new Hit{Value=band.Value,Format=band.Format.ToString().Replace('_',' '),
                    Center=rotated?new Point(source.Height-1-mid,x):new Point(x,mid)});
            }
        }
    }
}
