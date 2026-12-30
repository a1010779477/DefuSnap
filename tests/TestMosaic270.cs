using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static void SolidMaskGestures270(string path,ref int count)
        {
            foreach(int kind in new[]{0,1}){
                File.WriteAllLines(path,new[]{"4","-65536","-16777216","0","-1","0","Mask.Style=6","Mask.Shape="+kind});
                int radius=0;
                using(var f=ToolEditor(path)){
                    f.Choose(Mode.Mask);
                    CaptureGesture(f,new Point(200,180),new Point(440,300));
                    RequireEditor(f.active==0 && f.mode==Mode.Mask && f.decals.Count==1 &&
                        f.secondary.Exists(b=>b.Key=="place"),"filled shape immediately editable "+kind,ref count);
                    var d=f.decals[0];
                    RequireEditor(d.Style==6 && d.Shape==kind && d.Image==null && d.Permanent,
                        "solid shape remains a privacy cover "+kind,ref count);
                    var grip=f.FramePoint(d,CornerRadiusHandle);
                    if(kind==0){
                        RequireEditor(grip.X>0 && grip.Y<0 && f.ShapeHandleAt(d,grip)==CornerRadiusHandle &&
                            f.ShapeHandleAt(d,new PointF(-grip.X,grip.Y))<0 &&
                            f.ShapeHandleAt(d,new PointF(grip.X,-grip.Y))<0 &&
                            f.ShapeHandleAt(d,new PointF(-grip.X,-grip.Y))<0,
                            "one radius grip at the upper right",ref count);
                        var p=Point.Round(ArrowScreen(f,d,grip));
                        f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,0));
                        f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,p.X-30,p.Y,0));
                        RequireEditor(f.drag==Drag.ShapeNode && f.maskRadius>0 && f.maskRadius==f.decals[0].Value,
                            "on-canvas radius updates the mask preview",ref count);
                        f.Back();
                        RequireEditor(f.maskRadius==0 && f.decals[0].Equals(d) && f.undo.Count==1 &&
                            !f.toolDefaults.ContainsKey("Mask.Radius"),"cancel radius keeps prior geometry and settings",ref count);
                        CaptureGesture(f,p,new Point(p.X-30,p.Y));
                        radius=f.decals[0].Value;
                        RequireEditor(radius>0 && radius<=50 && f.maskRadius==radius &&
                            f.Preference("Mask.Radius",-1,50)==radius && f.undo.Count==2,
                            "radius drag saves once on release",ref count);
                        f.Undo(false);
                        RequireEditor(f.decals[0].Value==0,"undo canvas radius",ref count);
                        f.Undo(true);
                        RequireEditor(f.decals[0].Value==radius,"redo canvas radius",ref count);
                    }else RequireEditor(f.ShapeHandleAt(d,grip)<0,"no radius grip on an ellipse",ref count);

                    f.Choose(Mode.Select);
                    var center=new Point(320,240);
                    CaptureGesture(f,center,center);
                    RequireEditor(f.active==0 && f.mode==Mode.Mask && f.shape==kind && f.style==6,
                        "reselect solid fill by its interior "+kind,ref count);
                    CaptureGesture(f,center,new Point(350,260));
                    CaptureGesture(f,new Point(470,260),new Point(510,260));
                    d=f.decals[0];
                    RequireEditor(f.decals.Count==1 && d.X==370 && d.Y==260 && d.Width==280 && d.Height==120,
                        "move and stretch just the right edge of the fill "+kind,ref count);
                    CaptureGesture(f,new Point(510,320),new Point(530,340));
                    d=f.decals[0];
                    RequireEditor(d.Width==300 && d.Height==140 && d.X==380 && d.Y==270,
                        "corner resize anchors the opposite corner "+kind,ref count);
                    int distance=(int)f.FrameReach(d).Height+f.U(23);
                    CaptureGesture(f,new Point(380,270-distance),new Point(380+distance,270));
                    d=f.decals[0];
                    RequireEditor(Math.Abs(d.Angle-90)<.01 && d.Value==radius && d.Permanent &&
                        f.DecalHit(new Point(380,160))==0 && f.DecalHit(new Point(500,270))<0,
                        "rotated fill hit area and radius "+kind,ref count);
                    using(var image=f.FlattenSelection()){
                        RequireEditor(image.GetPixel(380,160).ToArgb()==Color.Black.ToArgb() &&
                            image.GetPixel(500,270).A==0,"export follows transformed fill "+kind,ref count);
                    }
                }
                using(var fresh=ToolEditor(path)){
                    fresh.Choose(Mode.Mask);
                    RequireEditor(fresh.maskRadius==radius,"restore on-canvas mask radius "+kind,ref count);
                }
            }
        }

        internal static int TestMosaic270()
        {
            int count=0;
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"mask-"+Guid.NewGuid().ToString("N")+".ini");
            var rect=new[]{new Point(100,100),new Point(300,200)};
            var color=Color.FromArgb(21,146,169);
            try{
                SolidMaskGestures270(path,ref count);
                // A 2.6 profile with a red pen and the old all-black mask.
                File.WriteAllLines(path,new[]{"7","-65536","-16777216","0","-1","0","Mask.Style=6","Mask.Size=16"});
                using(var f=ToolEditor(path)){
                    f.Choose(Mode.Mask);
                    RequireEditor(f.style==6 && f.InkIs(Color.Black) && f.maskRadius==0 &&
                        f.secondary.Exists(b=>b.Key=="more" && b.Lit) && f.secondary.Exists(b=>b.Key=="uiPick"),
                        "legacy solid mask defaults to black and square corners",ref count);
                    f.CommitVector(rect);
                    using(var pixels=f.FlattenSelection())
                        RequireEditor(pixels.GetPixel(101,101).ToArgb()==Color.Black.ToArgb(),"black mask covers corners",ref count);
                    var display=new Rectangle(0,0,1010,940);
                    f.monitor=display;f.LayoutTools();
                    var panel=f.pop;
                    RequireEditor(display.Contains(panel) && f.secondary.TrueForAll(b=>panel.Contains(b.R)),
                        "solid mask controls fit narrow monitor including layer actions",ref count);
                    f.source.SetPixel(420,160,color);
                    f.InvokeTool("uiPick");
                    f.mouse=new Point(420,160);
                    f.ExtraPointerDown(new MouseEventArgs(MouseButtons.Right,1,420,160,0));
                    RequireEditor(!f.PickingColor && f.InkIs(Color.Black),"cancel mask eyedropper",ref count);
                    f.InvokeTool("uiPick");
                    f.ExtraPointerDown(new MouseEventArgs(MouseButtons.Left,1,420,160,0));
                    RequireEditor(!f.PickingColor && f.InkIs(color) && f.decals[0].Tint.ToArgb()==color.ToArgb(),
                        "mask eyedropper changes the selected mask",ref count);

                    // Exercise live slider mapping and cancellation without capturing a real mouse.
                    for(int pass=0;pass<2;pass++){
                        f.initialValue=f.SliderValue;f.initialMark=f.decals[0];
                        f.slider=f.secondary.Find(b=>b.Key=="uiSlider");
                        f.mouse=new Point(f.slider.R.Right,f.slider.R.Y);f.UpdateSlider();
                        RequireEditor(f.maskRadius==50 && f.decals[0].Value==50 && f.decals[0].Line==16,
                            "radius preview leaves brush diameter alone",ref count);
                        f.FinishSlider(pass!=0);
                        if(pass==0)RequireEditor(f.maskRadius==0 && f.decals[0].Value==0,"cancel radius",ref count);
                    }
                    using(var pixels=f.FlattenSelection())
                        RequireEditor(pixels.GetPixel(101,101).A==0 && pixels.GetPixel(180,160).ToArgb()==color.ToArgb() &&
                            f.DecalHit(new Point(101,101))==-1 && f.DecalHit(new Point(180,160))==0,
                            "rounded solid pixels agree with hit testing",ref count);
                    f.Undo(false);
                    RequireEditor(f.decals[0].Value==0 && f.decals[0].Tint.ToArgb()==color.ToArgb(),"undo radius only",ref count);
                    f.Undo(false);
                    RequireEditor(f.decals[0].Tint.ToArgb()==Color.Black.ToArgb(),"undo sampled color",ref count);
                    f.Undo(true);f.Undo(true);
                    RequireEditor(f.decals[0].Value==50 && f.decals[0].Tint.ToArgb()==color.ToArgb(),"redo solid mask",ref count);
                    f.Choose(Mode.Line);
                    RequireEditor(f.InkIs(Color.Red) && f.stroke==7,"mask preferences isolated from pen",ref count);
                    f.CommitVector(new[]{new Point(380,300),new Point(600,300)});
                    using(var bg=new Bitmap(f.source)){
                        RequireEditor(f.BakeForHistory(bg,f.selection) && f.historyLayers.Count==1 &&
                            f.historyLayers[0].Kind==Mode.Line && bg.GetPixel(101,101).A==0 &&
                            bg.GetPixel(180,160).ToArgb()==color.ToArgb(),
                            "history flattens solid mask without keeping the source layer",ref count);
                    }
                }
                using(var f=ToolEditor(path)){
                    f.Choose(Mode.Mask);
                    RequireEditor(f.style==6 && f.shape==0 && f.maskRadius==50 && f.InkIs(color) && f.diameter==0,
                        "restore color, radius and diameter in a new editor",ref count);
                    f.InvokeTool("style0");f.CommitVector(rect);
                    RequireEditor(f.decals[0].Image!=null && f.DecalHit(new Point(101,101))==0 &&
                        !f.secondary.Exists(b=>b.Key=="uiSlider" || b.Key=="more" || b.Key=="uiPick"),
                        "texture masks keep square corners and their original tools",ref count);
                    f.active=0;f.LoadMarkStyle(f.decals[0]);f.InvokeTool("style6");
                    RequireEditor(f.decals[0].Image==null && f.DecalHit(new Point(101,101))==-1,
                        "changing an existing texture to solid restores corners",ref count);
                    f.Choose(Mode.Mask);f.ApplySample("ink",Color.FromArgb(12,Color.Blue));
                    foreach(int shape in new[]{1,2}){
                        f.InvokeTool("shape"+shape);
                        RequireEditor(!f.secondary.Exists(b=>b.Key=="uiSlider") && f.secondary.Exists(b=>b.Key=="uiPick") &&
                            f.secondary.Exists(b=>b.Key=="more"),"color controls for circle and brush",ref count);
                        var cover=f.NewVector(shape==1?rect:new[]{new Point(200,150)});
                        using(var pixels=new Bitmap(400,300)){
                            using(var g=Graphics.FromImage(pixels))RenderLayer(g,cover);
                            RequireEditor(pixels.GetPixel(200,150).ToArgb()==Color.Blue.ToArgb(),
                                "mask always opaque, even for translucent input",ref count);
                        }
                    }
                }
                File.AppendAllLines(path,new[]{"Mask.Ink=12","Mask.Radius=51"});
                using(var f=ToolEditor(path)){
                    f.Choose(Mode.Mask);
                    RequireEditor(f.InkIs(Color.Black) && f.maskRadius==0,"corrupt mask settings fail closed",ref count);
                }
            }finally{File.Delete(path);}
            return count;
        }
    }
}
