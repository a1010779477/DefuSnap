using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SettingsForm
    {
        internal static int TestOtherWatermarkSettings()
        {
            int checks=0,writes=0;bool fail=false;
            Action<bool,string> verify=delegate(bool pass,string message){
                if(!pass)throw new InvalidOperationException("Custom watermark settings: "+message);
                checks++;
            };
            using(var ui=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,
                delegate{writes++;return fail?"模拟写入失败":null;},delegate{},delegate{},delegate{},true,0)){
                ui.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,false,false);
                ui.ConfigureAccess(new AccessKeys());
                ui.ConfigureDisplay(true,false);
                ui.ConfigureWatermark(new TimeWatermark{Enabled=true,Style=3});
                ui.ConfigureOtherWatermark(new CustomWatermark());
                ui.OnShown(EventArgs.Empty);
                ui.ShowPage(5);
                verify(writes==0 && !ui.Dirty && !ui.OtherWatermark.Enabled && ui.Watermark.Enabled,"independent defaults");
                ui.ShowWatermarkTab(true);
                verify(writes==1 && !ui.Dirty && ui.OtherWatermark.Enabled && !ui.Watermark.Enabled,"select text preset");
                verify(ui.otherColumns.SelectedIndex==0 && ui.otherRows.SelectedIndex==0 &&
                    ui.otherColumns.Items.Count==20 && ui.otherRows.Items.Count==20 && ui.otherTotal.Text.Contains("1"),"single watermark by default");
                ui.otherText.Text="示例  仅供学习 | 2026";
                ui.FlushWatermark();
                verify(writes==2 && ui.OtherWatermark.Text==ui.otherText.Text && ui.OtherWatermark.Enabled,"text entry and flush");
                ui.otherAngle.Value=34;
                ui.otherScale.Value=60;
                ui.otherTransparency.Value=28;
                ui.otherInk.Choice=Color.Navy;
                ui.OtherChanged(0);
                var edit=ui.OtherWatermark;
                verify(edit.Enabled && edit.Scale==60 && edit.Angle==34 && edit.Transparency==28 &&
                    edit.Ink.ToArgb()==Color.Navy.ToArgb() && ui.Watermark.Style==3 && !ui.Watermark.Enabled && !ui.Dirty,"preserve inactive time style");
                edit.X=308;edit.Y=697;
                ui.ConfigureOtherWatermark(edit);
                ui.otherColumns.SelectedIndex=2;
                ui.otherRows.SelectedIndex=1;
                var grid=ui.OtherWatermark;
                verify(grid.Columns==3 && grid.Rows==2 && grid.X==500 && grid.Y==500 && ui.otherTotal.Text.Contains("6") &&
                    !ui.Dirty && ui.Watermark.Style==3,"3 by 2 auto-saved and centred without changing time");
                var preview=ui.otherPreview;
                int x=preview.Width/6,y=preview.Height/4;
                ui.StartPreviewDrag(preview,new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                verify(ui.OtherWatermark.X==500 && ui.OtherWatermark.Y==500,"grabbing first copy keeps group centre");
                ui.MovePreview(preview,new MouseEventArgs(MouseButtons.Left,1,x+preview.Width/25,y+preview.Height/25,0));
                ui.EndPreviewDrag();
                var moved=ui.OtherWatermark;
                verify(moved.X>530 && moved.X<=540 && moved.Y>525 && moved.Y<=540 && moved.Rows==2 && moved.Columns==3 &&
                    moved.Angle==34 && moved.Scale==60 && !ui.Dirty,"drag moves entire grid and saves");
                ui.ConfigureOtherWatermark(CustomWatermark.Parse(moved.Encode()));
                verify(ui.OtherWatermark.Encode()==moved.Encode() && ui.otherColumns.SelectedIndex==2 && ui.otherRows.SelectedIndex==1,
                    "reloading preserves group position");
                ui.CenterWatermark();
                var centered=ui.OtherWatermark;
                verify(centered.Encode()==grid.Encode(),"centre without loss of style or grid");
                fail=true;
                ui.otherAngle.Value=0;
                verify(ui.OtherWatermark.Encode()==centered.Encode() && !ui.Dirty,"rollback on failed commit");
                ui.otherColumns.SelectedIndex=8;
                verify(ui.OtherWatermark.Encode()==centered.Encode() && ui.otherColumns.SelectedIndex==2 &&
                    ui.otherTotal.Text.Contains("6") && !ui.Dirty,"failed grid change rolls back controls");
                fail=false;
                string dir=AppDomain.CurrentDomain.BaseDirectory;
                string logo=Path.Combine(dir,"印章甲.png"),second=Path.Combine(dir,"印章乙.png");
                using(var b=new Bitmap(36,30)){
                    using(var g=Graphics.FromImage(b))g.Clear(Color.FromArgb(180,60,70,80));
                    b.Save(logo,ImageFormat.Png);b.Save(second,ImageFormat.Png);
                }
                ui.ImportWatermarks(new[]{logo,second});
                string key=ui.OtherWatermark.ImageKey;
                verify(ui.OtherWatermark.UseImage && WatermarkImages.LabelFor(key)=="印章甲" &&
                       ui.otherImageList.Items.Count>=2 && ui.otherPicture!=null,"multi-select uses first picture");
                verify(ui.OtherWatermark.Columns==3 && ui.OtherWatermark.Rows==2,"picture shares text layout");
                ui.otherColumns.SelectedIndex=19;
                ui.otherRows.SelectedIndex=19;
                verify(ui.otherTotal.Text.Contains("400") && ui.OtherWatermark.Columns==20 &&
                    ui.OtherWatermark.Rows==20 && !ui.Dirty,"picture grid upper bounds and total");
                foreach(var asset in WatermarkImages.List())
                    if(WatermarkImages.LabelFor(asset)=="印章乙")ui.otherImageList.SelectedIndex=Array.IndexOf(ui.otherKeys,asset);
                var final=ui.OtherWatermark;
                verify(final.ImageKey!=key && WatermarkImages.LabelFor(final.ImageKey)=="印章乙","select from library");
                ui.SetOtherMode(false);
                verify(ui.OtherWatermark.Text==centered.Text && ui.otherPicture==null,"text retained when switching back");
                ui.SetOtherMode(true);
                verify(ui.OtherWatermark.Encode()==final.Encode() && ui.otherPicture!=null,"image retained after mode change");
                ui.ShowWatermarkTab(false);
                verify(ui.Watermark.Enabled && !ui.OtherWatermark.Enabled && !ui.Dirty && ui.OtherWatermark.ImageKey==final.ImageKey,
                    "time preset keeps picture selection");
                WatermarkImages.Remove(key);
                WatermarkImages.Remove(final.ImageKey);
            }
            return checks;
        }
    }

    internal sealed partial class EditorForm
    {
        internal static int TestOtherWatermarkCapture()
        {
            int checks=0;
            var opt=new CustomWatermark{Enabled=true,UseImage=true,Angle=0,Scale=50,Transparency=50};
            var box=new Rectangle(80,60,700,420);
            using(var logo=new Bitmap(100,50))
            using(var ed=new EditorForm(new Bitmap(900,600))){
                using(var g=Graphics.FromImage(logo))g.Clear(Color.Red);
                using(var g=Graphics.FromImage(ed.source))g.Clear(Color.White);
                ed.selection=box;
                ed.SetCaptureWatermark(new TimeWatermark{Enabled=true,Detail=0},new DateTime(2026,12,24));
                ed.SetOtherWatermark(opt,logo);
                opt.Transparency=100;
                ed.mode=Mode.Number;
                ed.decals.Add(ed.NewVector(new[]{new Point(430,270)}));
                using(var original=ed.FlattenSelection())
                using(var result=ed.FlattenSelection(true)){
                    RequireEditor(original.GetPixel(300,210).G==255 && result.GetPixel(300,210).G>=125 &&
                        result.GetPixel(300,210).G<=130,"one overlay, OCR left untouched",ref checks);
                    RequireEditor(!SamePatch(original,new Point(605,350),result,new Point(605,350),new Size(95,70)),
                        "time and logo coexist",ref checks);
                    RequireEditor(SamePatch(original,Point.Empty,result,Point.Empty,new Size(90,90)),"no overlay outside bounds",ref checks);
                    bool tinted=false;
                    for(int y=190;y<230;y++)for(int x=330;x<370;x++)
                        if(original.GetPixel(x,y).B>245 && result.GetPixel(x,y).B<140)tinted=true;
                    RequireEditor(tinted,"watermark overlays annotation",ref checks);
                }
                ed.decals.Clear();ed.mode=Mode.Select;
                var click=new MouseEventArgs(MouseButtons.Left,1,430,270,0);
                RequireEditor(!ed.WatermarkPointer(click,Keys.None) && ed.WatermarkPointer(click,Keys.Alt),"opt-in move gesture",ref checks);
                ed.OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,500,312,0));
                RequireEditor(ed.customMark.X==600 && ed.customMark.Y==600 && ed.selection==box,"move without dragging selection",ref checks);
                ed.CancelDrag();
                RequireEditor(ed.customMark.X==500 && ed.customMark.Y==500 && ed.selection==box,"cancel drag",ref checks);
                ed.WatermarkPointer(click,Keys.Alt);
                ed.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,500,312,0));
                RequireEditor(ed.customMark.X==600 && ed.customMark.Y==600 && ed.drag==Drag.None,"move committed for capture",ref checks);
                var wheel=new MouseEventArgs(MouseButtons.None,0,430,270,120);
                RequireEditor(!ed.WatermarkWheel(wheel,Keys.Control) && ed.WatermarkWheel(wheel,Keys.Alt) &&
                    ed.customMark.Scale==53 && ed.WatermarkWheel(wheel,Keys.Shift|Keys.Alt) && ed.customMark.Angle==5,"scale and rotate",ref checks);
                RequireEditor(ed.WatermarkPointer(new MouseEventArgs(MouseButtons.Right,1,430,270,0),Keys.Alt) &&
                    ed.customMark.X==500 && ed.customMark.Y==500 && opt.Angle==0 && opt.Scale==50,"centre and keep defaults",ref checks);
                ed.DirectAction="ocr";
                using(var plain=ed.FlattenSelection())
                using(var ocr=ed.FlattenSelection(true))
                    RequireEditor(SamePatch(plain,Point.Empty,ocr,Point.Empty,box.Size),"no mark in OCR-only mode",ref checks);
                ed.DirectAction=null;
                ed.SetCaptureWatermark(new TimeWatermark(),DateTime.Now);
                var grid=new CustomWatermark{Enabled=true,UseImage=true,Columns=3,Rows=2,Scale=25,Angle=0,Transparency=50};
                ed.SetOtherWatermark(grid,logo);
                var anchor=new MouseEventArgs(MouseButtons.Left,1,197,165,0);
                RequireEditor(ed.WatermarkPointer(anchor,Keys.Alt) && ed.customMark.X==500 && ed.customMark.Y==500,
                    "grab the first stamp without jumping",ref checks);
                ed.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,211,186,0));
                RequireEditor(ed.selection==box && ed.customMark.X>500 && ed.customMark.Y>500 && grid.X==500 && grid.Y==500,
                    "drag whole grid without altering preferences",ref checks);
                using(var output=ed.FlattenSelection(true)){
                    bool moved=true;
                    for(int row=0;row<2;row++)for(int col=0;col<3;col++){
                        int x=(int)Math.Round((col+.5)*box.Width/3)+14;
                        int y=(int)Math.Round((row+.5)*box.Height/2)+21;
                        moved&=Math.Abs(output.GetPixel(x,y).G-128)<=2;
                    }
                    RequireEditor(moved,"all six logos follow one drag",ref checks);
                }
                ed.DirectAction="ocr";
                using(var plain=ed.FlattenSelection())
                using(var ocr=ed.FlattenSelection(true))
                    RequireEditor(SamePatch(plain,Point.Empty,ocr,Point.Empty,box.Size),"OCR ignores the entire grid",ref checks);
                ed.DirectAction=null;
                var clock=new TimeWatermark{Enabled=true,Style=1,Pixels=40,Backplate=false};
                ed.SetCaptureWatermark(clock,new DateTime(2026,12,24,21,54,0));
                grid.Scale=100;grid.Angle=45;grid.Y=1000;
                ed.SetOtherWatermark(grid,logo);
                using(var result=ed.FlattenSelection(true))
                using(var timeOnly=new Bitmap(box.Width,box.Height)){
                    var area=ed.DrawGridClock(null,new Rectangle(Point.Empty,box.Size));
                    using(var g=Graphics.FromImage(timeOnly)){
                        g.Clear(Color.White);
                        ed.DrawGridClock(g,new Rectangle(Point.Empty,box.Size));
                    }
                    var lower=new Point(0,area.Bottom);
                    RequireEditor(area.Height<box.Height && SamePatch(result,lower,timeOnly,lower,new Size(box.Width,box.Height-area.Bottom)) &&
                        !SamePatch(result,Point.Empty,timeOnly,Point.Empty,area.Size),"clock and rotated grid have separate space",ref checks);
                }
                ed.SetCaptureWatermark(new TimeWatermark(),DateTime.Now);
                ed.SetOtherWatermark(new CustomWatermark{Enabled=true,Text="仅供学习",Angle=-18,Columns=3,Rows=2},null);
                ed.mode=Mode.Number;
                ed.decals.Add(ed.NewVector(new[]{new Point(150,140)}));
                using(var plain=ed.FlattenSelection())
                using(var flat=ed.FlattenSelection(true))
                using(var background=ed.source.Clone(box,PixelFormat.Format32bppArgb)){
                    RequireEditor(!SamePatch(plain,Point.Empty,flat,Point.Empty,flat.Size),"text-only stamp",ref checks);
                    var patch=new Point(160,80);
                    RequireEditor(ed.BakeForHistory(background,box) && SamePatch(flat,patch,background,patch,new Size(400,280)),
                        "same stamp in saved project",ref checks);
                }
            }
            return checks;
        }
    }
}
