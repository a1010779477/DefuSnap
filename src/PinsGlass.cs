using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    // A layered tool window lets the desktop show through between pictures.
    // The shelf must never take focus from the document receiving a drop.
    internal abstract class PinGlass : Form
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Blend { public byte op, flags, opacity, alpha; }
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr window, IntPtr target, ref Point location,
            ref Size size, IntPtr source, ref Point offset, int key, ref Blend blend, int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        // Only a clicked desktop pin can receive the user's editing shortcuts.
        // Showing a new pin, its tools or the rack never steals keyboard focus.
        protected override bool ShowWithoutActivation { get { return true; } }
        protected virtual bool AcceptFocus { get { return false; } }
        protected override CreateParams CreateParams {
            get {
                var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x80;
                if (!AcceptFocus) p.ExStyle |= 0x08000000;
                if (Shelf != null && Shelf.PreviewOnly) p.ExStyle |= 0x20; // WS_EX_TRANSPARENT
                return p;
            }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && Shelf != null && (Shelf.PreviewOnly || Shelf.Capturing)) { m.Result = (IntPtr)(-1); return; }
            if (m.Msg == 0x21 && (!AcceptFocus || (ModifierKeys&Keys.Control)!=0)) { m.Result = (IntPtr)3; return; }
            base.WndProc(ref m);
        }
        // UpdateLayeredWindow surfaces do not repaint on Invalidate.
        internal virtual void RedrawTheme() { }
        protected readonly PinShelf Shelf;
        protected readonly Font LabelFont = new Font("Microsoft YaHei UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        protected readonly Font NumberFont = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
        protected float S;
        protected int P(float n) { return (int)Math.Round(S * n); }
        protected PointF Local(Point physical) { return new PointF(physical.X / S, physical.Y / S); }
        protected PinGlass(PinShelf shelf)
        {
            Shelf = shelf;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            FormBorderStyle = FormBorderStyle.None;
            Text = "一得截图工具 · 钉图";
            RefreshScale();
        }
        protected void RefreshScale()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                S = Math.Max(.75f, Math.Min(g.DpiX / 96f, Screen.PrimaryScreen.WorkingArea.Width / 510f));
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { LabelFont.Dispose(); NumberFont.Dispose(); }
            base.Dispose(disposing);
        }
        // A desktop pin can reuse its rendered surface for a burst of opacity
        // changes. Ordinary callers still release the native bitmap immediately.
        protected sealed class LayerSurface : IDisposable
        {
            internal readonly Size Size;
            internal IntPtr Pixels;
            internal LayerSurface(Bitmap image){
                Size=image.Size;
                Pixels=image.GetHbitmap(Color.FromArgb(0));
            }
            public void Dispose(){
                if(Pixels==IntPtr.Zero)return;
                DeleteObject(Pixels);Pixels=IntPtr.Zero;
            }
        }
        protected void Display(Bitmap pixels, Point location, byte opacity=255)
        {
            if(IsDisposed)return;
            using(var surface=new LayerSurface(pixels))DisplaySurface(surface,location,opacity);
        }
#if TEST_LAYOUT
        internal static bool TestOffscreen;
#endif
        protected void DisplaySurface(LayerSurface surface,Point location,byte opacity)
        {
            if (IsDisposed) return;
#if TEST_LAYOUT
            // Let regression tests run the real renderer and drop handlers
            // without showing a topmost window over the user's desktop.
            if(TestOffscreen){Bounds=new Rectangle(location,surface.Size);return;}
#endif
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            IntPtr old = IntPtr.Zero;
            try {
                old = SelectObject(dc,surface.Pixels);
                var offset = Point.Empty;
                var blend = new Blend { opacity = opacity, alpha = 1 };
                Size size = surface.Size;
                Bounds = new Rectangle(location, size);
                if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref location, ref size, dc, ref offset, 0, ref blend, 2))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                if (!Visible) Show();
            } finally {
                if (old != IntPtr.Zero) SelectObject(dc, old);
                DeleteDC(dc);
            }
        }
        protected Bitmap Canvas(float w, float h)
        {
            return new Bitmap((int)Math.Ceiling(w*S), (int)Math.Ceiling(h*S), PixelFormat.Format32bppPArgb);
        }
        protected Graphics BeginPaint(Bitmap canvas)
        {
            var g = Graphics.FromImage(canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(S, S);
            return g;
        }
        protected static RectangleF Rect(float x, float y, float w, float h)
        { return new RectangleF(x, y, w, h); }
        protected static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xff000000) | rgb); }
        protected static void Pill(Graphics g, RectangleF r, float radius, Color fill, Color edge)
        {
            float d = Math.Min(radius*2, Math.Min(r.Width, r.Height));
            using (var path = new GraphicsPath()) {
                path.AddArc(r.Left,r.Top,d,d,180,90);
                path.AddArc(r.Right-d,r.Top,d,d,270,90);
                path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
                path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
                path.CloseFigure();
                using (var brush = new SolidBrush(fill)) g.FillPath(brush,path);
                if (edge != Color.Empty) using (var pen = new Pen(edge)) g.DrawPath(pen,path);
            }
        }
        protected static void Shadow(Graphics g, RectangleF r, float radius)
        {
            for (int i=4; i>=1; i--) {
                var area = r; area.Inflate(i, i); area.Offset(0, i*.7f);
                Pill(g,area,radius+i,Color.FromArgb(i==1 ? 38 : 18, 12,19,30),Color.Empty);
            }
        }
        protected static void Dot(Graphics g, Color color, float cx, float cy, float r)
        {
            using (var b = new SolidBrush(color)) g.FillEllipse(b,cx-r,cy-r,r*2,r*2);
        }
        protected static void TextAt(Graphics g, RectangleF r, string label, Font font, Color color)
        {
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                       FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
            using (var b = new SolidBrush(color)) g.DrawString(label,font,b,r,format);
        }
        protected static void XMark(Graphics g, float x, float y, Color color)
        {
            using (var p = new Pen(color, 1.55f) { StartCap=LineCap.Round, EndCap=LineCap.Round }) {
                g.DrawLine(p,x-3,y-3,x+3,y+3); g.DrawLine(p,x+3,y-3,x-3,y+3);
            }
        }
        protected static void Picture(Graphics g, Bitmap bitmap, RectangleF area)
        {
            if (bitmap != null)
                g.DrawImage(bitmap,area,new RectangleF(0,0,bitmap.Width,bitmap.Height),GraphicsUnit.Pixel);
        }
        protected static bool Moved(Point start, Point end)
        {
            Size size = SystemInformation.DragSize;
            return Math.Abs(start.X-end.X) > size.Width / 2 || Math.Abs(start.Y-end.Y) > size.Height / 2;
        }
        protected Color Accent {
            get {
                switch (Shelf.Style) {
                    case 1: return C(0x2d72be);
                    case 2: return C(0x8d6af2);
                    case 3: return C(0xbb4670);
                    case 4: return C(0xbd671a);
                    default: return SnapUi.Primary;
                }
            }
        }
        protected Color Ink { get { return Shelf.Style == 2 || Shelf.Style == 4 ? C(0xf8f8ff) : SnapUi.Ink; } }
        protected Color Paper {
            get {
                switch (Shelf.Style) {
                    case 1: return AppTheme.Pick(C(0xeef7ff),C(0x192e44));
                    case 2: return C(0x25243d);
                    case 3: return AppTheme.Pick(C(0xffeff2),C(0x39272e));
                    case 4: return C(0x202224);
                    default: return SnapUi.Surface;
                }
            }
        }
        protected void Clip(Graphics g, float x, float y, bool active)
        {
            var saved=g.Save(); g.TranslateTransform(x,y);
            Dot(g,Color.FromArgb(44,0,0,0),0,4,9);
            switch (Shelf.Style) {
                case 1: // glazed magnetic button
                    Dot(g,C(0xf6fbff),0,2,8.7f); Dot(g,C(0x2664ad),0,2,7);
                    Dot(g,C(0x57a6f4),0,1,6); Dot(g,C(0xcdedff),-2,-1,2);
                    break;
                case 2: // brass star on a dark wire
                    var points=new PointF[10];
                    for (int i=0;i<10;i++) {
                        double angle = i*Math.PI/5-Math.PI/2;
                        float radius = i%2==0 ? 10 : 5;
                        points[i]=new PointF((float)Math.Cos(angle)*radius,2+(float)Math.Sin(angle)*radius);
                    }
                    using (var b=new SolidBrush(C(0xffd272))) g.FillPolygon(b,points);
                    using (var p=new Pen(C(0xffecb9),1)) g.DrawPolygon(p,points);
                    break;
                case 3:
                    for (int i=0;i<5;i++) {
                        var r=g.Save();g.RotateTransform(i*72);Dot(g,C(0xff87ac),0,-5,5.2f);
                        Dot(g,C(0xffc0d0),0,-5,4.5f);g.Restore(r);
                    }
                    Dot(g,C(0xffdd72),0,0,3.6f); Dot(g,Color.White,-1,-1,1.2f); break;
                case 4:
                    using (var p=new Pen(C(0xd7dce1),1.6f)) g.DrawEllipse(p,-4,-9,8,11);
                    Pill(g,Rect(-11,-2,22,12),2,C(0x282a28),C(0x939899));
                    Pill(g,Rect(-8,0,16,2),1,C(0xffb453),Color.Empty);
                    break;
                default:
                    g.RotateTransform(-6);
                    Pill(g,Rect(-5,-8,10,22),2.4f,C(0xc3874a),C(0x885431));
                    Pill(g,Rect(-4,-8,8,20),2,C(0xf1cd95),Color.Empty);
                    Pill(g,Rect(-3,-7,2,17),1,C(0xffe5ba),Color.Empty);
                    Pill(g,Rect(-5,0,10,3),1,C(0x877566),Color.Empty);
                    Dot(g,C(0x504a42),0,1.5f,2.3f); Dot(g,C(0xebdcc0),0,1.2f,1.3f);
                    break;
            }
            if (active) {
                Dot(g,Accent,8,9,5.4f);
                using (var p=new Pen(Color.White,1.4f)) {
                    g.DrawLine(p,5.6f,9,7.6f,11); g.DrawLine(p,7.6f,11,10.8f,6.8f);
                }
            }
            g.Restore(saved);
        }
    }
}
