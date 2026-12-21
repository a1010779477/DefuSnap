using System;
using System.Drawing;
using System.Windows.Forms;
namespace DefuSnap {
    internal sealed partial class EditorForm {
        bool pinWindow;
        internal void MakePinWindow(){
            TopMost=false;ShowInTaskbar=true;MinimizeBox=true;MaximizeBox=true;
            FormBorderStyle=FormBorderStyle.Sizable;
            var work=Screen.FromRectangle(area).WorkingArea;
            int w=Math.Min(work.Width-16,Math.Max(740,Math.Min((int)(work.Width*.79),Math.Max(source.Width+90,(int)(work.Width*.62)))));
            int h=Math.Min(work.Height-16,Math.Max(458,Math.Min((int)(work.Height*.80),Math.Max(source.Height+210,(int)(work.Height*.65)))));
            MinimumSize=new Size(Math.Min(710,w),Math.Min(428,h));
            Bounds=new Rectangle(work.X+(work.Width-w)/2,work.Y+(work.Height-h)/2,w,h);
            pinWindow=true;RefreshPinCanvas();
        }
        void RefreshPinCanvas(){
            if(!pinWindow || !IsHandleCreated || disposing || WindowState==FormWindowState.Minimized || ClientSize.Width<100 || ClientSize.Height<100)return;
            area=RectangleToScreen(ClientRectangle);
            PickMonitor(new Point(area.Width/2,area.Height/2));
            canvas=Rectangle.FromLTRB(0,U(55),area.Width,Math.Max(U(65),area.Height-U(119)));
            manualBar=false;Fit();LayoutTools();Invalidate();
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);RefreshPinCanvas();}
        protected override void OnMove(EventArgs e){
            base.OnMove(e);
            if(pinWindow&&IsHandleCreated&&!disposing&&WindowState!=FormWindowState.Minimized)area.Location=PointToScreen(Point.Empty);
        }
    }
}
