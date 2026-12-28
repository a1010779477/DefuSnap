using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestMarkDialog230
    {
        internal static int Run()
        {
            var root=AppDomain.CurrentDomain.BaseDirectory;
            if(!StoragePaths.Current.Portable || Program.DataFolder!=Path.Combine(root,"Data") ||
               !Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)).StartsWith("core-",StringComparison.Ordinal))
                throw new InvalidOperationException("An isolated portable test directory is required.");
            var source=Path.Combine(root,"mark-"+Guid.NewGuid().ToString("N")+".png");
            using(var pixels=new Bitmap(60,40)){
                pixels.SetPixel(9,11,Color.Red);
                pixels.Save(source,System.Drawing.Imaging.ImageFormat.Png);
            }
            string key=WatermarkImages.Import(source);
            try{return SettingsForm.TestWatermarkPresets(key);}
            finally{WatermarkImages.Remove(key);}
        }
    }

    internal sealed partial class SettingsForm
    {
        internal static int TestWatermarkPresets(string key)
        {
            int checks=0,writes=0;
            bool fail=false;
            Action<bool,string> check=delegate(bool ok,string name){
                if(!ok)throw new InvalidOperationException("Watermark presets: "+name);
                checks++;
            };
            var clock=new TimeWatermark{Detail=4,Pixels=28};
            var custom=new CustomWatermark{Text="原稿",Enabled=true};
            string a=clock.Encode(),b=custom.Encode();
            using(var host=new Panel{Size=new Size(960,800)})
            using(var ui=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,
                delegate{writes++;return fail?"模拟写入失败":null;},delegate{},delegate{},delegate{},true,0)){
                ui.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,false,false);
                ui.ConfigureAccess(new AccessKeys());
                ui.ConfigureDisplay(true,false);
                ui.ConfigureWatermark(clock);
                ui.ConfigureOtherWatermark(custom);
                ui.TopLevel=false;
                ui.FormBorderStyle=FormBorderStyle.None;
                host.Controls.Add(ui);
                ui.Visible=true;
                ui.CreateControl();
                ui.OnShown(EventArgs.Empty);
                ui.ShowPage(5);

                check(ui.otherBody.Visible && !ui.timeBody.Visible && ui.autoSave && !ui.Dirty && writes==0,
                    "existing text preset opens on its page without saving");
                check(ui.automaticMark.Visible && !ui.automaticMark.Checked,"automatic watermark starts off");
                ui.automaticMark.Checked=true;
                check(ui.Watermark.Automatic && TimeWatermark.Parse(ui.Watermark.Encode()).Automatic &&
                    !ui.Dirty && !ui.Watermark.Enabled && ui.OtherWatermark.Enabled,"automatic is independent of the preset");
                fail=true;ui.automaticMark.Checked=false;fail=false;
                check(ui.Watermark.Automatic && ui.automaticMark.Checked && !ui.Dirty,"failed automatic switch write rolls back");
                ui.automaticMark.Checked=false;
                check(ui.timeTab.Visible && ui.otherTab.Visible && ui.bothTab.Visible,"preset choices visible");
                ui.otherText.Text="  ";
                check(ui.otherStatus.Text.Contains("文字"),"guide users with missing text");
                ui.otherText.Text="样稿";
                ui.otherInk.Choice=Color.DarkCyan;
                ui.otherAngle.Value=32;
                ui.otherScale.Value=39;
                ui.otherTransparency.Value=16;
                ui.otherRows.SelectedIndex=2;
                ui.otherColumns.SelectedIndex=1;
                ui.timeTab.PerformClick();
                check(ui.timeBody.Visible && !ui.otherBody.Visible && ui.Watermark.Enabled &&
                      !ui.OtherWatermark.Enabled && !ui.Dirty,"select time without confirmation");
                ui.watermarkInk.Choice=Color.Lime;
                ui.watermarkStyle.SelectedIndex=2;
                ui.watermarkPixels.Value=52;
                ui.bothTab.PerformClick();
                ui.FlushWatermark();
                var stamp=ui.Watermark;
                var mark=ui.OtherWatermark;
                check(ui.otherBody.Visible && !ui.timeBody.Visible && !ui.pending.Enabled && !ui.Dirty &&
                      stamp.Enabled && stamp.Pixels==52 && stamp.TextColor==Color.Lime && mark.Enabled &&
                      mark.Text=="样稿" && mark.Scale==39 && mark.Angle==32 && mark.Transparency==16 &&
                      mark.Ink==Color.DarkCyan && mark.Rows==3 && mark.Columns==2,"combined preset retains styles");
                check(stamp.Format(new DateTime(2022,3,4,5,6,7))=="2022-03-04 05:06:07","time format retained");
                stamp.Enabled=mark.Enabled=false;
                check(ui.Watermark.Enabled && ui.OtherWatermark.Enabled && clock.Encode()==a && custom.Encode()==b,
                    "independent inputs and outputs");

                var savedTime=ui.Watermark.Encode();
                var savedCustom=ui.OtherWatermark.Encode();
                fail=true;
                ui.timeTab.PerformClick();
                check(ui.Watermark.Encode()==savedTime && ui.OtherWatermark.Encode()==savedCustom &&
                    !ui.Dirty && ui.otherBody.Visible,"failed choice restores previous preset");
                fail=false;
                ui.otherTab.PerformClick();
                check(!ui.Watermark.Enabled && ui.OtherWatermark.Enabled && !ui.Dirty,"leave combined preset for text");
                var count=writes;
                ui.ConfigureWatermark(new TimeWatermark());
                ui.ConfigureOtherWatermark(new CustomWatermark());
                check(ui.timeBody.Visible && !ui.otherBody.Visible && !ui.Watermark.Enabled && !ui.OtherWatermark.Enabled &&
                      !ui.Dirty && writes==count,"legacy defaults use time page without rewriting preferences");
                ui.ConfigureWatermark(TimeWatermark.Parse(savedTime));
                ui.ConfigureOtherWatermark(CustomWatermark.Parse(savedCustom));
                check(ui.otherBody.Visible && ui.Watermark.Enabled && ui.OtherWatermark.Enabled && !ui.Dirty &&
                    writes==count,"restore existing combined preset without saving");

                string library=String.Join("|",WatermarkImages.List());
                ui.otherPictureMode.PerformClick();
                check(ui.otherStatus.Text.Contains("图片") && ui.otherPicture==null,"missing picture hint");
                ui.otherImageList.SelectedIndex=Array.IndexOf(ui.otherKeys,key);
                ui.FlushWatermark();
                check(ui.OtherWatermark.ImageKey==key && ui.OtherWatermark.UseImage && ui.OtherWatermark.Enabled &&
                    ui.Watermark.Enabled && !ui.Dirty && ui.otherPicture!=null &&
                    ui.otherPicture.GetPixel(9,11).ToArgb()==Color.Red.ToArgb(),"substitute image in combined preset");
                ui.timeTab.PerformClick();
                ui.otherTab.PerformClick();
                check(!ui.Watermark.Enabled && ui.OtherWatermark.Enabled && ui.OtherWatermark.ImageKey==key &&
                      ui.otherImageRow.Visible && !ui.otherTextRow.Visible && library==String.Join("|",WatermarkImages.List()),
                    "switch back to the saved picture without changing the image library");
            }
            return checks;
        }
    }
}
