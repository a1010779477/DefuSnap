using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        struct RepairLine
        {
            internal Rectangle Box;
            internal string Text;
        }

        readonly List<RepairLine> repairLines = new List<RepairLine>();
        int hoveredRepairLine = -1;
        CancellationTokenSource repairScanCts;
        Rectangle repairScannedSelection;
        int repairScannedDecals = -1;

        void CancelRepairLineScan()
        {
            if (repairScanCts != null)
            {
                try { repairScanCts.Cancel(); } catch { }
                repairScanCts.Dispose();
                repairScanCts = null;
            }
            hoveredRepairLine = -1;
        }

        void StartRepairLineScan(bool force = false)
        {
            if (selection.IsEmpty || selection.Width < 16 || selection.Height < 16 || IsDisposed || disposing) return;
            if (!force && repairLines.Count > 0 && repairScannedSelection == selection && repairScannedDecals == decals.Count) return;
            CancelRepairLineScan();
            if (force) repairLines.Clear();
            repairScannedSelection = selection;
            repairScannedDecals = decals.Count;

            Rectangle targetSel = selection;
            int targetDecals = decals.Count;
            Bitmap sample;
            try { sample = RepairSample(targetSel); }
            catch { return; }

            var cts = repairScanCts = new CancellationTokenSource();
            Task.Run(delegate
            {
                try
                {
                    var layout = new OcrLayout();
                    string text = OcrWorker.RecognizeWithLayout(sample, cts.Token, layout, false);
                    var lines = BuildRepairLines(text, layout, targetSel);
                    if (cts.IsCancellationRequested || IsDisposed || disposing) return;
                    BeginInvoke(new Action(delegate
                    {
                        if (cts != repairScanCts || IsDisposed || disposing || mode != Mode.Repair || selection != targetSel || decals.Count != targetDecals) return;
                        repairLines.Clear();
                        repairLines.AddRange(lines);
                        UpdateRepairLineHover();
                        Invalidate();
                    }));
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { AppLog.Fault("改字自动识别文字行", ex); }
                finally
                {
                    sample.Dispose();
                }
            });
        }

        static List<RepairLine> BuildRepairLines(string text, OcrLayout layout, Rectangle sel)
        {
            var result = new List<RepairLine>();
            if (string.IsNullOrEmpty(text) || layout == null || layout.Glyphs.Count == 0) return result;
            int len = text.Length;
            int pos = 0;
            int glyphIdx = 0;
            int glyphCount = layout.Glyphs.Count;
            while (pos < len)
            {
                int nl = text.IndexOf('\n', pos);
                int lineEnd = nl < 0 ? len : nl;
                int nextPos = nl < 0 ? len : nl + 1;
                string rawLine = text.Substring(pos, lineEnd - pos).Trim('\r', ' ', '\t');

                while (glyphIdx < glyphCount && layout.Glyphs[glyphIdx].Offset < pos) glyphIdx++;
                int lineStartGlyph = glyphIdx;
                while (glyphIdx < glyphCount && layout.Glyphs[glyphIdx].Offset < lineEnd) glyphIdx++;
                int lineEndGlyph = glyphIdx;

                // Split long lines at Chinese colon (often Bold title + Regular body) or wide horizontal gaps
                int segStartG = lineStartGlyph;
                while (segStartG < lineEndGlyph)
                {
                    int segEndG = segStartG + 1;
                    while (segEndG < lineEndGlyph)
                    {
                        var prevG = layout.Glyphs[segEndG - 1];
                        var currG = layout.Glyphs[segEndG];
                        float hRef = Math.Max(8f, Math.Min(prevG.Box.Height, currG.Box.Height));
                        float gap = currG.Box.Left - prevG.Box.Right;
                        bool afterColon = prevG.Offset < len && text[prevG.Offset] == '：' && (lineEndGlyph - segStartG) >= 12;
                        if (gap > hRef * 1.8f || afterColon) break;
                        segEndG++;
                    }
                    int tStart = layout.Glyphs[segStartG].Offset;
                    int tEnd = segEndG < lineEndGlyph ? layout.Glyphs[segEndG].Offset : lineEnd;
                    string segText = text.Substring(tStart, Math.Max(0, tEnd - tStart)).Trim('\r', ' ', '\t');
                    float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                    int hits = 0;
                    for (int k = segStartG; k < segEndG; k++)
                    {
                        var b = layout.Glyphs[k].Box;
                        if (b.Width > 0 && b.Height > 0)
                        {
                            if (b.Left < minX) minX = b.Left;
                            if (b.Top < minY) minY = b.Top;
                            if (b.Right > maxX) maxX = b.Right;
                            if (b.Bottom > maxY) maxY = b.Bottom;
                            hits++;
                        }
                    }
                    if (hits > 0 && !string.IsNullOrWhiteSpace(segText))
                    {
                        int h = Math.Max(8, (int)Math.Ceiling(maxY - minY));
                        int padX = Math.Max(4, Math.Min(10, h / 3));
                        int padY = Math.Max(2, Math.Min(6, h / 4));
                        Rectangle box = Rectangle.FromLTRB(
                            Math.Max(sel.Left, sel.Left + (int)Math.Floor(minX) - padX),
                            Math.Max(sel.Top, sel.Top + (int)Math.Floor(minY) - padY),
                            Math.Min(sel.Right, sel.Left + (int)Math.Ceiling(maxX) + padX),
                            Math.Min(sel.Bottom, sel.Top + (int)Math.Ceiling(maxY) + padY)
                        );
                        if (box.Width >= 6 && box.Height >= 6)
                            result.Add(new RepairLine { Box = box, Text = segText });
                    }
                    segStartG = segEndG;
                }
                pos = nextPos;
            }
            return result;
        }

        int RepairLineAt(Point sourcePt)
        {
            if (repairLines.Count == 0) return -1;
            int best = -1;
            long bestArea = long.MaxValue;
            for (int i = 0; i < repairLines.Count; i++)
            {
                var r = repairLines[i].Box;
                if (r.Contains(sourcePt))
                {
                    long area = (long)r.Width * r.Height;
                    if (area < bestArea) { bestArea = area; best = i; }
                }
            }
            return best;
        }

        void UpdateRepairLineHover()
        {
            int next = (mode == Mode.Repair && drag == Drag.None && !repairLasso && !OverTool(mouse) && repairLines.Count > 0)
                ? RepairLineAt(Local(mouse)) : -1;
            if (next != hoveredRepairLine)
            {
                hoveredRepairLine = next;
                Invalidate();
            }
        }

        void PaintRepairLines(Graphics g)
        {
            if (mode != Mode.Repair || repairLines.Count == 0 || drag == Drag.Mark) return;
            float unit = Math.Max(0.75f, dpi) / scale;
            using (var normalPen = new Pen(Color.FromArgb(95, 25, 128, 246), 1f * unit) { DashStyle = DashStyle.Dash })
            using (var hotFill = new SolidBrush(Color.FromArgb(42, 25, 128, 246)))
            using (var hotPen = new Pen(Color.FromArgb(225, 25, 128, 246), 1.6f * unit))
            {
                for (int i = 0; i < repairLines.Count; i++)
                {
                    Rectangle r = repairLines[i].Box;
                    if (i == hoveredRepairLine)
                    {
                        g.FillRectangle(hotFill, r);
                        g.DrawRectangle(hotPen, r);
                    }
                    else
                    {
                        g.DrawRectangle(normalPen, r);
                    }
                }
            }
        }
    }
}
