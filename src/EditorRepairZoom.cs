using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        PointF beforeRepairOrigin;
        Rectangle beforeRepairCanvas,beforeRepairSelection;
        float beforeRepairScale;
        bool beforeRepairFit;
        bool CanPanView {get{return panoramic || (mode==Mode.Repair && scale>1);}}
        bool RepairPanAt(Point p,Keys modifiers)
        {
            return mode==Mode.Repair && CanPanView && modifiers==Keys.Control &&
                canvas.Contains(p) && !OverTool(p) && (View(selection).Contains(p) || !RepairFits);
        }

        const string ZoomHint="按住 Ctrl，滚动滚轮缩放图片";
        const string PanHint="按住 Ctrl，用鼠标左键拖动图片";
        const int HintHold=2300,HintFade=350;
        Timer repairHintTimer;
        string repairHint;
        int repairHintStart;
        Rectangle repairHintBox;
        bool repairOverflow;

        void HideRepairHint()
        {
            if(repairHint==null)return;
            repairHintTimer.Stop();
            repairHint=null;
            if(!repairHintBox.IsEmpty)Invalidate(Expanded(repairHintBox,2));
            repairHintBox=Rectangle.Empty;
        }
        void ShowRepairHint(string text)
        {
            HideRepairHint();
            if(repairHintTimer==null){
                repairHintTimer=new Timer();
                repairHintTimer.Tick+=delegate{FadeRepairHint(Environment.TickCount);};
            }
            repairHint=text;
            repairHintStart=Environment.TickCount;
            repairHintTimer.Interval=HintHold;
            repairHintTimer.Start();
        }
        void FadeRepairHint(int now)
        {
            if(repairHint==null)return;
            if(unchecked(now-repairHintStart)>=HintHold+HintFade){HideRepairHint();return;}
            repairHintTimer.Interval=35;
            if(!repairHintBox.IsEmpty)Invalidate(Expanded(repairHintBox,2));
        }
        bool RepairFits
        {
            get { return Rectangle.Intersect(canvas,PointerMonitor()).Contains(View(selection)); }
        }

        // This overlay has no control, focus or hit area. Keep it clear of both
        // the active pointer and the tool panels, and out of all image exports.
        void PaintRepairHint(Graphics g)
        {
            if(repairHint==null || mode!=Mode.Repair || drag!=Drag.None || input!=null || fastBusy)return;
            int elapsed=unchecked(Environment.TickCount-repairHintStart);
            int alpha=Bound((HintHold+HintFade-elapsed)*255/HintFade,0,255);
            if(alpha==0)return;
            if(repairHintBox.IsEmpty){
                var visible=Rectangle.Intersect(canvas,PointerMonitor());
                int w;
                using(var font=new Font("Microsoft YaHei UI",14*dpi,GraphicsUnit.Pixel))
                    w=Math.Min(visible.Width-U(12),TextRenderer.MeasureText(repairHint,font).Width+U(22));
                if(w<=0)return;
                int h=U(34);
                for(int side=0;side<2;side++){
                    var box=new Rectangle(visible.Left+(visible.Width-w)/2,
                        side==0?visible.Top+U(16):visible.Bottom-U(16)-h,w,h);
                    if(!visible.Contains(box) || Expanded(box,U(24)).Contains(mouse) ||
                        box.IntersectsWith(lastPointerBox) || pointerObstacles.Exists(r=>r.IntersectsWith(Expanded(box,U(6)))))continue;
                    repairHintBox=box;
                    break;
                }
            }
            if(repairHintBox.IsEmpty)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            FillRound(g,repairHintBox,U(9),Color.FromArgb(alpha*badgeInk.A/255,badgeInk));
            Label(g,repairHint,repairHintBox,Color.FromArgb(alpha,Color.White),14);
        }

        // The editor can switch tools by button, keyboard or a toolbar change.
        // Retain the view on entry, independently of the editable image/undo stack.
        void SyncRepairView()
        {
            if(beforeRepairScale>0){
                if(mode==Mode.Repair && selection==beforeRepairSelection){
                    repairHintBox=Rectangle.Empty;
                    if(repairOverflow && RepairFits){
                        repairOverflow=false;
                        if(repairHint==PanHint)HideRepairHint();
                    }
                    return;
                }
                HideRepairHint();
                repairOverflow=false;
                if(!panoramic){
                    origin=PointF.Empty;scale=1;space=false;
                }else if(selection==beforeRepairSelection){
                    if(canvas!=beforeRepairCanvas && beforeRepairFit)Fit();
                    else{
                        scale=beforeRepairScale;
                        origin=beforeRepairOrigin;
                        if(canvas!=beforeRepairCanvas){
                            origin.X+=canvas.Left-beforeRepairCanvas.Left+(canvas.Width-beforeRepairCanvas.Width)*.5f;
                            origin.Y+=canvas.Top-beforeRepairCanvas.Top+(canvas.Height-beforeRepairCanvas.Height)*.5f;
                            ClampPan();
                        }
                    }
                }
                beforeRepairScale=0;
            }
            if(mode!=Mode.Repair)return;
            beforeRepairScale=scale;
            beforeRepairOrigin=origin;
            beforeRepairCanvas=canvas;
            beforeRepairSelection=selection;
            beforeRepairFit=panoramic && Math.Abs(scale-FitScale())<.00001f;
            ShowRepairHint(ZoomHint);
        }

        bool RepairWheel(MouseEventArgs e,Keys modifiers)
        {
            if(mode!=Mode.Repair || (modifiers&Keys.Control)==0)return false;
            if(e.Delta!=0 && drag==Drag.None && input==null && !fastBusy &&
                canvas.Contains(e.Location) && !OverTool(e.Location) && View(selection).Contains(e.Location)){
                Zoom(scale*(float)Math.Pow(1.25,e.Delta/120.0),e.Location);
                RefreshHover();
            }
            return true;
        }

        // Unlike Fit, zooming a small image must not re-center it under the pointer.
        // Keep part of the selection reachable. Allow an outer edge to move
        // clear of the fixed toolbar even for a full desktop selection.
        void ClampRepairView(bool zoom)
        {
            float pad=zoom?1:U(36);
            float x=Math.Min(pad,selection.Width*scale),y=Math.Min(pad,selection.Height*scale);
            origin.X=Math.Min(canvas.Right-x-selection.Left*scale,Math.Max(canvas.Left+x-selection.Right*scale,origin.X));
            origin.Y=Math.Min(canvas.Bottom-y-selection.Top*scale,Math.Max(canvas.Top+y-selection.Bottom*scale,origin.Y));
            if(!panoramic){
                int side=scale>1?U(24):0;
                int margin=scale>1?Math.Min(canvas.Height/3,bar.Height+pop.Height+U(56)):0;
                origin.X=Math.Min(side,Math.Max(canvas.Right-whole.Width*scale-side,origin.X));
                origin.Y=Math.Min(margin,Math.Max(canvas.Bottom-whole.Height*scale-margin,origin.Y));
            }
        }

        // Draw only the visible portion. A zoomed multi-monitor desktop or long
        // screenshot can easily exceed the bounds of a GDI+ destination bitmap.
        void PaintRepairPixels(Graphics g,Rectangle bounds)
        {
            if(!panoramic && !View(whole).Contains(canvas))
                using(var back=new SolidBrush(Color.FromArgb(30,39,54)))g.FillRectangle(back,canvas);
            var part=Rect(Local(canvas.Location),Local(new Point(canvas.Right,canvas.Bottom)));
            part.Inflate(1,1);
            part.Intersect(bounds);
            if(part.Width<=0 || part.Height<=0)return;
            var saved=g.Save();
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.TranslateTransform(origin.X,origin.Y);
            g.ScaleTransform(scale,scale);
            g.DrawImage(source,part,part,GraphicsUnit.Pixel);
            g.Restore(saved);
        }
    }
}
