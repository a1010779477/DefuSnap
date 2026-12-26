using System;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SettingsForm
    {
        readonly bool singleCapture;

        // Reuse the two watermark tabs without constructing the settings pages
        // or attaching a preferences writer. The caller owns the accepted copy.
        internal SettingsForm(TimeWatermark stamp,CustomWatermark other,DateTime capturedAt)
        {
            singleCapture=true;
            previewTime=capturedAt;
            u=new SnapUi(620,508);
            Text="水印截图";
            AutoScaleMode=AutoScaleMode.None;
            BackColor=SnapUi.Surface;
            Font=u.Normal;
            DoubleBuffered=true;
            StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            ShowInTaskbar=MinimizeBox=MaximizeBox=false;
            ClientSize=u.R(0,0,620,508).Size;
            var host=new SettingsPanel{Bounds=u.R(18,12,584,428),BackColor=SnapUi.Surface};
            Controls.Add(host);
            CreateWatermarkPage(host);
            ConfigureWatermark(stamp??new TimeWatermark());
            ConfigureOtherWatermark(other??new CustomWatermark());
            ShowWatermarkTab(this.other.Enabled && !watermark.Enabled);
            Caption(this,"只改这一张，不影响以后的默认设置。",18,452,338,40,u.Mid,SnapUi.Muted);
            CancelButton=u.Button(this,"取消","","normal",u.R(366,452,90,40),delegate{DialogResult=DialogResult.Cancel;});
            AcceptButton=u.Button(this,"应用到本张","","primary",u.R(466,452,136,40),ApplyToCapture);
        }

        void ApplyToCapture()
        {
            if(other.Enabled && (other.UseImage?otherPicture==null:String.IsNullOrWhiteSpace(other.Text))){
                ShowWatermarkTab(true);
                otherStatus.ForeColor=SnapUi.Danger;
                otherStatus.Text=other.UseImage?"请选择可用图片，或关闭其他水印":"请输入文字，或关闭其他水印";
                if(!other.UseImage)otherText.Focus();
                else if(otherImageList.Enabled)otherImageList.Focus();
                else otherToggle.Focus();
                return;
            }
            DialogResult=DialogResult.OK;
        }

        // Transfer the loaded pixels, never the thumbnail cache. On cancel
        // the preview still owns both and releases them with its controls.
        internal Bitmap TakeWatermarkPicture()
        {
            if(!singleCapture || DialogResult!=DialogResult.OK || !other.Enabled || !other.UseImage)return null;
            otherTile.Dispose();
            var picture=otherPicture;
            otherPicture=null;
            return picture;
        }
    }
}
