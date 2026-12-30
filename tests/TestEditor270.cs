using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static void SecondClick270(EditorForm f,Point p)
        {
            var e=new MouseEventArgs(MouseButtons.Left,2,p.X,p.Y,0);
            f.OnMouseDown(e);
            f.OnMouseDoubleClick(e);
            f.OnMouseUp(e);
        }
        static void BlankGestures270(ref int checks)
        {
            var first=new Point(170,215);
            var blank=new Point(702,410);
            foreach(var tool in new[]{Mode.Number,Mode.Arrow,Mode.Box,Mode.Oval,Mode.Line,Mode.Dash,
                Mode.Polyline,Mode.Pen,Mode.Mask,Mode.Text,Mode.Eraser,Mode.Lens,Mode.Repair}){
                using(var f=ToolEditor(null)){
                    using(var g=Graphics.FromImage(f.source))g.Clear(Color.White);
                    f.Choose(Mode.Number);
                    CaptureGesture(f,first,first);
                    f.Choose(tool);
                    if(tool==Mode.Mask){f.toolDefaults["Mask.Shape"]=2;f.toolDefaults["Mask.Style"]=6;}
                    if(tool==Mode.Arrow)CaptureGesture(f,new Point(250,220),new Point(500,300));
                    int saved=f.decals.Count,number=f.numberNext,calls=0;
                    bool clean=false;
                    f.Confirmed=delegate(Bitmap image){
                        calls++;
                        using(image)clean=image.GetPixel(blank.X,blank.Y).ToArgb()==Color.White.ToArgb() &&
                            image.GetPixel(first.X-10,first.Y).ToArgb()!=Color.White.ToArgb();
                    };
                    CaptureGesture(f,blank,blank);
                    RequireEditor(calls==0,"first click only "+tool,ref checks);
                    SecondClick270(f,new Point(blank.X+1,blank.Y));
                    RequireEditor(calls==1 && clean && f.decals.Count==saved && f.numberNext==number,
                        "blank finish without stray layers "+tool,ref checks);
                }
            }
            using(var f=ToolEditor(null)){
                f.toolDefaults["Mask.Shape"]=2;f.toolDefaults["Mask.Style"]=6;
                f.Choose(Mode.Mask);
                CaptureGesture(f,blank,blank);
                f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,2,blank.X,blank.Y,0));
                f.OnMouseUp(new MouseEventArgs(MouseButtons.Left,2,blank.X+34,blank.Y,0));
                RequireEditor(!f.consumed && f.decals.Count==1 && f.undo.Count==1 &&
                    f.decals[0].Kind==Mode.Mask,"unconfirmed double click preserves the first cover",ref checks);
            }
            using(var f=ToolEditor(null)){
                f.Choose(Mode.Number);
                CaptureGesture(f,first,first);
                CaptureGesture(f,first,first);
                f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,2,first.X,first.Y,0));
                RequireEditor(f.EditingNumberNote && !f.consumed,"existing number still opens note",ref checks);
                f.EndNumberNote(false);
                f.Choose(Mode.Polyline);
                CaptureGesture(f,blank,blank);
                var next=new Point(900,490);
                CaptureGesture(f,next,next);
                SecondClick270(f,next);
                RequireEditor(f.bends.Count==0 && f.decals.Count==2 && f.active==1 &&
                    f.decals[1].Nodes.Length==2 && !f.consumed,"finish pending polyline only",ref checks);
                f.Choose(Mode.Box);
                CaptureGesture(f,first,first);
                SecondClick270(f,first);
                RequireEditor(!f.consumed,"mark from a different tool is not blank",ref checks);
                f.Choose(Mode.Arrow);
                f.selection=new Rectangle(200,200,500,340);
                f.SetOutline(Outline.Ellipse);
                var outside=new Point(208,208);
                CaptureGesture(f,outside,outside);
                SecondClick270(f,outside);
                RequireEditor(!f.consumed,"blank finish stays inside selection outline",ref checks);
            }
        }
        static void ShapeGestures270(ref int checks)
        {
            var start=new Point(170,220);var end=new Point(570,420);
            foreach(var kind in new[]{Mode.Box,Mode.Oval}){
                using(var f=ToolEditor(null)){
                    f.Choose(kind);
                    CaptureGesture(f,start,end);
                    RequireEditor(f.active==0 && f.decals.Count==1,"new frame immediately editable "+kind,ref checks);
                    var original=f.decals[0];
                    foreach(int id in frameHandles){
                        var pt=f.FramePoint(original,id);
                        Point p=Point.Round(new PointF(original.X+pt.X,original.Y+pt.Y));
                        CaptureGesture(f,p,new Point(p.X+20,p.Y+10));
                        var d=f.decals[0];
                        float dw=(id&1)!=0?-20:(id&2)!=0?20:0;
                        float dh=(id&4)!=0?-10:(id&8)!=0?10:0;
                        RequireEditor(d.Width==400+dw && d.Height==200+dh && d.X==370+(dw==0?0:10) &&
                            d.Y==320+(dh==0?0:5) && d.Line==original.Line && d.VectorScale==1,
                            "frame opposite edge anchored "+kind+" "+id,ref checks);
                        f.Undo(false);
                        RequireEditor(f.decals[0].Equals(original),"undo resize "+id,ref checks);
                        var edgePoint=new Point(370,220);
                        CaptureGesture(f,edgePoint,edgePoint);
                    }
                    if(kind!=Mode.Box)continue;
                    var grip=f.FramePoint(original,CornerRadiusHandle);
                    RequireEditor(grip.X>0 && grip.Y<0 && f.ShapeHandleAt(original,grip)==CornerRadiusHandle &&
                        f.ShapeHandleAt(original,new PointF(-grip.X,grip.Y))<0 &&
                        f.ShapeHandleAt(original,new PointF(grip.X,-grip.Y))<0 &&
                        f.ShapeHandleAt(original,new PointF(-grip.X,-grip.Y))<0,"only upper right radius grip",ref checks);
                    var from=Point.Round(new PointF(original.X+grip.X,original.Y+grip.Y));
                    CaptureGesture(f,from,new Point(from.X-60,from.Y));
                    var shaped=f.decals[0];
                    RequireEditor(BoxRadius(shaped)==30 && f.DecalHit(start)<0 && f.DecalHit(new Point(370,220))==0,
                        "round grip changes actual outline and hit test",ref checks);
                    using(var result=f.FlattenSelection()){
                        RequireEditor(result.GetPixel(start.X,start.Y).A==0 && result.GetPixel(440,220).A>0,
                            "export rounds box without handles",ref checks);
                    }
                    using(var stream=new MemoryStream())
                    using(var clone=ToolEditor(null)){
                        f.historyLayers.Add(shaped);
                        f.WriteLayers(new BinaryWriter(stream),f.whole);
                        stream.Position=0;clone.ReadLayers(new BinaryReader(stream));
                        RequireEditor(BoxRadius(clone.decals[0])==30,"reopen rounded rectangle",ref checks);
                    }
                    for(int i=0;i<=5;i++){
                        var old=original;old.Value=i;
                        RequireEditor(BoxRadius(old)==0,"legacy square corners "+i,ref checks);
                    }
                    f.Undo(false);f.Undo(true);
                    RequireEditor(BoxRadius(f.decals[0])==30,"redo radius",ref checks);
                }
            }
            foreach(var kind in new[]{Mode.Line,Mode.Dash,Mode.Polyline}){
                using(var f=ToolEditor(null)){
                    f.Choose(kind);
                    f.CommitVector(kind==Mode.Polyline?new[]{start,new Point(350,330),end}:new[]{start,end});
                    var d=f.decals[0];
                    var reach=f.FrameReach(d);
                    RequireEditor(f.DecalControl(Point.Round(new PointF(d.X+reach.Width,d.Y+reach.Height)))==Drag.Scale,
                        "line scale grips remain available "+kind,ref checks);
                    d.Size*=1.2f;d.Angle=32;d.Mirrored=true;
                    f.scale=1.15f;f.origin=new PointF(15,8);
                    f.decals[0]=d;
                    var first=ArrowScreen(f,d,d.Nodes[0]);
                    var target=Point.Round(ArrowScreen(f,d,d.Nodes[1]));
                    var to=new Point(target.X+55,target.Y-20);
                    CaptureGesture(f,target,to);
                    var after=f.decals[0];
                    RequireEditor(Distance(first,ArrowScreen(f,after,after.Nodes[0]))<.01f &&
                        Distance(to,ArrowScreen(f,after,after.Nodes[1]))<1 && Math.Abs(after.VectorScale-d.VectorScale)<.001f,
                        "drag transformed endpoint or joint "+kind,ref checks);
                    f.Undo(false);
                    RequireEditor(f.decals[0].Equals(d),"node gesture undo "+kind,ref checks);
                }
            }
        }
        internal static int TestEditor270()
        {
            int checks=0;
            var prior=lastCapture;
            try{BlankGestures270(ref checks);ShapeGestures270(ref checks);}
            finally{lastCapture=prior;}
            return checks;
        }
    }
}
