using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal sealed partial class RepairDialog
        {
            static bool SolidPicture(Bitmap image,Color color)
            {
                if(image==null)return false;
                for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++)
                    if(image.GetPixel(x,y).ToArgb()!=color.ToArgb())return false;
                return true;
            }

            void CheckPicture(Bitmap panel,bool before,Color paper,ref int checks)
            {
                bool tall=original.Height>original.Width;
                var frame=tall?u.R(before?82:358,58,204,174):u.R(82,before?58:150,480,82);
                double zoom=Math.Min(4,Math.Min((frame.Width-u.P(12))/(double)original.Width,
                                                (frame.Height-u.P(12))/(double)original.Height));
                int w=(int)Math.Round(original.Width*zoom),h=(int)Math.Round(original.Height*zoom);
                int left=frame.Left+(frame.Width-w)/2,top=frame.Top+(frame.Height-h)/2;
                string label=(tall?"tall ":"wide ")+(before?"original ":"preview ");
                Color arm=panel.GetPixel(left+w/5,top+h*3/4);
                Color bar=panel.GetPixel(left+w*4/5,top+h/5);
                Color outside=panel.GetPixel(left+w*4/5,top+h*3/4);
                RequireEditor(arm.ToArgb()==paper.ToArgb() && bar.ToArgb()==paper.ToArgb(),
                    label+"both arms of the concave selection stay clear",ref checks);
                if(contour==null){
                    RequireEditor(outside.ToArgb()==paper.ToArgb() &&
                        panel.GetPixel(left+w*2/5,top+h*3/4).ToArgb()==paper.ToArgb(),
                        label+"rectangle has no mask or outline",ref checks);
                    return;
                }
                RequireEditor(outside.GetBrightness()<paper.GetBrightness() &&
                    outside.GetBrightness()>paper.GetBrightness()*.5f,label+"outside is dimmed but visible",ref checks);
                // On neutral paper, a distinct line must be visible between
                // both faces of the L. No dependency on the current palette.
                bool vertical=false,horizontal=false;
                for(int i=-u.P(4);i<=u.P(4);i++){
                    Color a=panel.GetPixel(left+w*2/5+i,top+h*3/4);
                    Color b=panel.GetPixel(left+w*4/5,top+h*2/5+i);
                    vertical|=a.GetSaturation()>.05f || a.GetBrightness()>paper.GetBrightness()+.04f;
                    horizontal|=b.GetSaturation()>.05f || b.GetBrightness()>paper.GetBrightness()+.04f;
                }
                RequireEditor(vertical && horizontal,label+"both inset contour edges are drawn",ref checks);
            }

            internal static void TestLassoPictures(int width,int height,bool lasso,ref int checks)
            {
                Point[] polygon=lasso?new[]{Point.Empty,new Point(width,0),new Point(width,height*2/5),
                    new Point(width*2/5,height*2/5),new Point(width*2/5,height),new Point(0,height)}:null;
                using(var source=new Bitmap(width,height)){
                    Color first=Color.Silver,last=Color.Gray;
                    using(var gfx=Graphics.FromImage(source))gfx.Clear(first);
                    using(var dialog=new RepairDialog(source,polygon))
                    using(var panel=new Bitmap(dialog.ClientSize.Width,dialog.ClientSize.Height))
                    using(var gfx=Graphics.FromImage(panel)){
                        gfx.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        dialog.Picture(gfx,source,true);
                        dialog.CheckPicture(panel,true,first,ref checks);
                        if(lasso){
                            dialog.Picture(gfx,null,false);
                            dialog.CheckPicture(panel,false,first,ref checks);
                        }
                        dialog.preview=new Bitmap(width,height);
                        using(var paint=Graphics.FromImage(dialog.preview))paint.Clear(last);
                        dialog.Picture(gfx,dialog.preview,false);
                        dialog.CheckPicture(panel,false,last,ref checks);
                        dialog.DialogResult=DialogResult.OK;
                        using(var result=dialog.TakeResult())
                            RequireEditor(SolidPicture(source,first) && SolidPicture(result,last),
                                "display mask never alters original or returned pixels",ref checks);
                    }
                }
            }
        }

        internal static int TestRepairLasso260()
        {
            int checks=0;
            foreach(bool lasso in new[]{true,false}){
                RepairDialog.TestLassoPictures(255,65,lasso,ref checks);
                RepairDialog.TestLassoPictures(95,245,lasso,ref checks);
            }
            var previous=Toolbar;
            try {
                Toolbar=new ToolbarLayout();
                using(var f=new EditorForm(new Bitmap(1280,820))){
                    var capture=new Rectangle(140,100,650,430);
                    f.selection=capture;
                    f.Choose(Mode.Repair);
                    RequireEditor(!f.repairLasso && f.secondary.Exists(b=>b.Key=="repairRect" && b.Lit && !b.Off) &&
                        f.secondary.Exists(b=>b.Key=="repairLasso" && !b.Lit && !b.Off),"rectangle is the initial repair option",ref checks);
                    var tool=f.secondary.Find(b=>b.Key=="repairLasso");
                    f.BeginPointer(new MouseEventArgs(MouseButtons.Left,1,tool.R.Left+4,tool.R.Top+4,0));
                    RequireEditor(f.repairLasso && f.mode==Mode.Repair && f.secondary.Exists(b=>b.Key=="repairLasso" && b.Lit) &&
                        f.secondary.Exists(b=>b.Key=="repairHint" && b.Label.Contains("Ctrl+滚轮")),"lasso button and zoom hint",ref checks);

                    // Deliberately offset and magnify the image. These pointer
                    // locations describe a concave L in source coordinates.
                    f.scale=3;f.origin=new PointF(-372,-180);f.LayoutTools();
                    Func<int,int,MouseEventArgs> at=delegate(int x,int y){
                        var p=f.View(new Rectangle(x,y,1,1));
                        return new MouseEventArgs(MouseButtons.Left,1,p.X,p.Y,0);
                    };
                    f.BeginPointer(at(255,165));
                    f.OnMouseMove(at(281,165));f.OnMouseMove(at(310,165));f.OnMouseMove(at(310,165));
                    f.OnMouseMove(at(310,214));f.OnMouseMove(at(277,214));
                    f.OnMouseMove(at(277,189));f.OnMouseMove(at(255,189));
                    Rectangle box;
                    Point[] lasso=f.RepairPolygon(out box);
                    RequireEditor(f.drag==Drag.Mark && f.points.Count==6 && f.start==new Point(255,165) &&
                        box==new Rectangle(255,165,55,49),"source bounds ignore repeated and collinear samples",ref checks);
                    RequireEditor(lasso.Length==6 && lasso[0]==Point.Empty && lasso[2]==new Point(55,49) &&
                        lasso[4]==new Point(22,24) && f.CheckRepairLasso(box,lasso),"sample-relative polygon closes without returning to start",ref checks);
                    using(var frame=new Bitmap(1000,700))
                    using(var g=Graphics.FromImage(frame)){
                        var origin=f.origin;
                        g.TranslateTransform(origin.X,origin.Y);g.ScaleTransform(f.scale,f.scale);
                        f.DrawRepairBox(g);
                        RequireEditor(frame.GetPixel(at(290,202).X,at(290,202).Y).A>0 &&
                            frame.GetPixel(at(263,202).X,at(263,202).Y).A==0,"lasso preview fills only its interior",ref checks);
                    }
                    f.OnMouseMove(at(255,165));
                    RequireEditor(f.RepairPolygon(out box).Length==6,"explicit closure does not duplicate the first point",ref checks);
                    using(var sample=f.RepairSample(box))
                    using(var dialog=new RepairDialog(sample,lasso))
                        RequireEditor(sample.Size==box.Size && dialog.Controls.Count>0,"lasso sample accepted by repair dialog",ref checks);
                    var message=new Message();
                    RequireEditor(f.ProcessCmdKey(ref message,Keys.Escape) && f.drag==Drag.None && f.points.Count==0 &&
                        f.selection==capture && f.mode==Mode.Repair && f.repairLasso,"Escape discards the active trace only",ref checks);
                    f.OnMouseUp(at(255,165));
                    f.BeginPointer(at(270,190));
                    f.OnMouseMove(at(90,50));
                    RequireEditor(f.points.Count==2 && f.points[1]==capture.Location,"lasso stays inside capture",ref checks);
                    f.BeginPointer(new MouseEventArgs(MouseButtons.Right,1,410,350,0));
                    RequireEditor(f.drag==Drag.None && f.points.Count==0 && f.selection==capture,"right-click cancels trace",ref checks);
                    f.BeginPointer(at(255,165));f.OnMouseUp(at(305,215));
                    RequireEditor(f.drag==Drag.None && f.points.Count==0 && f.status!=null && f.decals.Count==0 && f.undo.Count==0,
                        "two-point stroke cannot fall back to rectangular repair",ref checks);
                    f.InvokeTool("repairRect");
                    RequireEditor(!f.repairLasso && f.secondary.Exists(b=>b.Key=="repairRect" && b.Lit),"switch back to rectangle",ref checks);
                    f.InvokeTool("repairLasso");f.Back();f.Choose(Mode.Repair);
                    RequireEditor(!f.repairLasso,"new repair session starts in rectangle mode",ref checks);

                    f.outline=Outline.Ellipse;f.selection=new Rectangle(200,130,160,120);
                    box=new Rectangle(206,136,148,108);
                    var diamond=new[]{new Point(74,0),new Point(148,54),new Point(74,108),new Point(0,54)};
                    RequireEditor(!f.OutlineContains(box) && f.CheckRepairLasso(box,diamond),
                        "lasso inside curved capture need not contain the bounding corners",ref checks);
                    diamond[0]=Point.Empty;
                    RequireEditor(!f.CheckRepairLasso(box,diamond),"reject protrusion beyond capture outline",ref checks);
                }

                // The editor uses SourceCopy for repair. Alpha-zero padding
                // must never clear the corners outside the polygon on export.
                using(var f=new EditorForm(new Bitmap(640,480))){
                    using(var g=Graphics.FromImage(f.source))g.Clear(Color.CornflowerBlue);
                    f.selection=new Rectangle(100,100,200,160);
                    var box=new Rectangle(120,120,101,91);
                    var poly=new[]{Point.Empty,new Point(101,0),new Point(101,26),
                        new Point(37,26),new Point(37,91),new Point(0,91)};
                    var patch=new Bitmap(box.Width,box.Height);
                    using(var g=Graphics.FromImage(patch))g.Clear(Color.Gold);
                    patch.SetPixel(18,16,Color.Transparent);
                    f.ApplyRepair(box,patch,poly);
                    using(var saved=f.FlattenSelection(true)){
                        RequireEditor(saved.GetPixel(90,90).ToArgb()==Color.CornflowerBlue.ToArgb() &&
                            saved.GetPixel(90,30).ToArgb()==Color.Gold.ToArgb() &&
                            saved.GetPixel(30,90).ToArgb()==Color.Gold.ToArgb() &&
                            saved.GetPixel(38,36).A==0,"clip the actual replace operation, preserving alpha",ref checks);
                    }
                    f.Undo(false);
                    using(var saved=f.FlattenSelection(true))
                        RequireEditor(saved.GetPixel(30,90).ToArgb()==Color.CornflowerBlue.ToArgb(),"undo restores pixels",ref checks);
                    f.Undo(true);
                    using(var saved=f.FlattenSelection(true))
                        RequireEditor(saved.GetPixel(90,90).ToArgb()==Color.CornflowerBlue.ToArgb() &&
                            saved.GetPixel(90,30).ToArgb()==Color.Gold.ToArgb(),"redo keeps the lasso",ref checks);
                }
            } finally {Toolbar=previous;}
            return checks;
        }
    }
}
