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
            return r!=null && !String.IsNullOrEmpty(r.Text) && r.Text.IndexOf('\0')<0 &&
                r.ResultPoints!=null && r.ResultPoints.Length>=2;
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
                    if(!HasText(code))continue;
                    var center=CenterOf(code,image.Size);
                    if(center.X<0 || center.Y<0 || center.X>=image.Width || center.Y>=image.Height)continue;
                    if(!results.Exists(h=>Math.Abs(h.Center.X-center.X)<5 && Math.Abs(h.Center.Y-center.Y)<5))
                        results.Add(new Hit{Center=center,Value=code.Text,Format=code.BarcodeFormat.ToString().Replace('_',' ')});
                }
            }
            ScanBars(source,false,results,stop);
            stop.ThrowIfCancellationRequested();
            ScanBars(source.rotateCounterClockwise(),true,results,stop);
            RemainingLabels(source,results,stop);
            return results;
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
        static void RemainingLabels(LuminanceSource source,List<Hit> results,CancellationToken stop)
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
                var item=reader.Decode(source.crop(box.X,box.Y,box.Width,box.Height));
                if(!HasText(item))continue;
                var center=CenterOf(item,box.Size);
                center.Offset(box.Location);
                if(box.Contains(center))results.Add(new Hit{Value=item.Text,Center=center,Format=item.BarcodeFormat.ToString().Replace('_',' ')});
            }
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

        // Narrow bars sometimes decode on just one clean row. Verify that
        // the same light/dark pattern really extends across a band of pixels.
        static int StripeEdge(byte[] data,int w,int h,int y,int left,int right,int dir)
        {
            int edge=y,limit=Math.Max(2,(right-left)/5);
            while(edge+dir>=0 && edge+dir<h){
                int next=(edge+dir)*w,different=0;
                for(int i=left;i<=right;i++)
                    if(Math.Abs(data[next+i]-data[y*w+i])>65 && ++different>limit)return edge;
                edge+=dir;
            }
            return edge;
        }
        sealed class Stripe
        {
            internal string Value,Format;
            internal int X,Top,Bottom;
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
                        int x=(left+right)/2;
                        if((pass&1)!=0)x=row.Size-1-x;
                        var band=stripes.FindLast(s=>s.Bottom+step>=y && Math.Abs(s.X-x)<5 && s.Value==code.Text);
                        if(band==null || band.Bottom<y){
                            int l=(pass&1)==0?left:row.Size-1-right;
                            int r=l+right-left;
                            if(band==null){
                                int top=StripeEdge(data,row.Size,source.Height,y,l,r,-1);
                                band=new Stripe{Value=code.Text,Format=code.BarcodeFormat.ToString().Replace('_',' '),X=x,Top=top};
                                stripes.Add(band);
                            }
                            band.Bottom=StripeEdge(data,row.Size,source.Height,y,l,r,1);
                        }
                        for(int j=left;j<=right;j++)if(row[j])row.flip(j);
                    }
                    if((pass&1)!=0)row.reverse();
                }
            }
            foreach(var band in stripes){
                if(band.Bottom-band.Top<2)continue; // Reject accidental matches on ordinary text.
                int mid=(band.Top+band.Bottom)/2;
                results.Add(new Hit{Value=band.Value,Format=band.Format,
                    Center=rotated?new Point(source.Height-1-mid,band.X):new Point(band.X,mid)});
            }
        }
    }
}
