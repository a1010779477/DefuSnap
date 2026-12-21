using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace DefuSnap {
    internal static class TestV140{
        static int total;
        static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);total++;}
        static void Layout(string name,int size){
            var t=typeof(HdrCapture).GetNestedType(name,System.Reflection.BindingFlags.NonPublic);
            Check(Marshal.SizeOf(t)==size,"ABI "+name+" "+Marshal.SizeOf(t));
        }
        static unsafe void TestHdr(){
            Layout("PathInfo",72);Layout("ModeInfo",64);Layout("WhiteInfo",24);
            Layout("NameInfo",84);Layout("TextureInfo",44);Layout("Frame",48);
            Layout("OutputInfo",IntPtr.Size==8?152:144);
            var half=new ushort[]{0,0,0,0,0x3c00,0,0,0,0x4000,0x4000,0x4000,0,
                0,0x3c00,0,0,0,0,0x3c00,0,0x4600,0x4600,0x4600,0};
            using(var b=new Bitmap(7,8,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(b))g.Clear(Color.Cyan);
                fixed(ushort* p=half){
                    HdrCapture.Blit(b,new Rectangle(1,1,3,2),Point.Empty,3,2,1,(IntPtr)p,24,2);
                    Check(b.GetPixel(0,0).G==255 && b.GetPixel(0,0).B==255 && b.GetPixel(4,2).B==255,"Only one monitor in mixed capture");
                    Check(b.GetPixel(1,1).R==0 && b.GetPixel(2,1).R==188,"SDR reference white and transfer");
                    Check(b.GetPixel(1,2).G==188 && b.GetPixel(2,2).B==188,"RGB order");
                    int s=b.GetPixel(3,1).R,t=b.GetPixel(3,2).R;
                    Check(s>240 && t>s && t<=255,"highlight rolloff");
                    HdrCapture.Blit(b,new Rectangle(1,1,2,3),Point.Empty,3,2,2,(IntPtr)p,24,1);
                    Check(b.GetPixel(1,1).G>240 && b.GetPixel(2,1).R==0,"portrait mapping");
                    HdrCapture.Blit(b,new Rectangle(0,0,1,1),new Point(0,1),3,2,4,(IntPtr)p,24,2);
                    Check(b.GetPixel(0,0).R==188,"rotated subregion");
                    HdrCapture.Blit(b,new Rectangle(1,2,1,1),new Point(2,0),3,2,3,(IntPtr)p,24,2);
                    Check(b.GetPixel(1,2).G==188,"upside down");
                    bool rejected=false;
                    try{HdrCapture.Blit(b,new Rectangle(0,0,2,2),new Point(2,1),3,2,1,(IntPtr)p,24,2);}
                    catch(ArgumentException){rejected=true;}
                    Check(rejected,"HDR source bounds");
                }
                HdrCapture.Mode=2;HdrCapture.Correct(b,new Rectangle(0,0,7,8));
                Check(b.GetPixel(0,0).R==188,"HDR switched off");HdrCapture.Mode=0;
            }
        }
        internal static int Run(){
            TestHdr();
            var defaults=Shortcuts.Defaults();
            var global=Keys.Control|Keys.Alt|Keys.F8;
            Check(Shortcuts.Validate(defaults,global)==null,"Default bindings");
            defaults["box"]=Keys.Control|Keys.Shift|Keys.Q;
            defaults["pinEdit"]=Keys.Control|Keys.Shift|Keys.Q;
            Check(Shortcuts.Validate(defaults,global)==null,"Different keyboard scopes");
            Shortcuts.Load(Shortcuts.Encode(defaults),true);
            Check(Shortcuts.DoubleClickEdit && Shortcuts.Match(defaults["box"],"pinEdit"),"Pin edits persist");
            Keys pressed=defaults["box"];Check(!Shortcuts.Translate(ref pressed)&&pressed==Keys.R,"New shortcut routed");
            Check(Shortcuts.Translate(ref pressed),"Displaced key");
            defaults["arrow"]=defaults["box"];Check(Shortcuts.Validate(defaults,global)!=null,"Duplicate key");
            defaults["arrow"]=global;Check(Shortcuts.Validate(defaults,global)!=null,"Global conflict");
            Shortcuts.Load(null,false);
            var edge=QuickBall.EdgePosition(new Point(-500,930),new Size(60,60),new Rectangle(0,0,1300,900));
            Check(edge==new Point(-40,880),"Recoverable corner");
            foreach(string k in new[]{"ocr","pin","polygon","round","circle","triangle","free"}){
                var slots=QuickBall.Normalize(new[]{k,"ocr","pin"});
                Check(slots[0]==k && slots[0]!=slots[1] && slots[1]!=slots[2],"Ball "+k);
            }
            using(var b=new Bitmap(20,20,PixelFormat.Format32bppArgb)){
                b.SetPixel(10,10,Color.Red);
                Program.WithImageData(b,Exporter.Png(b),delegate(DataObject d){
                    using(var stream=new MemoryStream(((MemoryStream)d.GetData("PNG")).ToArray()))
                    using(var png=new Bitmap(stream)){
                        Check(png.GetPixel(0,0).A==0 && png.GetPixel(10,10).R==255,"PNG transparent");
                    }
                    var plain=d.GetData(DataFormats.Bitmap) as Bitmap;
                    Check(plain!=null && plain.GetPixel(0,0).ToArgb()==Color.White.ToArgb(),"White clipboard fallback");
                });
            }
            return total;
        }
    }
}
