using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestLens220
    {
        public static void Run(){EditorForm.CheckGuidedLens();}
    }

    internal sealed partial class EditorForm
    {
        static void CheckLens(bool condition,string description)
        {
            if(!condition)throw new InvalidOperationException("Guided lens: "+description);
        }
        static void DragLens(EditorForm f,Point from,Point to)
        {
            f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,from.X,from.Y,0));
            f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,to.X,to.Y,0));
            f.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,to.X,to.Y,0));
        }
        internal static void CheckGuidedLens()
        {
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"lens-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                using(var f=new EditorForm(new Bitmap(1280,800))){
                    f.LoadDrawingStyle(path);f.Choose(Mode.Lens);
                    CheckLens(!f.guidedLens && f.secondary.Exists(b=>b.Key=="uiDirect" && b.Label=="原地放大" && b.Lit),"default is direct");
                    f.InvokeTool("uiGuided");
                }
                using(var f=new EditorForm(new Bitmap(1280,800))){
                    f.LoadDrawingStyle(path);
                    f.selection=new Rectangle(50,70,1100,550);
                    f.Choose(Mode.Lens);
                    CheckLens(f.guidedLens && f.secondary.Exists(b=>b.Key=="uiGuided" && b.Lit),"saved preference");
                    using(var g=Graphics.FromImage(f.source)){
                        g.Clear(Color.White);
                        g.FillRectangle(Brushes.Blue,160,180,80,40);
                        g.FillRectangle(Brushes.Green,160,280,80,40);
                    }
                    DragLens(f,new Point(160,180),new Point(240,220));
                    Decal d=f.decals[0];
                    CheckLens(d.Guided && d.SampleCenter==new PointF(200,200) && d.Width==160 && d.Height==80 &&
                        d.Image.Size==new Size(80,40) && d.X>320,"source and projected dimensions");
                    var display=f.monitor;
                    CheckLens(display.Contains(f.pop) && f.active==0,"active toolbar on screen");
                    DragLens(f,new Point((int)d.X,(int)d.Y),new Point(700,200));
                    d=f.decals[0];
                    CheckLens(d.SampleCenter==new PointF(200,200) && d.X==700 && d.Y==200 && f.assets.Count==1,"drag view, keep source");
                    CheckLens(f.DecalHit(new Point(200,200))==0 && f.DecalHit(new Point(400,200))==0 &&
                        f.DecalHit(new Point(700,200))==0 && f.DecalHit(new Point(400,100))<0,"hit source, beam and view");
                    using(var image=f.FlattenSelection()){
                        CheckLens(image.GetPixel(650,130).B==255 && image.GetPixel(650,130).R==0,"export sampled area");
                        CheckLens(image.GetPixel(260,130).G<image.GetPixel(460,130).G &&
                            image.GetPixel(460,130).G<255 && image.GetPixel(350,75).G==255,"gradient stays inside the beam");
                    }
                    DragLens(f,new Point(200,200),new Point(200,300));
                    d=f.decals[0];
                    CheckLens(d.SampleCenter==new PointF(200,300) && d.X==700 && d.Y==200 &&
                        d.Image.GetPixel(40,20).ToArgb()==Color.Green.ToArgb(),"drag source and resample");
                    f.PickOption(false,2);
                    d=f.decals[0];
                    CheckLens(d.Width==240 && d.Height==120 && LensSourceBox(d)==new RectangleF(160,280,80,40),"zoom keeps the selected source");
                    f.Undo(false);CheckLens(f.decals[0].Width==160,"undo zoom");
                    f.Undo(false);CheckLens(f.decals[0].SampleCenter==new PointF(200,200),"undo source");
                    f.Undo(false);CheckLens(f.decals[0].X<500 && f.decals[0].SampleCenter==new PointF(200,200),"undo view");
                    f.Undo(true);f.Undo(true);f.Undo(true);
                    using(var layer=new MemoryStream())
                    using(var background=f.source.Clone(f.selection,f.source.PixelFormat)){
                        CheckLens(f.BakeForHistory(background,f.selection),"history layer remains editable");
                        using(var writer=new BinaryWriter(layer,System.Text.Encoding.UTF8,true))f.WriteLayers(writer,f.selection);
                        layer.Position=0;
                        using(var restored=new EditorForm((Bitmap)background.Clone())){
                            using(var reader=new BinaryReader(layer))restored.ReadLayers(reader);
                            var saved=restored.decals[0];
                            CheckLens(saved.Guided && saved.SampleCenter==new PointF(150,230) && saved.X==650 && saved.Y==130 &&
                                saved.Image.GetPixel(40,20).ToArgb()==Color.Green.ToArgb(),"reopen cropped history with projection");
                        }
                    }
                    f.active=0;f.LoadMarkStyle(f.decals[0]);f.InvokeTool("uiSquare");
                    f.InvokeTool("uiDirect");
                    CheckLens(!f.decals[0].Guided && f.decals[0].X==200 && f.decals[0].Y==300,"convert to centred projection");
                    f.InvokeTool("uiGuided");
                    CheckLens(f.decals[0].Guided && f.decals[0].Shape==0,"convert rectangle to guided projection");
                    display.Width=1010;f.monitor=display;f.LayoutTools();
                    CheckLens(display.Contains(f.pop),"narrow lens toolbar");
                    foreach(int shape in new[]{0,1})foreach(var delta in new[]{new PointF(500,0),new PointF(0,-260),
                        new PointF(-260,270),new PointF(415,225),new PointF(-280,-170)}){
                        d=f.decals[0];d.Shape=shape;d.X=640;d.Y=360;
                        SetLensCenter(ref d,new PointF(d.X+delta.X,d.Y+delta.Y));
                        var corners=BeamCorners(d);
                        CheckLens(corners!=null,"two external tangents");
                        using(var area=ShapeRegion(d))
                            foreach(var t in new[]{0f,.12f,.33f,.5f,.75f,.92f,1f})
                                CheckLens(area.IsVisible(d.X+t*delta.X,d.Y+t*delta.Y),"continuous region between source and destination");
                    }
                    f.InvokeTool("uiDirect");
                    f.Choose(Mode.Lens);f.decals.Clear();
                    DragLens(f,new Point(160,180),new Point(240,220));
                    CheckLens(!f.decals[0].Guided && f.decals[0].Width==80 && f.decals[0].X==200,"original direct behavior");
                }
            }finally{if(File.Exists(path))File.Delete(path);}
        }
    }
}
