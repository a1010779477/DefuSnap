using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestEditor210
    {
        internal static int Run(){return EditorForm.TestEditing210();}
    }

    // Exercise the normal hit testing without enumerating desktop windows.
    internal sealed partial class WindowTargets
    {
        internal void AddDesktop(Rectangle bounds){top.Insert(0,new Target{Box=bounds,Desktop=true});}
        internal void AddSyntheticWindow(Rectangle window,Rectangle control)
        {
            top.Add(new Target{Box=window,Children=new System.Collections.Generic.List<Rectangle>{control}});
        }
    }

    internal sealed partial class EditorForm
    {
        internal static int TestEditing210()
        {
            int count=0;
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"editor-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                TestStyles210(path,ref count);
                TestCapture210(path,ref count);
                TestWindowDetection210(ref count);
                TestImageWindow210(ref count);
                TestClearButton210(path,ref count);
            }finally{File.Delete(path);}
            return count;
        }

        static void TestStyles210(string path,ref int count)
        {
            using(var f=ToolEditor(path)){
                f.Choose(Mode.Lens);f.InvokeTool("uiSquare");f.PickOption(false,4);
                f.Choose(Mode.Eraser);f.InvokeTool("uiErase3");
                f.Choose(Mode.Mask);f.InvokeTool("shape2");f.InvokeTool("diam0");f.InvokeTool("style6");
                f.Choose(Mode.Number);f.PickOption(true,4);f.StepNumber(2);
                f.Choose(Mode.Text);
                var look=f.textLook;look.Family="Consolas";look.Pixels=34;look.Style=FontStyle.Italic;
                f.SetLook(look,"txtFont");f.TextCommand("txtBold");f.TextCommand("txtPlus");
                f.ApplySample("txtInk",Color.Navy);f.ApplySample("txtFill",Color.Wheat);f.ApplySample("txtOutline",Color.Black);
            }
            using(var f=ToolEditor(path)){
                f.Choose(Mode.Mask);
                RequireEditor(f.shape==2 && f.diameter==0 && f.style==6,"restore mask shape, brush and effect",ref count);
                f.Choose(Mode.Eraser);
                RequireEditor(f.eraseType==3 && !f.secondary.Exists(b=>b.Key=="uiSlider"),"restore eraser mode",ref count);
                f.Choose(Mode.Number);
                RequireEditor(f.numberFormat==4 && f.numberNext==1,"restore number style, restart the counter",ref count);
                f.Choose(Mode.Lens);
                RequireEditor(f.lensShape==0 && f.lensZoom==4,"restore rectangular lens and zoom",ref count);
                f.LoadMarkStyle(new Decal{Kind=Mode.Lens,Shape=1,Value=1,Line=4});
                f.ExtraMarkDown(new MouseEventArgs(MouseButtons.Left,1,70,70,0));
                RequireEditor(f.lensShape==0 && f.lensZoom==4,"inspecting old lens keeps drawing preferences",ref count);
                f.InvokeTool("uiCircle");f.PickOption(false,0);
                f.Choose(Mode.Text);
                var t=f.textLook;
                RequireEditor(t.Family=="Consolas" && t.Pixels==36 && t.Style==(FontStyle.Italic|FontStyle.Bold),"restore font, size and style",ref count);
                RequireEditor(t.Color.ToArgb()==Color.Navy.ToArgb() && t.Fill.ToArgb()==Color.Wheat.ToArgb() &&
                    t.Outline.ToArgb()==Color.Black.ToArgb(),"restore caption palette",ref count);
                // Resize old text without replacing the defaults for new text.
                t.Family="Arial";t.Style=FontStyle.Regular;t.Color=Color.Black;t.Pixels=18;
                f.textLook=t;f.decals.Add(new Decal{Caption="old",Look=t});f.active=0;
                f.TextCommand("txtPlus");f.Choose(Mode.Select);f.Choose(Mode.Text);
                t=f.textLook;
                RequireEditor(t.Family=="Consolas" && t.Pixels==20 &&
                    t.Color.ToArgb()==Color.Navy.ToArgb(),"editing only text size isolates other fields",ref count);
                f.OpenInput("");
                f.WheelLayer(new MouseEventArgs(MouseButtons.None,0,0,0,120),Keys.None);
                f.EndText(false);
                t=f.textLook;
                RequireEditor(t.Pixels==20,"cancel input restores size",ref count);
                f.OpenInput("");f.input.Text="new";
                f.WheelLayer(new MouseEventArgs(MouseButtons.None,0,0,0,120),Keys.None);
                f.EndText(true);
            }
            using(var f=ToolEditor(path)){
                f.Choose(Mode.Text);
                var t=f.textLook;
                RequireEditor(t.Pixels==22,"remember wheel size during typing",ref count);
                f.Choose(Mode.Lens);
                RequireEditor(f.lensShape==1 && f.lensZoom==0,"restore round lens and first zoom",ref count);
            }
            File.AppendAllLines(path,new[]{"Lens.Zoom=88","Lens.Shape=-1","Mask.Style=7","Mask.Shape=4","Eraser.Type=-1",
                "Number.Style=6","Text.Style=-1","Text.Size=513","Text.Family=unknown-font-210","Capture.Profile=-2147483648"});
            using(var f=ToolEditor(path)){
                f.Choose(Mode.Lens);f.Choose(Mode.Mask);f.Choose(Mode.Eraser);f.Choose(Mode.Number);f.Choose(Mode.Text);f.RestoreProfile();
                var t=f.textLook;
                RequireEditor(f.lensShape==1 && f.lensZoom==1 && f.style==0 && f.shape==0 && f.eraseType==0 &&
                    f.numberFormat==0 && t.Pixels==24 && t.Style==FontStyle.Regular &&
                    t.Family!="unknown-font-210" && !f.IsShaped && f.ratio==0,"ignore invalid preferences",ref count);
            }
        }

        static void TestCapture210(string path,ref int count)
        {
            using(var f=ToolEditor(path)){
                f.SetOutline(Outline.Round);
                f.drag=Drag.Radius;f.previousRounding=f.rounding;
                f.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,1186,30,0));
                f.drag=Drag.Resize;f.ChangeDetail(120);f.drag=Drag.None;
            }
            using(var f=ToolEditor(path)){
                f.selection=Rectangle.Empty;f.RestoreProfile();
                RequireEditor(f.outline==Outline.Round && f.rounding==10 && f.detailIndex==2,"restore round corner and magnifier",ref count);
                var button=f.RatioButton(f.RatioBox(),4);
                f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,button.X+2,button.Y+2,0));
            }
            using(var f=ToolEditor(path)){
                f.RestoreProfile();
                RequireEditor(f.ratio==4 && !f.IsShaped,"restore 16:9 in place of previous shape",ref count);
                f.SetInitialShape("circle");
            }
            using(var f=ToolEditor(path)){
                f.RestoreProfile();
                RequireEditor(f.ratio==1 && f.outline==Outline.Circle,"restore circle aspect",ref count);
                f.SetInitialShape("polygon");
            }
            var msg=new Message();
            using(var f=ToolEditor(path)){
                f.selection=Rectangle.Empty;f.RestoreProfile();
                RequireEditor(f.NeedsTrace && f.trace.Count==0,"restore polygon without vertices",ref count);
                RequireEditor(f.ProcessCmdKey(ref msg,Keys.Escape) && f.IsDisposed,"Esc exits empty polygon on startup",ref count);
            }
            using(var f=ToolEditor(path)){
                f.selection=Rectangle.Empty;f.SetOutline(Outline.Rect);f.protecting=true;
                RequireEditor(f.EscapePressed(true,true) && !f.EscapePressed(true,false) && !f.EscapePressed(false,false),
                    "Esc native message precedes backup check",ref count);
                RequireEditor(f.EscapePressed(true,false) && !f.EscapePressed(true,true) &&
                    !f.EscapePressed(true,false) && !f.EscapePressed(false,false) && f.EscapePressed(true,false),
                    "Esc fallback, held key and release",ref count);
                RequireEditor(f.ProcessCmdKey(ref msg,Keys.Escape) && f.IsDisposed && !f.protecting,"Esc exits plain capture",ref count);
            }
            using(var f=ToolEditor(path)){
                f.Choose(Mode.Long);int axis=-1;
                f.LongRequested+=delegate(Rectangle r,int i){axis=i;};
                f.InvokeTool("axis2");
                RequireEditor(axis==2,"start all-direction scroll",ref count);
            }
            using(var f=ToolEditor(path)){
                f.Choose(Mode.Long);
                RequireEditor(f.secondary.FindAll(b=>b.Lit).Count==1 && f.secondary.Exists(b=>b.Key=="axis2" && b.Lit),
                    "highlight last scroll direction",ref count);
            }
        }

        static void CaptureGesture(EditorForm f,Point start,Point end)
        {
            f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,start.X,start.Y,0));
            if(end!=start)f.OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,end.X,end.Y,0));
            f.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,end.X,end.Y,0));
        }

        static void TestWindowDetection210(ref int count)
        {
            var msg=new Message();
            var panel=new Rectangle(150,130,450,230);
            var point=new Point(340,230);
            var end=new Point(520,410);
            using(var f=new EditorForm(new Bitmap(1280,940,System.Drawing.Imaging.PixelFormat.Format32bppRgb)))
            using(var screen=new Bitmap(1280,940))
            using(var g=Graphics.FromImage(screen))
            using(var args=new PaintEventArgs(g,f.whole)){
                using(var background=Graphics.FromImage(f.source)){
                    background.Clear(Color.Gray);background.FillRectangle(Brushes.White,panel);
                }
                f.selection=Rectangle.Empty;f.mouse=point;f.PrepareCapture(null);
                RequireEditor(f.targets!=null && f.candidate==panel && f.SelectionHint().Contains("Tab"),"window detection defaults to visible panel",ref count);
                f.DrawEditor(args);
                RequireEditor(screen.GetPixel(230,260).R==255,"highlight detected panel",ref count);
                RequireEditor(f.ProcessCmdKey(ref msg,Keys.Tab) && f.candidate==f.whole &&
                    f.ProcessCmdKey(ref msg,Keys.Shift|Keys.Tab) && f.candidate==panel,"cycle detected regions in both directions",ref count);
                CaptureGesture(f,point,point);
                RequireEditor(f.selection==panel,"click selects detected panel",ref count);

                var control=new Rectangle(300,196,112,64);
                var window=new Rectangle(48,60,640,400);
                f.selection=Rectangle.Empty;f.LayoutTools();
                f.targets.AddSyntheticWindow(window,control);
                f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,point.X+10,point.Y,0));
                RequireEditor(f.candidate==control && f.ProcessCmdKey(ref msg,Keys.Tab) && f.candidate==window,
                    "native control takes priority and Tab selects its parent window",ref count);
                CaptureGesture(f,new Point(point.X+10,point.Y),new Point(point.X+10,point.Y));
                RequireEditor(f.selection==window,"click preserves the keyboard choice",ref count);

                f.selection=Rectangle.Empty;f.LayoutTools();
                f.targets.AddDesktop(f.whole);
                f.mouse=point;f.UpdateTarget(true);
                RequireEditor(f.candidate==f.whole && f.candidates.Count==1,"ignore panel-like desktop wallpaper",ref count);
                f.DrawEditor(args);
                f.mouse=end;
                using(var dirty=f.CaptureChanges(point,f.whole,f.whole)){
                    RequireEditor(dirty.IsVisible(point) && dirty.IsVisible(end) && !dirty.IsVisible(940,700),
                        "update both crosshairs without refreshing unrelated pixels",ref count);
                }
                f.PrepareCapture(null,null,false);
                f.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,point.X+10,point.Y,0));
                string hint=f.SelectionHint();
                RequireEditor(f.targets==null && f.candidate==Rectangle.Empty && f.downTarget==Rectangle.Empty &&
                    f.candidates.Count==0 && !f.CycleTarget(Keys.Tab) && !f.CycleTarget(Keys.Shift|Keys.Tab),
                    "manual selection clears old targets and disables cycling",ref count);
                RequireEditor(!hint.Contains("单击") && !hint.Contains("Tab") && hint.Contains("拖动"),"manual selection hint",ref count);
                f.DrawEditor(args);
                RequireEditor(screen.GetPixel(230,260).R<160,"manual selection leaves panel dimmed",ref count);
                f.ratio=4;
                CaptureGesture(f,point,point);
                RequireEditor(f.selection==Rectangle.Empty && f.bar==Rectangle.Empty && f.drag==Drag.None,"manual click with fixed ratio leaves no box",ref count);
                f.ratio=0;
                CaptureGesture(f,point,new Point(point.X+2,point.Y+2));
                RequireEditor(f.selection==Rectangle.Empty,"ignore click jitter",ref count);
                CaptureGesture(f,point,end);
                RequireEditor(f.selection==new Rectangle(point,new Size(180,180)) && f.bar!=Rectangle.Empty,"manual drag opens editor tools",ref count);
                CaptureGesture(f,new Point(400,300),new Point(430,330));
                RequireEditor(f.selection==new Rectangle(370,260,180,180),"move manual selection",ref count);
                RequireEditor(f.ProcessCmdKey(ref msg,Keys.Control|Keys.A) && f.selection==f.whole &&
                    f.ProcessCmdKey(ref msg,Keys.Escape) && f.IsDisposed,"manual selection keeps select all and escape",ref count);
            }
            using(var f=new EditorForm(new Bitmap(1280,940))){
                f.selection=Rectangle.Empty;f.PrepareCapture(null,"pin",false);f.Configure(true,null);f.DirectAction="pin";
                Size pinned=Size.Empty;
                f.PinRequested+=delegate(Bitmap result){using(result)pinned=result.Size;};
                CaptureGesture(f,point,point);
                RequireEditor(!f.IsDisposed && pinned.IsEmpty && f.selection==Rectangle.Empty,"manual quick pin ignores clicks",ref count);
                CaptureGesture(f,point,end);
                RequireEditor(f.IsDisposed && pinned==new Size(180,180),"manual quick pin completes on drag",ref count);
            }
        }

        static void TestImageWindow210(ref int count)
        {
            using(var f=new EditorForm(new Bitmap(1800,1200),true)){
                f.Configure(true,"图片编辑");f.MakeImageWindow();
                var work=Screen.FromRectangle(f.Bounds).WorkingArea;
                RequireEditor(f.FormBorderStyle==FormBorderStyle.Sizable && !f.TopMost && f.MaximizeBox &&
                    f.Width<work.Width && f.Height<work.Height,"non-fullscreen image editor",ref count);
                var handle=f.Handle;
                f.RefreshImageCanvas();
                var viewport=f.canvas;
                RequireEditor(f.scale>0 && f.scale<=1 && viewport.Contains(f.View(f.selection)),"fit image to client",ref count);
                f.Zoom(2,Point.Empty);f.Width+=20;
                var bounds=f.monitor;
                RequireEditor(f.scale==2 && bounds.Contains(f.bar),"keep zoom while resizing",ref count);
                f.InvokeTool("fit");
                viewport=f.canvas;
                RequireEditor(viewport.Contains(f.View(f.selection)) && f.selection==f.whole,"fit without cropping",ref count);
            }
        }

        static void TestClearButton210(string path,ref int count)
        {
            var saved=Toolbar;
            try{
                File.WriteAllLines(path,new[]{"Pen","-Eraser","Arrow","confirm"});
                Toolbar=ToolbarLayout.Load(path);
                RequireEditor(Toolbar.KeyAt(2)=="clearAll" && Toolbar.IsVisible(2) && !Toolbar.IsVisible(1),"upgrade old toolbar",ref count);
                using(var f=new EditorForm(new Bitmap(1280,940))){
                    f.Choose(Mode.Box);
                    f.CommitVector(new[]{new Point(20,20),new Point(90,90)});f.LayoutTools();
                    RequireEditor(f.primary.Exists(b=>b.Key=="clearAll" && b.Label=="清" && !b.Off),"independent clear button",ref count);
                    f.InvokeTool("clearAll");
                    RequireEditor(f.decals.Count==0 && f.primary.Exists(b=>b.Key=="clearAll" && b.Off),"disable clear on empty",ref count);
                    f.Undo(false);
                    RequireEditor(f.decals.Count==1,"undo toolbar clear",ref count);
                    Toolbar.Move(2,0);Toolbar.Toggle(0);Toolbar.Save(path);Toolbar=ToolbarLayout.Load(path);f.LayoutTools();
                    RequireEditor(Toolbar.KeyAt(0)=="clearAll" && !f.primary.Exists(b=>b.Key=="clearAll"),"hide and reorder clear",ref count);
                }
            }finally{Toolbar=saved;}
        }
    }
}
