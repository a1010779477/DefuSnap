using System;
using System.Drawing;
using System.Windows.Forms;
namespace DefuSnap {
    internal sealed partial class EditorForm {
        bool imageWindow,canvasReady;
        internal void MakeImageWindow(){
            TopMost=false;ShowInTaskbar=true;MinimizeBox=true;MaximizeBox=true;
            FormBorderStyle=FormBorderStyle.Sizable;
            var work=Screen.FromRectangle(area).WorkingArea;
            int w=Math.Min(work.Width-16,Math.Max(740,Math.Min((int)(work.Width*.79),Math.Max(source.Width+90,(int)(work.Width*.62)))));
            int h=Math.Min(work.Height-16,Math.Max(458,Math.Min((int)(work.Height*.80),Math.Max(source.Height+210,(int)(work.Height*.65)))));
            MinimumSize=new Size(Math.Min(710,w),Math.Min(428,h));
            Bounds=new Rectangle(work.X+(work.Width-w)/2,work.Y+(work.Height-h)/2,w,h);
            imageWindow=true;RefreshImageCanvas();
        }
        void RefreshImageCanvas(){
            if(!imageWindow || !IsHandleCreated || disposing || WindowState==FormWindowState.Minimized || ClientSize.Width<100 || ClientSize.Height<100)return;
            bool fit=!canvasReady || Math.Abs(scale-FitScale())<.00001f;
            Rectangle old=canvas;
            area=RectangleToScreen(ClientRectangle);
            PickMonitor(new Point(area.Width/2,area.Height/2));
            canvas=Rectangle.FromLTRB(0,U(55),area.Width,Math.Max(U(65),area.Height-FooterHeight));
            // Fit remains automatic until the user zooms. Thereafter preserve
            // the inspected image point at the center during a window resize.
            if(fit)Fit();
            else{
                origin.X+=(canvas.Width-old.Width)*.5f;
                origin.Y+=canvas.Top-old.Top+(canvas.Height-old.Height)*.5f;
                ClampPan();
            }
            canvasReady=true;
            if(input!=null)SizeInput();
            LayoutTools();Invalidate();
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);RefreshImageCanvas();}
        protected override void OnMove(EventArgs e){
            base.OnMove(e);
            if(imageWindow&&IsHandleCreated&&!disposing&&WindowState!=FormWindowState.Minimized)area.Location=PointToScreen(Point.Empty);
        }
    }
}
