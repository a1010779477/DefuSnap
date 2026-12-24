using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace DefuSnap
{
    internal static class TestWatermarkImages
    {
        static int checks;
        static void Check(bool ok,string reason)
        {
            if(!ok)throw new InvalidOperationException("Watermark library: "+reason);
            checks++;
        }
        static void Reject(Action action,string reason)
        {
            try{action();}
            catch(InvalidDataException){checks++;return;}
            catch(IOException){checks++;return;}
            throw new InvalidOperationException("Expected rejection: "+reason);
        }
        internal static int Run()
        {
            checks=0;
            // TestCore creates a private portable profile and removes it on exit.
            var root=AppDomain.CurrentDomain.BaseDirectory;
            if(!StoragePaths.Current.Portable || Program.DataFolder!=Path.Combine(root,"Data") ||
                !Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)).StartsWith("core-",StringComparison.Ordinal))
                throw new InvalidOperationException("An isolated portable test directory is required.");
            var source=Directory.CreateDirectory(Path.Combine(root,"source-"+Guid.NewGuid().ToString("N"))).FullName;
            int originalCount=WatermarkImages.List().Length;
            string png=Path.Combine(source,"课堂,专用.2026.png");
            using(var pixels=new Bitmap(60,40,PixelFormat.Format32bppArgb)){
                pixels.SetPixel(12,21,Color.FromArgb(137,255,0,0));
                pixels.SetPixel(13,21,Color.Blue);
                pixels.Save(png,ImageFormat.Png);
            }
            string key=WatermarkImages.Import(png);
            Check(WatermarkImages.ValidKey(key) && WatermarkImages.LabelFor(key)=="课堂,专用.2026","Chinese name");
            string renamed=Path.Combine(source,"移动过的源图.png");
            File.Move(png,renamed);
            using(var loaded=WatermarkImages.Load(key)){
                Check(loaded.Size==new Size(60,40) && loaded.GetPixel(0,0).A==0,"PNG transparency");
                Check(loaded.GetPixel(12,21).ToArgb()==Color.FromArgb(137,255,0,0).ToArgb() &&
                    loaded.GetPixel(13,21).ToArgb()==Color.Blue.ToArgb(),"alpha and colours");
            }
            string copy=WatermarkImages.Import(renamed);
            var keys=WatermarkImages.List();
            Check(key!=copy && keys.Length==originalCount+2 && Array.IndexOf(keys,key)>=0 &&
                Array.IndexOf(keys,copy)>=0,"first asset survives another import");
            string dir=Path.Combine(Program.DataFolder,"Watermarks");
            string unrelated=Path.Combine(dir,"WM_other.png");
            File.Copy(renamed,unrelated);
            foreach(string bad in new[]{null,"","WM_other.png","..\\"+key,key+"\\test.png",key+"\r",key+":file",
                Path.Combine(dir,key),key.Replace("专用","\u0080"),key.Replace("专用","/"),key.Replace("专用","*")}){
                Check(!WatermarkImages.ValidKey(bad),"invalid key");
                Reject(delegate{WatermarkImages.Remove(bad);},"unmanaged removal");
                Reject(delegate{using(WatermarkImages.Load(bad)){}},"unmanaged read");
            }
            Check(WatermarkImages.List().Length==keys.Length && File.Exists(unrelated),"ignore unrelated files");
            using(var loaded=WatermarkImages.Load(key)){
                WatermarkImages.Remove(key);
                Check(!File.Exists(Path.Combine(dir,key)) && loaded.GetPixel(13,21).B==255,"detached loaded bitmap");
            }
            Reject(delegate{using(WatermarkImages.Load(key)){}},"removed asset");
            Check(File.Exists(renamed) && File.Exists(Path.Combine(dir,copy)),"remove keeps source and sibling");
            WatermarkImages.Remove(copy);

            foreach(var format in new[]{ImageFormat.Bmp,ImageFormat.Jpeg,ImageFormat.Tiff,ImageFormat.Gif}){
                string path=Path.Combine(source,"照片."+format.ToString().ToLowerInvariant());
                using(var image=new Bitmap(96,42)){
                    using(var g=Graphics.FromImage(image))g.Clear(Color.Blue);
                    image.Save(path,format);
                }
                string asset=WatermarkImages.Import(path);
                using(var bitmap=WatermarkImages.Load(asset))
                    Check(bitmap.Size==new Size(96,42) && bitmap.GetPixel(12,16).B>200,"convert "+format);
                WatermarkImages.Remove(asset);
            }
            using(var wide=new Bitmap(4096,64))wide.Save(png,ImageFormat.Png);
            string resized=WatermarkImages.Import(png);
            using(var bitmap=WatermarkImages.Load(resized))
                Check(bitmap.Size==new Size(2048,32),"scale large images proportionally");
            WatermarkImages.Remove(resized);
            using(var huge=new Bitmap(8193,4))huge.Save(png,ImageFormat.Png);
            Reject(delegate{WatermarkImages.Import(png);},"oversize input");
            File.WriteAllText(png,"不是图片");
            Reject(delegate{WatermarkImages.Import(png);},"bad PNG");
            Check(WatermarkImages.List().Length==originalCount && Directory.GetFiles(dir,"*.part").Length==0,"failed imports leave no assets");
            Console.WriteLine("PASS watermark image library: "+checks);
            return checks;
        }
    }
}
