using System;
using System.Drawing;

namespace DefuSnap
{
    internal static partial class TextRepair
    {
        static int Luma(int c)
        {
            return (77*((c>>16)&255)+150*((c>>8)&255)+29*(c&255)+128)>>8;
        }

        // JPEG colour and luminance can have different resolutions. On flat,
        // opaque surfaces, measure shape with luminance and learn the colour
        // shift at each edge opacity separately from the solid ink.
        static int[] SampleEdges(int[] data,byte[] coverage,byte[] mask,int paper,Color ink)
        {
            int bg=Luma(paper),fg=ink.ToArgb(),contrast=Luma(fg)-bg;
            if(Math.Abs(contrast)<48 || (uint)paper>>24!=255 || ink.A!=255)return null;
            var sums=new int[9,3];
            var counts=new int[9];
            for(int i=0;i<coverage.Length;i++) {
                if(mask[i]==2 || (uint)data[i]>>24!=255)continue;
                int a=(Luma(data[i])-bg)*255/contrast;
                coverage[i]=(byte)Math.Max(0,Math.Min(255,a));
                if(mask[i]!=1 || a<16 || a>=240)continue;
                int bin=(a+16)/32;
                int basis=Blend(paper,fg,a,255);
                if(Distance(basis,data[i])>26)continue;
                counts[bin]++;
                for(int j=0;j<3;j++)
                    sums[bin,j]+=((data[i]>>(j*8))&255)-((basis>>(j*8))&255);
            }
            bool shifted=false;
            for(int i=1;i<=7;i++)for(int j=0;j<3;j++) {
                int delta=counts[i]<6?0:sums[i,j]/counts[i];
                if(Math.Abs(delta)>3)shifted=true;
                sums[i,j]=Math.Max(-26,Math.Min(26,delta));
            }
            if(!shifted)return null;

            // Convert the measured composite colours back to a transparent
            // paint layer. Keep empty pixels clear and full coverage exact.
            var palette=new int[256];
            var channels=new int[3];
            palette[255]=fg;
            for(int a=1;a<255;a++) {
                int bin=a/32,t=a%32,opacity=a,basis=Blend(paper,fg,a,255);
                for(int j=0;j<3;j++) {
                    int shift=j*8,back=(paper>>shift)&255;
                    int delta=(sums[bin,j]*(32-t)+sums[bin+1,j]*t)/32;
                    int v=channels[j]=Math.Max(0,Math.Min(255,((basis>>shift)&255)+delta));
                    int range=v>back?255-back:back;
                    if(range!=0)opacity=Math.Max(opacity,(Math.Abs(v-back)*255+range-1)/range);
                }
                int pixel=opacity<<24;
                for(int j=0;j<3;j++) {
                    int back=(paper>>(j*8))&255;
                    int channel=back+(channels[j]-back)*255/opacity;
                    pixel|=channel<<(j*8);
                }
                palette[a]=pixel;
            }
            return palette;
        }
    }
}
