using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace DefuSnap
{
    // Shared drawing primitives. All dimensions passed to the helpers are logical pixels.
    internal sealed class SnapUi : IDisposable
    {
        public static readonly Color Ink = Color.FromArgb(27, 44, 60), Muted = Color.FromArgb(91, 109, 124),
            Accent = Color.FromArgb(11, 169, 130), Dark = Color.FromArgb(0, 123, 95), Mint = Color.FromArgb(225, 247, 240),
            Background = Color.FromArgb(245, 248, 250), Line = Color.FromArgb(222, 230, 235), Danger = Color.FromArgb(186, 55, 55);
        public readonly float Scale;
        public readonly Font Title, Strong, Normal, Small, Mid;
        public SnapUi(int minW, int minH)
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                Scale = Math.Max(.65f, Math.Min(g.DpiX / 96f, Math.Min((area.Width - 30f) / minW, (area.Height - 56f) / minH)));
            Title = Make(21, true); Strong = Make(14, true); Normal = Make(14, false); Small = Make(12, false); Mid = Make(13, false);
        }
        Font Make(float em, bool bold)
        {
            return new Font("Microsoft YaHei UI", Math.Max(9, em * Scale), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        public void Dispose() { Title.Dispose(); Strong.Dispose(); Normal.Dispose(); Small.Dispose(); Mid.Dispose(); }
        public int P(float v) { return (int)Math.Round(v * Scale); }
        public Rectangle R(float x, float y, float w, float h) { return new Rectangle(P(x), P(y), P(w), P(h)); }
        public void Text(Graphics g, string text, Font font, Color ink, Rectangle box, ContentAlignment align = ContentAlignment.MiddleLeft)
        {
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
            if (align == ContentAlignment.MiddleCenter) flags |= TextFormatFlags.HorizontalCenter;
            if (align == ContentAlignment.MiddleRight) flags |= TextFormatFlags.Right;
            TextRenderer.DrawText(g, text, font, box, ink, flags);
        }
        public void Box(Graphics g, Rectangle bounds, float radius, Color fill, Color border)
        {
            float x = bounds.X + .5f, y = bounds.Y + .5f;
            float w = bounds.Width - 1f, h = bounds.Height - 1f, d = Math.Min(Math.Min(w,h), 2f * radius * Scale);
            if (d <= 0) return;
            using (var path = new GraphicsPath())
            {
                path.AddArc(x, y, d, d, 180, 90);
                path.AddArc(x + w - d, y, d, d, 270, 90);
                path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
                path.AddArc(x, y + h - d, d, d, 90, 90);
                path.CloseFigure();
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!border.IsEmpty) using (var p = new Pen(border, Math.Max(1, .8f * Scale))) g.DrawPath(p, path);
            }
        }
        public void Glyph(Graphics g, string glyph, Color color, float cx, float cy, float size = 20f)
        {
            var saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(size * Scale / 24f, size * Scale / 24f);
            using (var p = new Pen(color, 1.85f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (glyph)
                {
                    case "snap":
                        g.DrawLines(p, new[] { new Point(-4,-9), new Point(-9,-9), new Point(-9,-4) });
                        g.DrawLines(p, new[] { new Point(4,-9), new Point(9,-9), new Point(9,-4) });
                        g.DrawLines(p, new[] { new Point(-4,9), new Point(-9,9), new Point(-9,4) });
                        g.DrawLines(p, new[] { new Point(4,9), new Point(9,9), new Point(9,4) });
                        g.DrawEllipse(p, -4,-4,8,8);
                        break;
                    case "timer":
                        g.DrawEllipse(p,-8,-7,16,16);
                        g.DrawLine(p,-3,-10,3,-10);g.DrawLine(p,0,-10,0,-7);
                        g.DrawLine(p,0,1,3,-3);g.DrawLine(p,6,-5,8,-7);
                        break;
                    case "history":
                        g.DrawArc(p, -9,-9,18,18,195,304);
                        g.DrawLines(p, new[] { new Point(-10,-7), new Point(-9,-2), new Point(-4,-3) });
                        g.DrawLines(p, new[] { new Point(0,-5), new Point(0,0), new Point(4,2) });
                        break;
                    case "picture":
                        g.DrawRectangle(p,-9,-8,18,16);g.DrawEllipse(p,-5,-5,3,3);
                        g.DrawLines(p,new[]{new Point(-9,6),new Point(-3,0),new Point(0,3),new Point(5,-2),new Point(9,2)});
                        break;
                    case "sticker":
                        g.DrawPolygon(p, new[] { new Point(-8,-8), new Point(8,-8), new Point(8,2), new Point(2,8), new Point(-8,8) });
                        g.DrawLines(p, new[] { new Point(2,8), new Point(2,2), new Point(8,2) });
                        g.DrawLine(p,-3,-3,-2.9f,-3); g.DrawLine(p,3,-3,3.1f,-3);
                        g.DrawArc(p,-3.5f,-4,7,6,65,97);
                        break;
                    case "help":
                        g.DrawEllipse(p, -9,-9,18,18);
                        g.DrawArc(p, -2.6f,-5,5.2f,5,195,255); g.DrawLine(p, 0,0,0,1.3f); g.DrawLine(p,0,5,.1f,5);
                        break;
                    case "minus": g.DrawLine(p, -6,0,6,0); break;
                    case "plus": g.DrawLine(p, -6,0,6,0); g.DrawLine(p, 0,-6,0,6); break;
                    case "copy":
                        g.DrawRectangle(p,-4,-4,12,13); g.DrawLines(p, new[] { new Point(-8,4), new Point(-9,4), new Point(-9,-9), new Point(3,-9), new Point(3,-8) });
                        break;
                    case "save":
                        g.DrawLines(p, new[] { new Point(-9,4), new Point(-9,9), new Point(9,9), new Point(9,4) });
                        g.DrawLine(p,0,-9,0,3); g.DrawLines(p, new[] { new Point(-4,-1), new Point(0,3), new Point(4,-1) });
                        break;
                    case "remove":
                        g.DrawLines(p, new[] { new Point(-7,-5), new Point(-6,9), new Point(6,9), new Point(7,-5) });
                        g.DrawLine(p,-9,-5,9,-5); g.DrawLine(p,-3,-8,3,-8); g.DrawLine(p,-2,-1,-2,5); g.DrawLine(p,2,-1,2,5);
                        break;
                    case "fit":
                        g.DrawRectangle(p,-9,-7,18,14); g.DrawLine(p,-5,0,5,0);
                        g.DrawLines(p, new[] { new Point(-3,-2), new Point(-5,0), new Point(-3,2) });
                        g.DrawLines(p, new[] { new Point(3,-2), new Point(5,0), new Point(3,2) });
                        break;
                    case "info": g.DrawEllipse(p,-9,-9,18,18); g.DrawLine(p,0,0,0,5); g.DrawLine(p,0,-4,.1f,-4); break;
                }
            }
            g.Restore(saved);
        }

        public SnapButton Button(Control host, string text, string symbol, string style, Rectangle bounds, Action clicked)
        {
            var b = new SnapButton(this, text, symbol, style) { Bounds = bounds };
            // Button factory arguments are fixed UI captions or icons. Never log live input values.
            b.Click += delegate {
                if(!(host is LogForm) && text!="运行日志")AppLog.Write("点击 "+(string.IsNullOrEmpty(text)?symbol:text));
                clicked();
            }; host.Controls.Add(b); return b;
        }
    }

    internal class SnapButton : Button
    {
        protected readonly SnapUi U;
        protected string StyleName;
        readonly string glyph;
        bool hover, down;
        public SnapButton(SnapUi u, string text, string icon, string style)
        {
            U = u; Text = text; StyleName = style; glyph = icon;
            Font = (style == "primary" || style == "secondary") ? u.Strong : u.Mid;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        public void Highlight(bool active) { StyleName = active ? "record" : "normal"; Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            bool light = StyleName == "flat" || StyleName == "danger";
            Color fill = light ? BackColor : Color.White, line = light ? Color.Empty : SnapUi.Line, ink = SnapUi.Ink;
            if (StyleName == "danger") ink = SnapUi.Danger;
            if (StyleName == "record") { fill = SnapUi.Mint; line = SnapUi.Accent; ink = SnapUi.Dark; }
            if (StyleName == "primary")
            {
                fill = down ? SnapUi.Dark : hover ? Color.FromArgb(6,144,112) : Color.FromArgb(5,151,117);
                ink = Color.White; line = Color.Empty;
            }
            else if (Enabled && hover)
            {
                fill = StyleName == "danger" ? Color.FromArgb(253,235,235) : (down ? Color.FromArgb(191,237,224) : SnapUi.Mint);
                if (StyleName != "danger") ink = SnapUi.Dark;
            }
            if (!Enabled) { ink = Color.FromArgb(146,159,169); line = Color.Empty; fill = Color.FromArgb(233,238,241); }
            if (Focused && ShowFocusCues) line = SnapUi.Dark;
            U.Box(g, ClientRectangle, Height > U.P(45) ? 11 : 8, fill, line);
            int iw = String.IsNullOrEmpty(glyph) ? 0 : U.P(Height > U.P(45) ? 22 : 18);
            int tw = Text.Length == 0 ? 0 : TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            int gap = tw > 0 && iw > 0 ? U.P(7) : 0;
            int x = Math.Max(0, (Width - iw - gap - tw) / 2);
            if (iw > 0) U.Glyph(g, glyph, ink, x + iw * .5f, Height * .5f, iw / U.Scale);
            if (tw > 0)
            {
                int start = iw > 0 ? x + iw + gap : U.P(4);
                U.Text(g, Text, Font, ink, new Rectangle(start,0,iw > 0 ? Width - start : Width - 2*start, Height),
                    iw > 0 ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleCenter);
            }
        }
    }
}
