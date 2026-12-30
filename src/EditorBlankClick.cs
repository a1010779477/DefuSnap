using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        // Number, pen and mask tools can create a layer on the *first* click.
        // Remember what was underneath before that click, so an actual double
        // click on an existing badge or arrow still edits its text.
        sealed class BlankClick
        {
            public Point Location;
            public Mode Tool;
            public int Time, Count;
            public Change Prior;
        }
        BlankClick blankClick;
        Change LatestChange {get{return undo.Count==0?null:undo[undo.Count-1];}}

        bool InsidePicture(Point p)
        {
            if(!canvas.Contains(p) || !View(selection).Contains(p) || OverTool(p))return false;
            if(!IsShaped)return true;
            using(var path=OutlineAt(selection))return path.IsVisible(Local(p));
        }
        void TrackBlankClick(MouseEventArgs e)
        {
            if(e.Clicks!=1 || e.Button!=MouseButtons.Left || bends.Count>0 || !InsidePicture(e.Location) ||
               DecalHit(e.Location,true)>=0)return;
            blankClick=new BlankClick{Location=e.Location,Tool=mode,Count=decals.Count,
                Time=Environment.TickCount,Prior=LatestChange};
        }
        static bool SameClickPoint(Point a,Point b)
        {
            Size s=SystemInformation.DoubleClickSize;
            return Math.Abs(a.X-b.X)<=s.Width/2 && Math.Abs(a.Y-b.Y)<=s.Height/2;
        }
        bool BeginBlankFinish(MouseEventArgs e)
        {
            var click=blankClick;
            blankClick=null;
            if(click==null || e.Button!=MouseButtons.Left || e.Clicks<2 || drag!=Drag.None ||
                mode!=click.Tool || !SameClickPoint(e.Location,click.Location) || !InsidePicture(e.Location))return false;
            if(input!=null){
                if(editing>=0 || EditingNumberNote || input.Composing || input.TextLength!=0)return false;
                EndText(false);
            }
            if(mode==Mode.Polyline && bends.Count!=1)return false;
            if(LatestChange!=click.Prior){
                var step=LatestChange;
                if(step==null || step.Overlay==null || step.Overlay.Count!=click.Count ||
                    (undo.Count>1?undo[undo.Count-2]:null)!=click.Prior)return false;
            }
            blankClick=click;
            // Complete on release like the selection tool. Releasing the second
            // click must not reach the window behind the screenshot.
            down=e.Location;before=selection;oldOrigin=origin;drag=Drag.Confirm;
            if(IsHandleCreated && (relay==null || !relay.Routing))Capture=true;
            Invalidate();
            return true;
        }
        void FinishBlankClick(MouseEventArgs e)
        {
            var click=blankClick;
            blankClick=null;drag=Drag.None;
            if(Capture)Capture=false;
            if(click==null || !SameClickPoint(e.Location,down) || !InsidePicture(e.Location)){
                LayoutTools();RefreshHover();Invalidate();return;
            }
            // A drag or lost capture must not remove a cover. Only discard the
            // first click, including its number increment, once release confirms.
            if(mode==Mode.Polyline)bends.Clear();
            if(LatestChange!=click.Prior){
                var step=LatestChange;
                decals=step.Overlay;numberNext=step.Next;active=-1;
                undo.RemoveAt(undo.Count-1);
            }
            Finish(false);
        }
        void EmptyCaptionDown(object sender,MouseEventArgs e)
        {
            // A new empty input can own the second press instead of the canvas.
            if(blankClick==null || sender!=input || e.Button!=MouseButtons.Left ||
               unchecked((uint)(Environment.TickCount-blankClick.Time))>SystemInformation.DoubleClickTime)return;
            var p=new Point(input.Left+e.X,input.Top+e.Y);
            BeginBlankFinish(new MouseEventArgs(e.Button,2,p.X,p.Y,0));
        }
    }
}
