using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        TimeWatermark captureWatermark;
        TimeWatermark timeStyle;
        DateTime captureTime;
        CustomWatermark customMark;
        CustomWatermark customStyle;
        readonly CustomWatermark.Tile watermarkTile=new CustomWatermark.Tile();
        Bitmap customImage,ownedMarkImage;
        Point markStart;
        PointF markOffset;
        Rectangle markSpace;

        bool markTools;
        internal Func<TimeWatermark,CustomWatermark,bool> SaveWatermark;
        // The preset and automatic application are independent.
        // Older profiles with neither flag set use the time preset on first click.
        internal void SetWatermarkPreset(TimeWatermark clock,CustomWatermark other,DateTime time)
        {
            timeStyle=clock.Copy();
            customStyle=other.Copy();
            if(!customStyle.Enabled)timeStyle.Enabled=true;
            captureTime=time;
            if(clock.Automatic){
                ApplyStamp();
                markTools=!Toolbar.IsHidden("watermark") && CanEditWatermark;
                LayoutTools();Invalidate();
            }
        }

        internal void SetCaptureWatermark(TimeWatermark value,DateTime time)
        {
            captureWatermark=value.Enabled?value.Copy():null;
            captureTime=time;
        }
        internal void SetOtherWatermark(CustomWatermark value,Bitmap image)
        {
            watermarkTile.Dispose();
            bool usable=value.UseImage?image!=null:!String.IsNullOrWhiteSpace(value.Text);
            customMark=value.Enabled && usable && value.Transparency<100?value.Copy():null;
            customImage=customMark!=null && value.UseImage?image:null;
        }
        bool HasWatermark {get{return (captureWatermark!=null || customMark!=null) && DirectAction!="ocr";}}
        bool CanEditWatermark {get{return (!panoramic || timeStyle!=null) && DirectAction==null;}}

        void ToggleWatermark()
        {
            if(!CanEditWatermark || timeStyle==null || selection.IsEmpty || consumed || fastBusy)return;
            if(HasWatermark || markTools){
                markTools=false;
                captureWatermark=null;
                customMark=null;
                customImage=null;
                watermarkTile.Dispose();
            }else{markTools=true;ApplyStamp();}
            LayoutTools();RefreshHover();Invalidate();
        }
        void ApplyStamp(bool warn=true)
        {
                string warning=null;
                if(customStyle.Enabled){
                    if(customStyle.Transparency==100)warning="水印完全透明，请在「时间与水印」调低透明度";
                    else if(!customStyle.UseImage && String.IsNullOrWhiteSpace(customStyle.Text))
                        warning="请先在「时间与水印 → 其他水印」输入文字";
                    else if(customStyle.UseImage && ownedMarkImage==null){
                        // Read the local copy only on demand. Missing assets must
                        // never prevent ordinary screenshots or start a dialog.
                        try{ownedMarkImage=WatermarkImages.Load(customStyle.ImageKey);}
                        catch(Exception){warning="请在「时间与水印 → 其他水印」重新选择图片";}
                    }
                }
                SetCaptureWatermark(timeStyle,captureTime);
                SetOtherWatermark(customStyle,ownedMarkImage);
                if(warn && warning!=null)BadgeNote(warning);
        }

        bool SeparateClock {get{return captureWatermark!=null && customMark!=null && customMark.Repeated && !IsShaped;}}

        // Draw the time just once and use the remaining rectangle for the
        // grid. Passing null measures that same rectangle for a drag gesture.
        Rectangle DrawGridClock(Graphics g,Rectangle bounds)
        {
            Rectangle lower=bounds;
            lower.Y+=bounds.Height/3;
            lower.Height=bounds.Bottom-lower.Y;
            var clock=captureWatermark.Draw(g,lower,captureTime);
            int above=clock.Top-bounds.Top,left=clock.Left-bounds.Left;
            if((long)above*bounds.Width>=(long)left*bounds.Height)
                bounds.Height=Math.Max(1,above-Math.Min(4,above/12));
            else bounds.Width=Math.Max(1,left-Math.Min(4,left/12));
            return bounds;
        }

        // The screen, final selection and history all use the same coordinates.
        // Keep both marks above the screenshot, with the time legible on top.
        void PaintWatermarks(Graphics g,Rectangle bounds)
        {
            if(!HasWatermark || bounds.Width<1 || bounds.Height<1)return;
            if(SeparateClock){
                customMark.Draw(g,DrawGridClock(g,bounds),customImage,null,watermarkTile);
                return;
            }
            using(var shape=IsShaped?OutlineAt(bounds):null){
                if(customMark!=null)customMark.Draw(g,bounds,customImage,shape,watermarkTile);
                if(captureWatermark!=null)captureWatermark.Draw(g,bounds,captureTime,shape);
            }
        }

        bool CanAdjustWatermark(Point point,Keys modifiers)
        {
            return customMark!=null && DirectAction==null && (modifiers&Keys.Alt)!=0 &&
                (modifiers&Keys.Control)==0 && drag==Drag.None && input==null && !fastBusy &&
                !PickingColor && !ratios && trace.Count==0 && bends.Count==0 &&
                !selection.IsEmpty && canvas.Contains(point) && View(selection).Contains(point) && !OverTool(point);
        }
        bool WatermarkPointer(MouseEventArgs e,Keys modifiers)
        {
            if(!CanAdjustWatermark(e.Location,modifiers))return false;
            if(e.Button==MouseButtons.Right){
                customMark.X=customMark.Y=500;
                BadgeNote("水印已居中  ·  仅本次截图");
                return true;
            }
            if(e.Button!=MouseButtons.Left)return false;
            markStart=new Point(customMark.X,customMark.Y);
            before=selection;oldOrigin=origin;
            Point at=Local(e.Location);
            RectangleF box;
            markSpace=SeparateClock?DrawGridClock(null,selection):selection;
            using(var shape=IsShaped?OutlineAt(selection):null)
                box=customMark.Placement(markSpace,customImage,shape);
            // Grabbing any copy moves the entire group about its actual centre.
            markOffset=box.Contains(at)?new PointF(box.Left+box.Width/2-at.X,box.Top+box.Height/2-at.Y):PointF.Empty;
            drag=Drag.Watermark;
            if(IsHandleCreated && (relay==null || !relay.Routing))Capture=true;
            MoveWatermark(e.Location);RefreshHover();
            return true;
        }
        void MoveWatermark(Point point)
        {
            var local=Local(point);
            customMark.X=Bound((int)Math.Round((local.X+markOffset.X-markSpace.Left)*1000.0/markSpace.Width),0,1000);
            customMark.Y=Bound((int)Math.Round((local.Y+markOffset.Y-markSpace.Top)*1000.0/markSpace.Height),0,1000);
            Invalidate();
        }
        bool WatermarkWheel(MouseEventArgs e,Keys modifiers)
        {
            if(e.Delta==0 || !CanAdjustWatermark(e.Location,modifiers))return false;
            int steps=Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta)/120);
            if((modifiers&Keys.Shift)!=0)
                customMark.Angle=Bound(customMark.Angle+steps*5,-180,180);
            else
                customMark.Scale=Bound(customMark.Scale+steps*3,CustomWatermark.MinScale,CustomWatermark.MaxScale);
            string count=customMark.Columns*customMark.Rows>1?"   "+customMark.Columns+" × "+customMark.Rows:"";
            BadgeNote("本次水印"+count+"   ·   "+customMark.Scale+(customMark.Spacing>=0?" px":"%")+"   ·   "+customMark.Angle+"°");
            return true;
        }
    }
}
