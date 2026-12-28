using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DefuSnap
{
    internal static partial class TextRepair
    {
        // Keep the unselected part visible in the preview. The editor clips
        // the actual draw. No pixel outside the loop reaches OCR.
        sealed class Cutout
        {
            readonly byte[] inside;
            readonly int[] original;
            readonly int paper,width,height;

            internal Cutout(int[] data,int w,int h,Point[] points)
            {
                if(points.Length<3)throw new ArgumentException("请圈出完整文字。");
                width=w;height=h;
                original=(int[])data.Clone();
                inside=new byte[data.Length];
                var rect=new Rectangle(0,0,w,h);
                using(var bitmap=new Bitmap(w,h,PixelFormat.Format32bppArgb)){
                    using(var g=Graphics.FromImage(bitmap)){
                        g.SmoothingMode=SmoothingMode.None;
                        g.PixelOffsetMode=PixelOffsetMode.Half;
                        g.FillPolygon(Brushes.White,points,FillMode.Alternate);
                    }
                    Copy(bitmap,rect,data,true);
                }
                int selected=0;
                for(int i=0;i<data.Length;i++)if(data[i]!=0){inside[i]=1;selected++;}
                if(selected<6)throw new ArgumentException("圈选范围太小。");
                // Estimate paper only from the inner rim of the traced shape.
                var hist=new int[4096];
                int best=0;
                for(int p=0;p<data.Length;p++){
                    if(inside[p]==0)continue;
                    if(p>=w && p<data.Length-w && p%w!=0 && p%w!=w-1 &&
                        inside[p-w]+inside[p+w]+inside[p-1]+inside[p+1]==4)continue;
                    int c=original[p];
                    int bin=((c>>12)&3840)|((c>>8)&240)|((c>>4)&15);
                    if(++hist[bin]>best){best=hist[bin];paper=c;}
                }
                Mask(data);
            }

            void Mask(int[] data)
            {
                for(int i=0;i<data.Length;i++)data[i]=inside[i]==0?paper:original[i];
            }

            internal Bitmap Selected()
            {
                var data=new int[original.Length];Mask(data);
                var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb);
                try { Copy(bitmap,new Rectangle(0,0,width,height),data,false);return bitmap; }
                catch { bitmap.Dispose();throw; }
            }

            internal void Restore(Bitmap image)
            {
                var rect=new Rectangle(0,0,width,height);
                var data=new int[original.Length];
                Copy(image,rect,data,true);
                for(int i=0;i<data.Length;i++)
                    if(inside[i]==0)data[i]=original[i];
                Copy(image,rect,data,false);
            }
        }
    }
}
