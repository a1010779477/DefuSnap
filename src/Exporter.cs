using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class Exporter
    {
        public static int Quality;
        static readonly ImageCodecInfo jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(),
            delegate(ImageCodecInfo e) { return e.FormatID == ImageFormat.Jpeg.Guid; });

        internal static byte[] Png(Bitmap image)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                image.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
        static byte[] Jpeg(Bitmap image, int level)
        {
            if (jpeg == null) throw new InvalidOperationException("系统没有 JPEG 编码器。");
            using (MemoryStream ms = new MemoryStream())
            using (EncoderParameters parameters = new EncoderParameters(1))
            {
                parameters.Param[0] = new EncoderParameter(Encoder.Quality,(long)level);
                image.Save(ms, jpeg, parameters);
                return ms.ToArray();
            }
        }
        public static byte[] Encode(Bitmap image)
        {
            int q = Quality;
            byte[] best = Png(image);
            if (q!=1 && q!=2) return best;

            // Keep the lossless file for text when it is already smaller.
            try
            {
                byte[] other = Jpeg(image, q==1 ? 92 : 80);
                if (other.Length < best.Length) best = other;
            }
            catch (System.Runtime.InteropServices.ExternalException) { }
            catch (InvalidOperationException) { }
            if (q==2)
            {
                try
                {
                    byte[] indexed = CompactPng(image);
                    if (indexed!=null && indexed.Length<best.Length) best=indexed;
                }
                catch (System.Runtime.InteropServices.ExternalException) { }
                catch (ArgumentException) { }
            }
            return best;
        }

        // Weighted RGB quantisation, without spatial resampling or dithering.
        // Frequent colours and subtle edges get more of the 256 palette slots.
        struct Sample
        {
            public int count;
            public long r,g,b;
        }
        struct Box
        {
            public int start,end,channel,cut;
            public double variance;
            public Color color;
        }
        static Box Measure(int[] order, Sample[] hist, int start,int end)
        {
            Box b = new Box {start=start,end=end};
            long population=0,red=0,green=0,blue=0;
            long rx=0,gx=0,bx=0,rr=0,gg=0,bb=0;
            for (int i=start;i<end;i++)
            {
                int id=order[i],r=(id>>10),g=(id>>5)&31,c=id&31;
                Sample s=hist[id];
                long n=s.count;
                population+=n;
                red+=s.r; green+=s.g; blue+=s.b;
                rx+=r*n; gx+=g*n; bx+=c*n;
                rr+=r*r*n; gg+=g*g*n; bb+=c*c*n;
            }
            long half=population/2;
            b.color=Color.FromArgb((int)((red+half)/population),(int)((green+half)/population),(int)((blue+half)/population));
            if(end-start>1)
            {
                double rv=(rr-rx*(double)rx/population)*1.05;
                double gv=(gg-gx*(double)gx/population)*1.28;
                double bv=bb-bx*(double)bx/population;
                if(gv>=rv && gv>=bv) { b.variance=gv; b.channel=5; b.cut=(int)(gx/population); }
                else if(rv>=bv) { b.variance=rv; b.channel=10; b.cut=(int)(rx/population); }
                else { b.variance=bv; b.channel=0; b.cut=(int)(bx/population); }
            }
            return b;
        }
        static byte[] Palette(Sample[] hist, ColorPalette output)
        {
            int[] order=new int[hist.Length];
            int n=0;
            for(int id=0;id<hist.Length;id++) if(hist[id].count>0) order[n++]=id;
            Box[] boxes=new Box[256];
            boxes[0]=Measure(order,hist,0,n);
            int count=1;
            while(count<Math.Min(256,n))
            {
                int best=0;
                for(int i=1;i<count;i++) if(boxes[i].variance>boxes[best].variance) best=i;
                Box b=boxes[best];
                int pivot=b.start;
                for(int j=b.start;j<b.end;j++)
                {
                    int id=order[j];
                    if(((id>>b.channel)&31)>b.cut) continue;
                    order[j]=order[pivot]; order[pivot++]=id;
                }
                if(pivot<=b.start || pivot>=b.end) break;
                boxes[best]=Measure(order,hist,b.start,pivot);
                boxes[count++]=Measure(order,hist,pivot,b.end);
            }
            byte[] lut=new byte[hist.Length];
            for(int i=0;i<count;i++)
            {
                Box box=boxes[i];
                output.Entries[i]=box.color;
                for(int j=box.start;j<box.end;j++) lut[order[j]]=(byte)i;
            }
            for(int i=count;i<256;i++) output.Entries[i]=Color.White;
            return lut;
        }
        static unsafe byte[] CompactPng(Bitmap image)
        {
            int width=image.Width,height=image.Height;
            Rectangle area=new Rectangle(0,0,width,height);
            Sample[] hist=new Sample[32768];
            PixelFormat fmt=image.PixelFormat==PixelFormat.Format32bppRgb ?
                PixelFormat.Format32bppRgb : PixelFormat.Format32bppArgb;
            BitmapData input=image.LockBits(area,ImageLockMode.ReadOnly,fmt);
            try
            {
                for(int y=0;y<height;y++)
                {
                    byte* p=(byte*)input.Scan0+y*input.Stride;
                    for(int x=0;x<width;x++,p+=4)
                    {
                        int id=((p[2]>>3)<<10)|((p[1]>>3)<<5)|(p[0]>>3);
                        hist[id].count++; hist[id].r+=p[2]; hist[id].g+=p[1]; hist[id].b+=p[0];
                    }
                }
                using(Bitmap indexed=new Bitmap(width,height,PixelFormat.Format8bppIndexed))
                {
                    ColorPalette colors=indexed.Palette;
                    byte[] lut=Palette(hist,colors);
                    indexed.Palette=colors;
                    BitmapData destination=indexed.LockBits(area,ImageLockMode.WriteOnly,PixelFormat.Format8bppIndexed);
                    try
                    {
                        for(int y=0;y<height;y++)
                        {
                            byte* p=(byte*)input.Scan0+y*input.Stride;
                            byte* dst=(byte*)destination.Scan0+y*destination.Stride;
                            for(int x=0;x<width;x++,p+=4)
                                dst[x]=lut[((p[2]>>3)<<10)|((p[1]>>3)<<5)|(p[0]>>3)];
                        }
                    }
                    finally {indexed.UnlockBits(destination);}
                    return Png(indexed);
                }
            }
            finally {image.UnlockBits(input);}
        }
        public static bool SaveAs(IWin32Window owner, Bitmap image)
        { return SaveAs(owner,image,false); }
        public static bool SaveAs(IWin32Window owner, Bitmap image, bool lossless)
        {
            try
            {
                byte[] current=lossless?null:Encode(image);
                bool jpg=!lossless && current[0]==0xff;
                string extension=jpg ? "jpg" : "png";
                string style=Quality==0 ? "原画无损" : Quality==1 ? "清晰均衡" : "小巧易读";
                using(SaveFileDialog dialog=new SaveFileDialog())
                {
                    dialog.Title=lossless?"另存拼图 · 原画无损 PNG":"另存截图";
                    dialog.RestoreDirectory=true;
                    dialog.OverwritePrompt=true;
                    dialog.AddExtension=true;
                    dialog.DefaultExt=extension;
                    dialog.Filter=lossless?"无损 PNG (*.png)|*.png":style+" (*."+extension+")|*."+extension+"|无损 PNG (*.png)|*.png|JPEG 图片 (*.jpg, *.jpeg)|*.jpg;*.jpeg";
                    dialog.FileName=(lossless?"拼图_":"截图_")+DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    if(dialog.ShowDialog(owner)!=DialogResult.OK) return false;
                    string ext=Path.GetExtension(dialog.FileName).ToLowerInvariant();
                    if(lossless){
                        if(ext!=".png")throw new ArgumentException("为保留清晰度，请使用 .png 扩展名。");
                        current=Png(image);
                    }
                    bool asJpeg=ext==".jpg" || ext==".jpeg";
                    if(!asJpeg && ext!=".png") throw new ArgumentException("请使用 .png、.jpg 或 .jpeg 扩展名。");
                    if(asJpeg && (!jpg || dialog.FilterIndex==3))
                        current=Jpeg(image, Quality==0 ? 96 : Quality==1 ? 92 : 80);
                    if(!asJpeg && (jpg || dialog.FilterIndex!=1)) current=Png(image);
                    File.WriteAllBytes(dialog.FileName,current);
                    return true;
                }
            }
            catch(Exception error)
            {
                AppLog.Fault("另存图片",error);
                MessageBox.Show(owner,"未能保存截图。\r\n"+error.Message,"德芙截图工具",
                    MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return false;
            }
        }
    }
}
