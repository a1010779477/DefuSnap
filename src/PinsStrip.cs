using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class PinStrip : PinGlass
    {
        enum Act { Picture, Clip, Close, Prev, Next, Collapse, Hold, HideHints }
        sealed class Hit
        {
            public RectangleF Rect;
            public Act Action;
            public PinnedPage Page;
            public bool Same(Hit other) { return other != null && Page == other.Page && Action == other.Action; }
        }
        readonly List<Hit> hits = new List<Hit>();
        Hit hover, press;
        Point anchor;
        int start, count, columns;
        float width, previewX, spacing, factor;
        const int hintHeight = 71;
        int cardsHeight = 127, baseHeight = 127 + hintHeight;
        bool sideControls;
        internal int First { get { return start; } set { start = Math.Max(0,value); } }
        Bitmap preview;
        bool previewPending;
        long nextSample;
        PinnedPage large, focus;
        bool waiting, keepOpen, leaveEdge;
        internal bool Held { get { return keepOpen; } }
        internal bool CanPrev { get { return start > 0; } }
        internal bool CanNext { get { return start + count < Shelf.Pages.Count; } }
        internal void Turn(int direction) { AppLog.Write("晾衣架 · 翻页"); Shift(direction*count); }
        internal void ToggleHold() { keepOpen=!keepOpen; AppLog.Write(keepOpen?"晾衣架 · 常驻":"晾衣架 · 取消常驻"); Draw(); }
        internal void Dismiss() { keepOpen=false; Collapse(); }
        internal void UpdateHints()
        {
            sideControls=false;
            hover=press=null;
            Cursor=Cursors.Default;
            CancelPreview();
            Delay(1700);
            Draw();
        }
        internal void ResumeAfterCapture()
        {
            // A pointer and a preview left over from before capture must not
            // trigger an old action when the selection editor closes.
            UpdateHints();
        }
        long hoverAt, hideAt, copiedUntil;
        static long Now { get { return System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency; } }
        public PinStrip(PinShelf shelf) : base(shelf) { }
        internal void WarmFirst()
        {
            float pitch = 105 * Shelf.Percent/100f + 27;
            int capacity = Math.Max(1, (int)(((Screen.PrimaryScreen.WorkingArea.Width-1)/S-48)/pitch));
            for (int i=0; i<Math.Min(capacity,Shelf.Pages.Count); ++i)
                Shelf.Pages[i].RequestThumbnail();
        }
        public void Delay(int ms) { hideAt = Now + ms; }
        public void Copied()
        {
            if (!Visible) return;
            copiedUntil = Now+1100; Delay(1300); Draw();
        }
        public void CancelPreview()
        {
            large = null; previewPending=false;
            if (preview != null) { preview.Dispose(); preview = null; }
            hoverAt = Now + 350;
        }
        public void Forget(PinnedPage page)
        {
            if (page == large) CancelPreview();
            if (hover != null && hover.Page == page) hover = null;
            if (focus == page) focus = null;
            if (press != null && press.Page == page) press = null;
        }
        public void RevealPage(PinnedPage page)
        {
            focus = page;
            if (Visible) Draw();
        }
        public void Open(bool fresh)
        {
            if (!Shelf.Active || !Shelf.RackEnabled || Shelf.Capturing) return;
            RefreshScale();
            var area = Screen.PrimaryScreen.WorkingArea;
            S = Math.Max(.1f, Math.Min(S, Math.Min(area.Width/510f,area.Height/335f)));
            if (fresh) start = 0;
            Delay(fresh ? 3700 : 1100);
            Draw();
        }
        public void Collapse()
        {
            if (Shelf.Pages.Count==0) { keepOpen=false; focus=null; }
            hits.Clear(); ready.Clear();
            sideControls = false;
            press = hover = null;
            if (Capture) Capture = false;
            CancelPreview();
            leaveEdge = true;
            copiedUntil = 0;
            Hide();
        }
        public void Poll()
        {
            if (Shelf.Capturing || !Shelf.RackEnabled) return;
            var at = Cursor.Position;
            Rectangle monitor = Screen.PrimaryScreen.Bounds;
            if (!Visible) {
                // No dwell. Suppress an intentional collapse or a drag until
                // the pointer exits the hot edge and enters it again.
                bool edge = at.Y >= monitor.Top && at.Y < monitor.Top + Math.Max(3,P(3))
                    && at.X > monitor.Left + monitor.Width/6 && at.X < monitor.Right - monitor.Width/6;
                if (!edge) leaveEdge = false;
                else if (MouseButtons != MouseButtons.None) leaveEdge = true;
                else if (!leaveEdge) Open(false);
                return;
            }
            if (press != null) return;
            bool dirty = false;
            if (waiting) {
                for (int i=start; i<start+count && i<Shelf.Pages.Count; i++) {
                    var page = Shelf.Pages[i];
                    if (page.Ready && !ready.Contains(page)) { dirty = true; break; }
                }
            }
            if (Shelf.PreviewOnly) { if (dirty) Draw(); return; }
            if (copiedUntil > 0 && Now > copiedUntil) { copiedUntil = 0; dirty = true; }
            bool inside = at.X >= Left && at.X < Right && at.Y >= monitor.Top && at.Y < Bottom;
            bool sides = !Shelf.ShowHints && inside && at.Y>=Top && at.Y<Top+P(cardsHeight);
            if (sideControls!=sides) { sideControls=sides; dirty=true; }
            if (inside) {
                hideAt = Math.Max(hideAt, Now + 590);
                Hit next = Test(Local(PointToClient(at)));
                if (next != null && next.Page != null && next.Action == Act.Picture &&
                    next.Page != large && hover != null && hover.Same(next) && Now >= hoverAt && next.Page.Ready) {
                    CancelPreview();
                    large = next.Page;
                    try {
                        int maxH = Math.Max(1, Math.Min(P(314), Screen.PrimaryScreen.WorkingArea.Bottom - Top - P(baseHeight+24)));
                        long from=Now;
                        preview = large.Read(new Size(P(406),maxH));
                        AppLog.Stage("晾衣架图片预览","加载成功",Now-from,preview.Width,preview.Height);
                        previewPending=true;
                        previewX = next.Rect.X + next.Rect.Width/2;
                    } catch(Exception ex) { AppLog.Fault("晾衣架图片预览 · 加载",ex);preview = null; }
                    dirty = true;
                }
                if (preview != null && at.Y >= Top + P(baseHeight) && next == null) {
                    CancelPreview(); dirty = true;
                }
            }
            if (!inside && !keepOpen && Now > hideAt) { Collapse(); leaveEdge=false; return; }
            if (dirty) Draw();
        }
        readonly HashSet<PinnedPage> ready = new HashSet<PinnedPage>();
        void AddTarget(Act act, RectangleF area, PinnedPage item = null)
        { if (!Shelf.PreviewOnly) hits.Add(new Hit { Rect = area, Action = act, Page = item }); }
        Hit Test(PointF point)
        {
            for (int i=hits.Count-1; i>=0; i--) if (hits[i].Rect.Contains(point)) return hits[i];
            return null;
        }
        int DisplayY(Rectangle screen)
        {
            // Reserve a small preview area below the bar on compact displays.
            int room = Math.Max(0, screen.Height-P(baseHeight+102));
            return screen.Top + Math.Min(P(Shelf.TopOffset),room);
        }
        internal void Reposition()
        {
            if (Visible && Shelf.Active) Top = DisplayY(Screen.PrimaryScreen.WorkingArea);
        }
        internal override void RedrawTheme() { Draw(); }
        public void Draw()
        {
            if (!Shelf.Active || !Shelf.RackEnabled || Shelf.Capturing) return;
            Rectangle screen = Screen.PrimaryScreen.WorkingArea;
            int total = Shelf.Pages.Count;
            factor = Shelf.Percent / 100f;
            spacing = 105 * factor + 27;
            cardsHeight = 127 + (int)Math.Ceiling(78*(factor-1));
            // The hidden command strip does not leave an invisible input
            // region underneath the photos. Shrink the real HWND as well.
            baseHeight = cardsHeight + (Shelf.ShowHints ? hintHeight : 0);
            columns = Math.Max(1,(int)(((screen.Width-1)/S - 48)/spacing));
            if (focus != null) {
                int i = Shelf.Pages.IndexOf(focus); if (i >= 0) start = i / columns * columns;
                focus = null;
            }
            start = Math.Max(0,Math.Min(start,total - columns));
            count = Math.Min(total,columns);
            width = Math.Max(482,count*spacing+48);
            hits.Clear(); ready.Clear(); waiting = false;
            int extra = preview == null ? 0 : (int)Math.Ceiling(preview.Height/S)+20;
            long from=Now;
            string module=Shelf.PreviewOnly?"晾衣架设置预览":preview==null?"晾衣架":"晾衣架图片预览";
            try{
                using (var b = Canvas(width,baseHeight+extra)) {
                    using (var g=BeginPaint(b)) PaintAll(g);
                    Display(b,new Point(screen.Left + (screen.Width-b.Width)/2,DisplayY(screen)));
                    if(previewPending || from>=nextSample){
                        AppLog.Stage(module,"绘制成功",Now-from,b.Width,b.Height);
                        nextSample=Now+5000;
                    }
                    previewPending=false;
                }
            }catch{
                AppLog.Stage(module,"绘制失败",Now-from,0,0);
                throw;
            }
        }
        float Sag(float x)
        {
            float t = (x-12)/(width-24);
            return 13 + (Shelf.Style == 1 || Shelf.Style == 4 ? 0 : t*(1-t)*42);
        }
        void PaintAll(Graphics g)
        {
            Color wire = C(new int[]{0xe5c59c,0x75b6f3,0xe3c382,0xfb97af,0x2d3038}[Shelf.Style]);
            float thickness = Shelf.Style == 1 ? 4 : Shelf.Style == 4 ? 7 : 2;
            PointF[] rope=new PointF[65];
            for(int i=0;i<rope.Length;i++) { float x=12+(width-24)*i/64; rope[i]=new PointF(x,Sag(x)); }
            using(var p=new Pen(Color.FromArgb(105,16,28,43),thickness+2)) g.DrawLines(p,rope);
            using(var p=new Pen(wire,thickness)) g.DrawLines(p,rope);
            if (Shelf.Style == 4) {
                using(var b=new SolidBrush(C(0xf9d89a))) for (float x=19;x<width-19;x+=11) g.FillRectangle(b,x,11.5f,6,3);
            }
            if (Shelf.Style == 2) {
                for(float x=22; x<width-14;x+=34) {
                    Dot(g,Color.FromArgb(48,255,222,158),x,Sag(x),6);
                    Dot(g,C(0xffecad),x,Sag(x),2.5f);
                }
            }
            foreach (float end in new float[]{12,width-12}) {
                Dot(g,Color.FromArgb(115,18,30,44),end,14,6);
                Dot(g,wire,end,13,4.8f); Dot(g,Color.White,end-1,12,1.5f);
            }
            for (int i=0; i<count; i++) {
                var page = Shelf.Pages[start+i];
                float x = width/2 + (i-(count-1)*.5f)*spacing;
                PaintCard(g, page, x, Sag(x));
            }
            if (Shelf.ShowHints) PaintBar(g);
            else if (sideControls && !Shelf.PreviewOnly) PaintSideControls(g);
            if (preview != null) {
                float pw=preview.Width/S, ph=preview.Height/S;
                var r=Rect(Math.Max(10,Math.Min(width-pw-10,previewX-pw/2)),baseHeight+4,pw,ph);
                var frame=r; frame.Inflate(4,4);
                Shadow(g,frame,6); Pill(g,frame,6,Paper,Accent);
                Picture(g,preview,r);
                AddTarget(Act.Picture,frame,large);
            }
        }
        void PaintCard(Graphics g, PinnedPage item, float x, float y)
        {
            if (item.Ready) ready.Add(item);
            else { item.RequestThumbnail(); waiting = true; }
            bool hot = hover != null && hover.Page == item;
            var size=PinnedPage.Fit(item.Size,new Size((int)Math.Round(105*factor),(int)Math.Round(78*factor)));
            float w=Math.Max(36*factor,size.Width)+10, h=Math.Max(36*factor,size.Height)+12;
            var card=Rect(x-w*.5f,y+5,w,h);
            var saved=g.Save();
            if (!hot && Shelf.Style!=1) {
                g.TranslateTransform(x,y);
                g.RotateTransform((item.Id*11%7-3)*.86f);
                g.TranslateTransform(-x,-y);
            }
            var image=Rect(x-size.Width*.5f,card.Top+(h-size.Height)*.5f,size.Width,size.Height);
            Shadow(g,card,6);
            Pill(g,card,6,Paper,hot ? Accent : Color.FromArgb(70,10,18,26));
            if (item.Thumbnail == null) {
                TextAt(g,card,item.Ready ? "!" : "···",NumberFont,Ink);
            } else Picture(g,item.Thumbnail,image);
            g.Restore(saved);
            AddTarget(Act.Picture,card,item);
            Clip(g,x,y,Shelf.Floating(item));
            AddTarget(Act.Clip,Rect(x-13,y-9,26,25),item);
            if (hot) {
                float cx=card.Right-6, cy=card.Top+6;
                Dot(g,Color.White,cx,cy,9);
                Dot(g,hover.Action == Act.Close ? SnapUi.Danger : C(0x243c50),cx,cy,8);
                XMark(g,cx,cy,Color.White);
                AddTarget(Act.Close,Rect(cx-9,cy-9,18,18),item);
            }
        }
        void PaintSideControls(Graphics g)
        {
            // Keep the actions on the ends of the line, inside the photo row.
            // The centre remains available for editing and dragging pictures.
            if (CanPrev || CanNext) {
                Side(g, Act.Prev, Rect(4,3,24,24), "", CanPrev);
                Side(g, Act.Next, Rect(width-28,3,24,24), "", CanNext);
            }
            Side(g, Act.Hold, Rect(1,33,31,24), "常驻", true);
            Side(g, Act.Collapse, Rect(width-32,33,31,24), "收起", true);
        }
        void Side(Graphics g, Act action, RectangleF box, string caption, bool enabled)
        {
            Pill(g,box,12,Paper,Color.FromArgb(115,111,123,140));
            Button(g,action,box,caption,enabled);
        }
        void PaintBar(Graphics g)
        {
            float x=width/2-228;
            float y=cardsHeight-1;
            var panel=Rect(x,y,456,33);
            Shadow(g,panel,16); Pill(g,panel,16,Paper,Color.FromArgb(60,120,129,151));
            Button(g,Act.Prev,Rect(x+5,y+4,25,25),"",start>0);
            Button(g,Act.Next,Rect(x+116,y+4,25,25),"",start+count<Shelf.Pages.Count);
            var text=(start+1)+(count>1?"–"+(start+count):"")+" / "+Shelf.Pages.Count;
            TextAt(g,Rect(x+29,y+2,88,29),text,NumberFont,Ink);
            string hint="点击编辑 · 拖出图片 · 右键复制";
            if (hover != null) {
                if (hover.Action == Act.Clip) hint=Shelf.Floating(hover.Page) ? "收回晾衣架" : "钉到桌面";
                if (hover.Action == Act.Close) hint="移除这一张钉图";
                if (hover.Action == Act.Picture)
                    hint=hover.Page.Size.Width+" × "+hover.Page.Size.Height+(Shelf.Floating(hover.Page)?"   ·   点夹子收回":"   ·   点夹子固定");
            }
            if (copiedUntil != 0) hint="✓  已复制图片";
            TextAt(g,Rect(x+142,y+1,190,30),hint,LabelFont,Ink);
            Button(g,Act.Hold,Rect(x+333,y+4,61,25),keepOpen ? "已常驻" : "常驻",true);
            Button(g,Act.Collapse,Rect(x+397,y+4,53,25),"收起",true);
            var hide=Rect(width/2-65,y+37,130,25);
            bool hot=hover!=null && hover.Action==Act.HideHints;
            Shadow(g,hide,12);
            Pill(g,hide,12,hot?SnapUi.Primary:Paper,Color.FromArgb(66,120,129,151));
            var ink=hot?Color.White:Ink;
            float cx=hide.Left+16,cy=hide.Top+12.5f;
            using(var p=new Pen(ink,1.4f)) {
                g.DrawArc(p,cx-7,cy-5,14,10,195,150);
                g.DrawArc(p,cx-7,cy-5,14,10,15,150);
                g.DrawLine(p,cx-6,cy-6,cx+6,cy+6);
            }
            TextAt(g,Rect(hide.Left+24,hide.Top,96,25),"隐藏功能提示区",LabelFont,ink);
            AddTarget(Act.HideHints,hide);
        }
        void Button(Graphics g, Act action, RectangleF box, string label, bool enabled)
        {
            if (enabled) AddTarget(action,box);
            bool active = (hover!=null && action==hover.Action && enabled) || (action==Act.Hold && keepOpen);
            Color color = active ? Color.White : enabled ? Ink : Color.FromArgb(80,Ink);
            if(active) Pill(g,box,12,SnapUi.Primary,Color.Empty);
            if(label.Length>0) TextAt(g,box,label,LabelFont,color);
            else {
                float x=box.X+box.Width/2, y=box.Y+box.Height/2, d=action==Act.Prev?-1:1;
                using(var p=new Pen(color,1.8f)) g.DrawLines(p,new[]{new PointF(x-2*d,y-4),new PointF(x+2*d,y),new PointF(x-2*d,y+4)});
            }
        }
        void Shift(int direction)
        {
            int target=Math.Min(Shelf.Pages.Count-count,Math.Max(0,start+direction));
            if (target==start) return;
            start=target; CancelPreview(); hover=null; Draw(); Delay(1400);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Shelf.PreviewOnly || Shelf.Capturing) return;
            if(e.Delta!=0) Shift(e.Delta>0 ? -1 : 1);
            base.OnMouseWheel(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Shelf.PreviewOnly || Shelf.Capturing) return;
            base.OnMouseMove(e);
            if (press != null && press.Action==Act.Picture && Moved(anchor,e.Location)) {
                var page=press.Page; press=null; Capture=false; Shelf.Drag(page,this); return;
            }
            var next = Test(Local(e.Location));
            if (hover==next || (hover!=null && hover.Same(next))) return;
            hover = next;
            Cursor = next==null ? Cursors.Default : Cursors.Hand;
            if (next==null || next.Page!=large || next.Action != Act.Picture) CancelPreview();
            hoverAt = Now+310;
            Draw();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Shelf.PreviewOnly || Shelf.Capturing) return;
            base.OnMouseDown(e);
            var hit=Test(Local(e.Location));
            if (e.Button==MouseButtons.Right && hit!=null && hit.Page!=null) {
                Shelf.Menu(hit.Page,this,e.Location); return;
            }
            if (e.Button!=MouseButtons.Left || hit==null) return;
            press=hit; anchor=e.Location; Capture=true;
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && MouseButtons != MouseButtons.None) press=null;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (Shelf.PreviewOnly || Shelf.Capturing) return;
            base.OnMouseUp(e);
            var result=press; press=null; Capture=false;
            if (e.Button!=MouseButtons.Left || result==null || !result.Same(Test(Local(e.Location)))) return;
            switch (result.Action) {
                case Act.Picture: Shelf.Edit(result.Page); break;
                case Act.Close: Shelf.Remove(result.Page); break;
                case Act.Clip: Shelf.Toggle(result.Page); break;
                case Act.Prev: Turn(-1); break;
                case Act.Next: Turn(1); break;
                case Act.Hold: ToggleHold(); break;
                case Act.Collapse: Dismiss(); break;
                case Act.HideHints: AppLog.Write("晾衣架 · 隐藏功能提示"); Shelf.RequestHideHints(); break;
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) CancelPreview();
            base.Dispose(disposing);
        }
    }
}
