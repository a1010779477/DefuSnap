using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestClipboardPin
    {
        static int checks;
        static void Check(bool ok,string name){
            if(!ok)throw new InvalidOperationException("Clipboard pin: "+name);
            checks++;
        }
        static Bitmap ReadImage(IDataObject data){
            string ignored;
            return ClipboardPinContent.Read(data,out ignored);
        }
        static void Reject(DataObject data,string label){
            try{using(var invalid=ReadImage(data)){}}
            catch(InvalidDataException ex){Check(!String.IsNullOrWhiteSpace(ex.Message),label);return;}
            throw new InvalidOperationException("Expected rejection: "+label);
        }
        static DataObject TextData(string value){
            var data=new DataObject();data.SetData(DataFormats.UnicodeText,false,value);return data;
        }
        static int FirstInk(Bitmap card,int top,int bottom){
            for(int x=5;x<card.Width;x++)for(int y=top;y<bottom;y++)
                if(card.GetPixel(x,y).R<126)return x;
            return -1;
        }
        static void TextCards(){
            string original;
            Check(ClipboardPinContent.Read(null,out original)==null && original==null,"null data");
            Check(ReadImage(new DataObject())==null,"empty data");
            Check(ReadImage(TextData("  \t\r\n"))==null,"blank");
            var text=TextData("中文\tA & B\r\n第二行");
            text.SetData(DataFormats.Text,false,"ASCII");
            using(var b=ClipboardPinContent.Read(text,out original)){
                Check(original=="中文\tA & B\r\n第二行","prefer Unicode, keep original");
                Check(FirstInk(b,0,b.Height/2)>5 && FirstInk(b,b.Height/2,b.Height)>5,"two lines of text");
            }
            var ansi=new DataObject();ansi.SetData(DataFormats.Text,false,"A & B");
            using(var b=ClipboardPinContent.Read(ansi,out original))
                Check(original=="A & B" && b.Width>100 && b.Height>30,"text fallback");
            using(var a=ReadImage(TextData("测试")))
            using(var b=ReadImage(TextData("    测试")))
            using(var c=ReadImage(TextData("\t测试")))
            using(var gap=ReadImage(TextData("测试\r\r测试"))){
                int x=FirstInk(a,0,a.Height);
                Check(FirstInk(b,0,b.Height)>x+5,"space indentation");
                Check(FirstInk(c,0,c.Height)>x+5,"tab indentation");
                Check(gap.Height>a.Height*2-20 && FirstInk(gap,gap.Height/2-8,gap.Height/2+8)==-1,"empty line");
            }
            var longText=new string('青',110)+" end 😀\n"+new string('e',150);
            using(var card=ClipboardPinContent.Read(TextData(longText),out original)){
                Check(original==longText && card.Width<=815 && card.Height>180,"wrapped without changing source");
                Check(FirstInk(card,card.Height-48,card.Height)>5,"last line painted");
            }
            Reject(TextData(new string('A',16001)),"oversize text");
            Reject(TextData("A"+new string('\n',400)),"oversize lines");
            Reject(TextData("A\0B"),"embedded NUL");
        }
        static void Images(){
            using(var raw=new Bitmap(47,33,PixelFormat.Format32bppArgb))
            using(var white=new Bitmap(40,40))
            using(var encoded=new MemoryStream()){
                raw.SetPixel(3,6,Color.FromArgb(123,62,28,146));
                raw.SetPixel(8,4,Color.DarkBlue);
                raw.Save(encoded,ImageFormat.Png);
                var data=TextData("caption");
                data.SetImage(white);
                data.SetData("PNG",false,encoded);
                long position=encoded.Position;
                string original;
                using(var image=ClipboardPinContent.Read(data,out original)){
                    Check(original==null && image.Size==raw.Size,"PNG before bitmap or text");
                    Check(image.GetPixel(0,0).ToArgb()==0 && image.GetPixel(3,6).A==123,"alpha");
                    Check(image.GetPixel(8,4).ToArgb()==Color.DarkBlue.ToArgb(),"lossless pixel");
                }
                Check(encoded.CanRead && encoded.Position==position,"borrowed stream");
                var bytes=encoded.ToArray();
                using(var image=ReadImage(new DataObject("image/png",bytes)))
                    Check(image.Width==47,"image/png bytes");
                var bmp=new DataObject();bmp.SetImage(raw);
                using(var image=ClipboardPinContent.Read(bmp,out original)){
                    Check(original==null && image.GetPixel(3,6).A==123,"bitmap alpha");
                    image.SetPixel(8,4,Color.Red);
                }
                Check(raw.GetPixel(8,4).ToArgb()==Color.DarkBlue.ToArgb(),"bitmap ownership");
                bmp.SetData("PNG",false,new byte[]{4,8,15});
                using(var image=ReadImage(bmp))
                    Check(image.GetPixel(3,6).A==123,"bad PNG bitmap fallback");
                bytes[16]=0x70;
                Reject(new DataObject("PNG",bytes),"PNG oversized header");
                Reject(new DataObject("PNG",new byte[]{4,8,15}),"invalid PNG");
            }
        }
        static void Files(){
            Reject(new DataObject(DataFormats.FileDrop,new[]{@"\\host\share\file.png"}),"remote");
            Reject(new DataObject(DataFormats.FileDrop,new[]{"a.png","b.png"}),"multiple files");
            Reject(new DataObject(DataFormats.FileDrop,new[]{@"C:\a.txt"}),"unsupported file");
            string prefix=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"mock-"+Guid.NewGuid().ToString("N"));
            using(var raw=new Bitmap(49,32)){
                foreach(var format in new[]{ImageFormat.Png,ImageFormat.Jpeg,ImageFormat.Bmp}){
                    string path=prefix+"."+format.ToString().ToLowerInvariant();
                    try{
                        raw.Save(path,format);
                        string original;
                        using(var image=ClipboardPinContent.Read(new DataObject(DataFormats.FileDrop,new[]{path}),out original)){
                            File.Delete(path);
                            Check(original==null && image.Size==raw.Size,"independent file "+format);
                        }
                    }finally{File.Delete(path);}
                }
            }
        }
        internal static int Run(){checks=0;TextCards();Images();Files();return checks;}
    }
}
