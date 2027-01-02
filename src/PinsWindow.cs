using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DefuSnap
{
    // The image rectangle is in physical desktop pixels. The border is outside
    // this rectangle and the transient toolbar uses a separate layered window.
    internal sealed partial class PinWindow : PinGlass
    {
        protected override bool AcceptFocus {get{return true;}}
        PinnedPage page;
        Bitmap view;
        LayerSurface opacitySurface;
        PinTools tools;
        readonly Timer dropView=new Timer {Interval=4000};
        readonly Timer dismiss=new Timer {Interval=90};
        int pad {get{return P(7)+Shelf.Border.Padding;}}
        Point anchor;
        Rectangle image, origin;
        bool pressed, moving, exporting, dirty=true, borderless;
        internal bool Borderless {get{return borderless;}}
        internal void ToggleBorderless(){borderless=!borderless;Draw();}
        int gx,gy,leave;
        long lastZoom;
        internal Rectangle ImageBounds {get{return image;}}
        internal float ScaleFactor {get{return page.Size.Width>=page.Size.Height ? image.Width/(float)page.Size.Width : image.Height/(float)page.Size.Height;}}

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool AttachThreadInput(uint idAttach,uint idAttachTo,bool fAttach);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SetFocus(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool BringWindowToTop(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();
        internal void RaiseWithoutFocus(){
            if(Visible && IsHandleCreated)SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x13u);
        }
        internal void FocusPin(){
            if(!Visible || !IsHandleCreated)return;
            IntPtr fg=GetForegroundWindow();
            uint fgPid;
            uint fgTid=fg!=IntPtr.Zero?GetWindowThreadProcessId(fg,out fgPid):0;
            uint curTid=GetCurrentThreadId();
            bool attached=fgTid!=0 && fgTid!=curTid && AttachThreadInput(curTid,fgTid,true);
            try{
                BringWindowToTop(Handle);
                SetForegroundWindow(Handle);
                SetFocus(Handle);
                Activate();
                Focus();
            }finally{
                if(attached)AttachThreadInput(curTid,fgTid,false);
            }
        }

        public PinWindow(PinShelf shelf, PinnedPage item, Rectangle? at, int index, int count,bool stack=false) : base(shelf)
        {
            KeyPreview=true;
            page=item;TopMost=item.OnTop;
            image=at.HasValue && at.Value.Width>0 && at.Value.Height>0
                ? at.Value : Place(page.Size, Screen.FromPoint(Cursor.Position).WorkingArea, index, count, pad);
            if (!SystemInformation.VirtualScreen.IntersectsWith(image))
                image=Place(page.Size, Screen.PrimaryScreen.WorkingArea, index, count, pad);
            if(stack)image=shelf.Landing.OnDesktop(image.Size);
            // UpdateLayeredWindow has its own painted surface. Keep a decoded
            // copy only during a burst of resizing. The lossless source stays.
            dropView.Tick+=delegate{
                dropView.Stop();
                ReleaseOpacitySurface();
                if(view!=null){
                    if(wordMap==null && !IsDisposed && Visible)wordMap=new PinWordMap(view,page.Size);
                    view.Dispose();view=null;
                }
            };
            dismiss.Tick+=delegate{
                ProbeLine();
                if (pressed || picking || copying!=null || (tools!=null && tools.Visible && tools.Bounds.Contains(Cursor.Position))
                        || Bounds.Contains(Cursor.Position)) leave=0;
                else if(++leave>=(HasSelection?8:3)) HideTools();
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
        internal void PlaceDrop(Point at)
        {
            var area=Screen.FromPoint(at).WorkingArea;
            var size=Place(image.Size,area,0,1,pad).Size;
            if(size!=image.Size)dirty=true;
            image=new Rectangle(Math.Max(area.Left,Math.Min(area.Right-size.Width,at.X-size.Width/2)),
                                Math.Max(area.Top,Math.Min(area.Bottom-size.Height,at.Y-size.Height/2)),size.Width,size.Height);
            HideTools();
            if(Visible)Location=new Point(image.X-pad,image.Y-pad);
        }
        public void UpdatePage(PinnedPage updated)
        {
            ReleaseOpacitySurface();
            EndInline();CancelProbe();wordMap=null;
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
            EndInline();CancelProbe();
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
            if(!Visible || pressed || picking || samplingColor || Shelf.Capturing || !Shelf.Active)return;
            if(tools==null)tools=new PinTools(Shelf,this){Owner=this};
            leave=0;
            dismiss.Start();
            if(!tools.Visible)tools.Open();
        }
        protected override void WndProc(ref Message m)
        {
            // A fully transparent pin must not obstruct the settings window.
            if(m.Msg==0x84 && Shelf!=null && Shelf.PinAlpha==0){m.Result=(IntPtr)(-1);return;}
            if(m.Msg==0x0100 && Shelf!=null && Shelf.Active && !Shelf.Capturing){
                int vk=m.WParam.ToInt32();
                if(vk==0x1B){ // VK_ESCAPE
                    if(samplingColor){FinishSample(null);return;}
                    if(mode!=PinMode.Move || HasSelection || picking){EndInline();Capture=false;HideTools();return;}
                    Shelf.Remove(page);return;
                }
                if(vk>=0x25 && vk<=0x28){ // VK_LEFT..VK_DOWN
                    Keys k=(Keys)vk | (ModifierKeys & Keys.Shift);
                    if(HandlePinArrow(k))return;
                }
            }
            base.WndProc(ref m);
        }
        void ReleaseOpacitySurface()
        {
            if(opacitySurface==null)return;
            opacitySurface.Dispose();opacitySurface=null;
        }
        internal void RefreshTransparency()
        {
            if(IsDisposed)return;
            if(!Visible || Shelf.Capturing || !Shelf.Active){dirty=true;return;}
            if(dirty){Draw();return;}
            if(opacitySurface==null){
                // Capture the rendered pin once, never the desktop. A slider
                // gesture then changes just the constant blend alpha.
                PrepareView();
                using(var b=RenderView())
                    opacitySurface=new LayerSurface(b);
            }
            dropView.Stop();dropView.Interval=750;dropView.Start();
            DisplaySurface(opacitySurface,Location,Shelf.PinAlpha);
        }
        void PrepareView()
        {
            if (view == null || (view.Size != page.Size && (view.Width < image.Width || view.Height < image.Height))) {
                var resized = page.Read(new Size((int)(image.Width*1.4f)+1,(int)(image.Height*1.4f)+1),editingStamp!=null);
                if (view!=null) view.Dispose();
                view=resized;wordMap=null;hotLine=null;
            }
        }
        public void Draw()
        {
            if (!Shelf.Active || IsDisposed || Shelf.Capturing) return;
            ReleaseOpacitySurface();
            PrepareView();
            using(var b=RenderView()){
                Display(b,new Point(image.X-pad,image.Y-pad),Shelf.PinAlpha);
                dirty=false;
            }
            dropView.Stop();
            dropView.Interval=4000;
            if((long)view.Width*view.Height>=128*1024)dropView.Start();
            if(tools!=null && tools.Visible)tools.Open();
        }
        Bitmap RenderView(){
            return Render(view,image.Size,pad,!borderless && Shelf.ShowShadow,editingStamp,page.Size,borderless?null:Shelf.Border);
        }
        internal static Bitmap Render(Bitmap pixels,Size size,int pad,bool shadow,PinStamp active=null,Size source=default(Size),PinBorder border=null)
        {
            var result=new Bitmap(size.Width+2*pad,size.Height+2*pad,PixelFormat.Format32bppPArgb);
            try{
                using(var g=Graphics.FromImage(result)){
                    var frame=new Rectangle(pad,pad,size.Width,size.Height);
                    // Draw outside the image. The shadow follows the border's outer edge.
                    int width=border==null?0:Math.Min(pad,border.Padding);
                    int margin=pad-width;
                    if(shadow){
                        for(int i=margin-1;i>=1;--i)
                        using(var p=new Pen(Color.FromArgb(i==1?120:Math.Max(6,60-60*i/margin),17,36,57)))
                            g.DrawRectangle(p,margin-i,margin-i,size.Width+(width+i)*2-1,size.Height+(width+i)*2-1);
                    }
                    if(width>0){
                        using(var p=new Pen(border.Ink))
                            for(int i=1;i<=width;i++)
                                g.DrawRectangle(p,pad-i,pad-i,size.Width+i*2-1,size.Height+i*2-1);
                    }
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
                    if(active!=null)active.DrawPreview(g,frame,source);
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
            if(samplingColor){
                FinishSample(e.Button==MouseButtons.Left?(Point?)PointToScreen(e.Location):null);return;
            }
            if(Shortcuts.HasGestures && !pressed && !picking && shortcutClick.LocalPress(true,ModifierKeys,e,Environment.TickCount)){
                Capture=true;return;
            }
            BeginPointer(e);
        }
        void BeginPointer(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Right){EndInline();HideTools();Shelf.Menu(page,this,e.Location);return;}
            if(e.Button!=MouseButtons.Left)return;
            HideTools();
            if(e.Clicks==2 && mode!=PinMode.Highlighter){
                EndInline();
                if(Shortcuts.DoubleClickEdit)Shelf.Edit(page);else Shelf.Remove(page);
                return;
            }
            BringToFront();
            FocusPin();
            anchor=PointToScreen(e.Location); origin=image;
            Hit(anchor,out gx,out gy);
            // With no painted shadow, a text line can fill a corner. Leave
            // that corner available for resizing unless explicitly selecting.
            if(gx!=0 && gy!=0 && mode==PinMode.Move && (ModifierKeys&Keys.Shift)==0)EndInline();
            else if(InlineDown(e))return;
            exporting=(ModifierKeys&Keys.Control)!=0;
            pressed=true; moving=false; Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseMove(e);
            if(shortcutClick.Active && shortcutClick.LocalMove(e.Location,BeginPointer))return;
            if(samplingColor){Cursor=Cursors.Cross;return;}
            if(picking){SelectTo(e.Location);return;}
            if(mode!=PinMode.Move && !HasSelection){
                Cursor=mode==PinMode.Highlighter?Cursors.Cross:Cursors.IBeam;
                ShowTools();return;
            }
            Point current=PointToScreen(e.Location);
            if (!pressed){
                int x,y; Hit(current,out x,out y);
                bool text=(ModifierKeys&Keys.Control)==0 && ((ModifierKeys&Keys.Shift)!=0 ||
                    ((x==0 || y==0) && image.Contains(current) && TextAtPoint(e.Location)!=null));
                Cursor=text ? Cursors.IBeam : x==0&&y==0 ? Cursors.SizeAll :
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
                Location=new Point(image.X-pad,image.Y-pad);
                Shelf.TrackRackDrop(current);
                return;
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
            if (!Capture) {
                shortcutClick.Reset();
                if(pressed && moving && gx==0 && gy==0)Shelf.TrackRackDrop(null);
                pressed=false;
                if(samplingColor)FinishSample(null);
                if(picking)EndInline();
            }
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(shortcutClick.Active && e.Button==MouseButtons.Left){
                shortcutClick.LocalRelease(this,e.Location,ApplyGesture);return;
            }
            if(picking && e.Button==MouseButtons.Left){
                SelectTo(e.Location);picking=false;Capture=false;
                if(selected.Width<2 || selected.Height<2)EndInline();
                else if(mode==PinMode.Highlighter){MarkSelected("highlight");return;}
                ShowTools();return;
            }
            if (Shelf.Capturing || e.Button!=MouseButtons.Left || !pressed)return;
            pressed=false;Capture=false;
            if(moving && gx==0 && gy==0){
                var point=PointToScreen(e.Location);
                Shelf.TrackRackDrop(null);
                if(Shelf.DropOnRack(page,point,origin))return;
                if(image.Location!=origin.Location)Shelf.RememberDrop(image,false);
            }
            if(moving)AppLog.Write(gx==0 && gy==0?"钉图 · 移动":"钉图 · 拖动缩放");
            ShowTools();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseWheel(e);
            if(e.Delta==0 || pressed || picking || samplingColor)return;
            if(HasSelection)EndInline();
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
                EndInline();CancelProbe();wordMap=null;
                ReleaseOpacitySurface();
                if(highlight!=null){highlight.Dispose();highlight=null;}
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
            readonly SnapHover glow;
            readonly System.Collections.Generic.List<RectangleF> areas=new System.Collections.Generic.List<RectangleF>();
            string hover,press,response,statusId;
            string[] actions=new string[0];
            readonly Timer reset=new Timer{Interval=1450};
            public PinTools(PinShelf shelf,PinWindow parent):base(shelf)
            {
                pin=parent;Cursor=Cursors.Hand;TopMost=pin.TopMost;
                glow=new SnapHover(this,false,delegate{if(Visible && !Disposing && !IsDisposed)Open();});
                reset.Tick+=delegate{reset.Stop();response=null;if(Visible)Open();};
            }
            string Hit(Point p)
            {
                for(int i=0;i<areas.Count;i++)
                    if(areas[i].Contains(Local(p)))return actions[i];
                return null;
            }
            string Label(string action)
            {
                if(action==statusId && response!=null)return response;
                switch(action){
                    case "size":return Math.Round(pin.ScaleFactor*100)+"%";
                    case "sample":return "取色";
                    case "done":return "完成";
                    case "width":return "粗细";
                    case "edit":return "编辑";
                    case "copy":return "复制";
                    case "save":return "另存";
                    case "top":return pin.page.OnTop?"已置顶":"置顶";
                    case "rack":return "挂上晾衣架";
                    case "undo":return "撤销";
                    case "ocr":return pin.copying==null?"复制文字":"识别中…";
                    case "highlight":case "marker":return "荧光笔";
                    case "alpha":return "透明度 "+pin.editingStamp.Transparency+"%";
                    case "less":return "−";
                    case "more":return "+";
                    case "wave":return "波浪线";
                    case "under":return "直线";
                    case "strike":return "删除线";
                    case "cancel":return "取消";
                    case "hint":return pin.mode==PinMode.Highlighter?"拖动框选任意区域加荧光笔":
                        pin.mode==PinMode.Type?"在图上点击文字起点":"划过文字即可复制或标记";
                    default:return "";
                }
            }
            static float WidthFor(string id){
                if(id.StartsWith("ink",StringComparison.Ordinal) || id.StartsWith("pen",StringComparison.Ordinal))return 24;
                switch(id){
                    case "width":return 34;
                    case "sample":return 54;
                    case "hint":return 174;
                    case "size":return 51;
                    case "top":return 56;
                    case "rack":return 81;
                    case "close":return 28;
                    case "ocr":return 79;
                    case "alpha":return 77;
                    case "less":case "more":return 28;
                    case "highlight":case "marker":case "wave":case "strike":return 55;
                    default:return 43;
                }
            }
            void LayoutActions()
            {
                if(pin.editingStamp!=null){
                    var list=new System.Collections.Generic.List<string>();
                    for(int i=0;i<PinInkBook.Palette.Length;i++)list.Add("ink"+i);
                    list.Add("sample");
                    if(pin.editingStamp.Kind!="highlight"){
                        list.Add("width");
                        foreach(var width in PinInkBook.Widths)list.Add("pen"+width);
                    }
                    if(pin.editingStamp.IsHighlighter)list.AddRange(new[]{"less","alpha","more"});
                    list.Add("done");
                    actions=list.ToArray();
                }
                else if(pin.HasSelection)actions=new[]{"ocr","marker","wave","under","strike","cancel"};
                else if(pin.mode!=PinMode.Move)actions=new[]{"hint","cancel"};
                else {
                    var list=new System.Collections.Generic.List<string>{"size"};
                    if(pin.page.HasStamps)list.Add("undo");
                    list.AddRange(new[]{"edit","highlight","copy","save","top"});
                    if(Shelf.RackEnabled)list.Add("rack");
                    list.Add("close");
                    actions=list.ToArray();
                }
                areas.Clear();float x=7;
                foreach(var id in actions){
                    float width=WidthFor(id);
                    areas.Add(Rect(x,7,width,28));
                    x+=width+1;
                }
            }
            public void Status(string id,string message){
                statusId=id;response=message;reset.Stop();reset.Start();Open();
            }
            internal override void RedrawTheme() { Open(); }
            public void Open()
            {
                if(IsDisposed || Shelf.Capturing || !pin.Visible || !Shelf.Active)return;
                LayoutActions();
                var picture=pin.image;
                if(pin.HasSelection){
                    picture=pin.selected;
                    picture.Offset(pin.Location);
                }
                var screen=Screen.FromRectangle(picture).WorkingArea;
                float w=areas[areas.Count-1].Right+7;
                S=Math.Min(pin.S,(screen.Width-2)/w);
                using(var bitmap=Canvas(w,44)){
                    using(var g=BeginPaint(bitmap)){
                        var area=Rect(4,4,w-8,34);
                        Shadow(g,area,10); Pill(g,area,10,SnapUi.Surface,SnapUi.Line);
                        for(int i=0;i<actions.Length;i++){
                            string id=actions[i];
                            var r=areas[i];
                            bool swatch=id.StartsWith("ink",StringComparison.Ordinal);
                            bool stroke=id.StartsWith("pen",StringComparison.Ordinal);
                            bool hot=id==hover && id!="hint" && id!="width" && id!="alpha";
                            bool chosen=(id=="top" && pin.page.OnTop) ||
                                (swatch && pin.editingStamp.Color.ToArgb()==PinInkBook.Palette[id[3]-'0'].ToArgb()) ||
                                (stroke && pin.editingStamp.Size==id[3]-'0');
                            if(hot || chosen){
                                var fill=chosen?SnapUi.Mint:SnapUi.Mix(SnapUi.Surface,
                                    id=="close"?AppTheme.Pick(Color.FromArgb(255,222,219),SnapUi.DangerHover):SnapUi.Hover,.45f+.55f*glow.Value);
                                Pill(g,r,7,fill,Color.Empty);
                            }
                            if(swatch){
                                Dot(g,chosen?SnapUi.Dark:SnapUi.Line,r.Left+12,r.Top+14,chosen?9:8);
                                Dot(g,PinInkBook.Palette[id[3]-'0'],r.Left+12,r.Top+14,7);
                            }else if(stroke){
                                using(var pen=new Pen(SnapUi.Dark,id[3]-'0'){StartCap=LineCap.Round,EndCap=LineCap.Round})
                                    g.DrawLine(pen,r.Left+6,r.Top+14,r.Right-6,r.Top+14);
                            }else if(id=="sample"){
                                Dot(g,SnapUi.Line,r.Left+8,r.Top+14,6);
                                Dot(g,pin.editingStamp.Color,r.Left+8,r.Top+14,5);
                                TextAt(g,Rect(r.Left+14,r.Top,r.Width-14,r.Height),Label(id),LabelFont,SnapUi.Ink);
                            }else if(id=="close")XMark(g,r.Left+14,r.Top+14,hot?SnapUi.Danger:SnapUi.Muted);
                            else TextAt(g,r,Label(id),id=="size"?NumberFont:LabelFont,hot||chosen||id=="size"?SnapUi.Dark:SnapUi.Ink);
                        }
                    }
                    Display(bitmap,ToolPosition(picture,screen,bitmap.Size,P(3),pin.HasSelection));
                }
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                string next=Hit(e.Location);
                if(hover!=next){
                    hover=next;glow.Reset();
                    if(next!=null && next!="hint" && next!="width" && next!="alpha")glow.Set(true);
                    Open();
                }
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);hover=null;glow.Reset();if(Visible)Open();
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if(Shelf.Capturing)return;
                if(e.Button==MouseButtons.Left){press=Hit(e.Location);Capture=true;}
                else if(e.Button==MouseButtons.Right){
                    var where=pin.PointToClient(PointToScreen(e.Location));
                    pin.EndInline();pin.HideTools();
                    Shelf.Menu(pin.page,pin,where);
                }
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                string item=press;press=null;Capture=false;
                if(Shelf.Capturing || e.Button!=MouseButtons.Left || item==null || item!=Hit(e.Location))return;
                response=null;reset.Stop();
                if(pin.editingStamp!=null){
                    if(item.StartsWith("ink",StringComparison.Ordinal))pin.Restyle(PinInkBook.Palette[item[3]-'0'],pin.editingStamp.Size);
                    else if(item.StartsWith("pen",StringComparison.Ordinal))pin.Restyle(pin.editingStamp.Color,item[3]-'0');
                    else if(item=="less" || item=="more")pin.Restyle(pin.editingStamp.Color,pin.editingStamp.Size,item=="less"?-5:5);
                    else if(item=="sample")pin.BeginInvoke((MethodInvoker)pin.BeginSample);
                    else if(item=="done"){pin.EndInline();Open();}
                    return;
                }
                switch(item){
                    case "size": pin.ResetSize();break;
                    case "undo":pin.UndoStamp();break;
                    case "highlight":pin.SetMode(PinMode.Highlighter);break;
                    case "edit": pin.HideTools();Shelf.Edit(pin.page);return;
                    case "copy": if(Shelf.Copy(pin.page))Status(item,"已复制");break;
                    case "save": if(Shelf.Save(pin.page,pin))Status(item,"已存");break;
                    case "top":pin.ToggleTopmost();break;
                    case "rack": Shelf.Toggle(pin.page);return;
                    case "close": Shelf.Remove(pin.page);return;
                    case "ocr":pin.CopySelected();break;
                    case "cancel":pin.EndInline();Open();break;
                    case "marker":case "wave":case "under":case "strike":pin.MarkSelected(item);break;
                }
            }
            protected override void Dispose(bool disposing){
                if(disposing)reset.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
