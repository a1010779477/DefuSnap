using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class CollagePreview : Control
    {
        readonly SnapUi u;
        TextureBrush dots;
        readonly Action before, changed;
        readonly Action<int> select;
        enum Drag { None, Move, Scale, Rotate, Crop }
        public event Action CropChanged;
        internal event Action EditRequested;
        public bool Cropping { get; private set; }
        RectangleF cropBox;
        RectangleF VisibleArea { get { return Cropping?layout.Bounds:layout.Area; } }
        Drag drag;
        PointF origin;
        Point start;
        CollageSheet.Piece initial;
        bool moved;
        float zoom=1,offsetX,offsetY;
        CollageSheet sheet;
        CollageLayout layout;
        readonly PreviewTrace trace;
        int hotBlock=-1;
        Drag hotHandle;

        public CollagePreview(SnapUi ui, Action save, Action refresh, Action<int> choose)
        {
            trace=new PreviewTrace(this,"拼图预览");
            u=ui; before=save; changed=refresh; select=choose;
            DoubleBuffered=true; ResizeRedraw=true;
            BackColor=SnapUi.Background;
            AccessibleName="拼图预览";
        }
        protected override void OnBackColorChanged(EventArgs e) {
            base.OnBackColorChanged(e);
            if(u==null || Disposing || IsDisposed)return;
            int step=Math.Max(9,u.P(17)),dot=Math.Max(1,u.P(1));
            using(var tile=new Bitmap(step,step)) {
                using(var g=Graphics.FromImage(tile))
                using(var pen=new SolidBrush(AppTheme.Pick(Color.FromArgb(182,200,223),SnapUi.Line))) {
                    g.Clear(AppTheme.Pick(Color.FromArgb(238,243,250),SnapUi.Background));
                    g.FillRectangle(pen,step/2,step/2,dot,dot);
                }
                if(dots!=null)dots.Dispose();
                dots=new TextureBrush(tile,WrapMode.Tile);
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing && dots!=null)dots.Dispose();
            base.Dispose(disposing);
        }

        public void ShowLayout(CollageSheet value,CollageLayout frame) {
            sheet=value; layout=frame;
            hotBlock=-1;hotHandle=Drag.None;
            if(frame!=null)trace.Expect();else trace.Cancel();
            Fit(); Invalidate();
        }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Fit(); }

        void Fit() {
            if(layout==null || drag!=Drag.None)return;
            int pad=u.P(sheet.Free?44:20);
            var bounds=VisibleArea;
            zoom=Math.Min(Math.Max(1,Width-2*pad)/bounds.Width,Math.Max(1,Height-2*pad)/bounds.Height);
            offsetX=Width*.5f-(bounds.Left+bounds.Width*.5f)*zoom;
            offsetY=Height*.5f-(bounds.Top+bounds.Height*.5f)*zoom;
        }

        PointF Display(PointF p) { return new PointF(offsetX+p.X*zoom,offsetY+p.Y*zoom); }
        PointF World(Point point) { return new PointF((point.X-offsetX)/zoom,(point.Y-offsetY)/zoom); }
        public void SetCropping(bool value) {
            EndDrag();
            hotBlock=-1;hotHandle=Drag.None;
            Cropping=value;
            cropBox=RectangleF.Empty;
            Cursor=value?Cursors.Cross:Cursors.Default;
            Fit();Invalidate();
            if(CropChanged!=null)CropChanged();
        }
        RectangleF CropFrom(Point end) {
            PointF a=World(start),b=World(end);
            var full=layout.Bounds;
            float x1=(float)Math.Round(Math.Min(a.X,b.X)),y1=(float)Math.Round(Math.Min(a.Y,b.Y));
            float x2=(float)Math.Round(Math.Max(a.X,b.X)),y2=(float)Math.Round(Math.Max(a.Y,b.Y));
            var area=RectangleF.Intersect(full,RectangleF.FromLTRB(x1,y1,x2,y2));
            return area.Width>=1 && area.Height>=1 ? area:RectangleF.Empty;
        }
        void DrawCrop(Graphics g,RectangleF paper) {
            RectangleF box=cropBox.IsEmpty?layout.Area:cropBox;
            var frame=new RectangleF(Display(box.Location),new SizeF(box.Width*zoom,box.Height*zoom));
            using(var shade=new Region(paper))
            using(var brush=new SolidBrush(Color.FromArgb(145,SnapUi.InkTone.Day))) {
                shade.Exclude(frame);g.FillRegion(brush,shade);
            }
            using(var pen=new Pen(SnapUi.Accent,Math.Max(1.5f,u.Scale*2)))
                g.DrawRectangle(pen,frame.X,frame.Y,frame.Width,frame.Height);
            if(cropBox.IsEmpty)return;
            using(var pen=new Pen(Color.FromArgb(150,Color.White),Math.Max(1,u.Scale))) {
                for(int i=1;i<3;i++){
                    float x=frame.X+frame.Width*i/3,y=frame.Y+frame.Height*i/3;
                    g.DrawLine(pen,x,frame.Top,x,frame.Bottom);g.DrawLine(pen,frame.Left,y,frame.Right,y);
                }
            }
            int labelWidth=u.P(156),labelHeight=u.P(25);
            int left=Math.Max(0,Math.Min(Width-labelWidth,(int)frame.X));
            int top=frame.Y>labelHeight+u.P(4)?(int)frame.Y-labelHeight-u.P(4):(int)frame.Y+u.P(4);
            var label=new Rectangle(left,top,labelWidth,labelHeight);
            u.Box(g,label,5,SnapUi.InkTone.Day,Color.Empty);
            u.Text(g,Math.Ceiling(box.Width)+" × "+Math.Ceiling(box.Height)+" px",u.Small,Color.White,label,ContentAlignment.MiddleCenter);
        }
        PointF[] Outline(CollageBlock block) {
            var points=block.Corners();
            for(int i=0;i<points.Length;i++)points[i]=Display(points[i]);
            return points;
        }
        static double Distance(PointF a,PointF b) {
            double dx=a.X-b.X,dy=a.Y-b.Y; return Math.Sqrt(dx*dx+dy*dy);
        }
        static float Direction(PointF center, PointF p) {
            return (float)(Math.Atan2(p.Y-center.Y,p.X-center.X)*180/Math.PI);
        }
        PointF RotateHandle(CollageBlock block) { return Display(block.Map(0,-block.OuterHeight*.5f-u.P(26)/zoom)); }
        Drag HandleAt(Point p) {
            if (sheet.Free) {
                var item=layout.Blocks[sheet.Selected];
                if(Distance(p,RotateHandle(item))<=u.P(13))return Drag.Rotate;
                // Leave the centre available for moving very small tiles at the 5% floor.
                if(Distance(p,Display(new PointF(item.X,item.Y)))<u.P(3))return Drag.None;
                foreach(var pt in Outline(item))if(Distance(pt,p)<=u.P(8))return Drag.Scale;
            }
            return Drag.None;
        }
        int Hit(Point p) {
            PointF at=World(p);
            for(int i=layout.Blocks.Count-1;i>=0;i--)if(layout.Blocks[i].Contains(at))return i;
            return -1;
        }
        void HoverTarget(int index,Drag handle) {
            if(hotBlock==index && hotHandle==handle)return;
            hotBlock=index;hotHandle=handle;Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            HoverTarget(-1,Drag.None);
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(Cropping && e.Button==MouseButtons.Right){SetCropping(false);return;}
            if(layout==null || e.Button!=MouseButtons.Left)return;
            Focus();
            if(Cropping) {
                start=e.Location; cropBox=RectangleF.Empty;
                drag=Drag.Crop; Capture=true;return;
            }
            if(layout.Cropped)return;
            HoverTarget(-1,Drag.None);
            Drag kind=HandleAt(e.Location);
            if(kind==Drag.None){
                int index=Hit(e.Location);
                if(index<0)return;
                select(index);
                if(e.Clicks==2 && EditRequested!=null){EditRequested();return;}
                if(!sheet.Free)return;
                kind=Drag.Move;
            }
            start=e.Location; origin=World(start);
            initial=sheet.Current.Copy();
            drag=kind; moved=false; Capture=true;
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(layout==null)return;
            if(Cropping) {
                if(drag==Drag.Crop){cropBox=CropFrom(e.Location);Invalidate();}
                return;
            }
            if(layout.Cropped){Cursor=Cursors.Default;return;}
            if(drag==Drag.None) {
                var kind=HandleAt(e.Location);
                int target=kind==Drag.None?Hit(e.Location):-1;
                HoverTarget(target==sheet.Selected?-1:target,kind);
                Cursor=kind==Drag.Rotate?Cursors.Hand:kind==Drag.Scale?Cursors.SizeNWSE:
                    target<0?Cursors.Default:sheet.Free?Cursors.SizeAll:Cursors.Hand;
                return;
            }
            if(e.Button!=MouseButtons.Left)return;
            if(!moved) {
                if(Distance(start,e.Location)<Math.Max(1,u.P(2)))return;
                before(); moved=true;
            }
            var item=sheet.Current;
            var now=World(e.Location);
            var center=new PointF(initial.X,initial.Y);
            if(drag==Drag.Move){
                item.X=initial.X+(float)Math.Round(now.X-origin.X);
                item.Y=initial.Y+(float)Math.Round(now.Y-origin.Y);
            }else if(drag==Drag.Scale){
                double factor=Distance(center,now)/Math.Max(.0001,Distance(center,origin));
                item.Scale=CollageSheet.ClampScale(initial.Scale*(float)factor);
            }else{
                float a=initial.Angle+Direction(center,now)-Direction(center,origin);
                if((ModifierKeys&Keys.Shift)!=0)a=(float)Math.Round(a/15)*15;
                item.Angle=CollageSheet.Wrap(a);
            }
            changed();
        }
        public bool Dragging { get { return drag!=Drag.None; } }
        public void EndDrag() {
            if(drag==Drag.None)return;
            drag=Drag.None; Capture=false; initial=null;
            Fit(); Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if(drag==Drag.Crop && e.Button==MouseButtons.Left) {
                RectangleF area=CropFrom(e.Location);
                if(!area.IsEmpty) {
                    before();sheet.Crop=area;SetCropping(false);
                }
                else cropBox=RectangleF.Empty;
            }
            base.OnMouseUp(e);EndDrag();
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture)EndDrag();
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(layout==null || Cropping || layout.Cropped || !sheet.Free || Dragging || e.Delta==0)return;
            int index=Hit(e.Location);
            if(index>=0)select(index);
            before();
            var item=sheet.Current;
            if((ModifierKeys&Keys.Shift)!=0)item.Angle=CollageSheet.Wrap(item.Angle+Math.Sign(e.Delta)*5);
            else item.Scale=CollageSheet.ClampScale(item.Scale*(float)Math.Pow(1.1,Math.Sign(e.Delta)));
            changed();
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            long start=PreviewTrace.Now;
            try{
                PaintLayout(e.Graphics);
                if(layout!=null)trace.Painted(start,Width,Height);
            }catch{trace.Failed(start);throw;}
        }
        void PaintLayout(Graphics g){
            if(layout==null) {
                u.Text(g,"正在准备图片…",u.Normal,SnapUi.Muted,ClientRectangle,ContentAlignment.MiddleCenter);
                return;
            }
            g.FillRectangle(dots,ClientRectangle);
            var paper=VisibleArea;
            PointF top=Display(paper.Location);
            float w=zoom*paper.Width,h=zoom*paper.Height;
            using(var shadow=new SolidBrush(Color.FromArgb(26,SnapUi.InkTone.Day)))
                g.FillRectangle(shadow,top.X+u.P(2),top.Y+u.P(3),w,h);
            g.FillRectangle(Brushes.White,top.X,top.Y,w,h);
            var frame=new RectangleF(top.X,top.Y,w,h);
            if(layout.Cropped && !Cropping)g.SetClip(frame);
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.InterpolationMode=Dragging?InterpolationMode.Bilinear:InterpolationMode.HighQualityBilinear;
            using(var edges=new ImageAttributes()) {
                edges.SetWrapMode(WrapMode.TileFlipXY);
                foreach(var block in layout.Blocks) {
                    if(!paper.IntersectsWith(block.Bounds))continue;
                    if(block.OuterWidth*zoom<.1f || block.OuterHeight*zoom<.1f)continue;
                    block.Draw(g,block.Source.Preview,edges,zoom,offsetX,offsetY,false);
                }
            }
            g.PixelOffsetMode=PixelOffsetMode.Default;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Cropping){DrawCrop(g,frame);return;}
            if(layout.Cropped){g.ResetClip();return;}
            if(!Dragging && hotBlock>=0 && hotBlock<layout.Blocks.Count && hotBlock!=sheet.Selected)
                using(var outlinePen=new Pen(Color.FromArgb(180,SnapUi.Accent),Math.Max(1,u.Scale*1.6f)) {DashStyle=DashStyle.Dash})
                    g.DrawPolygon(outlinePen,Outline(layout.Blocks[hotBlock]));
            var chosen=layout.Blocks[sheet.Selected];
            var outline=Outline(chosen);
            using(var pen=new Pen(SnapUi.Accent,Math.Max(1.4f,u.Scale*1.7f))) {
                // A thin frame should remain visible under the selection highlight.
                if(chosen.Border>0)pen.DashStyle=DashStyle.Dash;
                g.DrawPolygon(pen,outline);
                pen.DashStyle=DashStyle.Solid;
                if(!sheet.Free)return;
                var handle=RotateHandle(chosen);
                g.DrawLine(pen,Display(chosen.Map(0,-chosen.OuterHeight/2)),handle);
                int r=Math.Max(3,u.P(hotHandle==Drag.Scale?5:4));
                foreach(var p in outline) {
                    g.FillEllipse(Brushes.White,p.X-r,p.Y-r,r*2,r*2);
                    g.DrawEllipse(pen,p.X-r,p.Y-r,r*2,r*2);
                }
                r=u.P(10);
                using(var fill=new SolidBrush(hotHandle==Drag.Rotate?SnapUi.Mint:Color.White))
                    g.FillEllipse(fill,handle.X-r,handle.Y-r,r*2,r*2);
                g.DrawEllipse(pen,handle.X-r,handle.Y-r,r*2,r*2);
                float a=r*.49f;
                g.DrawArc(pen,handle.X-a,handle.Y-a,2*a,2*a,15,285);
                g.DrawLines(pen,new[]{new PointF(handle.X+a*.5f,handle.Y-a*1.45f),
                    new PointF(handle.X+a*.77f,handle.Y-a*.65f),new PointF(handle.X,handle.Y-a*.45f)});
            }
        }
    }

    internal sealed class CollageStrip : Control
    {
        readonly SnapUi u;
        internal event Action EditRequested;
        readonly VScrollBar bar=new VScrollBar();
        readonly Action<int> select;
        readonly SnapHover hover;
        int hot=-1;
        CollageSheet sheet;
        int Row { get { return u.P(49); } }
        public CollageStrip(SnapUi ui,Action<int> choose) {
            u=ui; select=choose; DoubleBuffered=true; ResizeRedraw=true; BackColor=SnapUi.Surface;
            hover=new SnapHover(this,false);
            bar.Dock=DockStyle.Right; bar.Visible=false; bar.ValueChanged+=delegate{SetHot(-1);Invalidate();};
            Controls.Add(bar); AccessibleName="图片顺序";
        }
        public void Bind(CollageSheet value) {
            sheet=value;
            EnsureVisible(); Invalidate();
        }
        void EnsureVisible() {
            if(sheet==null || Row==0)return;
            int page=Math.Max(1,Height/Row);
            bar.Maximum=sheet.Pieces.Count-1; bar.LargeChange=page; bar.Visible=page<sheet.Pieces.Count;
            int scroll=bar.Value;
            if(sheet.Selected<scroll)scroll=sheet.Selected;
            if(sheet.Selected>=scroll+page)scroll=sheet.Selected-page+1;
            bar.Value=Math.Max(0,Math.Min(scroll,sheet.Pieces.Count-page));
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); EnsureVisible(); }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(!bar.Visible)return;
            bar.Value=Math.Max(0,Math.Min(bar.Maximum-bar.LargeChange+1,bar.Value-Math.Sign(e.Delta)));
            HoverAt(e.Location);
        }
        void SetHot(int index) {
            if(index==hot)return;
            hot=index;
            Cursor=hot<0?Cursors.Default:Cursors.Hand;
            hover.Reset();hover.Set(hot>=0);Invalidate();
        }
        void HoverAt(Point at) {
            int index=bar.Value+at.Y/Row;
            SetHot(sheet!=null && ClientRectangle.Contains(at) && index<sheet.Pieces.Count?index:-1);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);HoverAt(e.Location);
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);SetHot(-1);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(sheet==null || e.Button!=MouseButtons.Left)return;
            Focus(); int index=bar.Value+e.Y/Row;
            if(index>=0 && index<sheet.Pieces.Count){
                select(index);
                if(e.Clicks==2 && EditRequested!=null)EditRequested();
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if(sheet==null)return;
            Graphics g=e.Graphics;
            int width=Width-(bar.Visible?bar.Width+u.P(3):0);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            int count=sheet.Pieces.Count;
            for(int i=bar.Value,y=0;i<count && y<Height;i++,y+=Row) {
                var source=sheet.Pieces[i].Image;
                bool active=i==sheet.Selected;
                var row=new Rectangle(0,y,width,Row-u.P(3));
                Color fill=active?SnapUi.Mint:SnapUi.Background;
                if(hot==i)fill=SnapUi.Mix(fill,active?AppTheme.Pick(Color.FromArgb(206,229,255),Color.FromArgb(39,76,115)):SnapUi.Hover,hover.Value);
                u.Box(g,row,8,fill,active?SnapUi.Accent:hot==i?SnapUi.Mix(SnapUi.Line,SnapUi.Accent,hover.Value):SnapUi.Line);
                if(active)u.Box(g,new Rectangle(0,y+u.P(11),u.P(4),u.P(24)),2,SnapUi.Primary,Color.Empty);
                u.Text(g,(i+1).ToString("00"),u.Small,active?SnapUi.Dark:SnapUi.Muted,
                       new Rectangle(0,y,u.P(31),row.Height),ContentAlignment.MiddleCenter);
                float ratio=Math.Min(u.P(45)/(float)source.Width,u.P(32)/(float)source.Height);
                float w=Math.Max(1,ratio*source.Width), h=Math.Max(1,ratio*source.Height);
                g.DrawImage(source.Preview,u.P(53)-w/2,y+(row.Height-h)/2,w,h);
                var piece=sheet.Pieces[i];
                if(piece.BorderWidth>0) {
                    // Keep a visible colour sample even when a thin frame is subpixel on screen.
                    u.Box(g,new Rectangle(u.P(65),y+row.Height-u.P(15),u.P(12),u.P(12)),3,piece.BorderColor,SnapUi.Muted);
                }
                u.Text(g,source.Width+" × "+source.Height,u.Small,active?SnapUi.Dark:SnapUi.Ink,
                    new Rectangle(u.P(84),y,width-u.P(89),row.Height));
            }
        }
    }
}
