using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DefuSnap
{
    internal sealed partial class PinShelf
    {
        PinShelf previewShelf;
        bool borrowed, previewPending;
        internal readonly bool PreviewOnly;
        internal int TopOffset, Percent = 100;

        public void SetLayout(int top, int percent)
        {
            if (disposed) return;
            top = Math.Max(0, Math.Min(200,top));
            percent = Math.Max(55, Math.Min(180,percent));
            if (top == TopOffset && percent == Percent) return;
            TopOffset = top; Percent = percent;
            if (Active && strip.Visible && !Capturing) {
                strip.CancelPreview();
                strip.Draw();
            }
        }

        // The preview has its own click-through HWND. Existing thumbnails are
        // shared by reference, preserving originals and the user's scroll position.
        public void PreviewLayout(int style, int top, int percent, bool showHints, bool linkDrag)
        {
            if (disposed || PreviewOnly) return;
            style = Math.Max(0, Math.Min(Styles.Length-1,style));
            top = Math.Max(0, Math.Min(200,top));
            percent = Math.Max(55, Math.Min(180,percent));
            if (previewShelf == null) {
                AppLog.Stage("晾衣架设置预览","开始生成",-1,0,0);
                long from=PreviewTrace.Now;
                var demo = new PinShelf(true);
                try {
                    demo.style = style;
                    demo.LinkDrag=linkDrag;
                    demo.showHints = showHints;
                    demo.SetLayout(top,percent);
                    if (Pages.Exists(page=>!page.DesktopOnly)) {
                        demo.borrowed = true;
                        demo.Pages.AddRange(Pages);
                        demo.strip.First = strip.First;
                    } else {
                        for (int i=0; i<5; i++)
                            using (var picture = Sample(i)) demo.Pages.Add(new PinnedPage(i+1,picture));
                    }
                    if (strip.Visible || beforeSuspend) resume = true;
                    previewShelf = demo;
                    RefreshVisibility();
                    AppLog.Stage("晾衣架设置预览","布局就绪",PreviewTrace.Now-from,0,0);
                    demo.strip.Open(false);
                    demo.clock.Start();
                } catch {
                    previewShelf = null; demo.Dispose(); RefreshVisibility(); throw;
                }
                return;
            }
            var view = previewShelf;
            // Keep one render pending during rapid slider changes. For a height
            // adjustment only, move the existing surface without decoding pixels.
            if (style != view.style || percent != view.Percent || showHints != view.showHints || linkDrag!=view.LinkDrag)
                view.previewPending = true;
            view.style = style; view.Percent = percent; view.showHints=showHints; view.LinkDrag=linkDrag;
            if (top != view.TopOffset) {
                view.TopOffset = top;
                if (!view.previewPending) view.strip.Reposition();
            }
        }

        void ClosePreview()
        {
            if (previewShelf == null) return;
            var view = previewShelf;
            previewShelf = null;
            view.Dispose();
        }
        public void EndPreview()
        {
            if (previewShelf == null) return;
            ClosePreview();
            RefreshVisibility();
        }

        // Demonstration cards live only in the preview, never in history or on disk.
        static Bitmap Sample(int i)
        {
            var size = new Size[]{new Size(320,210),new Size(188,228),new Size(304,198),new Size(210,226),new Size(324,190)}[i];
            var b = new Bitmap(size.Width,size.Height,PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int w=b.Width, h=b.Height;
                using (var coral = new SolidBrush(Color.FromArgb(249,137,110)))
                using (var mint = new SolidBrush(Color.FromArgb(46,184,158)))
                using (var gold = new SolidBrush(Color.FromArgb(255,200,87)))
                using (var blue = new SolidBrush(Color.FromArgb(90,134,231)))
                using (var navy = new SolidBrush(Color.FromArgb(29,54,85)))
                using (var grey = new SolidBrush(Color.FromArgb(211,226,239))) {
                    g.Clear(Color.FromArgb(251,253,255));
                    switch (i) {
                        case 0:
                            using(var sky=new LinearGradientBrush(new Rectangle(0,0,w,h), Color.FromArgb(107,182,248),
                                                                           Color.FromArgb(255,220,149),90f))
                                g.FillRectangle(sky,0,0,w,h);
                            g.FillEllipse(gold,194,30,72,72);
                            g.FillPolygon(blue,new Point[]{new Point(0,h),new Point(0,112),new Point(48,72),
                                new Point(151,165),new Point(244,110),new Point(w,157),new Point(w,h)});
                            g.FillPolygon(navy,new Point[]{new Point(0,h),new Point(0,149),new Point(88,119),
                                new Point(187,177),new Point(281,133),new Point(w,153),new Point(w,h)});
                            break;
                        case 1:
                            g.FillRectangle(navy,18,20,94,14); g.FillRectangle(grey,18,46,141,7);
                            for(int j=0;j<4;j++) {
                                int y=72+j*37;
                                g.FillEllipse(j<2 ? mint : grey,18,y,22,22);
                                if(j<2) using(var p=new Pen(Color.White,3))
                                    g.DrawLines(p,new Point[]{new Point(23,y+11),new Point(28,y+16),new Point(35,y+6)});
                                g.FillRectangle(j<2 ? navy:blue,53,y+6,j%2==0?97:113,9);
                            }
                            break;
                        case 2:
                            g.Clear(navy.Color);
                            using(var p=new Pen(Color.FromArgb(48,255,255,255),1)) {
                                for(int x=12;x<w;x+=24)g.DrawLine(p,x,0,x,h);
                                for(int y=8;y<h;y+=24)g.DrawLine(p,0,y,w,y);
                            }
                            using(var p=new Pen(Color.White,3)) {
                                g.DrawLine(p,12,133,w-12,133);g.DrawLine(p,151,18,151,h-12);
                            }
                            using(var p=new Pen(mint.Color,7))
                                g.DrawBezier(p,36,17,101,228,201,228,266,17);
                            g.FillEllipse(gold,144,168,14,14);
                            break;
                        case 3:
                            g.FillRectangle(navy,21,20,89,14);
                            g.FillRectangle(grey,21,44,156,8);
                            g.FillPie(mint,38,71,135,135,-90,155);
                            g.FillPie(blue,38,71,135,135,65,142);
                            g.FillPie(coral,38,71,135,135,207,63);
                            g.FillEllipse(Brushes.White,69,102,73,73);
                            break;
                        default:
                            g.FillRectangle(navy,20,17,104,15);
                            g.FillRectangle(grey,20,45,198,7);
                            int col=0;
                            foreach (int bh in new int[]{40,76,52,91,66,110,90}) {
                                g.FillRectangle(col==5 ? coral : col%2==0 ? mint : blue,20+col*42,h-18-bh,29,bh);
                                col++;
                            }
                            break;
                    }
                }
            }
            return b;
        }
    }
}
