using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace DefuSnap
{
    internal sealed class TimeWatermark
    {
        internal bool Enabled,Backplate=true,Automatic;
        internal int Detail=3,Style,Pixels=24,Transparency=40;
        internal Color TextColor=Color.White,PlateColor=Color.FromArgb(19,28,43);
        internal const int MinPixels=10,MaxPixels=96;
        internal static readonly string[] Details={"仅年","年月","年月日","年月日时分","年月日时分秒","时分","时分秒"};
        internal static readonly string[] Styles={"中文","点分","短横线","斜线","紧凑数字"};
        static readonly string[,] formats={
            {"yyyy年","yyyy年MM月","yyyy年MM月dd日","yyyy年MM月dd日HH点mm分","yyyy年MM月dd日HH点mm分ss秒","HH点mm分","HH点mm分ss秒"},
            {"yyyy","yyyy.MM","yyyy.MM.dd","yyyy.MM.dd.HH:mm","yyyy.MM.dd.HH:mm:ss","HH:mm","HH:mm:ss"},
            {"yyyy","yyyy-MM","yyyy-MM-dd","yyyy-MM-dd HH:mm","yyyy-MM-dd HH:mm:ss","HH:mm","HH:mm:ss"},
            {"yyyy","yyyy/MM","yyyy/MM/dd","yyyy/MM/dd HH:mm","yyyy/MM/dd HH:mm:ss","HH:mm","HH:mm:ss"},
            {"yyyy","yyyyMM","yyyyMMdd","yyyyMMddHHmm","yyyyMMddHHmmss","HHmm","HHmmss"}
        };
        internal TimeWatermark Copy(){return (TimeWatermark)MemberwiseClone();}
        internal string Format(DateTime time){
            return time.ToString(formats[Style,Detail],CultureInfo.InvariantCulture);
        }
        internal string Encode(){
            return String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5},{6:X6},{7:X6}",
                Enabled?1:0,Detail,Style,Pixels,Backplate?1:0,Transparency,TextColor.ToArgb()&0xffffff,PlateColor.ToArgb()&0xffffff)
                +(Automatic?",auto":"");
        }
        internal static TimeWatermark Parse(string raw){
            if(String.IsNullOrEmpty(raw) || raw.Length>64)return new TimeWatermark();
            var values=raw.Split(',');
            if(values.Length!=8 && !(values.Length==9 && values[8]=="auto"))return new TimeWatermark();
            var fields=new int[8];
            for(int i=0;i<fields.Length;i++){
                var style=i<6?NumberStyles.None:NumberStyles.AllowHexSpecifier;
                if((i>=6 && values[i].Length!=6) || !Int32.TryParse(values[i],style,CultureInfo.InvariantCulture,out fields[i]))
                    return new TimeWatermark();
            }
            if(fields[0]>1 || fields[1]>=Details.Length || fields[2]>=Styles.Length ||
               fields[3]<MinPixels || fields[3]>MaxPixels || fields[4]>1 || fields[5]>100)return new TimeWatermark();
            return new TimeWatermark{
                Enabled=fields[0]==1,Automatic=values.Length==9,Detail=fields[1],Style=fields[2],Pixels=fields[3],Backplate=fields[4]==1,
                Transparency=fields[5],TextColor=Color.FromArgb(255,Color.FromArgb(fields[6])),PlateColor=Color.FromArgb(255,Color.FromArgb(fields[7]))
            };
        }

        internal Rectangle Draw(Graphics g,Rectangle bounds,DateTime time,GraphicsPath shape=null){
            if(!Enabled || bounds.Width<1 || bounds.Height<1)return Rectangle.Empty;
            using(var font=new Font("Microsoft YaHei UI",Pixels,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var family=font.FontFamily)
            using(var format=StringFormat.GenericTypographic)
            using(var text=new GraphicsPath()){
                text.AddString(Format(time),family,(int)font.Style,Pixels,PointF.Empty,format);
                var ink=text.GetBounds();
                var box=Place(bounds,shape,ink.Size);
                if(g==null || box.IsEmpty)return box;
                var saved=g.Save();
                try{
                    g.SetClip(box,CombineMode.Intersect);
                    if(shape!=null)g.SetClip(shape,CombineMode.Intersect);
                    g.CompositingMode=CompositingMode.SourceOver;
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    Paint(g,text,ink,box);
                }finally{g.Restore(saved);}
                return box;
            }
        }
        Rectangle Place(Rectangle bounds,GraphicsPath shape,SizeF ink){
            int width=(int)Math.Ceiling(ink.Width+Pixels*.84f),height=(int)Math.Ceiling(ink.Height+Pixels*.52f);
            int margin=Math.Min(Pixels/2,Math.Min(bounds.Width,bounds.Height)/12);
            if(shape!=null){
                bounds=InsideShape(bounds,shape,width+2*margin,height+2*margin);
                if(bounds.IsEmpty)return Rectangle.Empty;
                margin=Math.Min(margin,Math.Min(bounds.Width,bounds.Height)/12);
            }
            bounds.Inflate(-margin,-margin);
            float scale=Math.Min(1f,Math.Min((float)bounds.Width/width,(float)bounds.Height/height));
            width=Math.Max(1,(int)(width*scale));height=Math.Max(1,(int)(height*scale));
            return new Rectangle(bounds.Right-width,bounds.Bottom-height,width,height);
        }
        // Rasterise only a small occupancy grid, even for a full desktop lasso.
        // For each bottom edge, a histogram of consecutive inside cells gives
        // all maximal rectangles in one pass. Prefer a full-size label, then
        // the position closest to the lower right. The final clip is exact.
        internal static Rectangle InsideShape(Rectangle bounds,GraphicsPath shape,int width,int height){
            if(shape.PointCount==0)return Rectangle.Empty;
            int cols=Math.Min(256,bounds.Width),rows=Math.Min(160,bounds.Height);
            float sx=(float)cols/bounds.Width,sy=(float)rows/bounds.Height;
            var inside=new bool[rows,cols];
            using(var reduced=(GraphicsPath)shape.Clone())
            using(var shrink=new Matrix(sx,0,0,sy,-bounds.X*sx,-bounds.Y*sy)){
                reduced.Transform(shrink);
                using(var region=new Region(reduced))
                using(var identity=new Matrix()){
                    region.Intersect(new Rectangle(0,0,cols,rows));
                    foreach(var r in region.GetRegionScans(identity))
                        for(int y=(int)r.Top;y<r.Bottom;y++)
                            for(int x=(int)r.Left;x<r.Right;x++)inside[y,x]=true;
                }
            }
            var result=Rectangle.Empty;
            double best=0,nearest=double.MaxValue;
            int[] bars=new int[cols+1],stack=new int[cols+1];
            for(int y=0;y<rows;y++){
                int count=0;
                for(int x=0;x<=cols;x++){
                    bars[x]=x<cols && inside[y,x]?bars[x]+1:0;
                    while(count>0 && bars[stack[count-1]]>bars[x]){
                        int h=bars[stack[--count]],left=count==0?0:stack[count-1]+1;
                        int w=x-left;
                        double fit=Math.Min(1,Math.Min(w/(sx*width),h/(sy*height)));
                        double distance=(cols-x)*(cols-x)+(rows-1-y)*(rows-1-y);
                        if(fit<best || (fit==best && distance>=nearest))continue;
                        best=fit;nearest=distance;
                        // Round both edges the same way. Inset rounding could
                        // collapse a single-row fit on a very narrow selection.
                        result=Rectangle.FromLTRB(bounds.Left+(int)Math.Round(left/sx),bounds.Top+(int)Math.Round((y+1-h)/sy),
                            bounds.Left+(int)Math.Round(x/sx),bounds.Top+(int)Math.Round((y+1)/sy));
                    }
                    stack[count++]=x;
                }
            }
            return result.Width>0 && result.Height>0?result:Rectangle.Empty;
        }
        void Paint(Graphics g,GraphicsPath text,RectangleF ink,Rectangle box){
            float scale=Math.Min(1f,Math.Min(box.Width/(ink.Width+Pixels*.84f),box.Height/(ink.Height+Pixels*.52f)));
            using(var transform=new Matrix(scale,0,0,scale,
                box.Left+(box.Width-ink.Width*scale)/2-ink.Left*scale,
                box.Top+(box.Height-ink.Height*scale)/2-ink.Top*scale))text.Transform(transform);
            if(Backplate && Transparency<100){
                using(var path=new GraphicsPath())
                using(var brush=new SolidBrush(Color.FromArgb(((100-Transparency)*255+50)/100,PlateColor))){
                    float d=box.Height*.37f;
                    path.AddArc(box.Left,box.Top,d,d,180,90);
                    path.AddArc(box.Right-d,box.Top,d,d,270,90);
                    path.AddArc(box.Right-d,box.Bottom-d,d,d,0,90);
                    path.AddArc(box.Left,box.Bottom-d,d,d,90,90);
                    path.CloseFigure();
                    g.FillPath(brush,path);
                }
            }
            var border=TextColor.R*299+TextColor.G*587+TextColor.B*114>=140000?Color.Black:Color.White;
            using(var stroke=new Pen(Color.FromArgb(172,border),Math.Max(.8f,Pixels*scale*.078f)))
            using(var brush=new SolidBrush(TextColor)){
                stroke.LineJoin=LineJoin.Round;
                g.DrawPath(stroke,text);
                g.FillPath(brush,text);
            }
        }
    }
}
