using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal static int TestHighlighter280()
        {
            int count=0;
            var original=Toolbar;
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"highlight-"+Guid.NewGuid().ToString("N")+".ini");
            try{
                File.WriteAllLines(path,new[]{"-Pen","Box","Text","undo","@rows=3"});
                Toolbar=ToolbarLayout.Load(path);
                RequireEditor(Toolbar.Split==4 && Toolbar.IsHidden("Pen") && Toolbar.KeyAt(2)=="Highlighter" &&
                    Toolbar.KeyAt(3)=="Text" && Toolbar.KeyAt(4)=="undo","keep custom rows on upgrade",ref count);
                Toolbar=new ToolbarLayout();
                foreach(bool picture in new[]{false,true}){
                    File.WriteAllLines(path,new[]{"7","-65536","-16777216","0","-1","0","Mask.Shape=1","Mask.Style=6"});
                    using(var f=new EditorForm(new Bitmap(1280,940),picture)){
                        f.LoadDrawingStyle(path);
                        using(var g=Graphics.FromImage(f.source)){
                            g.Clear(Color.White);
                            g.FillRectangle(Brushes.Black,200,122,10,10);
                        }
                        f.Choose(Mode.Mask);
                        f.InvokeTool("Highlighter");
                        RequireEditor(f.mode==Mode.Highlighter && f.primary.Exists(b=>b.Key=="Highlighter" && b.Lit) &&
                            f.secondary.Exists(b=>b.Key=="uiPick") && f.SliderValue==60 && f.InkIs(palette[2]),
                            "yellow, independent of pen and mask "+picture,ref count);
                        var first=new Point(350,150);var last=new Point(120,110);
                        CaptureGesture(f,first,new Point(last.X,first.Y));
                        RequireEditor(f.decals.Count==0,"no empty highlight",ref count);
                        CaptureGesture(f,first,last);
                        RequireEditor(f.decals.Count==1 && f.active==0 && !f.decals[0].Permanent &&
                            f.DecalHit(new Point(125,115))==0 && f.DecalHit(new Point(111,115))<0,
                            "reverse drag fills full rectangle",ref count);
                        using(var result=f.FlattenSelection()){
                            var light=result.GetPixel(126,115);var dark=result.GetPixel(205,125);
                            RequireEditor(light.R==255 && light.G>230 && light.B>150 && light.B<170 &&
                                dark.R==102 && dark.G>75 && dark.B<20 && result.GetPixel(100,125).ToArgb()==Color.White.ToArgb(),
                                "transparent yellow keeps light and dark pixels distinct",ref count);
                        }
                        f.InvokeTool("color4");
                        RequireEditor(f.decals[0].Tint.ToArgb()==palette[4].ToArgb() && f.decals[0].Value==60,
                            "recolor keeps transparency",ref count);
                        foreach(bool keep in new[]{false,true}){
                            f.initialValue=f.SliderValue;f.initialMark=f.decals[0];
                            f.slider=f.secondary.Find(b=>b.Key=="uiSlider");
                            f.mouse=new Point(f.slider.R.Left,f.slider.R.Top);f.UpdateSlider();
                            RequireEditor(f.decals[0].Value==5 && f.SliderValue==5,"slider lower bound",ref count);
                            f.mouse=new Point(f.slider.R.Right,f.slider.R.Top);f.UpdateSlider();
                            RequireEditor(f.decals[0].Value==95 && f.SliderValue==95,"slider upper bound",ref count);
                            f.FinishSlider(keep);
                            RequireEditor(f.SliderValue==(keep?95:60) && f.decals[0].Value==f.SliderValue,"slider commit "+keep,ref count);
                        }
                        f.Undo(false);
                        RequireEditor(f.decals.Count==1 && f.decals[0].Value==60,"one undo per slider drag",ref count);
                        f.Undo(true);
                        f.InvokeTool("place");
                        CaptureGesture(f,new Point(180,132),new Point(180,132));
                        RequireEditor(f.mode==Mode.Highlighter && f.SliderValue==95 && f.InkIs(palette[4]),"reselect rectangle",ref count);
                        using(var pixels=new Bitmap(f.source))
                        using(var stream=new MemoryStream())
                        using(var writer=new BinaryWriter(stream))
                        using(var restored=new EditorForm(new Bitmap(f.source))){
                            RequireEditor(f.BakeForHistory(pixels,f.selection),"editable highlight in history",ref count);
                            f.WriteLayers(writer,f.selection);writer.Flush();stream.Position=0;
                            using(var reader=new BinaryReader(stream))restored.ReadLayers(reader);
                            var mark=restored.decals[0];
                            RequireEditor(mark.Kind==Mode.Highlighter && mark.Value==95 && mark.Tint.ToArgb()==palette[4].ToArgb() &&
                                mark.Width==230 && mark.Height==40,"history keeps color, alpha and corners",ref count);
                        }
                    }
                    using(var fresh=ToolEditor(path)){
                        fresh.Choose(Mode.Highlighter);
                        RequireEditor(fresh.SliderValue==95 && fresh.InkIs(palette[4]),"remember editor highlighter",ref count);
                        fresh.Choose(Mode.Pen);
                        RequireEditor(fresh.SliderValue==7 && fresh.InkIs(Color.Red),"preserve pen settings",ref count);
                    }
                }
                File.WriteAllLines(path,new[]{"marker,"+Color.Green.ToArgb()+",5","highlight,-256,2,150"});
                PinShelf.TestHighlight280(path,delegate(bool pass,string name){RequireEditor(pass,name,ref count);});
            }finally{Toolbar=original;File.Delete(path);}
            return count;
        }
    }
    internal sealed partial class PinShelf
    {
        internal static void TestHighlight280(string path,Action<bool,string> check)
        {
            bool previous=PinGlass.TestOffscreen;
            try{
                PinGlass.TestOffscreen=true;
                using(var shelf=new PinShelf()){
                    shelf.inks=new PinInkBook(path);
                    var source=new Bitmap(400,200);
                    using(var g=Graphics.FromImage(source))g.Clear(Color.White);
                    shelf.Add(source);
                    var page=shelf.Pages[0];
                    shelf.windows[page.Id].TestHighlight280(check);
                    var saved=new PinInkBook(path);
                    var rectangle=saved.Create("highlight",Rectangle.Empty);
                    var text=saved.Create("marker",Rectangle.Empty);
                    check(rectangle.Color.ToArgb()==Color.Blue.ToArgb() && rectangle.Transparency==65 &&
                        text.Color.ToArgb()==Color.Green.ToArgb() && text.Transparency==60 && text.Size==5,
                        "free and text highlighters keep independent preferences");
                }
            }finally{PinGlass.TestOffscreen=previous;}
        }
    }
    internal sealed partial class PinWindow
    {
        internal void TestHighlight280(Action<bool,string> check)
        {
            image.Size=new Size(200,100);
            SetMode(PinMode.Highlighter);
            // Seed the press without taking mouse capture from a desktop application.
            selectionStart=new Point(pad+80,pad+21);
            picking=true;
            var end=new MouseEventArgs(MouseButtons.Left,1,pad+10,pad+20,0);
            OnMouseMove(end);
            check(selected==new Rectangle(pad+10,pad+20,71,2) && pickedLine==null && probing==null,
                "a thin rectangle never snaps to a text row or starts OCR");
            OnMouseUp(end);
            check(page.HasStamps && editingStamp!=null && editingStamp.Kind=="highlight" &&
                editingStamp.Area==new Rectangle(20,40,142,4) && editingStamp.Transparency==60,
                "scaled pin uses source coordinates and rejects corrupt transparency");
            using(var full=page.Read(Size.Empty))
                check(full.GetPixel(21,40).B==153 && full.GetPixel(160,43).B==153 &&
                    full.GetPixel(21,39).B==255 && full.GetPixel(21,44).B==255,"exact filled bounds on plain image");
            Restyle(Color.Blue,editingStamp.Size);
            Restyle(editingStamp.Color,editingStamp.Size,5);
            using(var full=page.Read(Size.Empty))
                check(full.GetPixel(60,41).R==166 && full.GetPixel(60,41).B==255,"one translucent fill after restyle");
            UndoStamp();
            check(!page.HasStamps,"one undo clears the restyled pin highlight");
            selected=new Rectangle(pad+10,pad+20,71,20);
            MarkSelected("marker");
            using(var full=page.Read(Size.Empty))
                check(full.GetPixel(21,40).R==255 && full.GetPixel(21,60).R==153,"existing text marker keeps its band");
        }
    }
}
