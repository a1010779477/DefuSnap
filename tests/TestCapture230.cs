using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ZXing;

namespace DefuSnap
{
    internal sealed partial class EditorForm
    {
        internal static int TestCapture230()
        {
            int count=0;
            var saved=lastCapture;
            try{
                lastCapture=null;
                using(var form=new EditorForm(new Bitmap(1120,720))){
                    form.selection=Rectangle.Empty;
                    form.RepeatCapture();
                    RequireEditor(form.selection==Rectangle.Empty && form.status!=null,"nothing to repeat",ref count);
                    form.area=new Rectangle(-900,-150,1120,720);
                    form.selection=new Rectangle(410,60,240,156);
                    form.outline=Outline.Triangle;
                    form.contour=new[]{new PointF(.1f,0),new PointF(.9f,.8f),new PointF(.3f,1)};
                    form.Confirmed+=delegate(Bitmap result){result.Dispose();};
                    form.Finish(false);
                }
                using(var form=new EditorForm(new Bitmap(1280,750))){
                    form.area=new Rectangle(-990,-120,1280,750);
                    using(var g=Graphics.FromImage(form.source))g.Clear(Color.Green);
                    form.selection=Rectangle.Empty;
                    var btn=form.RepeatButton(form.RatioBox());
                    var at=form.mouse=new Point(btn.Left+3,btn.Top+3);
                    var click=new MouseEventArgs(MouseButtons.Left,1,at.X,at.Y,0);
                    RequireEditor(form.RatioPointer(click) && !form.consumed && form.selection==new Rectangle(500,30,240,156),
                        "restore absolute negative screen coordinates without publishing",ref count);
                    RequireEditor(form.outline==Outline.Triangle && form.contour[1].Y==.8f,"restore shape",ref count);
                    using(var image=form.FlattenSelection())
                        RequireEditor(image.GetPixel(0,0).A==0 && image.GetPixel(100,100).G==Color.Green.G,"fresh desktop pixels",ref count);
                    form.contour[1]=PointF.Empty;
                    form.ApplyCoordinates(new Rectangle(-820,-90,180,170));
                    form.RepeatCapture();
                    RequireEditor(form.contour[1].Y==.8f,"repeated contour is independent",ref count);
                    form.Undo(false);
                    RequireEditor(!form.IsShaped && form.selection==new Rectangle(170,30,180,170),"undo repeat",ref count);
                }
                using(var image=new EditorForm(new Bitmap(540,420),true))image.RememberCapture();
                using(var other=new EditorForm(new Bitmap(1080,640))){
                    other.RepeatCapture();
                    RequireEditor(other.selection==other.whole && other.status!=null,"no partial restore after display change",ref count);
                    using(var longImage=new EditorForm(new Bitmap(300,1000),true)){
                        longImage.LongCaptureRegion=new Rectangle(60,80,300,200);
                        longImage.RememberCapture();
                        other.RepeatCapture();
                        RequireEditor(other.selection==longImage.LongCaptureRegion && !other.IsShaped,
                            "long screenshot reselects the original on-screen viewport",ref count);
                    }
                }
            }finally{lastCapture=saved;}
            TestOfflineCodes(ref count);
            TestWatermarkTool(ref count);
            TestStampClick(ref count);
            return count;
        }
        static void TestWatermarkTool(ref int count)
        {
            var previous=Toolbar;
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"toolbar-230.ini");
            var when=new DateTime(2026,12,25,10,5,30);
            var defaults=new CustomWatermark{Enabled=true,Text="默认内容",Angle=-20};
            var clock=new TimeWatermark{Enabled=true,Detail=0};
            try{
                // Existing customized layouts must keep their order and hidden tools.
                File.WriteAllLines(path,new[]{"-Long","ocr","Box","Crop","Arrow","confirm"});
                Toolbar=ToolbarLayout.Load(path);
                using(var f=new EditorForm(new Bitmap(1260,720))){
                    f.SetWatermarkPreset(clock,defaults,when);
                    f.Choose(Mode.Pen);
                    RequireEditor(!f.HasWatermark && f.primary.Exists(b=>b.Key=="watermark" && b.Label=="印" && !b.Lit),
                        "preset is available as one compact tool, not yet active",ref count);
                    f.InvokeTool("watermark");
                    RequireEditor(f.primary.Exists(b=>b.Key=="watermark" && b.Lit) && Toolbar.IsHidden("Long"),
                        "legacy layout adds the active watermark tool",ref count);
                    var order=new ToolbarLayout(Toolbar);
                    int index=0;
                    while(index<order.Count && order.KeyAt(index)!="watermark")index++;
                    RequireEditor(index<order.Count && order.Label(index)=="水印截图","watermark tool name",ref count);
                    order.Move(index,0);order.Toggle(0);
                    RequireEditor(order.Save(path),"save hidden watermark",ref count);
                    f.ApplyToolbar(ToolbarLayout.Load(path));
                    RequireEditor(f.HasWatermark && f.mode==Mode.Pen && !f.primary.Exists(b=>b.Key=="watermark"),
                        "hiding button preserves marks and active pen",ref count);
                    order.Toggle(0);order.Save(path);f.ApplyToolbar(ToolbarLayout.Load(path));
                    RequireEditor(f.primary[1].Key=="watermark" && f.primary[1].Lit,"show and reorder watermark",ref count);
                    f.InvokeTool("watermark");
                    RequireEditor(!f.HasWatermark && !f.primary[1].Lit && f.mode==Mode.Pen,"single click detaches both",ref count);
                    f.InvokeTool("watermark");
                    RequireEditor(f.captureWatermark!=null && f.customMark.Text=="默认内容" && f.customMark.Angle==-20 &&
                        f.captureTime==when && defaults.Text=="默认内容" && defaults.Angle==-20 && clock.Enabled,
                        "preset, frozen clock and user settings survive toggle",ref count);
                    using(var plain=f.FlattenSelection())
                    using(var marked=f.FlattenSelection(true))
                        RequireEditor(!SamePatch(plain,Point.Empty,marked,Point.Empty,plain.Size),"applied mark on export only",ref count);
                }
                using(var f=new EditorForm(new Bitmap(1200,700),true)){
                    f.LayoutTools();
                    RequireEditor(!f.primary.Exists(b=>b.Key=="watermark"),"no new mark on reopened image",ref count);
                    f.SetWatermarkPreset(clock,defaults,when);f.LayoutTools();
                    RequireEditor(!f.HasWatermark && !f.primary[1].Lit,"long capture waits for stamp click",ref count);
                    f.InvokeTool("watermark");
                    RequireEditor(f.primary[1].Key=="watermark" && f.customMark.Text=="默认内容","new long shot uses defaults",ref count);
                }
            }finally{Toolbar=previous;File.Delete(path);}
        }
        static void TestStampClick(ref int count)
        {
            var root=AppDomain.CurrentDomain.BaseDirectory;
            if(!StoragePaths.Current.Portable || Program.DataFolder!=Path.Combine(root,"Data") ||
               !Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)).StartsWith("core-",StringComparison.Ordinal))
                throw new InvalidOperationException("Isolated watermark test directory required");
            var file=Path.Combine(root,"stamp-click.png");
            using(var logo=new Bitmap(96,48)){
                using(var g=Graphics.FromImage(logo))g.Clear(Color.Firebrick);
                logo.Save(file,System.Drawing.Imaging.ImageFormat.Png);
            }
            string key=WatermarkImages.Import(file);
            File.Delete(file);
            var previous=lastCapture;
            try{
                var instant=new DateTime(2026,12,28,15,7,11);
                foreach(var choice in new[]{"default","clock","text","picture","missing","empty"}){
                    var clock=new TimeWatermark{Enabled=choice=="clock",Detail=4,Style=3};
                    var custom=new CustomWatermark{Enabled=choice!="default" && !clock.Enabled,
                        UseImage=choice=="picture" || choice=="missing",Text=choice=="empty"?"":"内部样稿",
                        ImageKey=choice=="missing"?"":key,Angle=0,Transparency=0};
                    using(var f=new EditorForm(new Bitmap(1240,720))){
                        f.selection=new Rectangle(80,90,980,430);
                        using(var g=Graphics.FromImage(f.source))g.Clear(Color.White);
                        f.SetWatermarkPreset(clock,custom,instant);f.LayoutTools();
                        custom.Text="改动";clock.Style=1;
                        var button=f.primary.Find(b=>b.Key=="watermark");
                        RequireEditor(button!=null && button.Label=="印" && !button.Lit && f.ownedMarkImage==null,
                            "small inactive stamp and no eager image load "+choice,ref count);
                        using(var clean=f.FlattenSelection())
                        using(var untouched=f.FlattenSelection(true)){
                            RequireEditor(SamePatch(clean,Point.Empty,untouched,Point.Empty,clean.Size),
                                "no stamp before clicking "+choice,ref count);
                            f.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,button.R.Left+4,button.R.Top+5,0));
                            if(choice=="missing" || choice=="empty"){
                                RequireEditor(!f.HasWatermark && f.status!=null && !f.consumed,
                                    "unavailable preset shows inline guidance "+choice,ref count);
                                continue;
                            }
                            RequireEditor(f.HasWatermark && f.primary.Exists(b=>b.Key=="watermark" && b.Lit) &&
                                !f.consumed && f.captureTime==instant,"single click applies preset "+choice,ref count);
                            if(choice=="picture")
                                RequireEditor(f.captureWatermark==null && f.customMark.UseImage &&
                                    f.customImage.GetPixel(23,20).ToArgb()==Color.Firebrick.ToArgb(),"library image only",ref count);
                            else if(choice=="text")
                                RequireEditor(f.captureWatermark==null && f.customMark.Text=="内部样稿" &&
                                    f.customImage==null,"saved text only",ref count);
                            else RequireEditor(f.customMark==null && f.captureWatermark.Style==3 &&
                                f.captureWatermark.Enabled,"saved or fallback clock only",ref count);
                            using(var marked=f.FlattenSelection(true)){
                                RequireEditor(!SamePatch(clean,Point.Empty,marked,Point.Empty,clean.Size),"stamp rendered "+choice,ref count);
                                f.InvokeTool("watermark");
                                using(var clear=f.FlattenSelection(true))RequireEditor(!f.HasWatermark &&
                                    SamePatch(clean,Point.Empty,clear,Point.Empty,clean.Size),"second click clears "+choice,ref count);
                                f.InvokeTool("watermark");
                                Bitmap output=null;
                                f.Confirmed+=delegate(Bitmap result){output=result;};
                                f.InvokeTool("confirm");
                                using(output)RequireEditor(output!=null && SamePatch(marked,Point.Empty,output,Point.Empty,marked.Size),
                                    "done exports exactly one stamp "+choice,ref count);
                            }
                        }
                    }
                }
            }finally{lastCapture=previous;WatermarkImages.Remove(key);}
        }

        static void TestOfflineCodes(ref int count)
        {
            string url="https://example.org/一得?x=01&n=2";
            var writer=new BarcodeWriter {Format=BarcodeFormat.QR_CODE,
                Options=new ZXing.QrCode.QrCodeEncodingOptions {Width=260,Height=260,CharacterSet="UTF-8",Margin=4}};
            using(var qr=writer.Write(url)){
                RequireEditor(LocalCodeReader.Scan(qr,System.Threading.CancellationToken.None).Exists(h=>h.Value==url),"QR URL with Unicode",ref count);
                using(var screen=new Bitmap(704,460)){
                    using(var g=Graphics.FromImage(screen)){g.Clear(Color.White);g.DrawImageUnscaled(qr,52,118);}
                    RequireEditor(LocalCodeReader.Scan(screen,System.Threading.CancellationToken.None).Exists(h=>h.Value==url),"QR on a larger screenshot",ref count);
                    using(var g=Graphics.FromImage(screen))g.Clear(Color.White);
                    RequireEditor(LocalCodeReader.Scan(screen,System.Threading.CancellationToken.None).Count==0,"no code",ref count);
                }
            }
            writer=new BarcodeWriter {Format=BarcodeFormat.CODE_128,
                Options=new ZXing.Common.EncodingOptions {Width=440,Height=120,PureBarcode=true,Margin=18}};
            const string tracking="SF00012658901035";
            using(var barcode=writer.Write(tracking)){
                RequireEditor(LocalCodeReader.Scan(barcode,System.Threading.CancellationToken.None).Exists(h=>h.Value==tracking),"shipment code",ref count);
                barcode.RotateFlip(RotateFlipType.Rotate90FlipNone);
                RequireEditor(LocalCodeReader.Scan(barcode,System.Threading.CancellationToken.None).Exists(h=>h.Value==tracking),"vertical barcode",ref count);
            }
            string copied=null,raw="  00123\n"+url+"  ";
            using(var host=new Panel())
            using(var dlg=new CodeResultDialog(raw,delegate(string text){copied=text;})){
                dlg.TopLevel=false;host.Controls.Add(dlg);dlg.Visible=true;
                RequireEditor(copied==null,"no automatic clipboard write",ref count);
                dlg.AcceptButton.PerformClick();
                RequireEditor(copied==raw,"one click copies exact content",ref count);
            }
        }
    }
}
