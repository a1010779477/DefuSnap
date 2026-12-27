using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static PointF ArrowScreen(EditorForm f,Decal d,PointF local)
        {
            float v=d.VectorScale*f.scale;
            var p=d.Offset((d.Mirrored?-1:1)*local.X*v,local.Y*v);
            var c=f.DecalCenter(d);
            return new PointF(c.X+p.X,c.Y+p.Y);
        }
        static void CheckArrowGestures(ref int checks)
        {
            using(var f=new EditorForm(new Bitmap(1280,900))){
                var tail=new Point(150,380);var tip=new Point(910,380);
                var grab=new Point(325,380);var knot=new Point(325,190);
                f.Choose(Mode.Arrow);
                CaptureGesture(f,tail,tip);
                RequireEditor(f.active==0 && f.decals.Count==1 && f.secondary.Exists(b=>b.Key=="uiArrowLabel" && b.Label=="加文字"),
                    "immediately editable arrow",ref checks);
                var original=f.decals[0];
                CaptureGesture(f,grab,grab);
                RequireEditor(f.undo.Count==1 && f.decals[0].Equals(original),"no edit from a plain click",ref checks);
                CaptureGesture(f,grab,knot);
                var curve=f.decals[0];
                RequireEditor(curve.Nodes.Length==3 && ArrowScreen(f,curve,curve.Nodes[0])==tail &&
                    ArrowScreen(f,curve,curve.Nodes[1])==knot && ArrowScreen(f,curve,curve.Nodes[2])==tip,
                    "off-centre bend keeps both ends fixed",ref checks);
                RequireEditor(f.undo.Count==2 && f.DecalHit(knot)==0 && f.DecalHit(grab)<0,"hit follows curved shaft",ref checks);
                f.Undo(false);
                RequireEditor(f.decals[0].Equals(original),"undo one drag",ref checks);
                f.Undo(true);
                RequireEditor(f.decals[0].Equals(curve),"redo one drag",ref checks);
                CaptureGesture(f,knot,new Point(360,250));
                var moved=f.decals[0];
                RequireEditor(moved.Nodes.Length==3 && ArrowScreen(f,moved,moved.Nodes[1])==new Point(360,250),
                    "drag existing knot after redo",ref checks);
                var line=ArrowCenterline(moved);
                var second=Point.Round(ArrowScreen(f,moved,ArrowAt(line,ArrowArcLength(line)*.73f)));
                var secondTarget=new Point(700,525);
                CaptureGesture(f,second,secondTarget);
                var twice=f.decals[0];
                RequireEditor(twice.Nodes.Length==4 && ArrowScreen(f,twice,twice.Nodes[2])==secondTarget &&
                    ArrowScreen(f,twice,twice.Nodes[3])==tip,"second bend inserted in order",ref checks);
                f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,700,525,0));
                f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,780,430,0));
                f.CancelDrag();
                RequireEditor(f.decals[0].Equals(twice) && f.undo.Count==4,"cancel restores previous path",ref checks);
                var newTip=new Point(940,220);
                CaptureGesture(f,tip,newTip);
                var changed=f.decals[0];
                RequireEditor(changed.Nodes.Length==4 && ArrowScreen(f,changed,changed.Nodes[0])==tail &&
                    ArrowScreen(f,changed,changed.Nodes[3])==newTip,"drag the tip without changing the tail",ref checks);
                f.DecalCommand("duplicate");
                var copy=f.decals[1];
                var handle=Point.Round(ArrowScreen(f,copy,copy.Nodes[1]));
                CaptureGesture(f,handle,new Point(290,325));
                RequireEditor(f.decals[0].Equals(changed) && ArrowScreen(f,changed,changed.Nodes[1])==new Point(360,250) &&
                    !Object.ReferenceEquals(f.decals[0].Nodes,f.decals[1].Nodes),"duplicate has independent bends",ref checks);
                RequireEditor(f.MoveWholeArrow(changed,tail,Keys.Control),"Ctrl moves the complete arrow",ref checks);
                f.Choose(Mode.Select);
                f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,tail.X,tail.Y,0));
                f.BeginArrowDrag(Keys.Control);
                f.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,tail.X+13,tail.Y+21,0));
                RequireEditor(f.decals[0].Nodes==changed.Nodes && f.decals[0].X==changed.X+13 &&
                    f.decals[0].Y==changed.Y+21,"Ctrl drag preserves the path in selection mode",ref checks);
            }
        }

        static void CheckArrowPresets(ref int checks)
        {
            using(var f=new EditorForm(new Bitmap(1280,900)))
            using(var output=new Bitmap(1280,900))
            using(var g=Graphics.FromImage(output)){
                f.Choose(Mode.Arrow);
                for(int style=0;style<arrowNames.Length;style++){
                    f.decals.Clear();f.active=-1;f.arrowStyle=style;f.stroke=5;
                    var d=f.NewVector(new[]{new Point(220,416),new Point(810,550)});
                    f.decals.Add(d);
                    var line=ArrowCenterline(d);
                    var hit=Point.Round(ArrowScreen(f,d,ArrowAt(line,ArrowArcLength(line)*.29f)));
                    CaptureGesture(f,hit,new Point(hit.X+19,hit.Y+67));
                    var edited=f.decals[0];
                    RequireEditor(f.decals.Count==1 && edited.Nodes.Length>=3 && ArrowStyle(edited)==style &&
                        Distance(ArrowScreen(f,edited,edited.Nodes[edited.Nodes.Length-1]),new Point(810,550))<.01f,
                        "bend preset "+style,ref checks);
                    edited.ArrowLabel="步骤 1\r\nA + B";
                    edited.Look=new TextLook{Family="Microsoft YaHei UI",Pixels=26,Style=FontStyle.Bold};
                    float angle;
                    var mid=ArrowMidpoint(edited,out angle);
                    using(var shape=ArrowArea(edited,0))
                    using(var text=ArrowLabelArea(edited)){
                        var box=text.GetBounds();
                        RequireEditor(shape.IsVisible(mid) && Math.Abs(angle)<=90 &&
                            Distance(mid,new PointF(box.Left+box.Width/2,box.Top+box.Height/2))<.01f,
                            "label at half path length "+style,ref checks);
                    }
                    g.Clear(Color.Transparent);RenderLayer(g,edited);
                    RequireEditor(PlacedBounds(edited).Contains(810,550) &&
                        Enumerable.Range(806,8).Any(x=>Enumerable.Range(546,8).Any(y=>output.GetPixel(x,y).A>0)),
                        "visible curved arrowhead "+style,ref checks);
                }
            }
        }

        static void CheckArrowTransforms(ref int checks)
        {
            using(var f=new EditorForm(new Bitmap(1280,900))){
                f.Choose(Mode.Arrow);f.scale=.8f;f.origin=new PointF(78,64);
                var d=f.NewVector(new[]{new Point(310,380),new Point(840,380)});
                d.Angle=31;d.Mirrored=true;d.Size*=1.27f;
                using(var path=new GraphicsPath()){
                    path.AddEllipse(356,290,20,20);
                    d.Cuts=new[]{new Cutout(path,d)};
                }
                f.decals.Add(d);
                var centre=Point.Round(f.DecalCenter(d));
                CaptureGesture(f,centre,new Point(500,217));
                var after=f.decals[0];
                RequireEditor(after.Nodes.Length==3 && Math.Abs(after.VectorScale-d.VectorScale)<.0001f &&
                    Distance(ArrowScreen(f,after,after.Nodes[0]),ArrowScreen(f,d,d.Nodes[0]))<.01f &&
                    Distance(ArrowScreen(f,after,after.Nodes[2]),ArrowScreen(f,d,d.Nodes[1]))<.01f,
                    "rotated, mirrored and zoomed arrow anchors",ref checks);
                var origin=f.origin;
                var rel=f.RelativeToDecal(after,Point.Round(new PointF(origin.X+366*f.scale,origin.Y+300*f.scale)));
                RequireEditor(IsCut(after,new PointF(rel.X/f.scale,rel.Y/f.scale)),"erased area stays put",ref checks);
            }
        }

        static void CheckArrowText(ref int checks)
        {
            using(var f=new EditorForm(new Bitmap(1280,900))){
                f.Choose(Mode.Arrow);
                CaptureGesture(f,new Point(200,330),new Point(840,330));
                var look=new TextLook{Family="Arial",Pixels=26,Style=FontStyle.Bold};
                using(var host=new Panel())
                using(var dialog=new ArrowLabelDialog(f.decals[0],look)){
                    dialog.TopLevel=false;dialog.FormBorderStyle=FormBorderStyle.None;
                    host.Size=dialog.ClientSize;host.Controls.Add(dialog);dialog.Visible=true;dialog.CreateControl();
                    var input=dialog.Controls.OfType<CaptionBox>().Single();
                    var size=dialog.Controls.OfType<TextBox>().Single(t=>t!=input);
                    var family=dialog.Controls.OfType<SnapChoice>().Single();
                    input.Text="第一行\r\nSecond line!";
                    var apply=dialog.Controls.OfType<SnapButton>().Single(b=>b.Text=="确定");
                    size.Text="513";
                    RequireEditor(!apply.Enabled,"invalid label size prevents commit",ref checks);
                    family.SelectedIndex=1;size.Text="32";
                    RequireEditor(input.Multiline && input.AcceptsReturn && dialog.Value==input.Text && apply.Enabled &&
                        dialog.Look.Pixels==32 && dialog.Look.Family!="Arial" && dialog.Look.Style==FontStyle.Bold,
                        "multiline label, font and size selection",ref checks);
                    using(var sample=new Bitmap(dialog.Width,dialog.Height))
                        dialog.DrawToBitmap(sample,new Rectangle(Point.Empty,dialog.Size));
                    RequireEditor(dialog.Controls.Cast<Control>().All(c=>dialog.ClientRectangle.Contains(c.Bounds)),
                        "arrow label controls visible inside dialog",ref checks);
                    f.ApplyArrowLabel(0,dialog.Value,dialog.Look);
                }
                var d=f.decals[0];
                RequireEditor(!d.IsText && d.Kind==Mode.Arrow && d.ArrowLabel.Contains("\r\n") &&
                    f.secondary.Exists(b=>b.Key=="uiArrowLabel" && b.Label=="改文字"),"text belongs to arrow",ref checks);
                for(int style=0;style<3;style++){
                    var shortArrow=d;
                    shortArrow.Value=ArrowId+style;shortArrow.Line=18;shortArrow.ArrowLabel="下载点击这里";
                    shortArrow.Nodes=new[]{new PointF(-125,0),new PointF(125,0)};
                    using(var heads=new GraphicsPath())
                    using(var stem=new GraphicsPath())
                    using(var guard=new GraphicsPath())
                    using(var label=ArrowLabelArea(shortArrow)){
                        ArrowParts(shortArrow,stem,heads,guard);
                        var caps=style==1?guard:heads;
                        RequireEditor(caps.PointCount>0 && caps.PathPoints.All(p=>Math.Abs(p.X)>label.GetBounds().Width*.5f),
                            "short thick arrow leaves space between label and tip "+style,ref checks);
                    }
                }
                using(var bmp=new Bitmap(1040,660))
                using(var g=Graphics.FromImage(bmp)){
                    RenderLayer(g,d);
                    using(var label=ArrowLabelArea(d)){
                        RequireEditor(f.FrameReach(d).Height>label.GetBounds().Height*.5f &&
                            f.DecalControl(new Point(520,295))!=Drag.Rotate,"rotation control clears multiline text",ref checks);
                        int edge=520+(int)Math.Ceiling(label.GetBounds().Left);
                        RequireEditor(bmp.GetPixel(edge-3,330).A>0 && bmp.GetPixel(edge+2,330).A==0 &&
                            Enumerable.Range(290,80).Any(y=>Enumerable.Range(435,170).Any(x=>bmp.GetPixel(x,y).A>0)),
                            "line interrupted under transparent text area",ref checks);
                    }
                }
                CaptureGesture(f,new Point(520,330),new Point(570,360));
                var moved=f.decals[0];
                RequireEditor(moved.Nodes.Length==2 && moved.X==570 && moved.Y==360 && moved.ArrowLabel==d.ArrowLabel,
                    "dragging label moves entire arrow",ref checks);
                CaptureGesture(f,new Point(380,360),new Point(355,175));
                var curved=f.decals[0];float angle;
                var mid=Point.Round(ArrowScreen(f,curved,ArrowMidpoint(curved,out angle)));
                RequireEditor(curved.Nodes.Length==3 && f.DecalHit(mid)==0 && f.MoveWholeArrow(curved,mid,Keys.None) &&
                    Math.Abs(angle)>2 && Distance(mid,new PointF(curved.X,curved.Y))>10,"label follows local tangent and arc midpoint",ref checks);
                f.ApplyArrowLabel(0,"",look);
                RequireEditor(f.decals[0].ArrowLabel==null && f.decals[0].Nodes==curved.Nodes,"remove just the label",ref checks);
                f.Undo(false);
                RequireEditor(f.decals[0].Equals(curved),"undo label removal",ref checks);
                f.active=0;
                f.PickArrowStyle(6,System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"arrow-style.ini"));
                var arc=f.decals[0];
                RequireEditor(arc.Nodes.Length==2 && ArrowStyle(arc)==6 && arc.ArrowLabel==curved.ArrowLabel &&
                    ArrowScreen(f,arc,arc.Nodes[0])==new Point(250,360) && ArrowScreen(f,arc,arc.Nodes[1])==new Point(890,360),
                    "explicit arc preset keeps text and endpoints",ref checks);
                f.Undo(false);
                RequireEditor(f.decals[0].Equals(curved),"undo preset restores all control points",ref checks);
            }
        }

        internal static int TestArrow250()
        {
            int count=0;
            CheckArrowGestures(ref count);
            CheckArrowPresets(ref count);
            CheckArrowTransforms(ref count);
            CheckArrowText(ref count);
            return count;
        }
    }
}
