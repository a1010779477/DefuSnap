using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace DefuSnap
{
    // C3 居中版。Windows 外壳用多尺寸 ICO，窗口从同版透明 PNG 等比缩放。
    internal static class Brand
    {
        internal static Bitmap DrawIcon(int n)
        {
            using (Stream stream = typeof(Brand).Assembly.GetManifestResourceStream("Defu.Brand.png"))
            using (Image image = Image.FromStream(stream))
            {
                var result = new Bitmap(n,n,PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(result))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(image, new Rectangle(0,0,n,n),0,0,image.Width,image.Height,GraphicsUnit.Pixel);
                }
                return result;
            }
        }
    }
}
