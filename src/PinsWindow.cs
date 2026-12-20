using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DefuSnap
{
    // The image rectangle is in physical desktop pixels. The border is outside
    // this rectangle and the transient toolbar uses a separate layered window.
    internal sealed class PinWindow : PinGlass
    {
        PinnedPage page;
        Bitmap view;
        PinTools tools;
        readonly Timer dropView=new Timer {Interval=4000};
        readonly Timer dismiss=new Timer {Interval=90};
        readonly int pad;
        Point anchor;
        Rectangle image, origin;
        bool pressed, moving, exporting, dirty=true;
        int gx,gy,leave;
        long lastZoom;
        internal Rectangle ImageBounds {get{return image;}}
        internal float ScaleFactor {get{return page.Size.Width>=page.Size.Height ? image.Width/(float)page.Size.Width : image.Height/(float)page.Size.Height;}}

        public PinWindow(PinShelf shelf, PinnedPage item, Rectangle? at, int index, int count) : base(shelf)
        {
            page=item;pad=P(7);
            image=at.HasValue && at.Value.Width>0 && at.Value.Height>0
                ? at.Value : Place(page.Size, Screen.FromPoint(Cursor.Position).WorkingArea, index, count, pad);
            if (!SystemInformation.VirtualScreen.IntersectsWith(image))
                image=Place(page.Size, Screen.PrimaryScreen.WorkingArea, index, count, pad);
            // UpdateLayeredWindow has its own painted surface. Keep a decoded
            // copy only during a burst of resizing. The lossless source stays.
            dropView.Tick+=delegate{
                dropView.Stop();
                if(view!=null){view.Dispose();view=null;}
            };
            dismiss.Tick+=delegate{
                if (pressed || (tools!=null && tools.Visible && tools.Bounds.Contains(Cursor.Position))
                        || Bounds.Contains(Cursor.Position)) leave=0;
                else if(++leave>=3) HideTools();
            };
        }

        internal static Rectangle Place(Size pixels,Rectangle area,int index,int count,int gap)
        {
            // A batch from history starts in a grid. Keep its total rendered
            // pixel count bounded even for many large imported screenshots.
            int cols=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(count*area.Width/(double)area.Height)));
            cols=Math.Min(cols,count);
            int rows=(count+cols-1)/cols;
            int cellWidth=area.Width/cols,cellHeight=area.Height/rows;
            int row=index/cols,column=index%cols;
            int width=Math.Max(1,cellWidth-4*gap);
            int height=Math.Max(1,cellHeight-(count==1?11:4)*gap);
            var size = pixels.Width<=width && pixels.Height<=height ? pixels
                : PinnedPage.Fit(pixels,new Size(width,height));
            int used=Math.Min(count-row*cols,cols);
            return new Rectangle(area.Left+(area.Width-used*cellWidth)/2+column*cellWidth+(cellWidth-size.Width)/2,
                area.Top+row*cellHeight+(cellHeight-size.Height)/2,size.Width,size.Height);
        }
        public void UpdatePage(PinnedPage updated)
        {
            if(page.Size!=updated.Size){
                var prev=image;
                float factor=ScaleFactor;
                page=updated;
                image=ResizeAt(prev.Location,0,0,factor);
            }else page=updated;
            if(view!=null){view.Dispose();view=null;}
            dirty=true;
        }

        internal void ShowIfNeeded()
        {
            if(!Visible || dirty)Draw();
        }
        internal void FreezeInput()
        {
            pressed=false;
            if(Capture)Capture=false;
            HideTools();
        }
        internal void HideTools()
        {
            if(IsDisposed)return;
            dismiss.Stop();
            if(tools!=null && tools.Visible)tools.Hide();
        }
        void ShowTools()
        {
            if(!Visible || pressed || Shelf.Capturing || !Shelf.Active)return;
            if(tools==null)tools=new PinTools(Shelf,this){Owner=this};
            leave=0;
            dismiss.Start();
            if(!tools.Visible)tools.Open();
        }
        public void Draw()
        {
            if (!Shelf.Active || IsDisposed || Shelf.Capturing) return;
            if (view == null || (view.Size != page.Size && (view.Width < image.Width || view.Height < image.Height))) {
                var resized = page.Read(new Size((int)(image.Width*1.4f)+1,(int)(image.Height*1.4f)+1));
                if (view!=null) view.Dispose();
                view=resized;
            }
            using(var b=Render(view,image.Size,pad,S)){
                Display(b,new Point(image.X-pad,image.Y-pad));
                dirty=false;
            }
            dropView.Stop();
            if((long)view.Width*view.Height>=128*1024)dropView.Start();
            if(tools!=null && tools.Visible)tools.Open();
        }
        internal static Bitmap Render(Bitmap pixels,Size size,int pad,float scale)
        {
            var result=new Bitmap(size.Width+2*pad,size.Height+2*pad,PixelFormat.Format32bppPArgb);
            try{
                using(var g=Graphics.FromImage(result)){
                    var frame=new Rectangle(pad,pad,size.Width,size.Height);
                    for(int i=pad-1;i>=1;--i)
                    using(var p=new Pen(Color.FromArgb(i==1?120:Math.Max(6,60-60*i/pad),17,36,57)))
                        g.DrawRectangle(p,pad-i,pad-i,size.Width+i*2-1,size.Height+i*2-1);
                    // Transparent pixels must also respond to drag/resize.
                    using(var hit=new SolidBrush(Color.FromArgb(1,255,255,255)))g.FillRectangle(hit,frame);
                    if(size==pixels.Size)g.DrawImageUnscaled(pixels,pad,pad);
                    else{
                        g.PixelOffsetMode=PixelOffsetMode.Half;
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        using(var attr=new ImageAttributes()){
                            attr.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(pixels,frame,0,0,pixels.Width,pixels.Height,GraphicsUnit.Pixel,attr);
                        }
                    }
                    // Four corner grips sit entirely outside the captured pixels.
                    if(Math.Min(size.Width,size.Height)>=12*scale){
                        int len=(int)(8*scale);
                        using(var pen=new Pen(SnapUi.Accent,Math.Max(2,2*scale))){
                            foreach(int x in new int[]{-1,1})
                            foreach(int y in new int[]{-1,1}){
                                int left=x<0 ? pad-1-(int)scale : frame.Right+(int)scale;
                                int top=y<0 ? pad-1-(int)scale : frame.Bottom+(int)scale;
                                g.DrawLines(pen,new Point[]{new Point(left-x*len,top),new Point(left,top),new Point(left,top-y*len)});
                            }
                        }
                    }
                }
                return result;
            }catch{result.Dispose();throw;}
        }
        // Keep one side of the image on screen while moving between monitors.
        static Rectangle Reachable(Rectangle rect,Rectangle screen,int margin)
        {
            int dx=Math.Min(margin,rect.Width),dy=Math.Min(margin,rect.Height);
            rect.X=Math.Max(screen.Left+dx-rect.Width,Math.Min(rect.X,screen.Right-dx));
            rect.Y=Math.Max(screen.Top+dy-rect.Height,Math.Min(rect.Y,screen.Bottom-dy));
            return rect;
        }
        Rectangle ResizeAt(Point pivot,float fx,float fy,float factor)
        {
            var screen=SystemInformation.VirtualScreen;
            // A very long canvas must still be pinnable without creating a
            // desktop-sized native buffer for every source pixel.
            float min=Math.Min(1,P(38)/(float)Math.Max(page.Size.Width,page.Size.Height));
            float max=Math.Min(16,Math.Min(screen.Width/(float)page.Size.Width,screen.Height/(float)page.Size.Height));
            factor=Math.Max(.000001f,Math.Min(max,Math.Max(min,factor)));
            int w=Math.Max(1,(int)Math.Round(factor*page.Size.Width));
            int h=Math.Max(1,(int)Math.Round(factor*page.Size.Height));
            var target=new Rectangle(pivot.X-(int)Math.Round(fx*w),pivot.Y-(int)Math.Round(fy*h),w,h);
            return Reachable(target,screen,P(32));
        }
        internal void ResetSize()
        {
            var area=Screen.FromRectangle(image).Bounds;
            AppLog.Write("钉图 · 恢复原始大小");
            var pivot=new Point(image.Left+image.Width/2,image.Top+image.Height/2);
            image=ResizeAt(pivot,.5f,.5f,1);
            if(image.Width<=area.Width && image.Height<=area.Height)
                image.Location=QuickBall.Constrain(image.Location,image.Size,area);
            Draw();
        }
        void Hit(Point cursor,out int x,out int y)
        {
            int dx=Math.Min(P(6),image.Width/4),dy=Math.Min(P(6),image.Height/4);
            x=cursor.X<image.Left+dx ? -1 : cursor.X>=image.Right-dx ? 1 : 0;
            y=cursor.Y<image.Top+dy ? -1 : cursor.Y>=image.Bottom-dy ? 1 : 0;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(Shelf.Capturing)return;
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Right){HideTools();Shelf.Menu(page,this,e.Location);return;}
            if(e.Button!=MouseButtons.Left)return;
            HideTools();
            if(e.Clicks==2){Shelf.Edit(page);return;}
            BringToFront();
            anchor=PointToScreen(e.Location); origin=image;
            Hit(anchor,out gx,out gy);
            exporting=(ModifierKeys&Keys.Control)!=0;
            pressed=true; moving=false; Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseMove(e);
            Point current=PointToScreen(e.Location);
            if (!pressed){
                int x,y; Hit(current,out x,out y);
                Cursor=x==0&&y==0 ? Cursors.SizeAll :
                    y==0 ? Cursors.SizeWE : x==0 ? Cursors.SizeNS :
                    x==y ? Cursors.SizeNWSE : Cursors.SizeNESW;
                ShowTools();return;
            }
            if(!moving && !Moved(anchor,current))return;
            moving=true;
            if(exporting) {
                pressed=false; Capture=false; Shelf.Drag(page,this);return;
            }
            int dx=current.X-anchor.X,dy=current.Y-anchor.Y;
            if(gx==0 && gy==0){
                Rectangle rect=origin;rect.Offset(dx,dy);
                image=Reachable(rect,Screen.FromPoint(current).Bounds,P(26));
                Location=new Point(image.X-pad,image.Y-pad);return;
            }
            var resized=DragSize(dx,dy);
            if(image!=resized){image=resized;Draw();}
        }
        Rectangle DragSize(int dx,int dy)
        {
            float x=(1-gx)*.5f,y=(1-gy)*.5f;
            var fixedCorner=new Point(origin.Left+(int)Math.Round(x*origin.Width),
                origin.Top+(int)Math.Round(y*origin.Height));
            float a=gx==0 ? 0 : page.Size.Width, b=gy==0 ? 0 : page.Size.Height;
            float factor=((origin.Width+gx*dx)*a+(origin.Height+gy*dy)*b)/(a*a+b*b);
            return ResizeAt(fixedCorner,x,y,factor);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) pressed=false;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (Shelf.Capturing || e.Button!=MouseButtons.Left || !pressed)return;
            pressed=false;Capture=false;
            if(moving)AppLog.Write(gx==0 && gy==0?"钉图 · 移动":"钉图 · 拖动缩放");
            ShowTools();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseWheel(e);
            if(e.Delta==0 || pressed)return;
            var at=PointToScreen(e.Location);
            long now=DateTime.UtcNow.Ticks;
            if(now-lastZoom>TimeSpan.TicksPerSecond){AppLog.Write("钉图 · 滚轮缩放");lastZoom=now;}
            float scale=ScaleFactor;
            scale*=(float)Math.Pow(1.12,e.Delta/120.0);
            image=ResizeAt(at,(at.X-image.Left)/(float)image.Width,(at.Y-image.Top)/(float)image.Height,scale);
            Draw();ShowTools();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){
                dropView.Dispose();
                dismiss.Dispose();
                if(tools!=null){tools.Dispose();tools=null;}
                if(view!=null){view.Dispose();view=null;}
            }
            base.Dispose(disposing);
        }

        // The compact toolbar never changes the bounds or scale of the image.
        sealed class PinTools : PinGlass
        {
            readonly PinWindow pin;
            int hover=-1,press=-1;
            string response;
            int statusIndex=-1;
            readonly Timer reset=new Timer{Interval=1150};
            public PinTools(PinShelf shelf,PinWindow parent):base(shelf)
            {
                pin=parent;Cursor=Cursors.Hand;
                reset.Tick+=delegate{reset.Stop();response=null;if(Visible)Open();};
            }
            float W {get{return Shelf.RackEnabled ? 332 : 235;}}
            RectangleF Box(int i)
            {
                if(i==0)return Rect(7,7,56,28);
                if(i==4)return Rect(201,7,97,28);
                if(i==5)return Rect(W-34,7,27,28);
                return Rect(64+45*(i-1),7,44,28);
            }
            int Hit(Point p)
            {
                for(int i=0;i<6;i++){
                    if(i==4&&!Shelf.RackEnabled)continue;
                    if(Box(i).Contains(Local(p)))return i;
                }
                return -1;
            }
            public void Open()
            {
                if(IsDisposed || Shelf.Capturing || !pin.Visible || !Shelf.Active)return;
                using(var bitmap=Canvas(W,44)){
                    using(var g=BeginPaint(bitmap)){
                        var area=Rect(4,4,W-8,34);
                        Shadow(g,area,10); Pill(g,area,10,Color.White,SnapUi.Line);
                        var labels=new[]{"","编辑","复制","另存","挂到晾衣架",""};
                        for(int i=0;i<labels.Length;i++){
                            if(i==4&&!Shelf.RackEnabled)continue;
                            var r=Box(i);
                            bool hot=i==hover;
                            if(hot)Pill(g,r,7,i==5?SnapUi.Danger:SnapUi.Mint,Color.Empty);
                            if(i==5)XMark(g,r.Left+13.5f,r.Top+14,hot?Color.White:SnapUi.Muted);
                            else if(i==0)TextAt(g,r,Math.Round(pin.ScaleFactor*100)+"%",NumberFont,SnapUi.Dark);
                            else TextAt(g,r,i==statusIndex&&response!=null?response:labels[i],LabelFont,hot?SnapUi.Dark:SnapUi.Ink);
                        }
                    }
                    var picture=pin.image;
                    var screen=Screen.FromRectangle(picture).WorkingArea;
                    int x=Math.Max(screen.Left,Math.Min(screen.Right-bitmap.Width,picture.Right-bitmap.Width));
                    int y=picture.Bottom+P(3);
                    if(y+bitmap.Height>screen.Bottom)y=picture.Top-P(3)-bitmap.Height;
                    if(y<screen.Top)y=screen.Bottom-bitmap.Height-P(5);
                    Display(bitmap,new Point(x,y));
                }
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int next=Hit(e.Location);
                if(hover!=next){hover=next;Open();}
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);hover=-1;if(Visible)Open();
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if(Shelf.Capturing)return;
                if(e.Button==MouseButtons.Left){press=Hit(e.Location);Capture=true;}
                else if(e.Button==MouseButtons.Right)Shelf.Menu(pin.page,this,e.Location);
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                int item=press;press=-1;Capture=false;
                if(Shelf.Capturing || e.Button!=MouseButtons.Left || item<0 || item!=Hit(e.Location))return;
                switch(item){
                    case 0: pin.ResetSize();break;
                    case 1: pin.HideTools();Shelf.Edit(pin.page);return;
                    case 2: if(Shelf.Copy(pin.page))response="已复制";break;
                    case 3: if(Shelf.Save(pin.page,pin))response="已存";break;
                    case 4: Shelf.Toggle(pin.page);return;
                    case 5: Shelf.Remove(pin.page);return;
                }
                if(!IsDisposed && response!=null){statusIndex=item;reset.Stop();reset.Start();Open();}
            }
            protected override void Dispose(bool disposing){
                if(disposing)reset.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
