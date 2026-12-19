using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class PinWindow : PinGlass
    {
        enum Part { None, Grip, Close, Picture, Copy }
        PinnedPage page;
        Bitmap view;
        RectangleF content, close, copy, title;
        Part press;
        Point anchor, origin;
        float zoom;
        public PinWindow(PinShelf shelf, PinnedPage item, int sequence) : base(shelf)
        {
            page = item;
            Rectangle area=Screen.PrimaryScreen.WorkingArea;
            zoom=Math.Min(1f, Math.Min(area.Width*.30f/page.Size.Width, area.Height*.38f/page.Size.Height));
            Location = new Point(area.Left+area.Width/3+(sequence%6)*P(26),
                Math.Max(shelf.StripBottom+P(10),area.Top+area.Height/4)+(sequence%6)*P(22));
        }
        public void UpdatePage(PinnedPage updated)
        {
            page=updated;
            if (view!=null) { view.Dispose(); view=null; }
        }
        public void Draw()
        {
            if (!Shelf.Active || IsDisposed || Shelf.Capturing) return;
            var area=Screen.FromPoint(Location).WorkingArea;
            float min = Math.Min(1, P(94)/(float)Math.Max(page.Size.Width,page.Size.Height));
            float max = Math.Min(6f, Math.Min((area.Width-P(32))/(float)page.Size.Width,(area.Height-P(68))/(float)page.Size.Height));
            zoom = Math.Max(.00001f,Math.Min(max,Math.Max(min,zoom)));
            int w = Math.Max(1,(int)Math.Round(page.Size.Width*zoom));
            int h = Math.Max(1,(int)Math.Round(page.Size.Height*zoom));
            if (view == null || (view.Size != page.Size && (view.Width + 1 < w || view.Height + 1 < h))) {
                var resized = page.Read(new Size((int)(w*1.25f)+1,(int)(h*1.25f)+1));
                if (view!=null) view.Dispose();
                view = resized;
            }
            float bw=Math.Max(184,w/S+24), bh=h/S+54;
            content=Rect((bw-w/S)/2,38,w/S,h/S);
            title=Rect(6,6,bw-12,31);
            close=Rect(bw-34,9,23,23);
            copy=Rect(bw-85,9,48,23);
            using (var b = Canvas(bw,bh)) {
                using (var g=BeginPaint(b)) {
                    var card=Rect(6,6,bw-12,bh-16);
                    Shadow(g,card,9);Pill(g,card,9,Paper,Color.FromArgb(80,130,142,154));
                    for(int i=0;i<3;i++) for(int j=0;j<2;j++) Dot(g,Ink,18+4*j,16+i*4,1.1f);
                    TextAt(g,Rect(27,8,64,25), Math.Round(zoom*100)+"%", NumberFont, Ink);
                    Pill(g,copy,9,Accent,Color.Empty);
                    TextAt(g,copy,"复制",LabelFont,Color.White);XMark(g,close.X+11,close.Y+11,Ink);
                    Picture(g,view,content);
                }
                Point at=Location;
                at.X = Math.Max(area.Left,Math.Min(at.X,area.Right-b.Width));
                at.Y = Math.Max(area.Top,Math.Min(at.Y,area.Bottom-b.Height));
                Display(b,at);
            }
        }
        Part Hit(Point mouse)
        {
            var p=Local(mouse);
            if(close.Contains(p))return Part.Close;
            if(copy.Contains(p))return Part.Copy;
            if(title.Contains(p))return Part.Grip;
            return content.Contains(p)?Part.Picture:Part.None;
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Right) { Shelf.Menu(page,this,e.Location); return; }
            if(e.Button!=MouseButtons.Left) return;
            anchor=Cursor.Position; origin=Location; press=Hit(e.Location); Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseMove(e);
            Point current=Cursor.Position;
            if(press==Part.Grip) {
                var screen=Screen.FromPoint(current).WorkingArea;
                Location=new Point(Math.Max(screen.Left-P(6),Math.Min(screen.Right-Width+P(6),origin.X+current.X-anchor.X)),
                    Math.Max(screen.Top,Math.Min(screen.Bottom-P(44),origin.Y+current.Y-anchor.Y)));
                return;
            }
            if(press==Part.Picture && Moved(anchor,current)) {
                press=Part.None; Capture=false; Shelf.Drag(page,this); return;
            }
            Cursor=Hit(e.Location)==Part.Grip ? Cursors.SizeAll : Cursors.Hand;
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && MouseButtons!=MouseButtons.None) press=Part.None;
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseUp(e);
            var result=press; press=Part.None; Capture=false;
            if(e.Button!=MouseButtons.Left || result!=Hit(e.Location))return;
            switch(result) {
                case Part.Picture: Shelf.Edit(page); break;
                case Part.Close: Shelf.Toggle(page); break;
                case Part.Copy: Shelf.Copy(page); break;
            }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Shelf.Capturing) return;
            base.OnMouseWheel(e);
            if(e.Delta==0 || press!=Part.None)return;
            zoom*=e.Delta>0 ? 1.15f : (1f/1.15f); Draw();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && view!=null) { view.Dispose(); view=null; }
            base.Dispose(disposing);
        }
    }
}
