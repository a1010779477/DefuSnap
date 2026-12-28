using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;

namespace DefuSnap
{
    // ImageKey identifies a managed local asset. The form or capture owns the
    // decoded bitmap; copies of these preferences never share disposable state.
    internal sealed class CustomWatermark
    {
        internal const int MinScale=5,MaxScale=100,MaxText=100,MaxCount=20;
        internal bool Enabled,UseImage;
        internal string Text="",ImageKey="";
        internal Color Ink=Color.FromArgb(42,65,92);
        internal int Scale=42,Angle=-25,Transparency=60,X=500,Y=500;
        internal int Columns=1,Rows=1;
        internal static readonly string[] Fonts={"Microsoft YaHei UI","SimSun","KaiTi","SimHei","FangSong","DengXian","Arial","Times New Roman"};
        internal int Face,Spacing=-1;
        internal bool Repeated {get{return Spacing>=0 || Columns>1 || Rows>1;}}

        internal CustomWatermark Copy(){return (CustomWatermark)MemberwiseClone();}

        static string Pack(string value){
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value??""));
        }
        internal string Encode(){
            return String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6},{7:X6},{8},{9},{10},{11}",
                Enabled?1:0,UseImage?1:0,Scale,Angle,Transparency,X,Y,Ink.ToArgb()&0xffffff,Pack(Text),Pack(ImageKey),Columns,Rows)
                +(Face==0 && Spacing<0?"":String.Format(CultureInfo.InvariantCulture,",{0},{1}",Face,Spacing));
        }
        internal static CustomWatermark Parse(string raw){
            if(String.IsNullOrEmpty(raw) || raw.Length>2048)return new CustomWatermark();
            var fields=raw.Split(',');
            // The previous portable build stored a single stamp without counts.
            if(fields.Length!=10 && fields.Length!=12 && fields.Length!=14)return new CustomWatermark();
            int face=0,spacing=-1;
            if(fields.Length==14 && (!Int32.TryParse(fields[12],NumberStyles.None,CultureInfo.InvariantCulture,out face) ||
                face>=Fonts.Length || !Int32.TryParse(fields[13],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out spacing) ||
                spacing< -1 || spacing>300))return new CustomWatermark();
            int columns=1,rows=1;
            if(fields.Length>=12 &&
               (!Int32.TryParse(fields[10],NumberStyles.None,CultureInfo.InvariantCulture,out columns) ||
                !Int32.TryParse(fields[11],NumberStyles.None,CultureInfo.InvariantCulture,out rows) ||
                columns<1 || columns>MaxCount || rows<1 || rows>MaxCount))return new CustomWatermark();
            var n=new int[8];
            for(int i=0;i<n.Length;i++){
                var style=i==7?NumberStyles.AllowHexSpecifier:i==3?NumberStyles.AllowLeadingSign:NumberStyles.None;
                if(!Int32.TryParse(fields[i],style,CultureInfo.InvariantCulture,out n[i]))return new CustomWatermark();
            }
            if(n[0]>1 || n[1]>1 || n[2]<MinScale || n[2]>MaxScale || n[3]<-180 || n[3]>180 ||
               n[4]>100 || n[5]>1000 || n[6]>1000 || fields[7].Length!=6)return new CustomWatermark();
            try{
                var utf8=new UTF8Encoding(false,true);
                string text=utf8.GetString(Convert.FromBase64String(fields[8]));
                string key=utf8.GetString(Convert.FromBase64String(fields[9]));
                if(text.Length>MaxText || text.IndexOfAny(new[]{'\n','\r','\0'})>=0 ||
                    (key.Length!=0 && !WatermarkImages.ValidKey(key)))return new CustomWatermark();
                return new CustomWatermark{Enabled=n[0]!=0,UseImage=n[1]!=0,Scale=n[2],Angle=n[3],Columns=columns,Rows=rows,
                    Face=face,Spacing=spacing,Transparency=n[4],X=n[5],Y=n[6],Ink=Color.FromArgb(n[7]|unchecked((int)0xff000000)),Text=text,ImageKey=key};
            }catch(FormatException){return new CustomWatermark();}
            catch(DecoderFallbackException){return new CustomWatermark();}
        }

        internal RectangleF Placement(Rectangle bounds,Bitmap image,GraphicsPath shape=null){
            return Render(null,bounds,image,shape,null);
        }
        internal RectangleF Draw(Graphics g,Rectangle bounds,Bitmap image,GraphicsPath shape=null,Tile cache=null){
            if(!Enabled || Transparency>=100)return RectangleF.Empty;
            return Render(g,bounds,image,shape,cache);
        }

        static bool Inside(Graphics g,GraphicsPath shape,RectangleF box){
            using(var outside=new Region(box)){
                outside.Exclude(shape);
                return outside.IsEmpty(g);
            }
        }

        // Keep a gap at full scale. At very small pitches the rounded tile
        // must still fit in the shortest whole-pixel cell.
        static float Capacity(float pitch,int count){
            if(count==1)return pitch;
            return Math.Min(.88f*pitch,Math.Max(1,(float)Math.Floor(pitch)-1));
        }

        // One rotated extent, pitch and centre for the whole group. A new crop
        // recalculates the fit without changing the user's preferred scale.
        RectangleF Render(Graphics g,Rectangle bounds,Bitmap image,GraphicsPath shape,Tile cache){
            if(bounds.Width<1 || bounds.Height<1 || (shape!=null && shape.PointCount==0) ||
               Columns<1 || Columns>MaxCount || Rows<1 || Rows>MaxCount ||
               (UseImage?image==null:String.IsNullOrWhiteSpace(Text)))return RectangleF.Empty;
            using(var glyphs=UseImage?null:new GraphicsPath()){
                RectangleF source;
                if(UseImage)source=new RectangleF(0,0,image.Width,image.Height);
                else{
                    using(var font=new Font(Fonts[Face],100,FontStyle.Bold,GraphicsUnit.Pixel))
                    using(var family=font.FontFamily)
                    using(var format=StringFormat.GenericTypographic)
                        glyphs.AddString(Text,family,(int)font.Style,100,PointF.Empty,format);
                    if(glyphs.PointCount==0)return RectangleF.Empty;
                    source=glyphs.GetBounds();
                }
                if(source.Width<=0 || source.Height<=0)return RectangleF.Empty;
                double radians=Angle*Math.PI/180;
                float cos=(float)Math.Abs(Math.Cos(radians)),sin=(float)Math.Abs(Math.Sin(radians));
                float w=source.Width*cos+source.Height*sin,h=source.Width*sin+source.Height*cos;
                // Fitting each cell to a different part of a lasso would
                // change sizes or stack multiple stamps at the same point.
                var area=Repeated && shape!=null?TimeWatermark.InsideShape(bounds,shape,bounds.Width,bounds.Height):bounds;
                if(area.IsEmpty)return RectangleF.Empty;
                int cols=Math.Min(Columns,area.Width),rows=Math.Min(Rows,area.Height);
                // With automatic tiling keep the glyph size independent of the
                // pitch, including when the user resizes the selection.
                float tileScale=Scale/(UseImage?Math.Max(source.Width,source.Height):100f);
                if(Spacing>=0){
                    cols=Math.Max(1,Math.Min(MaxCount,(int)((area.Width+Spacing)/(w*tileScale+Spacing))));
                    rows=Math.Max(1,Math.Min(MaxCount,(int)((area.Height+Spacing)/(h*tileScale+Spacing))));
                }
                float dx=(float)area.Width/cols,dy=(float)area.Height/rows;
                float fitFactor=Math.Min(Capacity(dx,cols)/w,Capacity(dy,rows)/h);
                float factor=Spacing>=0?Math.Min(fitFactor,tileScale):fitFactor*(Scale/100f);
                float width=Math.Min(area.Width,dx*(cols-1)+w*factor);
                float height=Math.Min(area.Height,dy*(rows-1)+h*factor);
                float left=Math.Max(area.Left,Math.Min(area.Right-width,bounds.Left+bounds.Width*(X/1000f)-width/2));
                float top=Math.Max(area.Top,Math.Min(area.Bottom-height,bounds.Top+bounds.Height*(Y/1000f)-height/2));
                var box=new RectangleF(left,top,width,height);
                if(g==null)return box;
                // A centre near the corner of an ellipse, or over the opening
                // of a freehand outline, can put every pixel outside the crop.
                if(!Repeated && shape!=null && !Inside(g,shape,box)){
                    var fit=TimeWatermark.InsideShape(bounds,shape,(int)Math.Ceiling(width),(int)Math.Ceiling(height));
                    if(fit.IsEmpty)return RectangleF.Empty;
                    float shrink=Math.Min(1f,Math.Min(fit.Width/width,fit.Height/height));
                    factor*=shrink;
                    width*=shrink;
                    height*=shrink;
                    box=new RectangleF(
                        Math.Max(fit.Left,Math.Min(fit.Right-width,box.Left+(box.Width-width)/2)),
                        Math.Max(fit.Top,Math.Min(fit.Bottom-height,box.Top+(box.Height-height)/2)),
                        width,height);
                }
                var saved=g.Save();
                try{
                    g.SetClip(bounds,CombineMode.Intersect);
                    if(shape!=null)g.SetClip(shape,CombineMode.Intersect);
                    g.CompositingMode=CompositingMode.SourceOver;
                    if(!Repeated){
                        PaintOne(g,box.Left+box.Width/2,box.Top+box.Height/2,source,factor,image,glyphs);
                        return box;
                    }
                    // Limit off-screen storage even for a very long panorama.
                    int tw=(int)Math.Ceiling(w*factor),th=(int)Math.Ceiling(h*factor);
                    bool raster=tw<=8192 && th<=8192 && (long)tw*th<=4194304;
                    using(var temporary=raster && cache==null?new Tile():null){
                        var tile=raster?(cache??temporary).Get(this,tw,th,source,factor,image,glyphs):null;
                        float x0=box.Left+(box.Width-dx*(cols-1))/2;
                        float y0=box.Top+(box.Height-dy*(rows-1))/2;
                        var visible=g.VisibleClipBounds;
                        for(int row=0;row<rows;row++){
                            float y=y0+row*dy;
                            if(y+h*factor/2<visible.Top || y-h*factor/2>visible.Bottom)continue;
                            for(int col=0;col<cols;col++){
                                float x=x0+col*dx;
                                if(x+w*factor/2<visible.Left || x-w*factor/2>visible.Right)continue;
                                if(tile!=null){
                                    g.DrawImageUnscaled(tile,(int)Math.Floor(x-tw/2f+.5f),(int)Math.Floor(y-th/2f+.5f));
                                }else{
                                    var state=g.Save();
                                    try{PaintOne(g,x,y,source,factor,image,glyphs);}
                                    finally{g.Restore(state);}
                                }
                            }
                        }
                    }
                }finally{g.Restore(saved);}
                return box;
            }
        }

        void PaintOne(Graphics g,float x,float y,RectangleF source,float factor,Bitmap image,GraphicsPath glyphs){
            g.TranslateTransform(x,y);
            g.RotateTransform(Angle);
            g.ScaleTransform(factor,factor);
            g.TranslateTransform(-source.Left-source.Width/2,-source.Top-source.Height/2);
            if(UseImage){
                g.InterpolationMode=Repeated?InterpolationMode.HighQualityBilinear:InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                using(var attrs=new ImageAttributes()){
                    attrs.SetWrapMode(WrapMode.TileFlipXY);
                    attrs.SetColorMatrix(new ColorMatrix{Matrix33=(100-Transparency)/100f});
                    g.DrawImage(image,new Rectangle(Point.Empty,image.Size),0,0,image.Width,image.Height,GraphicsUnit.Pixel,attrs);
                }
            }else{
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var ink=new SolidBrush(Color.FromArgb(((100-Transparency)*255+50)/100,Ink)))
                    g.FillPath(ink,glyphs);
            }
        }

        // A preview or editor owns one raster, independent of its position.
        // Reusing it avoids decoding and rotating a large PNG for every cell.
        internal sealed class Tile : IDisposable
        {
            Bitmap pixels,picture;
            CustomWatermark style;
            float scale;

            internal Bitmap Get(CustomWatermark mark,int width,int height,RectangleF source,float factor,Bitmap image,GraphicsPath glyphs){
                if(pixels!=null && pixels.Width==width && pixels.Height==height && scale==factor &&
                   style.Angle==mark.Angle && style.Transparency==mark.Transparency && style.UseImage==mark.UseImage &&
                    (mark.UseImage?picture==image:style.Text==mark.Text && style.Face==mark.Face && style.Ink==mark.Ink))return pixels;
                Dispose();
                var next=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
                try{
                    using(var g=Graphics.FromImage(next))
                        mark.PaintOne(g,width/2f,height/2f,source,factor,image,glyphs);
                    picture=image;style=mark.Copy();scale=factor;
                    pixels=next;
                    return pixels;
                }catch{next.Dispose();throw;}
            }
            public void Dispose(){
                if(pixels!=null)pixels.Dispose();
                pixels=picture=null;style=null;
            }
        }
    }
}
