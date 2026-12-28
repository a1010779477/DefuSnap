using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal static int TestRepairZoom260()
        {
            int count=0;
            Action<bool,string> check=delegate(bool ok,string reason){
                if(!ok)throw new InvalidOperationException("Repair zoom: "+reason);
                count++;
            };
            Func<Point,int,MouseEventArgs> wheel=(p,delta)=>new MouseEventArgs(MouseButtons.None,0,p.X,p.Y,delta);
            Func<int,int,MouseEventArgs> left=(x,y)=>new MouseEventArgs(MouseButtons.Left,1,x,y,0);
            var originalToolbar=Toolbar;
            try{
                Toolbar=new ToolbarLayout();
                var bounds=new Rectangle(0,0,1280,760);
                using(var f=new EditorForm(new Bitmap(bounds.Width,bounds.Height),bounds,false)){
                    var original=new Rectangle(120,110,600,318);
                    f.selection=original;
                    f.monitor=bounds;f.dpi=1;f.LayoutTools();
                    var anchor=new Point(335,222);
                    f.mouse=anchor;
                    using(var g=Graphics.FromImage(f.source))g.Clear(Color.AliceBlue);
                    f.source.SetPixel(anchor.X,anchor.Y,Color.OrangeRed);
                    check(!f.RepairWheel(wheel(anchor,120),Keys.Control) && f.scale==1,"select mode unchanged");
                    f.InvokeTool("Repair");
                    Rectangle bar=f.bar,pop=f.pop;
                    check(f.repairHint==ZoomHint && f.repairHintTimer.Enabled && !f.RepairPanAt(anchor,Keys.Control),
                        "entry explains zoom and keeps the original capture stationary");
                    using(var frame=new Bitmap(bounds.Width,bounds.Height))
                    using(var g=Graphics.FromImage(frame)){
                        int controls=f.Controls.Count;
                        f.DrawEditor(new PaintEventArgs(g,bounds));
                        var note=f.repairHintBox;
                        check(!note.IsEmpty && bounds.Contains(note) && !note.IntersectsWith(bar) && !note.IntersectsWith(pop) &&
                            !note.Contains(anchor) && !f.OverTool(note.Location) && f.Controls.Count==controls,
                            "entry tip is painted without a control or a hit target");
                        f.OnMouseMove(wheel(note.Location,0));
                        check(f.repairHint==null && !f.repairHintTimer.Enabled,"moving close dismisses the overlay");
                        f.OnMouseMove(wheel(anchor,0));
                    }
                    check(!f.RepairWheel(wheel(anchor,120),Keys.None) && f.scale==1,"unmodified wheel");
                    f.RepairWheel(wheel(bar.Location,120),Keys.Control);
                    check(f.scale==1,"toolbar is not part of the image");
                    f.RepairWheel(wheel(anchor,120),Keys.Control);
                    check(f.scale==1.25f && f.Local(anchor)==anchor,"cursor stays over the same source point");
                    check(f.repairHint==null && f.RepairFits,"no pan tip while the image fits");
                    f.RepairWheel(wheel(anchor,2400),Keys.Control);
                    check(f.scale==8 && f.Local(anchor)==anchor && f.selection==original,"eight times without resampling the selection");
                    check(f.repairHint==PanHint && !f.RepairFits && !f.RepairPanAt(pop.Location,Keys.Control),
                        "image overflows, panels stay clickable");
                    f.FadeRepairHint(unchecked(f.repairHintStart+HintHold));
                    check(f.repairHintTimer.Interval<100 && f.repairHint==PanHint,"fade begins after hold");
                    f.FadeRepairHint(unchecked(f.repairHintStart+HintHold+HintFade));
                    f.RepairWheel(wheel(anchor,-120),Keys.Control);
                    f.RepairWheel(wheel(anchor,120),Keys.Control);
                    check(f.repairHint==null && !f.repairHintTimer.Enabled,"no repeated reminder while still outside");
                    check(f.bar==bar && f.pop==pop && f.FindButton(new Point(pop.X+12,pop.Y+12))!=null,"stationary toolbar");
                    using(var shown=new Bitmap(bounds.Width,bounds.Height))
                    using(var g=Graphics.FromImage(shown)){
                        f.DrawCanvas(g);
                        check(shown.GetPixel(anchor.X+3,anchor.Y+3).ToArgb()==Color.OrangeRed.ToArgb() &&
                            shown.GetPixel(anchor.X+9,anchor.Y+3).ToArgb()==Color.AliceBlue.ToArgb(),"zoom displays source pixel boundaries");
                    }
                    var box=new Rectangle(anchor.X-10,anchor.Y-7,23,15);
                    Rectangle screen=f.View(box);
                    f.BeginPointer(new MouseEventArgs(MouseButtons.Left,1,screen.Right,screen.Bottom,0));
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,screen.Left,screen.Top,0));
                    f.RepairWheel(wheel(anchor,-120),Keys.Control);
                    check(f.drag==Drag.Mark && Rect(f.start,f.end)==box && f.scale==8,"precise reverse rectangle and no mid-drag zoom");
                    f.Back();
                    f.InvokeTool("repairLasso");
                    f.BeginPointer(new MouseEventArgs(MouseButtons.Left,1,screen.X,screen.Y,0));
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,screen.Right,screen.Y,0));
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,screen.Right,screen.Bottom,0));
                    Rectangle lasso;
                    var path=f.RepairPolygon(out lasso);
                    check(lasso==box && path!=null && path.Length==3 && path[2]==new Point(box.Width,box.Height),
                        "lasso stores original pixel coordinates");
                    f.Back();
                    using(var sample=f.RepairSample(box))
                    using(var output=f.FlattenSelection(true)){
                        check(sample.Size==box.Size && output.Size==original.Size &&
                            sample.GetPixel(10,7).ToArgb()==output.GetPixel(anchor.X-original.Left,anchor.Y-original.Top).ToArgb(),
                            "preview and export keep original resolution");
                    }
                    var patch=f.RepairSample(box);
                    patch.SetPixel(10,7,Color.Teal);
                    f.ApplyRepair(box,patch);
                    using(var shown=new Bitmap(bounds.Width,bounds.Height))
                    using(var g=Graphics.FromImage(shown))
                    using(var output=f.FlattenSelection(true)){
                        f.DrawCanvas(g);
                        check(shown.GetPixel(anchor.X+3,anchor.Y+3).ToArgb()==Color.Teal.ToArgb() &&
                            output.GetPixel(anchor.X-original.Left,anchor.Y-original.Top).ToArgb()==Color.Teal.ToArgb(),
                            "applied patch aligns with the magnified pixel and the export");
                    }
                    f.Undo(false);
                    check(f.scale==8 && f.decals.Count==0 && f.Local(anchor)==anchor,"undo image change without losing zoom");
                    Message msg=new Message();
                    check(f.ProcessCmdKey(ref msg,Keys.Space) && f.space,"Space starts view movement");
                    f.BeginPointer(new MouseEventArgs(MouseButtons.Left,1,anchor.X,anchor.Y,0));
                    f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,anchor.X+80,anchor.Y+32,0));
                    check(f.drag==Drag.Pan && f.Local(anchor)==new Point(anchor.X-10,anchor.Y-4),"pan in source pixels");
                    f.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,anchor.X+80,anchor.Y+32,0));
                    f.OnKeyUp(new KeyEventArgs(Keys.Space));
                    f.RepairWheel(wheel(anchor,-2400),Keys.Control);
                    check(f.scale==1 && f.origin==PointF.Empty && !f.CanPanView,"desktop returns to original resolution");
                    f.RepairWheel(wheel(anchor,480),Keys.Control);
                    check(f.repairHint==PanHint,"a new overflow after returning to actual size rearms the tip");
                    f.BeginPointer(new MouseEventArgs(MouseButtons.Middle,1,anchor.X,anchor.Y,0));
                    check(f.drag==Drag.Pan,"middle mouse pan");
                    f.Back();
                    f.ProcessCmdKey(ref msg,Keys.Escape);
                    check(f.mode==Mode.Select && f.scale==1 && f.origin==PointF.Empty && f.selection==original &&
                        f.undo.Count==0 && f.decals.Count==0,"Esc exits with no change to image or undo");
                    f.InvokeTool("Repair");
                    f.manualBar=true;f.bar=new Rectangle(new Point(22,575),bar.Size);f.LayoutTools();
                    bar=f.bar;
                    f.RepairWheel(wheel(anchor,120),Keys.Control);
                    check(f.scale>1 && f.bar==bar,"manual bar position retained");
                    f.ApplyToolbar(new ToolbarLayout(Toolbar){TwoRows=true});
                    var rows=f.bar;
                    check(f.scale>1 && rows.Height==2*bar.Height && bounds.Contains(rows) &&
                        bounds.Contains(f.pop) && !rows.IntersectsWith(f.pop),"two-row toolbar remains usable");
                    f.InvokeTool("Arrow");
                    check(f.mode==Mode.Arrow && f.scale==1 && f.origin==PointF.Empty &&
                        f.repairHint==null && !f.repairHintTimer.Enabled,"another tool restores the view and stops the tip");
                }
                // Reach the bottom-right text behind the toolbar of a full-screen
                // capture. Moving the view must not enter either selection mode.
                using(var f=new EditorForm(new Bitmap(bounds.Width,bounds.Height),bounds,false)){
                    f.monitor=f.selection=bounds;f.dpi=1;f.mouse=new Point(600,300);
                    f.InvokeTool("Repair");
                    f.RepairWheel(wheel(f.mouse,2400),Keys.Control);
                    var target=new Rectangle(1250,742,29,17);
                    check(!bounds.IntersectsWith(f.View(target)) && f.repairHint==PanHint,"edge text starts offscreen");
                    var initial=f.origin;
                    f.BeginPointer(left(600,300),Keys.Control);
                    f.OnMouseMove(left(300,200));
                    check(f.drag==Drag.Pan && f.repairHint==null && f.points.Count==0 && f.origin!=initial,
                        "Ctrl-drag starts pan instead of a rectangle");
                    f.Back();
                    check(f.origin==initial && f.mode==Mode.Repair && f.drag==Drag.None,"Escape rolls back only the drag");
                    f.InvokeTool("repairLasso");
                    for(int i=0;i<10;i++){
                        f.BeginPointer(left(1130,580),Keys.Control);
                        f.OnKeyUp(new KeyEventArgs(Keys.ControlKey));
                        f.OnMouseMove(left(95,35));
                        check(f.drag==Drag.Pan && f.points.Count==0,"Ctrl release does not start a lasso");
                        f.OnMouseUp(left(95,35));
                    }
                    var edge=f.View(target);
                    check(bounds.Contains(edge) && !edge.IntersectsWith(f.bar) && !edge.IntersectsWith(f.pop) &&
                        f.repairLasso && f.selection==bounds && f.undo.Count==0 && f.decals.Count==0,
                        "Ctrl-pan uncovers the far edge without edits");
                    f.BeginPointer(left(edge.Left,edge.Top),Keys.None);
                    f.OnMouseMove(left(edge.Right,edge.Top));f.OnMouseMove(left(edge.Right,edge.Bottom));
                    Rectangle traced;
                    check(f.RepairPolygon(out traced)!=null && traced==target,"lasso after Ctrl-pan addresses original pixels");
                    f.Back();f.InvokeTool("repairRect");
                    f.BeginPointer(left(edge.Right,edge.Bottom),Keys.None);
                    f.OnMouseMove(left(edge.Left,edge.Top));
                    check(f.drag==Drag.Mark && Rect(f.start,f.end)==target,"rectangle after Ctrl-pan addresses original pixels");
                    f.Back();f.Back();
                    check(f.scale==1 && f.origin==PointF.Empty && f.selection==bounds,"exit restores the full desktop");
                }
                // Imported, history and pinned images share the image-window path.
                Toolbar=new ToolbarLayout();
                using(var f=new EditorForm(new Bitmap(260,130),bounds,true)){
                    f.dpi=1;f.monitor=bounds;
                    f.canvas=new Rectangle(0,55,1280,586);f.Fit();
                    f.Configure(true,"图片编辑");
                    var view=f.View(f.selection);
                    var anchor=new Point(view.X+38,view.Y+47);
                    var origin=f.origin;
                    f.InvokeTool("Repair");
                    f.RepairWheel(wheel(anchor,240),Keys.Control);
                    check(f.scale>1 && f.Local(anchor)==new Point(38,47),"small image follows cursor instead of centering");
                    f.InvokeTool("place");
                    check(f.scale==1 && f.origin==origin,"exit restores image fit");
                    f.Zoom(4,anchor);
                    origin=f.origin;
                    f.InvokeTool("Repair");
                    f.RepairWheel(wheel(anchor,1200),Keys.Control);
                    check(f.scale==8,"image editors reach eight times");
                    check(f.repairHint==PanHint,"image editor uses the actual canvas for overflow");
                    var zoomed=f.origin;
                    f.BeginPointer(left(anchor.X,anchor.Y),Keys.Control);
                    f.OnMouseMove(left(anchor.X+40,anchor.Y+24));
                    f.OnMouseUp(left(anchor.X+40,anchor.Y+24));
                    check(f.origin==new PointF(zoomed.X+40,zoomed.Y+24) && f.drag==Drag.None && f.repairHint==null,
                        "Ctrl-drag works in the image window");
                    f.InvokeTool("place");
                    check(f.scale==4 && f.origin==origin,"restore a pre-existing custom zoom");
                    f.Zoom(8,anchor);
                    check(f.scale==5,"other image modes keep their existing zoom limit");
                }
            }finally{Toolbar=originalToolbar;}
            return count;
        }
    }
}
