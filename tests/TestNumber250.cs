using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        static Point NumberButtonPoint(EditorForm f,int index)
        {
            var b=f.StepBox(f.decals[f.active],index);
            return new Point(b.Left+b.Width/2,b.Top+b.Height/2);
        }

        static void ClickNumberControl(EditorForm f,int index)
        {
            var p=NumberButtonPoint(f,index);
            f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,p.X,p.Y,0));
            CaptureGesture(f,p,p);
        }

        static void TestNumberEntry(ref int checks)
        {
            using(var host=new Panel())
            using(var f=new EditorForm(new Bitmap(1280,880))){
                f.TopLevel=false;f.FormBorderStyle=FormBorderStyle.None;f.ClientSize=f.source.Size;
                host.Size=f.ClientSize;host.Controls.Add(f);f.Visible=true;f.CreateControl();
                f.Choose(Mode.Number);
                var first=new Point(260,225);
                var second=new Point(260,360);
                var message=new Message();
                CaptureGesture(f,first,first);
                RequireEditor(f.decals.Count==1 && f.numberNext==2 && f.active==0,"first number selected",ref checks);
                var d=f.decals[0];var look=f.textLook;
                ClickNumberControl(f,4);
                RequireEditor(f.EditingNumberNote && f.input.MaxLength==512 && f.input.Visible &&
                    f.input.Parent==f && f.input.Left>first.X,"A starts native inline input",ref checks);
                f.input.Text="这样标注";
                f.input.Select(f.input.Text.Length,0);
                f.LayoutNumberInput();
                var box=f.numberTextBox;
                var draft=f.numberDraft;
                RequireEditor(draft.NumberNote==f.input.Text && f.decals[0].Equals(d) &&
                    box.Width>d.Size && f.numberNext==2 && f.undo.Count==1,"live note stays out of history",ref checks);
                RequireEditor(f.WheelLayer(new MouseEventArgs(MouseButtons.None,0,320,220,120),Keys.None) &&
                    look.Equals(f.textLook) && draft.Size==d.Size,"note wheel leaves ordinary text preferences alone",ref checks);
                f.ProcessCmdKey(ref message,Keys.Control|Keys.A);
                RequireEditor(f.input.SelectionLength==4,"Ctrl+A selects just the note",ref checks);
                f.input.SelectedText="这样标注，试一试！";
                var expanded=f.numberTextBox;
                RequireEditor(expanded.Width>box.Width,"underline grows while typing",ref checks);
                CaptureGesture(f,second,second);
                RequireEditor(f.input==null && f.decals.Count==2 && f.decals[0].NumberNote=="这样标注，试一试！" &&
                    f.decals[1].X==second.X && f.decals[1].Value==2 && f.numberNext==3 && f.active==1 &&
                    f.undo.Count==3,"one click applies text and places the next number",ref checks);
                ClickNumberControl(f,4);
                f.input.Text="是不是更加方便些";
                f.ProcessCmdKey(ref message,Keys.Enter);
                RequireEditor(f.input==null && f.decals[1].NumberNote=="是不是更加方便些" &&
                    f.decals[1].Kind==Mode.Number && !f.decals[1].IsText && f.numberNext==3,
                    "Enter keeps a single editable numbered layer",ref checks);
                var original=f.decals[1];
                var changes=f.undo.Count;
                f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,2,second.X,second.Y,0));
                RequireEditor(f.EditingNumberNote && f.input.Text==original.NumberNote,"double-click to edit note",ref checks);
                f.input.Text="未完成";
                f.ProcessCmdKey(ref message,Keys.Escape);
                RequireEditor(f.decals[1].Equals(original) && f.undo.Count==changes && f.mode==Mode.Number,
                    "Escape cancels only the draft",ref checks);
                f.InvokeTool("uiNumberNote");f.input.Clear();f.ProcessCmdKey(ref message,Keys.Enter);
                RequireEditor(f.decals[1].NumberNote==null && f.decals.Count==2 && f.numberNext==3,
                    "clearing removes only the description",ref checks);
                f.Undo(false);
                RequireEditor(f.decals[1].Equals(original),"restore note with undo",ref checks);
                f.Undo(false);
                RequireEditor(f.decals[1].NumberNote==null && f.numberNext==3,"undo note creation independently",ref checks);
                f.Undo(false);
                RequireEditor(f.decals.Count==1 && f.numberNext==2 && f.decals[0].NumberNote!=null,
                    "undo placement restores counter",ref checks);
                f.Undo(true);f.Undo(true);
                RequireEditor(f.decals[1].Equals(original) && f.numberNext==3,"redo placement and note",ref checks);
                var label=new Point(second.X+94,second.Y);
                CaptureGesture(f,label,new Point(label.X+74,label.Y+42));
                RequireEditor(f.active==1 && f.decals.Count==2 && f.decals[1].X==second.X+74 &&
                    f.decals[1].Y==second.Y+42 && f.decals[1].NumberNote==original.NumberNote,
                    "drag the description to move the badge",ref checks);
                ClickNumberControl(f,0);ClickNumberControl(f,1);
                RequireEditor(f.decals[1].Value==2 && f.numberNext==3 && f.decals[1].NumberNote==original.NumberNote,
                    "plus and minus retain note",ref checks);
                var corner=NumberButtonPoint(f,2);
                CaptureGesture(f,corner,new Point(corner.X-25,corner.Y+25));
                RequireEditor(f.decals[1].Size>original.Size && f.decals[1].NumberNote==original.NumberNote &&
                    NumberNoteTextBox(f.decals[1]).Width>NumberNoteTextBox(original).Width,"scale label with number",ref checks);
                ClickNumberControl(f,3);
                RequireEditor(f.decals.Count==1 && f.active<0 && f.mode==Mode.Number,"close button removes attached label",ref checks);
                f.Undo(false);
                RequireEditor(f.decals.Count==2 && f.decals[1].NumberNote==original.NumberNote,"undo deletion",ref checks);
            }
        }

        static void TestNumberRender(ref int checks)
        {
            using(var f=new EditorForm(new Bitmap(1280,900)))
            using(var preview=new Bitmap(1280,900))
            using(var g=Graphics.FromImage(preview)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var bg=Graphics.FromImage(f.source))bg.Clear(Color.Black);
                f.Choose(Mode.Number);
                f.mouse=new Point(370,240);
                f.RefreshHover();
                RequireEditor(f.numberCursor!=null && f.Cursor==f.numberCursor,"solid badge preview replaces the crosshair",ref checks);
                f.PaintNumberPreview(g);
                using(var flat=f.FlattenSelection()){
                    RequireEditor(preview.GetPixel(356,240).A>0 && flat.GetPixel(356,240).ToArgb()==Color.Black.ToArgb() &&
                        f.decals.Count==0 && f.numberNext==1,"cursor preview never exported or counted",ref checks);
                }
                var p=new Point(1230,320);
                CaptureGesture(f,p,p);
                f.EditNumberNote();
                f.input.Text="右侧空间不足";
                f.EndNumberNote(true);
                var d=f.decals[0];
                RequireEditor(d.NumberNoteLeft && PlacedBounds(d).Right<1280 &&
                    f.DecalHit(new Point(1150,320))==0,"note flips to fit near right edge",ref checks);
                f.scale=.62f;f.origin=new PointF(86,63);
                d.Angle=24;d.Mirrored=true;d.X=600;d.Y=400;
                for(int style=0;style<numberStyles.Length;style++){
                    d.Style=style;f.decals[0]=d;
                    var offset=d.Offset(85,0);
                    var center=f.DecalCenter(d);
                    var hit=Point.Round(new PointF(center.X+offset.X*f.scale,center.Y+offset.Y*f.scale));
                    RequireEditor(f.DecalHit(hit)==0,"rotated and mirrored note hit at zoom "+style,ref checks);
                }
                d.Angle=0;d.Mirrored=false;d.NumberNoteLeft=false;d.Tint=Color.Red;d.Size=31;
                d.NumberNote="这样标注";
                g.Clear(Color.Transparent);RenderLayer(g,d);
                var box=NumberNoteTextBox(d);
                RequireEditor(box.Left>20 && box.Left<26 && box.Width>70 && box.Width<100 &&
                    preview.GetPixel(669,418).R>220 && preview.GetPixel(750,418).A==0,
                    "reference-size note and underline follow text",ref checks);
                bool outline=false,foreground=false;
                for(int y=388;y<=412;y++)for(int x=623;x<700;x++){
                    var c=preview.GetPixel(x,y);
                    if(c.A>190 && c.R>210){outline|=c.G>210;foreground|=c.G<40;}
                }
                RequireEditor(outline && foreground,"white outline around tinted text",ref checks);
                f.decals[0]=d;f.scale=1;f.origin=PointF.Empty;f.active=0;
                var canvas=f.canvas;
                foreach(float dpi in new[]{.85f,1f,1.5f,2f}){
                    f.dpi=dpi;
                    for(int i=0;i<6;i++)
                        RequireEditor(f.NumberButtonAt(d,NumberButtonPoint(f,i))==i,"number controls "+i+" at "+dpi,ref checks);
                    var edge=d;edge.X=7;edge.Y=8;
                    for(int i=0;i<6;i++){
                        var b=f.StepBox(edge,i);
                        RequireEditor(canvas.Contains(b) && f.NumberButtonAt(edge,new Point(b.X+b.Width/2,b.Y+b.Height/2))==i,
                            "control remains accessible at edge "+i+" at "+dpi,ref checks);
                    }
                }
                f.dpi=1;f.mouse=new Point(600,400);f.pointerObstacles.Clear();f.PaintNumberSteps(g,d);
                RequireEditor(!f.PointerBox().IntersectsWith(f.StepBox(d,3)),"coordinate bubble clears the close button",ref checks);
                f.Choose(Mode.Select);
                RequireEditor(f.Cursor!=f.numberCursor,"normal pointer on leaving numbering",ref checks);
            }
        }

        internal static int TestNumber250()
        {
            int checks=0;
            TestNumberEntry(ref checks);
            TestNumberRender(ref checks);
            return checks;
        }
    }
}
