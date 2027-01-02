using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading.Tasks;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        Bitmap fastSource, fastDimmed, ratioCache;
        string ratioCacheKey;
        byte[] fastPixels;
        int fastStride;
        bool fastReady;

        Rectangle lastDetailBox, lastHintBox, lastSizeBadgeBox, lastCandBadgeBox;
        long lastMoveTick;
        static readonly long MoveFrameTicks = Stopwatch.Frequency / 120; // ~8.3ms cap to prevent 1000Hz mouse starving WM_PAINT

        static readonly Dictionary<int, Font> cachedFonts = new Dictionary<int, Font>();
        static readonly Dictionary<string, Size> cachedBadgeSizes = new Dictionary<string, Size>();

        static Font GetCachedFont(float pixelSize, bool bold)
        {
            int key = ((int)Math.Round(pixelSize * 4f) << 1) | (bold ? 1 : 0);
            Font f;
            if (!cachedFonts.TryGetValue(key, out f))
            {
                f = new Font("Microsoft YaHei UI", Math.Max(1f, pixelSize), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                cachedFonts[key] = f;
            }
            return f;
        }

        Size MeasureBadgeText(string text)
        {
            string key = ((int)Math.Round(dpi * 100)).ToString() + "|" + text;
            Size sz;
            if (!cachedBadgeSizes.TryGetValue(key, out sz))
            {
                sz = System.Windows.Forms.TextRenderer.MeasureText(text, GetCachedFont(13 * dpi, false));
                if (cachedBadgeSizes.Count > 256) cachedBadgeSizes.Clear();
                cachedBadgeSizes[key] = sz;
            }
            return sz;
        }

        bool ShouldThrottleMouseMove()
        {
            long now = Stopwatch.GetTimestamp();
            if (now - lastMoveTick < MoveFrameTicks) return true;
            lastMoveTick = now;
            return false;
        }

        unsafe void InitFastBuffers()
        {
            if (panoramic || source == null || source.Width <= 0 || source.Height <= 0) return;
            int w = source.Width, h = source.Height;
            fastStride = w * 4;
            fastSource = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            fastDimmed = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            fastPixels = new byte[fastStride * h];

            var rect = new Rectangle(0, 0, w, h);
            var srcData = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var dstSrcData = fastSource.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            var dstDimData = fastDimmed.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                byte* srcBase = (byte*)srcData.Scan0;
                int srcStride = srcData.Stride;
                byte* dsBase = (byte*)dstSrcData.Scan0;
                int dsStride = dstSrcData.Stride;
                byte* dmBase = (byte*)dstDimData.Scan0;
                int dmStride = dstDimData.Stride;
                int stride = fastStride;
                const uint shadeB = 41u * 128u;
                const uint shadeG = 20u * 128u;
                const uint shadeR = 8u * 128u;

                fixed (byte* pixBase = fastPixels)
                {
                    byte* pPix = pixBase;
                    Parallel.For(0, h, y =>
                    {
                        uint* s32 = (uint*)(srcBase + y * srcStride);
                        uint* d32 = (uint*)(dsBase + y * dsStride);
                        uint* m32 = (uint*)(dmBase + y * dmStride);
                        uint* p32 = (uint*)(pPix + y * stride);
                        for (int x = 0; x < w; x++)
                        {
                            uint px = s32[x] | 0xFF000000u;
                            d32[x] = px;
                            p32[x] = px;
                            uint b = (((px & 0xFFu) * 127u) + shadeB) >> 8;
                            uint g = ((((px >> 8) & 0xFFu) * 127u) + shadeG) >> 8;
                            uint r = ((((px >> 16) & 0xFFu) * 127u) + shadeR) >> 8;
                            m32[x] = 0xFF000000u | (r << 16) | (g << 8) | b;
                        }
                    });
                }
            }
            finally
            {
                fastDimmed.UnlockBits(dstDimData);
                fastSource.UnlockBits(dstSrcData);
                source.UnlockBits(srcData);
            }
            fastReady = true;
        }

        void DisposeFastBuffers()
        {
            fastReady = false;
            if (fastSource != null) { fastSource.Dispose(); fastSource = null; }
            if (fastDimmed != null) { fastDimmed.Dispose(); fastDimmed = null; }
            if (ratioCache != null) { ratioCache.Dispose(); ratioCache = null; }
            ratioCacheKey = null;
            fastPixels = null;
        }

        static void DrawFastRect(Graphics g, Bitmap bmp, Rectangle rect)
        {
            if (bmp == null || rect.Width <= 0 || rect.Height <= 0) return;
            var prevMode = g.CompositingMode;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(bmp, rect, rect, GraphicsUnit.Pixel);
            g.CompositingMode = prevMode;
        }

        void InvalidateGuides(Point oldPt, Point newPt)
        {
            if (!CaptureGuides) return;
            if (oldPt.X >= 0 && oldPt.Y >= 0)
            {
                Invalidate(new Rectangle(0, oldPt.Y - 1, whole.Width, 4));
                Invalidate(new Rectangle(oldPt.X - 1, 0, 4, whole.Height));
            }
            if (newPt.X >= 0 && newPt.Y >= 0)
            {
                Invalidate(new Rectangle(0, newPt.Y - 1, whole.Width, 4));
                Invalidate(new Rectangle(newPt.X - 1, 0, 4, whole.Height));
            }
        }

        void InvalidateFastHover(Rectangle oldCand, Rectangle newCand, Point oldMouse, Point newMouse)
        {
            if (panoramic || !fastReady || profileMenu || OverProfiles(oldMouse) || OverProfiles(newMouse))
            {
                Invalidate();
                return;
            }
            InvalidateGuides(oldMouse, newMouse);
            if (!lastPointerBox.IsEmpty) Invalidate(Expanded(lastPointerBox, 4));
            Invalidate(Expanded(PointerBox(), 4));
            if (!lastHintBox.IsEmpty) Invalidate(Expanded(lastHintBox, 4));
            int px = newMouse.X + U(22), py = newMouse.Y + U(26);
            if (px + U(385) > monitor.Right) px = newMouse.X - U(400);
            if (py + U(32) > monitor.Bottom) py = newMouse.Y - U(44);
            Invalidate(new Rectangle(Bound(px - 4, monitor.Left, monitor.Right), Bound(py - 4, monitor.Top, monitor.Bottom), U(420), U(40)));
            if (oldCand != newCand)
            {
                int pad = Math.Max(8, U(8));
                if (!oldCand.IsEmpty) Invalidate(Expanded(oldCand, pad));
                if (!newCand.IsEmpty) Invalidate(Expanded(newCand, pad));
                if (!lastCandBadgeBox.IsEmpty) Invalidate(Expanded(lastCandBadgeBox, 4));
            }
        }

        void InvalidateFastDrag(Rectangle oldSel, Rectangle newSel, Point oldMouse, Point newMouse)
        {
            if (panoramic || !fastReady || IsShaped)
            {
                Invalidate();
                return;
            }
            InvalidateGuides(oldMouse, newMouse);
            if (!lastPointerBox.IsEmpty) Invalidate(Expanded(lastPointerBox, 4));
            Invalidate(Expanded(PointerBox(), 4));
            if (!lastDetailBox.IsEmpty) Invalidate(Expanded(lastDetailBox, 8));
            if (!lastSizeBadgeBox.IsEmpty) Invalidate(Expanded(lastSizeBadgeBox, 6));
            int pad = Math.Max(14, U(14));
            if (!oldSel.IsEmpty && !newSel.IsEmpty)
            {
                Invalidate(Expanded(Rectangle.Union(oldSel, newSel), pad));
            }
            else
            {
                if (!oldSel.IsEmpty) Invalidate(Expanded(oldSel, pad));
                if (!newSel.IsEmpty) Invalidate(Expanded(newSel, pad));
            }
            if (!newSel.IsEmpty)
                Invalidate(new Rectangle(newSel.Left - 8, newSel.Top - U(46), U(380), U(48)));
            int detW = U(230), detH = U(280);
            Invalidate(new Rectangle(newMouse.X - detW - U(30), newMouse.Y - detH - U(30), (detW + U(30)) * 2, (detH + U(30)) * 2));
        }
    }
}
