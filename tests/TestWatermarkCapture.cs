using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SettingsForm
    {
        internal static int TestWatermarkSettings()
        {
            int checks=0,writes=0;
            bool fail=false;
            Action<bool,string> verify=delegate(bool pass,string reason){
                if(!pass)throw new InvalidOperationException("Watermark preferences: "+reason);
                checks++;
            };
            using(var form=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,
                delegate{writes++;return fail?"模拟写入失败":null;},delegate{},delegate{},delegate{},true,0)){
                form.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,false,false);
                form.ConfigureAccess(new AccessKeys());
                form.ConfigureDisplay(true,false);
                form.ConfigureWatermark(new TimeWatermark());
                form.ConfigureOtherWatermark(new CustomWatermark{Enabled=true,Text="示例"});
                form.OnShown(EventArgs.Empty);
                form.ShowPage(5);
                verify(!form.Watermark.Enabled && !form.Dirty && writes==0,"no writes on load");
                form.ShowWatermarkTab(false);
                verify(writes==1 && form.Watermark.Enabled && !form.OtherWatermark.Enabled && !form.Dirty,"time preset saved");
                form.watermarkStyle.SelectedIndex=1;
                form.watermarkDetail.SelectedIndex=4;
                verify(writes==3 && form.Watermark.Style==1 && form.Watermark.Detail==4,"format and precision independent");
                form.watermarkPixels.Value=68;
                form.watermarkTransparency.Value=25;
                form.watermarkInk.Choice=Color.Navy;
                form.watermarkBackground.Choice=Color.Wheat;
                form.WatermarkChanged(0);
                var saved=form.Watermark;
                verify(saved.TextColor.ToArgb()==Color.Navy.ToArgb() && saved.PlateColor.ToArgb()==Color.Wheat.ToArgb() &&
                    saved.Pixels==68 && saved.Transparency==25 && !form.Dirty,"custom colours and sizes");
                form.watermarkPlate.Checked=false;
                verify(!form.Watermark.Backplate && !form.watermarkBackground.Enabled && !form.watermarkTransparency.Enabled,"plate controls disabled");
                form.watermarkPlate.Checked=true;
                verify(form.Watermark.Encode()==saved.Encode(),"plate restored with same colour");
                fail=true;
                form.watermarkPixels.Value=12;
                verify(form.Watermark.Encode()==saved.Encode() && form.watermarkPixels.Value==68 && !form.Dirty,"failed save restores settings");
                fail=false;
                form.ShowWatermarkTab(true);
                saved.Enabled=false;
                verify(form.Watermark.Encode()==saved.Encode() && form.OtherWatermark.Enabled,"switching presets preserves time style");
                int previous=writes;
                form.ConfigureWatermark(TimeWatermark.Parse(saved.Encode()));
                verify(writes==previous && !form.Dirty && form.Watermark.Encode()==saved.Encode(),"load persisted form without incidental save");
            }
            return checks;
        }
    }

    internal sealed partial class EditorForm
    {
        // Compare the same portion of a preview, a published selection or
        // the background of an editable project without reading the screen.
        static bool SamePatch(Bitmap a,Point from,Bitmap b,Point to,Size size)
        {
            for(int y=0;y<size.Height;y+=2)
                for(int x=0;x<size.Width;x+=2)
                    if(a.GetPixel(from.X+x,from.Y+y).ToArgb()!=b.GetPixel(to.X+x,to.Y+y).ToArgb())return false;
            return true;
        }

        internal static int TestWatermarkCapture()
        {
            int checks=0;
            DateTime instant=new DateTime(2026,12,24,21,54,59);
            var options=new TimeWatermark{Enabled=true,Style=1,Detail=4,Pixels=24,Transparency=40};
            using(var form=new EditorForm(new Bitmap(920,600,PixelFormat.Format32bppRgb))){
                using(var g=Graphics.FromImage(form.source))g.Clear(Color.White);
                var selectionBox=new Rectangle(60,66,730,410);
                form.selection=selectionBox;
                var sample=new Point(370,340);
                var view=new Point(sample.X+selectionBox.X,sample.Y+selectionBox.Y);
                var size=new Size(350,65);
                form.SetCaptureWatermark(options,instant);
                var frozen=options.Copy();
                options.Enabled=false;options.Pixels=78;
                using(var plain=form.FlattenSelection())
                using(var image=form.FlattenSelection(true))
                using(var expected=(Bitmap)plain.Clone()){
                    using(var g=Graphics.FromImage(expected))frozen.Draw(g,new Rectangle(Point.Empty,expected.Size),instant);
                    RequireEditor(!SamePatch(plain,sample,image,sample,size),"watermark in captured picture",ref checks);
                    RequireEditor(SamePatch(expected,sample,image,sample,size),"snapshot of style and time used once",ref checks);
                    RequireEditor(SamePatch(plain,sample,form.source,view,size),"clean source and OCR",ref checks);
                    using(var preview=new Bitmap(form.source.Width,form.source.Height)){
                        using(var g=Graphics.FromImage(preview)){
                            g.Clear(Color.White);
                            form.PaintWatermarks(g,form.selection);
                        }
                        RequireEditor(SamePatch(preview,view,image,sample,size),"preview uses the same crop coordinates",ref checks);
                    }
                    form.mode=Mode.Number;
                    form.decals.Add(form.NewVector(new[]{new Point(176,190)}));
                    using(var background=form.source.Clone(form.selection,PixelFormat.Format32bppArgb)){
                        RequireEditor(form.BakeForHistory(background,form.selection) && form.historyLayers.Count==1,"stamp preserves editable annotations",ref checks);
                        RequireEditor(SamePatch(background,sample,image,sample,size),"project keeps original time",ref checks);
                        using(var reopened=new EditorForm((Bitmap)background.Clone(),true))
                        using(var exported=reopened.FlattenSelection(true))
                            RequireEditor(SamePatch(exported,sample,image,sample,size),"no double stamp on history or pin edit",ref checks);
                    }
                    form.decals.Clear();
                    form.DirectAction="ocr";
                    using(var ocr=form.FlattenSelection(true))RequireEditor(SamePatch(ocr,sample,plain,sample,size),"OCR-only action",ref checks);
                    form.DirectAction=null;
                    form.SetCaptureWatermark(options,instant);
                    using(var disabled=form.FlattenSelection(true))RequireEditor(SamePatch(disabled,sample,plain,sample,size),"disabled output unchanged",ref checks);
                    form.SetCaptureWatermark(frozen,instant);
                    form.outline=Outline.Ellipse;
                    using(var ellipse=form.FlattenSelection(true))
                    using(var original=form.FlattenSelection()){
                        RequireEditor(ellipse.GetPixel(ellipse.Width-1,ellipse.Height-1).ToArgb()==0,"shaped corner remains transparent",ref checks);
                        RequireEditor(!SamePatch(ellipse,Point.Empty,original,Point.Empty,ellipse.Size),"watermark inside ellipse",ref checks);
                    }
                }
            }
            foreach(bool pin in new[]{false,true})
                using(var form=new EditorForm(new Bitmap(850,1550),!pin)){
                    using(var g=Graphics.FromImage(form.source))g.Clear(Color.White);
                    form.selection=new Rectangle(10,240,740,1200);
                    form.Configure(true,null);
                    form.SetCaptureWatermark(new TimeWatermark{Enabled=true,Pixels=22,Transparency=0},instant);
                    bool confirmed=false,pinned=false;
                    Bitmap result=null;
                    form.Confirmed+=delegate(Bitmap b){confirmed=true;result=b;};
                    form.PinRequested+=delegate(Bitmap b){pinned=true;result=b;};
                    form.Finish(false,pin);
                    using(result){
                        RequireEditor(pinned==pin && confirmed!=pin && result!=null,"confirmation dispatch",ref checks);
                        RequireEditor(result.Size==new Size(740,1200) && result.GetPixel(700,1185).R<150 &&
                            result.GetPixel(700,185).R==255,"single stamp at lower right on pin or cropped long image",ref checks);
                    }
                }
            return checks;
        }
    }
}
