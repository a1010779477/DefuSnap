using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        void DrawRepairBox(Graphics g)
        {
            Rectangle r=Rect(start,end);
            if(r.Width==0 || r.Height==0)return;
            using(var fill=new SolidBrush(Color.FromArgb(80,255,202,30)))
            using(var edgePen=new Pen(Color.FromArgb(255,181,0),Math.Max(1,dpi/scale))) {
                g.FillRectangle(fill,r);
                g.DrawRectangle(edgePen,r);
            }
        }

        // Sample only the selected pixels, including prior fixes and covers.
        // Keep output watermarks and editor chrome out of both OCR and preview.
        Bitmap RepairSample(Rectangle box)
        {
            var sample=new Bitmap(box.Width,box.Height,PixelFormat.Format32bppArgb);
            try {
                using(var g=Graphics.FromImage(sample)) {
                    g.CompositingMode=CompositingMode.SourceCopy;
                    g.DrawImage(source,new Rectangle(Point.Empty,box.Size),box,GraphicsUnit.Pixel);
                    g.CompositingMode=CompositingMode.SourceOver;
                    g.TranslateTransform(-box.Left,-box.Top);
                    RenderDecals(g);
                }
                return sample;
            } catch { sample.Dispose();throw; }
        }

        void OpenRepair(Rectangle box)
        {
            if(box.Width<6 || box.Height<6){BadgeNote("按住左键拖动，框住要改的字");return;}
            if(box.Width>8192 || box.Height>8192 || (long)box.Width*box.Height>4194304) {
                BadgeNote("范围太大，请一次框选一行文字");return;
            }
            if(!selection.Contains(box) || !OutlineContains(box)){BadgeNote("请在截图轮廓内框选文字");return;}
            tip=hovered=null;tipTimer.Stop();Invalidate();
            try {
                using(var sample=RepairSample(box))
                using(var dialog=new RepairDialog(sample)) {
                    dialog.TopMost=TopMost;
                    if(!ShowEditorDialog(dialog,mouse) || IsDisposed || consumed)return;
                    ApplyRepair(box,dialog.TakeResult());
                }
            } catch(Exception ex) {
                AppLog.Fault("离线改字",ex);
                BadgeNote("改字未完成，请缩小范围后重试");
            }
        }

        void ApplyRepair(Rectangle box,Bitmap patch)
        {
            if(patch==null)return;
            var previous=Snapshot();
            assets.Add(patch);
            decals.Add(new Decal{Kind=Mode.Repair,Image=patch,Size=Math.Max(box.Width,box.Height),
                X=box.Left+box.Width*.5f,Y=box.Top+box.Height*.5f});
            Remember(new Change{Overlay=previous});
            active=-1;
            AppLog.Write("离线改字 · 应用");
        }
    }
}
