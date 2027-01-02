using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // WinForms double buffering otherwise turns a thin crosshair's update
        // region into its bounding rectangle (the entire virtual desktop).
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern int GetUpdateRgn(IntPtr hwnd,IntPtr region,bool erase);
        // The framework default is 225 x 96. Above that limit WinForms
        // allocates and destroys a desktop-sized DIB on every WM_PAINT.
        Size previousBufferLimit,captureBufferLimit;
        void ReuseCaptureBuffer(){
            if(panoramic || !captureBufferLimit.IsEmpty)return;
            var context=BufferedGraphicsManager.Current;
            previousBufferLimit=context.MaximumBuffer;
            var needed=new Size(Math.Max(previousBufferLimit.Width,ClientSize.Width+1),
                                Math.Max(previousBufferLimit.Height,ClientSize.Height+1));
            if(needed==previousBufferLimit)return;
            context.MaximumBuffer=needed;
            captureBufferLimit=needed;
        }
        void ReleaseCaptureBuffer(){
            if(captureBufferLimit.IsEmpty)return;
            var context=BufferedGraphicsManager.Current;
            if(context.MaximumBuffer==captureBufferLimit)context.MaximumBuffer=previousBufferLimit;
            captureBufferLimit=Size.Empty;
        }
        Region captureClip;
        bool PaintCaptureRegion(ref Message message)
        {
            IntPtr handle=CreateRectRgn(0,0,0,0);
            if(handle==IntPtr.Zero)return false;
            Region clip=null;
            try{
                if(GetUpdateRgn(message.HWnd,handle,false)!=3)return false;
                clip=Region.FromHrgn(handle);
            }finally{DeleteObject(handle);}
            var previous=captureClip;
            using(clip){
                captureClip=clip;
                try{base.WndProc(ref message);}
                finally{captureClip=previous;}
            }
            return true;
        }
        bool PartialCapturePaint {
            get{return !panoramic && !IsShaped && mode==Mode.Select && !profileMenu &&
                status==null && repairHint==null && decals.Count==0 && !HasWatermark &&
                (drag==Drag.None && selection.IsEmpty || drag==Drag.New || drag==Drag.Resize || drag==Drag.Move);}
        }
        Point HintPosition(){
            int x=mouse.X+U(22),y=mouse.Y+U(26);
            if(x+U(385)>monitor.Right)x=mouse.X-U(400);
            if(y+U(32)>monitor.Bottom)y=mouse.Y-U(44);
            return new Point(x,y);
        }
        Bitmap frozenPreview;
        bool previewUnavailable;
        void DrawFrozen(Graphics g,Rectangle area){
            // GDI+ converts an RGB desktop on every draw, even for a tiny clip.
            // Keep the original pixels for recognition and export.
            if(captureClip!=null && frozenPreview==null && !previewUnavailable &&
                source.PixelFormat==System.Drawing.Imaging.PixelFormat.Format32bppRgb){
                try{frozenPreview=source.Clone(whole,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);}
                catch(OutOfMemoryException){previewUnavailable=true;}
            }
            var image=frozenPreview??source;
            if(area==whole)g.DrawImageUnscaled(image,0,0);
            else g.DrawImage(image,area,area,GraphicsUnit.Pixel);
        }
        void DirtyGuides(Region region,Point p){
            if(!CaptureGuides)return;
            region.Union(new Rectangle(p.X-1,0,4,whole.Height));
            region.Union(new Rectangle(0,p.Y-1,whole.Width,4));
        }
        void DirtyFrame(Region region,Rectangle box){
            if(box.Width<=0 || box.Height<=0)return;
            int pad=U(12)+3;
            using(var frame=new Region(Expanded(box,pad))){
                if(box.Width>2*pad && box.Height>2*pad)frame.Exclude(Expanded(box,-pad));
                region.Union(frame);
            }
        }
        Region CaptureChanges(Point previous,Rectangle old,Rectangle next)
        {
            bool hover=drag==Drag.None;
            if(hover){old=InsideRatio(old,ratio);next=InsideRatio(next,ratio);}
            var dirty=new Region();
            dirty.MakeEmpty();
            if(old!=next){
                if(old.Width>0 && old.Height>0)dirty.Union(old);
                if(next.Width>0 && next.Height>0)dirty.Xor(next);
                DirtyFrame(dirty,old);DirtyFrame(dirty,next);
            }
            DirtyGuides(dirty,previous);DirtyGuides(dirty,mouse);
            if(!lastPointerBox.IsEmpty)dirty.Union(Expanded(lastPointerBox,3));
            // Keep the same obstacle order as DrawCanvas for the coordinate badge.
            foreach(var box in pointerObstacles)if(box!=RatioBox())dirty.Union(Expanded(box,U(2)+3));
            pointerObstacles.Clear();
            if(hover){
                if(targets!=null && next.Width>0 && next.Height>0){
                    var visible=Rectangle.Intersect(next,monitor);
                    pointerObstacles.Add(BadgeBounds(CandidateLabel(next),new Point(visible.Left+U(8),visible.Top+U(8))));
                }
                pointerObstacles.Add(RatioBox());
                pointerObstacles.Add(BadgeBounds(SelectionHint(),HintPosition()));
            }else if(next.Width>0 && next.Height>0){
                pointerObstacles.Add(BadgeBounds(next.Width+" × "+next.Height,new Point(next.Left,next.Top-U(38))));
            }
            if(ShowingDetail){
                var frame=DetailFrame();
                if(!frame.IsEmpty)pointerObstacles.Add(frame);
            }
            foreach(var box in pointerObstacles)if(box!=RatioBox())dirty.Union(Expanded(box,U(2)+3));
            dirty.Union(Expanded(PointerBox(),3));
            dirty.Intersect(whole);
            return dirty;
        }
        void InvalidateCapture(Point previous,Rectangle old,Rectangle next){
            using(var dirty=CaptureChanges(previous,old,next))Invalidate(dirty);
        }
    }
}
