using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    // The actual single-image editor remains offscreen. Use a real solid mask
    // and its normal confirmation path without touching the desktop or clipboard.
    internal sealed partial class EditorForm
    {
        internal void TestPiece280(Size size,Color expected,Color mark,bool apply,bool crop){
            if(!panoramic || source.Size!=size || selection!=new Rectangle(Point.Empty,size) ||
                source.GetPixel(size.Width/2,size.Height/2).ToArgb()!=expected.ToArgb())
                throw new InvalidOperationException("Collage: editor did not open the current full-resolution image");
            foreach(var key in new[]{"Box","Arrow","Pen","Highlighter","Text","Mask","Repair","Crop","Transform","ocr","watermark","undo","redo","confirm","cancel"})
                if(!primary.Exists(b=>b.Key==key))throw new InvalidOperationException("Collage: missing tool "+key);
            if(primary.Exists(b=>b.Key=="pin" || b.Key=="history" || b.Key=="save"))
                throw new InvalidOperationException("Collage: unrelated publish action in piece editor");
            if(HasWatermark)throw new InvalidOperationException("Collage: automatic stamp altered existing photo");
            InvokeTool("watermark");
            if(!HasWatermark || secondary.Exists(b=>b.Key=="wmAuto"))
                throw new InvalidOperationException("Collage: manual watermark tools missing or changed screenshot settings");
            InvokeTool("watermark");
            InvokeTool("Mask");style=6;shape=0;maskRadius=0;ink=mark;
            int x=size.Width/2,y=size.Height/2;
            CommitVector(new[]{new Point(x-30,y-24),new Point(x+30,y+24)});
            if(crop)selection=Rectangle.Inflate(selection,-12,-8);
            InvokeTool(apply?"confirm":"cancel");
            if(consumed!=apply)throw new InvalidOperationException("Collage: wrong editor completion");
        }
    }

    internal static class TestCollageEdit280
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static int checks;
        static void Check(bool ok,string detail){
            if(!ok)throw new InvalidOperationException("Collage: "+detail);
            checks++;
        }
        static T Field<T>(object target,string name){
            return (T)target.GetType().GetField(name,Local).GetValue(target);
        }
        static object Call(object target,string name,params object[] args){
            return target.GetType().GetMethod(name,Local).Invoke(target,args);
        }
        static byte[] Picture(int width,int height,Color color){
            using(var image=new Bitmap(width,height)){
                using(var g=Graphics.FromImage(image))g.Clear(color);
                return Exporter.Png(image);
            }
        }
        static string[] HistorySelection(HistoryStore store){
            using(var history=new HistoryForm(store,null)){
                var list=Field<object>(history,"list");
                Call(list,"ToggleAll");
                var order=Field<List<string>>(list,"Order").ToArray();
                Check(order.Length==2 && order.SequenceEqual(store.List()) &&
                    Field<SnapButton>(history,"collage").Enabled,"history selection opens the shared collage workflow");
                return order;
            }
        }
        static CollageSheet Sheet(CollageForm form){return Field<CollageSheet>(form,"sheet");}
        static int Steps(CollageForm form){return Field<List<CollageSheet>>(form,"history").Count;}
        static void Edit(CollageForm form,Color expected,Color mark,bool apply,bool crop=false){
            form.PieceClock=new TimeWatermark{Enabled=true,Automatic=true};
            var source=Sheet(form).Current.Image;
            using(var editor=(EditorForm)Call(form,"CreatePieceEditor"))
                editor.TestPiece280(new Size(source.Width,source.Height),expected,mark,apply,crop);
            Check(form.PieceClock.Automatic,"collage does not change capture preset");
        }
        static void CheckPixels(CollageForm form,string target,Color expected){
            var layout=Field<CollageLayout>(form,"layout");
            using(var image=layout.Render(CancellationToken.None)){
                Check(layout.Blocks.Count==2 && image.Size==layout.Output,"render all pieces");
                foreach(var block in layout.Blocks){
                    var preview=block.Source.Preview;
                    var color=block.Source.File==target?expected:Color.Teal;
                    int x=(int)((block.X-layout.Area.Left)*layout.Ratio);
                    int y=(int)((block.Y-layout.Area.Top)*layout.Ratio);
                    Check(preview.GetPixel(preview.Width/2,preview.Height/2).ToArgb()==color.ToArgb() &&
                        image.GetPixel(x,y).ToArgb()==color.ToArgb(),"preview and final pixels "+color);
                }
            }
        }
        static void CheckLayout(CollageSheet before,CollageSheet sheet){
            Check(sheet.Selected==before.Selected && sheet.Mode==before.Mode && sheet.Gap==before.Gap &&
                sheet.EqualSize==before.EqualSize && sheet.Trim==before.Trim && sheet.Paper==before.Paper &&
                sheet.HighDetail==before.HighDetail && sheet.Pieces.Count==before.Pieces.Count,"retain layout options");
            for(int i=0;i<sheet.Pieces.Count;i++){
                var a=before.Pieces[i];var b=sheet.Pieces[i];
                Check(a.Image.File==b.Image.File && a.X==b.X && a.Y==b.Y && a.Scale==b.Scale && a.Angle==b.Angle &&
                    a.BorderWidth==b.BorderWidth && a.BorderColor==b.BorderColor,"retain order and transforms");
                if(i!=sheet.Selected)Check(a.Image==b.Image,"other image untouched");
            }
        }
        // Verify both double-click targets, replacing only the modal prompt.
        static void DoubleClicks(CollageForm form,CollageStrip strip,CollagePreview preview,int index){
            var left=Field<Action>(preview,"EditRequested");
            var right=Field<Action>(strip,"EditRequested");
            Check(left!=null && left==right && left.Target==form,"both entry points share one editor");
            preview.EditRequested-=left;strip.EditRequested-=right;
            int picked=-1;
            Action capture=delegate{picked=Sheet(form).Selected;};
            preview.EditRequested+=capture;strip.EditRequested+=capture;
            var block=Field<CollageLayout>(form,"layout").Blocks[1-index];
            var p=Point.Round((PointF)Call(preview,"Display",new PointF(block.X,block.Y)));
            Call(preview,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,2,p.X,p.Y,0));
            Check(picked==1-index && !preview.Dragging,"double click opens clicked canvas item without moving it");
            var ui=Field<SnapUi>(form,"u");
            Call(strip,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,2,ui.P(16),ui.P(49)*index+ui.P(14),0));
            Check(picked==index,"double click opens clicked thumbnail");
            preview.EditRequested-=capture;strip.EditRequested-=capture;
            preview.EditRequested+=left;strip.EditRequested+=right;
        }
        static void Exercise(string[] files,string target,CollageMode mode){
            using(var form=new CollageForm(files)){
                var edit=Field<SnapButton>(form,"edit");
                Check(!edit.Enabled,"edit disabled while loading");
                Call(form,"OnShown",EventArgs.Empty);
                var watch=Stopwatch.StartNew();
                while(Field<bool>(form,"busy") && watch.ElapsedMilliseconds<7000){Application.DoEvents();Thread.Sleep(5);}
                Check(Sheet(form)!=null && edit.Enabled && edit.Text=="编辑单张" &&
                    edit.Parent.ClientRectangle.Contains(edit.Bounds),"edit appears in sidebar after load");
                Call(form,"SetMode",mode);
                var preview=Field<CollagePreview>(form,"preview");
                preview.SetCropping(true);
                Check(!edit.Enabled,"no edit during canvas crop");
                preview.SetCropping(false);
                var sheet=Sheet(form);
                sheet.Crop=RectangleF.Inflate(sheet.Layout().Bounds,-2,-2);
                Call(form,"RefreshPage");
                Check(!edit.Enabled,"restore cropped canvas first");
                sheet.Crop=RectangleF.Empty;
                Call(form,"RefreshPage");
                int index=Array.IndexOf(files,target);
                var strip=Field<CollageStrip>(form,"strip");
                var ui=Field<SnapUi>(form,"u");
                Call(strip,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,ui.P(16),ui.P(49)*index+ui.P(14),0));
                Check(edit.Enabled && sheet.Selected==index && sheet.Current.Image.File==target &&
                    sheet.Current.Image.Width>sheet.Current.Image.Preview.Width,"selected the large source");
                DoubleClicks(form,strip,preview,index);
                Call(form,"Shift",index==0?1:-1);
                Call(form,"SetBorder",4,Color.Green);
                if(sheet.Free){
                    Call(form,"ScaleItem",.75f);Call(form,"Rotate",15f);
                }else Call(form,"SetGap",13);
                var before=sheet.Copy();int steps=Steps(form);
                Edit(form,Color.Navy,Color.Red,false);
                Check(Steps(form)==steps && Sheet(form).Current.Image==before.Current.Image,"cancel leaves no change");
                CheckPixels(form,target,Color.Navy);
                Edit(form,Color.Navy,Color.Red,true);
                var temp=Field<FileStream>(Sheet(form).Current.Image,"edited").Name;
                Check(Steps(form)==steps+1 && Sheet(form).Current.Image!=before.Current.Image,"apply one undo step");
                CheckLayout(before,Sheet(form));CheckPixels(form,target,Color.Red);
                Edit(form,Color.Red,Color.Gold,true,true);
                Check(Sheet(form).Current.Image.Width==before.Current.Image.Width-24 &&
                    Sheet(form).Current.Image.Height==before.Current.Image.Height-16,"reopen applied pixels and crop just this item");
                CheckLayout(before,Sheet(form));CheckPixels(form,target,Color.Gold);
                Call(form,"ResetLayout");
                Check(Sheet(form).Pieces.Select(p=>p.Image.File).SequenceEqual(files),"reset restores source order");
                CheckPixels(form,target,Color.Gold);
                Call(form,"Undo");CheckLayout(before,Sheet(form));CheckPixels(form,target,Color.Gold);
                Call(form,"Undo");CheckPixels(form,target,Color.Red);
                Call(form,"Undo");CheckPixels(form,target,Color.Navy);
                Check(Steps(form)==steps && Sheet(form).Current.Image==before.Current.Image,"undo restores original");
                Check(!File.Exists(temp),"unused revision file released after undo");
            }
        }
        internal static int Run(){
            checks=0;
            string root=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"拼图单张-"+Guid.NewGuid().ToString("N"))).FullName;
            byte[] first=Picture(340,144,Color.Teal),second=Picture(1960,160,Color.Navy);
            string a=Path.Combine(root,"甲.png"),b=Path.Combine(root,"乙.png");
            File.WriteAllBytes(a,first);File.WriteAllBytes(b,second);
            var store=new HistoryStore(Path.Combine(root,"历史"));
            string oldA=store.Add(first,10),oldB=store.Add(second,10);
            var history=HistorySelection(store);
            var originals=Directory.GetFiles(root,"*",SearchOption.AllDirectories).ToDictionary(p=>p,File.ReadAllBytes);
            foreach(var mode in new[]{CollageMode.Horizontal,CollageMode.Vertical,CollageMode.Free}){
                Exercise(new[]{a,b},b,mode);
                Exercise(history,oldB,mode);
            }
            Check(store.List().Length==2 && history.Contains(oldA) && history.Contains(oldB),"no new history entry");
            Check(Directory.GetFiles(root,"*",SearchOption.AllDirectories).Length==originals.Count &&
                originals.All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),"original files and history index unchanged");
            return checks;
        }
    }
}
