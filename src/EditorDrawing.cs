using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        int stroke=4,lensZoom=1,lensShape=1;
        int numberNext=1,numberSize=42,numberFormat;
        static readonly string[] numberStyles={"实心圆","圆圈","(1)","a b c","A B C","1 2 3"};
        static readonly float[] lensLevels={1.5f,2,3,4,6,8};
        readonly List<Point> bends=new List<Point>();
        Color preferredInk,preferredText,preferredFill,preferredOutline;
        int preferredStroke;
        string sampleTool;
        bool PickingColor { get{return sampleTool!=null;} }
        bool ExtraHover { get{return PickingColor || mode==Mode.Eraser || (mode==Mode.Number && MarkSelected) || bends.Count>0;} }
        bool MarkSelected { get{return active>=0 && decals[active].IsMark;} }

        static string DrawingFile(){
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefuSnap","drawing.ini");
        }
        void LoadDrawingStyle()
        {
            preferredInk=ink;preferredText=textLook.Color;preferredStroke=stroke;
            preferredFill=textLook.Fill;preferredOutline=textLook.Outline;
            numberSize=Math.Max(32,U(42));
            try{
                if(!File.Exists(DrawingFile()))return;
                string[] values=File.ReadAllLines(DrawingFile());
                if(values.Length<5)return;
                int[] styleData=new int[5];
                for(int i=0;i<5;i++)if(!int.TryParse(values[i],out styleData[i]))return;
                stroke=preferredStroke=Bound(styleData[0],1,32);
                ink=preferredInk=Color.FromArgb(styleData[1]);
                textLook.Color=preferredText=Color.FromArgb(styleData[2]);
                textLook.Fill=preferredFill=Color.FromArgb(styleData[3]);
                textLook.Outline=preferredOutline=Color.FromArgb(styleData[4]);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        void StoreDrawingStyle()
        {
            try{
                var name=DrawingFile();
                Directory.CreateDirectory(Path.GetDirectoryName(name));
                File.WriteAllLines(name+".new",new[]{
                    preferredStroke.ToString(),preferredInk.ToArgb().ToString(),preferredText.ToArgb().ToString(),
                    preferredFill.ToArgb().ToString(),preferredOutline.ToArgb().ToString()});
                if(File.Exists(name))File.Replace(name+".new",name,null);
                else File.Move(name+".new",name);
            }catch(IOException){AppLog.Write("保存标注偏好失败");}catch(UnauthorizedAccessException){AppLog.Write("无法写入标注偏好");}
        }
        void BeginSample(string kind)
        {
            sampleTool=kind;tipTimer.Stop();tip=null;Invalidate();RefreshHover();
        }
        Color SampleColor(Point p)
        {
            Point a=Local(p);
            if(!whole.Contains(a) || !canvas.Contains(p))return Color.Empty;
            var original=source.GetPixel(a.X,a.Y);
            if(decals.Count==0 || !selection.Contains(a))return Color.FromArgb(255,original);
            using(var pixel=new Bitmap(1,1)){
                using(var g=Graphics.FromImage(pixel)){
                    g.Clear(original);g.TranslateTransform(-a.X,-a.Y);
                    foreach(var item in decals)if(PlacedBounds(item).Contains(a))RenderLayer(g,item);
                }
                return Color.FromArgb(255,pixel.GetPixel(0,0));
            }
        }
        void PreviewSample(Graphics g)
        {
            Color c=SampleColor(mouse);
            string hex=c.IsEmpty?"图像以外":String.Format("#{0:X2}{1:X2}{2:X2}",c.R,c.G,c.B);
            int w=U(196),h=U(66),x=mouse.X+U(24),y=mouse.Y+U(24);
            if(x+w>monitor.Right)x=mouse.X-w-U(18);
            if(y+h>monitor.Bottom)y=mouse.Y-h-U(18);
            x=Bound(x,monitor.X,monitor.Right-w);y=Bound(y,monitor.Y,monitor.Bottom-h);
            FillRound(g,new Rectangle(x,y,w,h),U(9),dark);
            FillRound(g,new Rectangle(x+U(10),y+U(10),U(46),U(46)),U(6),Color.White);
            FillRound(g,new Rectangle(x+U(12),y+U(12),U(42),U(42)),U(5),c);
            Label(g,hex,new Rectangle(x+U(62),y+U(6),U(126),U(27)),Color.White,16,true);
            Label(g,"点击取色 · Esc 取消",new Rectangle(x+U(60),y+U(32),U(130),U(26)),Color.White,12);
        }
        void ApplySample(string key,Color color)
        {
            if(key.StartsWith("txt")){
                TextLook next=textLook;
                if(key=="txtInk")next.Color=preferredText=color;
                if(key=="txtFill")next.Fill=preferredFill=color;
                if(key=="txtOutline")next.Outline=preferredOutline=color;
                SetLook(next);
            }else{
                ink=preferredInk=color;
                if(MarkSelected) {
                    Decal d=decals[active];d.Tint=ink;ModifyMark(d);
                }
            }
            StoreDrawingStyle();LayoutTools();RefreshHover();Invalidate();
        }
        void LoadMarkStyle(Decal d)
        {
            ink=d.Tint;
            if(d.Kind==Mode.Mask){style=d.Style;shape=d.Shape;diameter=Math.Max(0,Array.IndexOf(brushes,d.Line));}
            else if(d.Kind==Mode.Number){numberSize=Bound((int)Math.Round(d.Size),14,240);numberFormat=d.Style;}
            else if(d.Kind==Mode.Lens){lensShape=d.Shape;lensZoom=d.Value;stroke=d.Line;}
            else stroke=d.Line;
        }
        void ModifyMark(Decal d)
        {
            if(!MarkSelected || decals[active].Equals(d))return;
            List<Decal> previous=Snapshot();
            decals[active]=d;
            Remember(new Change{Overlay=previous});
        }
        bool ExtraPointerDown(MouseEventArgs e)
        {
            if(drag!=Drag.None || input!=null)return false;
            if(PickingColor){
                string tool=sampleTool;
                if(e.Button==MouseButtons.Right){sampleTool=null;Invalidate();RefreshHover();return true;}
                Color col=SampleColor(mouse);
                if(!col.IsEmpty && e.Button==MouseButtons.Left){sampleTool=null;ApplySample(tool,col);}
                return true;
            }
            if(e.Button==MouseButtons.Right && bends.Count>0){CommitPolyline();LayoutTools();Invalidate();return true;}
            if(e.Button==MouseButtons.Left && mode==Mode.Number && MarkSelected && canvas.Contains(mouse) && !OverTool(mouse)){
                for(int i=0;i<2;i++)if(StepBox(decals[active],i).Contains(mouse)){
                    StepNumber(i==0?1:-1);return true;
                }
            }
            return false;
        }
        bool ExtraMarkDown(MouseEventArgs e)
        {
            if(mode==Mode.Number){
                Decal d=NewVector(new[]{start});
                d=ClampDecal(d);
                var prev=Snapshot();decals.Add(d);active=decals.Count-1;
                Remember(new Change{Overlay=prev});
                numberNext=Bound(numberNext+1,1,9999);
                AppLog.Write("添加序号");LayoutTools();Invalidate();return true;
            }
            if(mode==Mode.Polyline){
                active=-1;
                if(bends.Count==0 || bends[bends.Count-1]!=start)bends.Add(start);
                if(e.Clicks>=2)CommitPolyline();
                LayoutTools();Invalidate();return true;
            }
            return false;
        }
        bool ExtraShortcut(Keys key)
        {
            if(PickingColor){
                if(key==Keys.Escape){sampleTool=null;RefreshHover();Invalidate();}
                return true;
            }
            if(selection.IsEmpty)return false;
            if(bends.Count>0){
                if(key==Keys.Escape)bends.Clear();
                else if(key==Keys.Enter)CommitPolyline();
                else if(key==Keys.Back || key==(Keys.Control|Keys.Z))bends.RemoveAt(bends.Count-1);
                else return false;
                LayoutTools();Invalidate();return true;
            }
            if(key==Keys.J)Choose(Mode.Number);
            else if(key==Keys.X)Choose(Mode.Eraser);
            else if(key==Keys.B)Choose(Mode.Polyline);
            else if(key==Keys.G)Choose(Mode.Lens);
            else return false;
            return true;
        }
        void CommitPolyline()
        {
            if(bends.Count>=2 && mode==Mode.Polyline)CommitVector(bends.ToArray());
            bends.Clear();
        }
        void PaintBends(Graphics g)
        {
            var pts=new List<Point>(bends);
            if(!OverTool(mouse))pts.Add(Clamp(Local(mouse),selection));
            if(pts.Count>1)RenderLayer(g,NewVector(pts.ToArray()));
            float radius=Math.Max(3,U(4))/scale;
            foreach(var pt in bends){
                g.FillEllipse(Brushes.White,pt.X-radius,pt.Y-radius,2*radius,2*radius);
                using(var p=new Pen(ink,Math.Max(1,U(2))/scale))g.DrawEllipse(p,pt.X-radius,pt.Y-radius,2*radius,2*radius);
            }
        }
        static string SequenceText(int n,int format)
        {
            if(format==2)return "("+n+")";
            if(format==3 || format==4){
                string label="";
                for(int value=n;value>0;value/=26){value--;label=(char)((format==3?'a':'A')+value%26)+label;}
                return label;
            }
            return n.ToString();
        }
        static void PaintNumber(Graphics g,Decal d)
        {
            float r=d.Size*.5f;
            Color color=d.Tint;
            string value=SequenceText(d.Value,d.Style);
            if(d.Style==0) {
                using(var b=new SolidBrush(color))g.FillEllipse(b,-r,-r,d.Size,d.Size);
                color=(color.R*299+color.G*587+color.B*114)>163000 ? dark:Color.White;
            }else if(d.Style==1){
                float w=Math.Max(1,d.Size*.055f);
                using(var p=new Pen(color,w))g.DrawEllipse(p,-r+w/2,-r+w/2,d.Size-w,d.Size-w);
            }
            using(var b=new SolidBrush(color))
            using(var font=new Font("Segoe UI",d.Size*(value.Length>2?1.22f/value.Length:.66f),FontStyle.Bold,GraphicsUnit.Pixel))
            using(var fmt=new StringFormat(StringFormat.GenericTypographic){Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.DrawString(value,font,b,new PointF(0,-d.Size*.025f),fmt);
            }
        }
        Rectangle StepBox(Decal d,int i)
        {
            var c=DecalCenter(d);
            int side=U(22), x=(int)Math.Round(c.X-d.Width*scale*.5f)-U(34);
            if(x<0)x=(int)(c.X+d.Width*scale*.5f)+U(11);
            return new Rectangle(x,(int)c.Y+(i==0?-side-U(2):U(2)),side,side);
        }
        void PaintNumberSteps(Graphics g,Decal d)
        {
            for(int i=0;i<2;i++){
                var bounds=StepBox(d,i);
                FillRound(g,bounds,U(4),bounds.Contains(mouse)?sea:accent);
                Label(g,i==0?"+":"−",bounds,Color.White,16,true);
            }
        }
        void StepNumber(int delta)
        {
            if(MarkSelected){
                var d=decals[active];d.Value=Bound(d.Value+delta,1,9999);
                ModifyMark(d);numberNext=Bound(d.Value+1,1,9999);
            }else numberNext=Bound(numberNext+delta,1,9999);
            LayoutTools();Invalidate();
        }
    }
}
