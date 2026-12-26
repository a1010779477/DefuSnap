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
            try{return SettingsForm.TestMarkDialog(source,key);}
            finally{WatermarkImages.Remove(key);}
        }
    }

    internal sealed partial class SettingsForm
    {
        static void HostMarkDialog(Panel host,SettingsForm ui)
        {
            ui.TopLevel=false;
            ui.FormBorderStyle=FormBorderStyle.None;
            host.Controls.Add(ui);
            ui.Visible=true;
            ui.CreateControl();
            ui.OnShown(EventArgs.Empty);
        }

        internal static int TestMarkDialog(string source,string key)
        {
            int checks=0;
            Action<bool,string> check=delegate(bool ok,string name){
                if(!ok)throw new InvalidOperationException("Watermark dialog: "+name);
                checks++;
            };
            var date=new DateTime(2022,3,4,5,6,7);
            var clock=new TimeWatermark{Detail=4,Pixels=28};
            var custom=new CustomWatermark{Text="原稿",Enabled=true};
            var a=clock.Encode();
            var b=custom.Encode();
            using(var host=new Panel{Size=new Size(960,800)})
            using(var ui=new SettingsForm(clock,custom,date)){
                HostMarkDialog(host,ui);
                check(ui.Text=="水印截图" && ui.StartPosition==FormStartPosition.Manual &&
                      !ui.autoSave && ui.apply==null && Array.TrueForAll(ui.pages,p=>p==null),"standalone form");
                check(ui.otherBody.Visible && !ui.timeBody.Visible && !ui.AllowDrop && !ui.otherPreview.AllowDrop &&
                      ui.otherRemove==null && ui.otherImageRow.Controls.Count==1,"custom tab first, read-only image library");
                ui.otherText.Text="  ";
                ui.ShowWatermarkTab(false);
                ui.AcceptButton.PerformClick();
                check(ui.DialogResult==DialogResult.None && ui.otherBody.Visible && ui.otherStatus.Text.Contains("输入文字"),"reject empty text");
                ui.otherText.Text="本张";
                ui.otherInk.Choice=Color.DarkCyan;
                ui.otherAngle.Value=32;
                ui.otherScale.Value=39;
                ui.otherTransparency.Value=16;
                ui.otherRows.SelectedIndex=2;
                ui.otherColumns.SelectedIndex=1;
                ui.ShowWatermarkTab(false);
                ui.watermarkToggle.Checked=true;
                ui.watermarkInk.Choice=Color.Lime;
                ui.watermarkStyle.SelectedIndex=2;
                ui.watermarkPixels.Value=52;
                check(ui.previewTime==date && ui.watermark.Format(ui.previewTime)=="2022-03-04 05:06:07","fixed capture timestamp");
                ui.FlushWatermark();
                ui.AcceptButton.PerformClick();
                var stamp=ui.Watermark;
                var mark=ui.OtherWatermark;
                check(ui.DialogResult==DialogResult.OK && !ui.pending.Enabled && stamp.Enabled &&
                      stamp.Pixels==52 && stamp.TextColor==Color.Lime && mark.Enabled && mark.Text=="本张" &&
                      mark.Scale==39 && mark.Angle==32 && mark.Transparency==16 && mark.Ink==Color.DarkCyan &&
                      mark.Rows==3 && mark.Columns==2 && ui.TakeWatermarkPicture()==null,"apply both copies without writing");
                stamp.Enabled=mark.Enabled=false;
                check(ui.Watermark.Enabled && ui.OtherWatermark.Enabled && clock.Encode()==a && custom.Encode()==b,"independent inputs and outputs");
            }
            using(var host=new Panel{Size=new Size(960,800)})
            using(var ui=new SettingsForm(null,null,date)){
                HostMarkDialog(host,ui);
                check(ui.timeBody.Visible && !ui.otherBody.Visible,"time tab by default");
                ui.watermarkToggle.Checked=true;
                ui.ProcessDialogKey(Keys.Escape);
                check(ui.DialogResult==DialogResult.Cancel,"escape cancels");
                ui.DialogResult=DialogResult.None;
                ui.watermarkToggle.Checked=false;
                ui.AcceptButton.PerformClick();
                check(ui.DialogResult==DialogResult.OK && !ui.Watermark.Enabled && !ui.OtherWatermark.Enabled,"remove both marks");
            }
            var library=String.Join("|",WatermarkImages.List());
            Bitmap transferred=null;
            try{
                using(var host=new Panel{Size=new Size(960,800)})
                using(var ui=new SettingsForm(null,new CustomWatermark{Enabled=true,UseImage=true},date)){
                    HostMarkDialog(host,ui);
                    ui.AcceptButton.PerformClick();
                    check(ui.DialogResult==DialogResult.None && ui.otherStatus.Text.Contains("请选择"),"missing picture");
                    ui.otherImageList.SelectedIndex=Array.IndexOf(ui.otherKeys,key);
                    ui.ImportWatermarks(new[]{source});
                    ui.RemoveWatermark();
                    check(library==String.Join("|",WatermarkImages.List()) && ui.OtherWatermark.ImageKey==key &&
                          ui.TakeWatermarkPicture()==null,"read-only selection before applying");
                    var original=ui.otherPicture;
                    ui.AcceptButton.PerformClick();
                    transferred=ui.TakeWatermarkPicture();
                    check(transferred!=null && original==transferred && ui.TakeWatermarkPicture()==null,"transfer exactly once");
                }
                check(transferred.GetPixel(9,11).ToArgb()==Color.Red.ToArgb(),"image survives dialog disposal");
            }finally{if(transferred!=null)transferred.Dispose();}
            return checks;
        }
    }
}
