using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using ZXing;

namespace DefuSnap
{
    internal static class BarcodeRegression270
    {
        const string Payload="https://example.org/test/270?qr=001";

        // A Gaussian point spread of half a module mixes adjoining cells, as
        // happens when a small code is displayed after resampling.
        static Bitmap Blurred(int pitch,int ink,int paper,int gradient)
        {
            var bits=new MultiFormatWriter().encode(Payload,BarcodeFormat.QR_CODE,1,1,
                new Dictionary<EncodeHintType,object>{{EncodeHintType.MARGIN,4},{EncodeHintType.CHARACTER_SET,"UTF-8"}});
            int side=bits.Width*pitch,radius=(3*pitch+1)/2;
            double sum=0;
            var kernel=new double[2*radius+1];
            for(int i=-radius;i<=radius;i++)sum+=kernel[i+radius]=Math.Exp(-2.0*i*i/(pitch*pitch));
            var rows=new double[side*side];
            for(int y=0;y<side;y++)for(int x=0;x<side;x++){
                double value=0;
                for(int i=-radius;i<=radius;i++){
                    int col=Math.Min(side-1,Math.Max(0,x+i));
                    value+=kernel[i+radius]*(bits[col/pitch,y/pitch]?ink:paper);
                }
                rows[y*side+x]=value/sum;
            }
            var image=new Bitmap(side,side);
            for(int y=0;y<side;y++)for(int x=0;x<side;x++){
                double value=0;
                for(int i=-radius;i<=radius;i++){
                    int row=Math.Min(side-1,Math.Max(0,y+i));
                    value+=kernel[i+radius]*rows[row*side+x];
                }
                int v=(int)Math.Round(value/sum+gradient*(2.0*x/side-1));
                image.SetPixel(x,y,Color.FromArgb(v,v,v));
            }
            return image;
        }

        static bool Located(List<LocalCodeReader.Hit> hits,int x,int y)
        {
            return hits.Exists(h=>h.Format=="QR CODE" && h.Value==Payload &&
                Math.Abs(h.Center.X-x)<=3 && Math.Abs(h.Center.Y-y)<=3);
        }

        internal static int Run()
        {
            int checks=0;
            foreach(var sample in new[]{new[]{2,0,255,0},new[]{3,70,181,36},new[]{4,218,32,10},new[]{6,155,187,0}}){
                using(var tile=Blurred(sample[0],sample[1],sample[2],sample[3])){
                    var hits=LocalCodeReader.Scan(tile,CancellationToken.None);
                    if(hits.Count!=1 || !Located(hits,tile.Width/2,tile.Height/2))
                        throw new InvalidOperationException("Blurred QR at pitch "+sample[0]);
                    checks++;
                }
            }

            // The same content already found elsewhere must not hide a weak label.
            var writer=new BarcodeWriter{Format=BarcodeFormat.QR_CODE,
                Options=new ZXing.QrCode.QrCodeEncodingOptions{Width=180,Height=180,Margin=4}};
            using(var page=new Bitmap(730,360))
            using(var sharp=writer.Write(Payload))
            using(var faint=Blurred(4,0,255,0)){
                using(var g=Graphics.FromImage(page)){
                    g.Clear(Color.White);
                    g.DrawImageUnscaled(sharp,30,32);
                    g.DrawImageUnscaled(faint,475,151);
                }
                var hits=LocalCodeReader.Scan(page,CancellationToken.None);
                if(hits.Count!=2 || !Located(hits,120,122) || !Located(hits,475+faint.Width/2,151+faint.Height/2))
                    throw new InvalidOperationException("Separate sharp and blurred QR positions");
                checks++;
            }
            // A dark canvas has no white gutters, so a large retry must also
            // map a reduced-resolution result back into source coordinates.
            using(var page=new Bitmap(940,506))
            using(var tile=Blurred(8,130,160,0)){
                using(var g=Graphics.FromImage(page)){
                    g.Clear(Color.FromArgb(160,160,160));
                    g.DrawImageUnscaled(tile,483,65);
                }
                var hits=LocalCodeReader.Scan(page,CancellationToken.None);
                if(hits.Count!=1 || !Located(hits,483+tile.Width/2,65+tile.Height/2))
                    throw new InvalidOperationException("Downscaled QR position");
                checks++;
            }
            using(var noise=new Bitmap(240,185)){
                var random=new Random(270);
                for(int y=0;y<noise.Height;y++)for(int x=0;x<noise.Width;x++){
                    int v=random.Next(140,180);
                    noise.SetPixel(x,y,Color.FromArgb(v,v,v));
                }
                if(LocalCodeReader.Scan(noise,CancellationToken.None).Count!=0)
                    throw new InvalidOperationException("Low-contrast noise is not a code");
                checks++;
            }
            return checks;
        }
    }
}
