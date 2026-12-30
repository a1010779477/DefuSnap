using System;
using System.Drawing;
using System.Drawing.Text;
namespace DefuSnap
{
    internal static class TestRepair270
    {
        static void Check(bool value,string title,ref int count)
        {
            if(!value)throw new InvalidOperationException("Small text repair: "+title);
            count++;
        }

        // Weight by ink so changing the number of strokes or the margins does
        // not raise or lower the score just because the occupied area changed.
        static double Contrast(Bitmap b,bool light)
        {
            long mass=0,energy=0;
            for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++) {
                int a=b.GetPixel(x,y).G;
                if(!light)a=255-a;
                mass+=a;energy+=a*a;
            }
            return energy/(255.0*Math.Max(1,mass));
        }

        static void SmallText(int pixels,bool light,ref int count)
        {
            const string before="数学解题",after="函数图像";
            using(var image=new Bitmap(6*pixels,2*pixels)) {
                using(var font=new Font("Microsoft YaHei UI",pixels,GraphicsUnit.Pixel))
                using(var g=Graphics.FromImage(image)) {
                    g.Clear(light?Color.Black:Color.White);
                    g.TextRenderingHint=TextRenderingHint.AntiAlias;
                    g.DrawString(before,font,light?Brushes.White:Brushes.Black,6,1,StringFormat.GenericTypographic);
                }
                using(var template=new TextRepair.Template(image,new Rectangle(Point.Empty,image.Size))) {
                    template.SetOriginalText(before);
                    using(var repaired=template.Render(after,null,null,0,null,null,0,image)) {
                        double source=Contrast(image,light),target=Contrast(repaired,light);
                        Check(target>=source-.11 && target<=source+.14,
                            pixels+" px "+light+" contrast "+source+" -> "+target,ref count);
                    }
                }
            }
        }

        static void FontSample(string family,string letters,ref int count)
        {
            // Office and regional fonts may not be installed on this machine.
            FontFamily face;
            try { face=new FontFamily(family); }
            catch(ArgumentException) { return; }
            const int pitch=90;
            using(face)
            using(var font=new Font(face,64,GraphicsUnit.Pixel))
            using(var image=new Bitmap(letters.Length*pitch,100)) {
                using(var g=Graphics.FromImage(image)) {
                    g.Clear(Color.Black);
                    g.TextRenderingHint=TextRenderingHint.AntiAlias;
                    for(int i=0;i<letters.Length;i++)
                        g.DrawString(letters[i].ToString(),font,Brushes.White,i*pitch+5,2,StringFormat.GenericTypographic);
                }
                var boxes=new Rectangle[letters.Length];
                var mask=new byte[image.Width*image.Height];
                for(int i=0;i<boxes.Length;i++) {
                    int l=image.Width,r=0,t=image.Height,b=0;
                    for(int y=0;y<image.Height;y++)for(int x=i*pitch;x<(i+1)*pitch;x++) {
                        byte a=mask[y*image.Width+x]=image.GetPixel(x,y).G;
                        if(a<128)continue;
                        l=Math.Min(x,l);r=Math.Max(x+1,r);
                        t=Math.Min(y,t);b=Math.Max(y+1,b);
                    }
                    boxes[i]=Rectangle.FromLTRB(l,t,r,b);
                }
                FontStyle style;
                string match=TextRepair.MatchFont(mask,image.Width,boxes,letters,out style);
                bool same=false;
                if(match!=null)using(var actual=new FontFamily(match))same=actual.Name==face.Name;
                Check(same && style==FontStyle.Regular,"installed "+family+" -> "+match+" "+style,ref count);
            }
        }

        internal static int Run()
        {
            int count=0;
            foreach(bool light in new[]{false,true})foreach(int pixels in new[]{14,18,24})SmallText(pixels,light,ref count);
            FontSample("Microsoft YaHei UI","数学解题",ref count);
            FontSample("STXinwei","数学解题",ref count);
            FontSample("Arial","RPG89",ref count);
            FontSample("Comic Sans MS","RPG89",ref count);
            return count;
        }
    }
}
