using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace DefuSnap
{
    // Keep only bounded previews alive. The compositor reopens one original at a time.
    internal sealed class CollageSource : IDisposable
    {
        public readonly string File;
        public readonly int Width, Height;
        public readonly Bitmap Preview;
        internal readonly int OriginalIndex;
        readonly FileStream edited;
        CollageSource(string path,int index,int width,int height,Bitmap preview,FileStream edit) {
            File=path;OriginalIndex=index;Width=width;Height=height;Preview=preview;edited=edit;
        }

        static CollageSource Create(string file,int index,Bitmap image,int count,FileStream edit) {
            int w=image.Width,h=image.Height;
            double ratio=Math.Min(1,Math.Min(1920d/Math.Max(w,h),Math.Sqrt(16000000d/count/w/h)));
            int tw=Math.Max(1,(int)Math.Round(w*ratio)),th=Math.Max(1,(int)Math.Round(h*ratio));
            var preview=new Bitmap(tw,th,PixelFormat.Format32bppPArgb);
            try {
                using(var g=Graphics.FromImage(preview))
                using(var attributes=new ImageAttributes()) {
                    // A transparent file must preview the same underlying layers as export.
                    g.Clear(Color.Transparent);
                    g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(image,new Rectangle(0,0,tw,th),0,0,w,h,GraphicsUnit.Pixel,attributes);
                }
                return new CollageSource(file,index,w,h,preview,edit);
            }catch{preview.Dispose();throw;}
        }

        // Each revision owns a private stream. The original file, history record
        // and older undo snapshots remain untouched. Windows removes the copy
        // when its last handle closes, also on abnormal process exit.
        internal static CollageSource FromEdit(CollageSource previous,Bitmap image,int count) {
            var path=Path.Combine(Path.GetTempPath(),"DefuSnap-"+Guid.NewGuid().ToString("N")+".tmp");
            var stream=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
            try {
                image.Save(stream,ImageFormat.Png);
                return Create(previous.File,previous.OriginalIndex,image,count,stream);
            }catch{stream.Dispose();throw;}
        }
        internal void ReadPixels(Action<Bitmap> use) {
            lock(this){
                using(var original=edited==null?Open(File):null){
                    var stream=edited??original;
                    stream.Position=0;
                    using(var image=new Bitmap(stream)){
                        if(edited==null)PictureIO.Orient(image);
                        if(image.Width!=Width || image.Height!=Height)
                            throw new IOException("截图尺寸已变化，请重新选择。");
                        use(image);
                    }
                }
            }
        }
        internal Bitmap ReadForEdit() {
            if(Width>60000 || Height>60000 || (long)Width*Height>64000000)
                throw new InvalidDataException("单张编辑支持单边不超过 60000、总像素不超过 6400 万的图片。");
            var pixels=new Bitmap(Width,Height,PixelFormat.Format32bppArgb);
            try {
                ReadPixels(delegate(Bitmap image){
                    using(var g=Graphics.FromImage(pixels)){
                        g.CompositingMode=CompositingMode.SourceCopy;
                        g.DrawImageUnscaled(image,0,0);
                    }
                });
                return pixels;
            }catch{pixels.Dispose();throw;}
        }

        public static List<CollageSource> Load(string[] files, CancellationToken token, bool fromDrop=false)
        {
            if (files.Length<2) throw new InvalidDataException("请选择至少两张截图。");
            var result = new List<CollageSource>();
            try {
                foreach (var file in files) {
                    token.ThrowIfCancellationRequested();
                    using(var stream=Open(file))
                    using(var image=new Bitmap(stream)) {
                        if(fromDrop)ImageImportForm.ValidateSize(image.Size);
                        PictureIO.Orient(image);
                        result.Add(Create(file,result.Count,image,files.Length,null));
                    }
                }
                return result;
            } catch (Exception ex) {
                foreach (var item in result) item.Dispose();
                if (ex is OperationCanceledException) throw;
                throw new IOException("有图片无法打开，请重新选择截图。"+Environment.NewLine+ex.Message,ex);
            }
        }

        public static FileStream Open(string path) {
            return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        }
        public void Dispose() {
            lock(this){
                if(edited!=null)edited.Dispose();
                Preview.Dispose();
            }
        }
    }

    internal enum CollageMode { Horizontal, Vertical, Free }

    internal sealed class CollageSheet
    {
        public sealed class Piece
        {
            public CollageSource Image;
            public float X,Y,Scale=1,Angle;
            public int BorderWidth;
            public Color BorderColor=Color.Black;
            public Piece Copy() { return (Piece)MemberwiseClone(); }
        }

        public List<Piece> Pieces;
        public int Selected;
        public CollageMode Mode;
        public int Gap;
        public bool EqualSize=true;
        public bool Trim;
        public bool HighDetail=true;
        public RectangleF Crop;
        public RectangleF Paper;
        public Piece Current { get { return Pieces[Selected]; } }
        public bool Free { get { return Mode==CollageMode.Free; } }
        public bool Horizontal { get { return Mode==CollageMode.Horizontal; } }

        public CollageSheet(List<CollageSource> sources) {
            Pieces=sources.ConvertAll(x=>new Piece{Image=x});
            Arrange();
        }
        public CollageSheet Copy() {
            var sheet=(CollageSheet)MemberwiseClone();
            sheet.Pieces=Pieces.ConvertAll(p=>p.Copy());
            return sheet;
        }
        public void Move(int to) {
            if(to<0 || to>=Pieces.Count || Selected==to)return;
            var p=Current; Pieces.RemoveAt(Selected); Pieces.Insert(to,p); Selected=to;
        }

        // Initialize the free layout once. Linear layouts never overwrite its transforms.
        public void Arrange()
        {
            int count=Pieces.Count, columns=(int)Math.Ceiling(Math.Sqrt(count));
            var sizes=Pieces.ConvertAll(p=>Math.Max(p.Image.Width,p.Image.Height));
            sizes.Sort();
            float edge=Math.Min(4000,Math.Max(240,sizes[count/2]));
            float gap=Math.Max(12,(float)Math.Round(edge*.035));
            float x=gap,y=gap,row=0,width=0;
            for(int i=0;i<count;++i) {
                var p=Pieces[i];
                if(i>0 && i%columns==0){x=gap;y+=row+gap;row=0;}
                float scale=ClampScale(Math.Min(1f,edge*1.5f/Math.Max(p.Image.Width,p.Image.Height)));
                float w=(float)Math.Ceiling(p.Image.Width*scale);
                float h=(float)Math.Ceiling(p.Image.Height*scale);
                p.X=x+w/2; p.Y=y+h/2; p.Scale=scale; p.Angle=0;
                x+=w+gap; row=Math.Max(row,h); width=Math.Max(width,x);
            }
            Paper=new RectangleF(0,0,width,y+row+gap);
        }
        public static float ClampScale(float v) { return Math.Max(.05f,Math.Min(16f,v)); }
        public static float Wrap(float angle) {
            angle%=360; if(angle>180)angle-=360; if(angle< -180)angle+=360;
            return (float)Math.Round(angle,1);
        }

        public CollageLayout Layout()
        {
            var layout=new CollageLayout();
            RectangleF bounds=RectangleF.Empty;
            if(Free) {
                if(!Trim)bounds=Paper;
                foreach(var p in Pieces) {
                    float w=p.Image.Width*p.Scale,h=p.Image.Height*p.Scale;
                    var block=new CollageBlock(p.Image,p.X,p.Y,w,h,p.Angle,p.BorderWidth*p.Scale,p.BorderColor);
                    layout.Blocks.Add(block);
                    bounds=bounds.IsEmpty ? block.Bounds : RectangleF.Union(bounds,block.Bounds);
                }
            }
            else {
                // Align the outer edges without cropping or painting over a source pixel.
                // Use the largest framed cross-axis dimension. Only the final output
                // budget, after cropping, is allowed to scale down the whole sheet.
                int across=0;
                foreach(var p in Pieces) {
                    int edge=Horizontal?p.Image.Height:p.Image.Width;
                    across=Math.Max(across,edge+2*p.BorderWidth);
                }
                double offset=0;
                foreach(var p in Pieces) {
                    int border=p.BorderWidth;
                    double length=Horizontal?p.Image.Width:p.Image.Height;
                    int edge=Horizontal?p.Image.Height:p.Image.Width;
                    if(EqualSize) {
                        int inside=across-2*border;
                        length=Math.Max(1,Math.Round(length*inside/edge));
                        edge=inside;
                    }
                    // Panoramas and very narrow screenshots can need more than
                    // Int32.MaxValue logical pixels before output limits are applied.
                    float a=(float)(offset+border+length/2), b=(across-edge)/2+edge/2f;
                    layout.Blocks.Add(Horizontal?
                        new CollageBlock(p.Image,a,b,(float)length,edge,0,border,p.BorderColor):
                        new CollageBlock(p.Image,b,a,edge,(float)length,0,border,p.BorderColor));
                    offset+=length+2*border+Gap;
                }
                float extent=(float)(offset-Gap);
                bounds=new RectangleF(0,0,Horizontal?extent:across,Horizontal?across:extent);
            }
            layout.SetBounds(bounds,Crop,HighDetail);
            return layout;
        }
    }

    internal sealed class CollageBlock
    {
        public readonly CollageSource Source;
        public readonly float X,Y,Width,Height,Angle,Border;
        public readonly Color BorderColor;
        public float OuterWidth { get { return Width+2*Border; } }
        public float OuterHeight { get { return Height+2*Border; } }
        readonly float cos,sin;
        public CollageBlock(CollageSource image,float x,float y,float width,float height,float angle,
                            float border=0,Color borderColor=default(Color)) {
            Border=border; BorderColor=borderColor;
            Source=image; X=x; Y=y; Width=width; Height=height; Angle=angle;
            double radians=angle*Math.PI/180;
            cos=(float)Math.Round(Math.Cos(radians),8);
            sin=(float)Math.Round(Math.Sin(radians),8);
        }
        public RectangleF Bounds {
            get {
                float w=Math.Abs(cos)*OuterWidth+Math.Abs(sin)*OuterHeight;
                float h=Math.Abs(cos)*OuterHeight+Math.Abs(sin)*OuterWidth;
                return new RectangleF(X-w/2,Y-h/2,w,h);
            }
        }
        public bool Contains(PointF point) {
            float dx=point.X-X,dy=point.Y-Y;
            return Math.Abs(dx*cos+dy*sin)<=OuterWidth/2 && Math.Abs(dy*cos-dx*sin)<=OuterHeight/2;
        }
        public PointF Map(float x,float y) { return new PointF(X+x*cos-y*sin, Y+x*sin+y*cos); }
        public PointF[] Corners(bool outer=true) {
            float x=(outer?OuterWidth:Width)/2,y=(outer?OuterHeight:Height)/2;
            return new[] {Map(-x,-y),Map(x,-y),Map(x,y),Map(-x,y)};
        }

        // Selection handles, preview and PNG output all use the same transform.
        public void Draw(Graphics g,Image image,ImageAttributes edges,float scale,float dx,float dy,bool export) {
            var q=Corners(false);
            for(int i=0;i<q.Length;i++)q[i]=new PointF(q[i].X*scale+dx,q[i].Y*scale+dy);
            if(Border>0) {
                var outer=Corners();
                for(int i=0;i<outer.Length;i++)outer[i]=new PointF(outer[i].X*scale+dx,outer[i].Y*scale+dy);
                // A hollow ring leaves transparent pixels transparent over lower layers.
                using(var ring=new GraphicsPath(FillMode.Alternate))
                using(var ink=new SolidBrush(BorderColor)) {
                    ring.AddPolygon(outer);ring.AddPolygon(q);
                    var old=g.SmoothingMode;
                    g.SmoothingMode=Angle%90==0 && export?SmoothingMode.None:SmoothingMode.AntiAlias;
                    g.FillPath(ink,ring);
                    g.SmoothingMode=old;
                }
            }
            // At native size, preserve exact pixels and ignore the source file's DPI.
            bool native=export && Math.Abs(Width*scale-image.Width)<.001f &&
                                  Math.Abs(Height*scale-image.Height)<.001f;
            if(export)g.InterpolationMode=native && Angle%90==0?
                InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBicubic;
            if(Angle==0 && native) {
                var dest=new Rectangle((int)Math.Round(q[0].X),(int)Math.Round(q[0].Y),image.Width,image.Height);
                g.DrawImage(image,dest,0,0,image.Width,image.Height,GraphicsUnit.Pixel,edges);
            } else {
                g.DrawImage(image,new []{q[0],q[1],q[3]},new RectangleF(0,0,image.Width,image.Height),
                            GraphicsUnit.Pixel,edges);
            }
        }
    }

    internal sealed class CollageLayout
    {
        public readonly List<CollageBlock> Blocks=new List<CollageBlock>();
        public RectangleF Bounds, Area;
        public Size Output;
        public float Ratio;
        public bool Limited;
        public bool Cropped { get { return Area!=Bounds; } }

        // Compute resolution after cropping, before allocating any output bitmap.
        // Never magnify more than 2x just to compensate for a tiny image on a large sheet.
        public void SetBounds(RectangleF bounds,RectangleF crop=default(RectangleF),bool highDetail=true) {
            Bounds=bounds;
            Area=crop.IsEmpty ? bounds : RectangleF.Intersect(bounds,crop);
            if(Area.Width<=0 || Area.Height<=0)Area=bounds;
            double desired=1;
            if(highDetail) foreach(var b in Blocks) {
                if(!Area.IntersectsWith(b.Bounds))continue;
                double need=Math.Max(b.Source.Width/(double)b.Width,b.Source.Height/(double)b.Height);
                desired=Math.Max(desired,need);
            }
            double limit=Math.Min(60000d/Math.Max(Area.Width,Area.Height),
                Math.Sqrt(64000000d/Area.Width/Area.Height));
            double scale=Math.Min(limit,Math.Min(2,desired));
            Limited=scale+0.0001<desired;
            Ratio=(float)scale;
            int w=Math.Max(1,(int)Math.Ceiling(Area.Width*scale-.0001));
            int h=Math.Max(1,(int)Math.Ceiling(Area.Height*scale-.0001));
            if((long)w*h>64000000 || w>60000 || h>60000) {
                w=Math.Max(1,(int)Math.Floor(Area.Width*scale));
                h=Math.Max(1,(int)Math.Floor(Area.Height*scale));
            }
            Output=new Size(w,h);
        }

        public Bitmap Render(CancellationToken token) {
            token.ThrowIfCancellationRequested();
            Bitmap result=new Bitmap(Output.Width,Output.Height,PixelFormat.Format32bppRgb);
            try {
                using (var g=Graphics.FromImage(result))
                using (var attributes=new ImageAttributes()) {
                    g.Clear(Color.White);
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    foreach(var block in Blocks) {
                        token.ThrowIfCancellationRequested();
                        if(!block.Bounds.IntersectsWith(Area))continue;
                        block.Source.ReadPixels(delegate(Bitmap image){
                            block.Draw(g,image,attributes,Ratio,-Area.X*Ratio,-Area.Y*Ratio,true);
                        });
                    }
                    token.ThrowIfCancellationRequested();
                }
                return result;
            }
            catch { result.Dispose(); throw; }
        }
    }
}
