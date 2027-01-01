using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    // This partial is included only by the test runner. An unshown editor uses
    // synthetic pixels. Preferences live only in the temporary test directory.
    internal sealed partial class EditorForm
    {
        EditorForm(Bitmap generated,bool longImage=false)
        {
            panoramic=longImage;
            source=generated;area=monitor=canvas=whole=selection=new Rectangle(Point.Empty,source.Size);
            dpi=scale=1;origin=PointF.Empty;
        }
        static void RequireEditor(bool ok,string detail,ref int count)
        {
            if(!ok)throw new InvalidOperationException("Editor: "+detail);
            count++;
        }
        internal static int TestEditing()
        {
            int checks=0;
            using(var form=new EditorForm(new Bitmap(1280,940,PixelFormat.Format32bppRgb))){
                using(var g=Graphics.FromImage(form.source)){
                    g.Clear(Color.Red);g.FillRectangle(Brushes.Blue,640,0,640,940);
                }
                var initial=new Rectangle(120,140,110,90);
                var expanded=ExpandToPoint(form.whole,initial,new Point(39,240),0);
                RequireEditor(expanded.Contains(initial) && expanded.Contains(39,240),"expand by click",ref checks);
                var fixedBox=ExpandToPoint(form.whole,new Rectangle(390,520,100,100),new Point(22,1),1);
                RequireEditor(fixedBox.Width==fixedBox.Height && fixedBox.Contains(22,1) && fixedBox.Contains(430,550),"expand / fixed",ref checks);
                form.selection=initial;form.LayoutTools();
                RequireEditor(!form.primary.Exists(b=>b.Key=="Crop"),"hide crop for screen capture",ref checks);
                foreach(var kind in new[]{Outline.Round,Outline.Circle,Outline.Ellipse,Outline.Triangle,Outline.Free,Outline.Polygon}){
                    form.selection=initial;form.SetOutline(kind);
                    if(form.NeedsTrace){
                        form.AddTracePoint(new Point(175,140));form.AddTracePoint(new Point(230,185));
                        form.AddTracePoint(new Point(175,230));form.AddTracePoint(new Point(120,185));
                        form.FinishTrace();
                    }
                    using(var flat=form.FlattenSelection()){
                        RequireEditor(form.Lossless && flat.PixelFormat==PixelFormat.Format32bppArgb,"force lossless "+kind,ref checks);
                        RequireEditor(flat.GetPixel(0,0).ToArgb()==0 && flat.GetPixel(flat.Width/2,flat.Height/2).ToArgb()==Color.Red.ToArgb(),"transparent and opaque "+kind,ref checks);
                        using(var stream=new MemoryStream(Exporter.Png(flat),false))
                        using(var check=new Bitmap(stream))RequireEditor(check.GetPixel(0,0).A==0,"PNG "+kind,ref checks);
                    }
                    var selected=form.selection;
                    if(kind==Outline.Circle)RequireEditor(selected.Width==90 && selected.Height==90,"circle stays round",ref checks);
                    if(kind==Outline.Ellipse)RequireEditor(selected==initial && form.ratio==0,"ellipse uses full box",ref checks);
                    RequireEditor(!form.OutlineContains(new RectangleF(selected.Left+1,selected.Top+1,3,3)),"partial mark baked "+kind,ref checks);
                    RequireEditor(form.OutlineContains(new RectangleF(170,175,8,10)),"center editable "+kind,ref checks);
                }
                form.Undo(false);
                RequireEditor(form.outline==Outline.Free && form.contour.Length==4,"restore free outline",ref checks);
                form.Undo(true);
                RequireEditor(form.outline==Outline.Polygon && form.contour.Length==4,"restore polygon",ref checks);
                TestVertices(form,ref checks);
                form.SetOutline(Outline.Rect);form.selection=form.whole;
                form.mode=Mode.Arrow;
                for(int i=0;i<arrowNames.Length;i++){
                    form.arrowStyle=i;
                    Decal arrow=form.NewVector(new[]{new Point(180,210),new Point(490,380)});
                    using(var pixels=new Bitmap(800,600,PixelFormat.Format32bppArgb))
                    using(var g=Graphics.FromImage(pixels)){
                        RenderLayer(g,arrow);
                        using(var region=ShapeRegion(arrow)){
                            RequireEditor(!region.IsEmpty(g) && PlacedBounds(arrow).Contains(490,380),"arrow bounds "+i,ref checks);
                            bool painted=false;
                            for(int y=376;y<385;y++)for(int x=486;x<495;x++)painted|=pixels.GetPixel(x,y).A>0;
                            RequireEditor(painted,"arrow tip "+i,ref checks);
                        }
                    }
                    form.historyLayers.Add(arrow);
                }
                using(var data=new MemoryStream()){
                    using(var writer=new BinaryWriter(data,System.Text.Encoding.UTF8,true))form.WriteLayers(writer,form.selection);
                    data.Position=0;
                    using(var reader=new BinaryReader(data))form.ReadLayers(reader);
                    for(int i=0;i<arrowNames.Length;i++)RequireEditor(ArrowStyle(form.decals[i])==i,"restore arrow "+i,ref checks);
                }
                form.decals.Clear();
                form.SetOutline(Outline.Circle);
                form.selection=new Rectangle(100,100,200,200);
                form.mode=Mode.Number;
                form.decals.Add(form.NewVector(new[]{new Point(200,200)}));
                form.decals.Add(form.NewVector(new[]{new Point(125,125)}));
                using(var background=new Bitmap(200,200,PixelFormat.Format32bppArgb)){
                    using(var g=Graphics.FromImage(background))g.Clear(Color.Red);
                    RequireEditor(form.BakeForHistory(background,form.selection) && form.historyLayers.Count==1,"bake layer crossing profile",ref checks);
                    RequireEditor(background.GetPixel(3,3).ToArgb()==0,"no unselected pixels stored in project",ref checks);
                }
                form.SetOutline(Outline.Rect);form.selection=form.whole;
                form.decals.Clear();
                form.mode=Mode.Lens;
                var lens=form.NewVector(new[]{new Point(75,120),new Point(230,285)});
                RequireEditor(form.SampleMark(ref lens,0) && lens.Image.GetPixel(10,10).R==255,"lens original",ref checks);
                form.decals.Add(lens);form.active=0;form.decalStart=lens;form.drag=Drag.Sticker;
                lens.X=920;form.decals[0]=lens;
                using(var preview=new Bitmap(1280,940))
                using(var g=Graphics.FromImage(preview)){
                    form.RenderDecals(g);
                    RequireEditor(preview.GetPixel(920,200).B==255 && form.assets.Count==1,"live lens resampling",ref checks);
                }
                form.decals.Clear();form.drag=Drag.None;
                form.mode=Mode.Number;form.decals.Add(form.NewVector(new[]{new Point(160,120)}));
                RequireEditor(!form.WheelLayer(new MouseEventArgs(MouseButtons.None,0,160,120,120),Keys.Control),"wheel with modifier reserved",ref checks);
                form.WheelLayer(new MouseEventArgs(MouseButtons.None,0,160,120,120),Keys.None);
                RequireEditor(form.decals[0].Size>42,"wheel changes number",ref checks);
                form.decals[0]=new Decal{Caption="Text",Look=new TextLook{Family="Arial",Pixels=28}};
                form.mode=Mode.Text;form.textLook=form.decals[0].Look;
                form.WheelLayer(new MouseEventArgs(MouseButtons.None,0,160,120,-120),Keys.None);
                RequireEditor(form.decals[0].Look.Pixels<28,"wheel changes text",ref checks);
            }
            TestCoordinates(ref checks);
            TestPointer(ref checks);
            TestClearAll(ref checks);
            TestToolbar(ref checks);
            TestArrowPreferences(ref checks);
            return checks;
        }
        static void TestPointer(ref int count)
        {
            using(var form=new EditorForm(new Bitmap(1280,940)))
            using(var screen=new Bitmap(1280,940))
            using(var g=Graphics.FromImage(screen))
            using(var args=new PaintEventArgs(g,new Rectangle(0,0,1280,940))){
                form.area=new Rectangle(-320,-180,1280,940);
                using(var background=Graphics.FromImage(form.source))background.Clear(Color.White);
                form.selection=Rectangle.Empty;
                form.LayoutTools();
                foreach(Point p in new[]{Point.Empty,new Point(1279,0),new Point(0,939),new Point(1279,939),new Point(201,148)}){
                    form.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,p.X,p.Y,0));
                    form.DrawEditor(args);
                    var box=form.lastPointerBox;
                    var bounds=form.monitor;
                    RequireEditor(form.DesktopPointer==new Point(p.X-320,p.Y-180),"absolute pointer position",ref count);
                    RequireEditor(!box.IsEmpty && bounds.Contains(box) && !box.Contains(p) &&
                        !form.pointerObstacles.Exists(r=>r.IntersectsWith(box)),"pointer avoids hints and edges",ref count);
                }
                form.selection=new Rectangle(100,100,750,430);form.LayoutTools();
                form.mouse=new Point(340,300);form.DrawEditor(args);
                var before=form.lastPointerBox;
                int x=before.Left+8,y=before.Top+4;
                using(var flat=form.FlattenSelection())
                    RequireEditor(screen.GetPixel(x,y).R<160 && flat.GetPixel(x-100,y-100).R==255,"pointer never reaches capture",ref count);
                form.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,440,310,0));
                form.DrawEditor(args);
                RequireEditor(form.lastPointerBox!=before && form.DesktopPointer==new Point(120,130),"pointer follows after selection",ref count);
                form.drag=Drag.Resize;form.end=form.mouse;form.before=form.selection;form.handle=10;
                form.DrawEditor(args);
                RequireEditor(!form.pointerObstacles.Exists(r=>r.IntersectsWith(form.lastPointerBox)),"pointer avoids magnifier",ref count);
                form.before=form.selection=form.whole;
                foreach(var corner in new[]{5,6,9,10}){
                    var point=CaptureCoordinates.Corner(form.whole,corner);
                    form.handle=corner;form.mouse=form.end=new Point(Math.Min(point.X,1279),Math.Min(point.Y,939));
                    form.DrawEditor(args);
                    var label=form.lastPointerBox;var cursor=form.mouse;
                    RequireEditor(Math.Abs(label.Top-cursor.Y)<80 && !form.pointerObstacles.Exists(r=>r.IntersectsWith(label)),
                        "pointer stays beside mouse at edge "+corner,ref count);
                }
            }
            using(var form=new EditorForm(new Bitmap(1280,940),true))
            using(var screen=new Bitmap(1280,940))
            using(var g=Graphics.FromImage(screen))
            using(var args=new PaintEventArgs(g,new Rectangle(0,0,1280,940))){
                form.Configure(false,"",false);form.DrawEditor(args);
                RequireEditor(form.lastPointerBox==Rectangle.Empty,"no screen pointer in image editor",ref count);
            }
        }
        static void TestCoordinates(ref int count)
        {
            var desktop=new Rectangle(-320,-180,1280,940);
            var limit=new Point(desktop.Right,desktop.Bottom);
            Rectangle box;string error;
            RequireEditor(CaptureCoordinates.TryBounds(desktop,desktop.Location,limit,out box,out error) && box==desktop,"full virtual desktop",ref count);
            RequireEditor(CaptureCoordinates.TryBounds(desktop,new Point(959,759),limit,out box,out error) &&
                box.Size==new Size(1,1),"last desktop pixel",ref count);
            foreach(var end in new[]{new Point(0,40),new Point(20,-1),new Point(961,1),new Point(1,761)}){
                RequireEditor(!CaptureCoordinates.TryBounds(desktop,Point.Empty,end,out box,out error) &&
                    !String.IsNullOrEmpty(error),"invalid coordinate bounds "+end,ref count);
            }
            RequireEditor(!CaptureCoordinates.TryBounds(desktop,new Point(int.MinValue,0),new Point(int.MaxValue,1),out box,out error),"reject coordinate overflow",ref count);
            var corners=new[]{new Point(-90,-30),new Point(210,-30),new Point(-90,125),new Point(210,125)};
            RequireEditor(CaptureCoordinates.TryBounds(desktop,corners[0],corners[3],out box,out error) &&
                box==new Rectangle(-90,-30,300,155),"negative screen coordinates",ref count);
            using(var form=new EditorForm(new Bitmap(desktop.Width,desktop.Height))){
                form.area=desktop;form.selection=Rectangle.Empty;
                form.ApplyCoordinates(box);
                RequireEditor(form.selection==new Rectangle(230,150,300,155) && form.bar!=Rectangle.Empty,"coordinates to editable local selection",ref count);
                form.source.SetPixel(230,150,Color.Red);form.source.SetPixel(529,304,Color.Blue);
                using(var flat=form.FlattenSelection())
                    RequireEditor(flat.Size==box.Size && flat.GetPixel(0,0).R==255 && flat.GetPixel(299,154).B==255,"exact pixels at both edges",ref count);
                int[] ids={5,6,9,10};
                for(int i=0;i<ids.Length;i++){
                    var local=Point.Subtract(corners[i],(Size)desktop.Location);
                    RequireEditor(form.CoordinateCorner(local)==ids[i],"corner hit "+i,ref count);
                    var target=Point.Add(corners[i],new Size(12,-17));
                    Rectangle moved;
                    RequireEditor(CaptureCoordinates.TryMove(desktop,box,ids[i],target,out moved,out error) &&
                        CaptureCoordinates.Corner(moved,ids[i])==target && CaptureCoordinates.Corner(moved,ids[3-i])==corners[3-i],"hold opposite corner "+i,ref count);
                }
                RequireEditor(form.CoordinateCorner(new Point(350,150))==0,"ignore edge midpoint",ref count);
                Rectangle invalid;
                RequireEditor(!CaptureCoordinates.TryMove(desktop,box,5,new Point(211,0),out invalid,out error),"reject crossed corner",ref count);
                form.SetOutline(Outline.Circle);
                var circle=form.selection;
                form.ApplyCoordinates(box);
                RequireEditor(!form.IsShaped && form.ratio==0 && form.DesktopOrigin==box,"coordinates reset fixed shape",ref count);
                form.Undo(false);
                RequireEditor(form.outline==Outline.Circle && form.ratio==1 && form.selection==circle,"undo coordinates",ref count);
                form.Undo(true);
                RequireEditor(!form.IsShaped && form.selection==new Rectangle(230,150,300,155),"redo coordinates",ref count);
            }
        }
        static void TestToolbar(ref int count)
        {
            var saved=Toolbar;
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"toolbar.ini");
            try{
                Toolbar=new ToolbarLayout();
                using(var form=new EditorForm(new Bitmap(1024,768))){
                    form.Configure(true,"",false);
                    RequireEditor(form.primary.Count==31 && form.primary[1].Key=="Box" && form.primary[30].Key=="customize","default toolbar",ref count);
                    foreach(float scale in new[]{.65f,1,1.25f,1.5f,1.75f,2,2.5f}){
                        form.dpi=scale;form.monitor=new Rectangle(0,0,(int)(scale*1010),768);form.LayoutTools();
                        var bounds=form.monitor;var row=form.bar;
                        RequireEditor(bounds.Contains(row) && form.buttons.TrueForAll(b=>row.Contains(b.R)),"toolbar fits "+scale,ref count);
                        var panel=form.RatioBox();var coordinates=form.CoordinateButton(panel);
                        RequireEditor(bounds.Contains(panel) && panel.Contains(coordinates) && !coordinates.IntersectsWith(form.ShapeButton(panel)),
                            "coordinate button fits beside shape menu "+scale,ref count);
                        var repeat=form.RepeatButton(panel);
                        RequireEditor(repeat.Left>coordinates.Right && panel.Contains(repeat) &&
                            form.primary.Exists(b=>b.Key=="Transform") && !form.primary.Exists(b=>b.Key=="scan"),"repeat and new tools "+scale,ref count);
                    }
                    form.Choose(Mode.Eraser);
                    var hideEraser=new ToolbarLayout(Toolbar);
                    hideEraser.Toggle(11);
                    form.ApplyToolbar(hideEraser);
                    RequireEditor(form.mode==Mode.Select && form.secondary.Count==0,"exit eraser when hidden",ref count);
                    form.ApplyToolbar(new ToolbarLayout());
                    var draft=new ToolbarLayout(Toolbar);
                    draft.Toggle(0);draft.Move(2,0);
                    RequireEditor(Toolbar.KeyAt(0)=="Box" && Toolbar.IsVisible(0),"toolbar cancel isolation",ref count);
                    RequireEditor(draft.Save(file),"save toolbar",ref count);
                    Toolbar=ToolbarLayout.Load(file);form.LayoutTools();
                    RequireEditor(form.primary[1].Key=="Arrow" && !form.primary.Exists(b=>b.Key=="Box"),"restore order and checkboxes",ref count);
                    RequireEditor(!form.primary.Exists(b=>b.Key=="Crop") && form.primary.Exists(b=>b.Key=="Long"),"capture-only tools",ref count);
                    for(int i=0;i<Toolbar.Count;i++)if(Toolbar.IsVisible(i))Toolbar.Toggle(i);
                    form.LayoutTools();
                    RequireEditor(form.primary.Count==2 && form.primary[1].Key=="customize","can restore when empty",ref count);
                    var msg=new Message();
                    form.ProcessCmdKey(ref msg,Keys.R);
                    RequireEditor(form.mode==Mode.Box,"hidden tool via shortcut",ref count);
                }
                Toolbar.Reset();
                using(var form=new EditorForm(new Bitmap(900,630),true)){
                    form.Configure(false,"",false);
                    RequireEditor(!form.primary.Exists(b=>b.Key=="pin" || b.Key=="Long" || b.Key=="ratio") && form.primary.Exists(b=>b.Key=="Crop"),"image editor tool availability",ref count);
                }
                File.WriteAllLines(file,new[]{"-Line","Line","scan","obsolete"});
                var migrated=ToolbarLayout.Load(file);
                RequireEditor(migrated.Count==28 && migrated.KeyAt(0)=="Line" && !migrated.IsVisible(0),"unknown and duplicate tools",ref count);
            }finally{Toolbar=saved;if(File.Exists(file))File.Delete(file);}
        }
        static void TestClearAll(ref int count)
        {
            using(var icons=new EditorForm(new Bitmap(1280,940))){
                icons.Choose(Mode.Eraser);
                foreach(float scale in new[]{1f,1.25f,1.5f,1.75f,2f,2.5f}){
                    icons.dpi=scale;
                    var bounds=icons.monitor=new Rectangle(0,0,icons.U(1280),icons.U(940));
                    for(int i=0;i<4;i++){
                        icons.eraseType=i;icons.LayoutTools();
                        var main=icons.primary.Find(b=>b.Key=="clearAll");
                        var sub=icons.secondary.Find(b=>b.Key=="uiClearAll");
                        RequireEditor(main!=null && sub!=null && sub.Label=="清" && sub.Width==main.Width && bounds.Contains(sub.R),
                            "eraser clear layout "+i+" at "+scale,ref count);
                        int side=icons.U(32);
                        using(var image=new Bitmap(side*2,side)){
                            main.R=new Rectangle(0,0,side,side);sub.R=new Rectangle(side,0,side,side);
                            using(var g=Graphics.FromImage(image)){icons.PaintButton(g,main);icons.PaintButton(g,sub);}
                            bool ink=false,match=true;
                            for(int x=0;x<side;x++)for(int y=0;y<side;y++){
                                var pixel=image.GetPixel(x,y);
                                ink|=pixel.A!=0;match&=pixel.ToArgb()==image.GetPixel(x+side,y).ToArgb();
                            }
                            RequireEditor(ink && match,"eraser clear icon "+i+" at "+scale,ref count);
                        }
                    }
                }
            }
            using(var form=new EditorForm(new Bitmap(1280,940))){
                var selected=form.selection=new Rectangle(100,90,500,400);
                using(var g=Graphics.FromImage(form.source))g.Clear(Color.MediumPurple);
                var ends=new[]{new Point(160,120),new Point(280,190)};
                form.mode=Mode.Box;form.CommitVector(ends);
                form.mode=Mode.Mask;form.CommitVector(ends);
                form.Choose(Mode.Eraser);
                var clear=form.secondary.Find(b=>b.Key=="uiClearAll");
                RequireEditor(clear!=null && !clear.Off && clear.Label=="清" && clear.Width==form.MainTool("clearAll").Width,
                    "eraser clear button matches the toolbar",ref count);
                RequireEditor(clear.Help=="清除所有可编辑标注、马赛克、改字和贴画  Ctrl+Delete","eraser clear tooltip",ref count);
                int before=form.undo.Count;
                form.InvokeTool("uiClearAll");
                RequireEditor(form.decals.Count==0 && form.undo.Count==before+1,"clear marks in one step",ref count);
                RequireEditor(form.secondary.Exists(b=>b.Key=="uiClearAll" && b.Label=="清" && b.Off),"disable clear on empty canvas",ref count);
                using(var flat=form.FlattenSelection())
                    RequireEditor(form.selection==selected && flat.Size==selected.Size && flat.GetPixel(60,30).ToArgb()==Color.MediumPurple.ToArgb(),"clear preserves selection and pixels",ref count);
                var msg=new Message();
                var key=Keys.Control|Keys.Delete;
                form.ProcessCmdKey(ref msg,key);
                RequireEditor(form.undo.Count==before+1,"empty clear skips history",ref count);
                form.Undo(false);
                RequireEditor(form.decals.Count==2 && form.decals[0].Kind==Mode.Box && form.decals[1].Image!=null &&
                    form.decals[1].Image.Width>0,"undo restores vector and bitmap",ref count);
                form.Undo(true);
                RequireEditor(form.decals.Count==0 && form.selection==selected,"redo clear",ref count);
                form.Undo(false);
                RequireEditor(form.ProcessCmdKey(ref msg,key) && form.decals.Count==0 && form.redo.Count==0,"clear shortcut",ref count);
                form.Undo(false);
                string saved=Shortcuts.Encode(Shortcuts.Snapshot());
                bool edit=Shortcuts.DoubleClickEdit;
                try{
                    Shortcuts.Load("line="+(int)key,edit);
                    RequireEditor(Shortcuts.Match(key,"line") && !Shortcuts.Match(key,"clearAll"),"legacy shortcut takes precedence",ref count);
                    Shortcuts.Load(null,edit,key);
                    RequireEditor(!Shortcuts.Match(key,"clearAll"),"preserve old capture key",ref count);
                    var map=Shortcuts.Defaults();
                    var custom=Keys.Control|Keys.Shift|Keys.K;
                    map["clearAll"]=custom;
                    Shortcuts.Load(Shortcuts.Encode(map),edit);
                    form.Choose(Mode.Eraser);
                    RequireEditor(form.secondary.Exists(b=>b.Key=="uiClearAll" && b.Help.EndsWith(SettingsForm.FormatHotkey(custom))),
                        "eraser clear tooltip follows custom shortcut",ref count);
                    form.ProcessCmdKey(ref msg,key);
                    RequireEditor(form.decals.Count==2,"old clear shortcut released",ref count);
                    RequireEditor(form.ProcessCmdKey(ref msg,custom) && form.decals.Count==0,"custom clear shortcut",ref count);
                }finally{Shortcuts.Load(saved,edit);}
            }
        }
        static void TestVertices(EditorForm form,ref int count)
        {
            var slots=QuickBall.Normalize(new[]{"ellipse","circle","triangle"});
            RequireEditor(String.Join(",",slots)=="ellipse,circle,triangle","shape shortcuts",ref count);
            form.selection=new Rectangle(120,140,110,90);
            form.SetInitialShape("ellipse");
            RequireEditor(form.outline==Outline.Ellipse,"ellipse shortcut",ref count);
            var panel=form.ProfileBox();
            var screen=form.monitor;
            RequireEditor(screen.Contains(panel) && !panel.IntersectsWith(form.RatioBox()),"shape panel fits",ref count);
            for(int i=0;i<profiles.Length;i++){
                var cell=form.ProfileOption(panel,i);
                RequireEditor(panel.Contains(cell) && (i==0 || !cell.IntersectsWith(form.ProfileOption(panel,i-1))),"shape option "+i,ref count);
            }
            form.SetInitialShape("triangle");
            var original=form.selection;
            form.selection=new Rectangle(120,10,110,90);
            form.LayoutTools();
            using(var screenPixels=new Bitmap(1280,940))
            using(var g=Graphics.FromImage(screenPixels))
            using(var args=new PaintEventArgs(g,screen)){
                form.DrawEditor(args);
                var vertexPixel=screenPixels.GetPixel(175,10);
                RequireEditor(vertexPixel.ToArgb()==Color.FromArgb(8,124,255).ToArgb(),"top-edge triangle vertex visible",ref count);
            }
            form.selection=original;form.LayoutTools();
            var deltas=new[]{new Point(-25,-20),new Point(25,-10),new Point(3,25)};
            for(int vertex=0;vertex<3;vertex++){
                var prior=form.SelectionState();
                var beforePoints=TrianglePoints(prior.Rect,prior.Path);
                form.start=form.mouse=Point.Round(beforePoints[vertex]);
                form.before=prior.Rect;
                RequireEditor(form.BeginVertex() && form.vertexIndex==vertex,"select vertex "+vertex,ref count);
                form.mouse=Point.Add(form.start,(Size)deltas[vertex]);
                form.UpdateDrag();form.EndVertex(true);form.drag=Drag.None;
                var next=form.SelectionState();
                var after=TrianglePoints(next.Rect,next.Path);
                for(int i=0;i<3;i++){
                    PointF expected=beforePoints[i];
                    if(i==vertex)expected=PointF.Add(expected,(Size)deltas[vertex]);
                    RequireEditor(Distance(after[i],expected)<.02,"independent vertex "+vertex+" / "+i,ref count);
                }
                form.Undo(false);
                RequireEditor(form.selection==prior.Rect && form.contour==prior.Path,"undo vertex "+vertex,ref count);
                form.Undo(true);
                RequireEditor(form.selection==next.Rect && form.contour==next.Path,"redo vertex "+vertex,ref count);
            }
            var moved=form.SelectionState();
            var vertices=TrianglePoints(moved.Rect,moved.Path);
            form.start=form.mouse=Point.Round(vertices[0]);
            form.before=moved.Rect;
            RequireEditor(form.BeginVertex(),"start cancelled vertex",ref count);
            form.mouse=new Point(201,120);form.UpdateDrag();
            using(var screenPixels=new Bitmap(1280,940))
            using(var g=Graphics.FromImage(screenPixels)){
                RequireEditor(form.ShowingDetail,"magnifier follows dragged vertex",ref count);
                form.PaintDetail(g);
            }
            form.CancelDrag();
            RequireEditor(form.selection==moved.Rect && form.contour==moved.Path,"cancel vertex",ref count);
            using(var pixels=form.FlattenSelection()){
                int x=(int)((vertices[0].X+vertices[1].X+vertices[2].X)/3)-moved.Rect.Left;
                int y=(int)((vertices[0].Y+vertices[1].Y+vertices[2].Y)/3)-moved.Rect.Top;
                RequireEditor(pixels.GetPixel(x,y).A==255 && pixels.GetPixel(pixels.Width-1,0).ToArgb()==0,"triangle alpha",ref count);
            }
            form.drag=Drag.Move;form.start=moved.Rect.Location;
            form.mouse=Point.Add(form.start,new Size(44,23));form.UpdateDrag();
            var shifted=form.selection;
            var shiftedPoints=TrianglePoints(shifted,form.contour);
            for(int i=0;i<3;i++)RequireEditor(Distance(shiftedPoints[i],PointF.Add(vertices[i],new Size(44,23)))<.02,"move triangle "+i,ref count);
            form.drag=Drag.Resize;form.before=shifted;form.handle=10;
            form.mouse=new Point(shifted.Right+shifted.Width,shifted.Bottom+shifted.Height);form.UpdateDrag();form.drag=Drag.None;
            var stretched=TrianglePoints(form.selection,form.contour);
            for(int i=0;i<3;i++){
                var expected=new PointF(2*shiftedPoints[i].X-shifted.Left,2*shiftedPoints[i].Y-shifted.Top);
                RequireEditor(Distance(stretched[i],expected)<.02,"resize triangle "+i,ref count);
            }
        }
        static void TestArrowPreferences(ref int count)
        {
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"drawing-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                File.WriteAllLines(path,new[]{"5","-65536","-16777216","0","0"});
                using(var old=new EditorForm(new Bitmap(1280,940))){
                    old.LoadDrawingStyle(path);
                    RequireEditor(old.preferredArrow==0 && old.preferredStroke==5,"old drawing preferences",ref count);
                    old.PickArrowStyle(6,path);
                }
                using(var next=new EditorForm(new Bitmap(1280,940))){
                    next.LoadDrawingStyle(path);next.Choose(Mode.Arrow);
                    var mark=next.NewVector(new[]{new Point(200,200),new Point(400,300)});
                    RequireEditor(ArrowStyle(mark)==6,"arrow persists between editors",ref count);
                    mark.Value=ArrowId+1;next.LoadMarkStyle(mark);next.StoreDrawingStyle(path);
                    next.LoadDrawingStyle(path);next.Choose(Mode.Arrow);
                    RequireEditor(next.arrowStyle==6,"selecting old arrow does not change preference",ref count);
                    for(int i=arrowNames.Length-1;i>=0;i--){
                        next.PickArrowStyle(i,path);next.LoadDrawingStyle(path);
                        RequireEditor(next.arrowStyle==i && next.preferredArrow==i,"remember arrow "+i,ref count);
                    }
                    File.WriteAllLines(path,new[]{"5","-65536","-16777216","0","0","99999"});
                    next.LoadDrawingStyle(path);
                    RequireEditor(next.preferredArrow==0 && next.preferredStroke==5,"invalid arrow preference",ref count);
                }
            }finally{File.Delete(path);File.Delete(path+".new");}
        }
    }
}
