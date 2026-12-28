using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SettingsForm
    {
        readonly TimeWatermark watermark=new TimeWatermark();
        string savedWatermark;
        bool loadingWatermark;
        Toggle watermarkPlate,automaticMark;
        ComboBox watermarkDetail,watermarkStyle;
        TrackBar watermarkPixels,watermarkTransparency;
        WatermarkColor watermarkInk,watermarkBackground;
        Label watermarkStatus,watermarkSizeLabel,watermarkAlphaLabel,watermarkPlateHint;
        SettingsPanel watermarkPreview;
        DateTime previewTime=DateTime.Now;

        internal TimeWatermark Watermark {get{return watermark.Copy();}}
        bool WatermarkDirty {get{return savedWatermark!=null && savedWatermark!=watermark.Encode();}}

        internal void ConfigureWatermark(TimeWatermark value)
        {
            savedWatermark=value.Encode();
            SetWatermark(value);
            DisplayWatermarkPreset();
            UpdateState();
        }

        void SetWatermark(TimeWatermark value)
        {
            loadingWatermark=true;
            try{
                watermark.Enabled=value.Enabled;
                automaticMark.Checked=value.Automatic;
                watermarkDetail.SelectedIndex=value.Detail;
                watermarkStyle.SelectedIndex=value.Style;
                watermarkPixels.Value=value.Pixels;
                watermarkPlate.Checked=value.Backplate;
                watermarkTransparency.Value=value.Transparency;
                watermarkInk.Choice=value.TextColor;
                watermarkBackground.Choice=value.PlateColor;
                RefreshWatermark();
            }finally{loadingWatermark=false;}
        }

        void WatermarkChanged(int delay)
        {
            if(loadingWatermark || applying)return;
            RefreshWatermark();
            QueueSave(delay);
        }

        void RefreshWatermark()
        {
            watermark.Detail=watermarkDetail.SelectedIndex;
            watermark.Style=watermarkStyle.SelectedIndex;
            watermark.Pixels=watermarkPixels.Value;
            watermark.Backplate=watermarkPlate.Checked;
            watermark.Transparency=watermarkTransparency.Value;
            watermark.TextColor=watermarkInk.Choice;
            watermark.PlateColor=watermarkBackground.Choice;

            watermark.Automatic=automaticMark.Checked;
            watermarkStatus.Text="右下角显示时间";
            watermarkSizeLabel.Text=watermark.Pixels+" 像素";
            watermarkAlphaLabel.Text=watermark.Transparency+"%";
            watermarkBackground.Enabled=watermarkTransparency.Enabled=watermark.Backplate;
            watermarkPlateHint.Text=!watermark.Backplate?"不加底纹，只显示时间文字":watermark.Transparency==100?"底纹已完全透明":"透明度越高，底纹越浅";
            watermarkStyle.Invalidate();
            watermarkPreview.Invalidate();
        }

        SettingsPanel timeBody,otherBody;
        SnapButton timeTab,otherTab,bothTab;

        void CreateWatermarkPage(Panel host)
        {
            timeTab=u.Button(host,"时间水印","timer","normal",u.R(0,2,109,37),delegate{ShowWatermarkTab(false);});
            otherTab=u.Button(host,"其他水印","sticker","normal",u.R(115,2,109,37),delegate{ShowWatermarkTab(true);});
            bothTab=u.Button(host,"时间＋其他","","normal",u.R(230,2,112,37),delegate{SelectWatermarkPreset(true,true);});
            timeTab.Font=otherTab.Font=bothTab.Font=u.Strong;
            Caption(host,"自动水印",476,5,58,31,u.Mid,SnapUi.Ink);
            automaticMark=WatermarkSwitch(host,"截图自动添加水印",536,8);
            watermarkStatus=WatermarkStatus(host);
            otherStatus=WatermarkStatus(host);
            timeBody=new SettingsPanel{Bounds=u.R(0,46,584,380)};
            otherBody=new SettingsPanel{Bounds=timeBody.Bounds};
            host.Controls.Add(timeBody);
            host.Controls.Add(otherBody);
            CreateTimeBody(timeBody);
            CreateOtherBody(otherBody);
            DisplayWatermarkPreset();
        }

        Label WatermarkStatus(Panel host)
        {
            var status=Caption(host,"",344,5,122,31,u.Small,SnapUi.Muted);
            status.TextAlign=ContentAlignment.MiddleRight;
            return status;
        }

        internal void ShowWatermarkTab(bool custom)
        {
            SelectWatermarkPreset(!custom,custom);
        }

        void SelectWatermarkPreset(bool time,bool custom)
        {
            watermark.Enabled=time;
            other.Enabled=custom;
            DisplayWatermarkPreset();
            QueueSave(0);
        }

        void DisplayWatermarkPreset()
        {
            if(otherPreview==null)return;
            // Reading legacy settings must not write them back just by opening this page.
            bool custom=other.Enabled;
            timeTab.Highlight(!custom);
            otherTab.Highlight(custom && !watermark.Enabled);
            bothTab.Highlight(custom && watermark.Enabled);
            watermarkStatus.Visible=timeBody.Visible=!custom;
            otherStatus.Visible=otherBody.Visible=custom;
            RefreshOther();
        }

        void CreateTimeBody(Panel host)
        {
            watermarkPreview=new SettingsPanel{Bounds=u.R(0,0,584,150),AccessibleName="时间水印实时预览"};
            host.Controls.Add(watermarkPreview);
            watermarkPreview.Paint+=DrawWatermarkPreview;
            var clock=new Timer{Interval=1000};
            clock.Tick+=delegate{
                var now=DateTime.Now;
                if(watermark.Format(previewTime)!=watermark.Format(now)){
                    watermarkPreview.Invalidate();
                    watermarkStyle.Invalidate();
                }
                previewTime=now;
            };
            watermarkPreview.VisibleChanged+=delegate{previewTime=DateTime.Now;clock.Enabled=watermarkPreview.Visible;};
            watermarkPreview.Disposed+=delegate{clock.Dispose();};

            Card(host,161,373,214,267,320);
            Caption(host,"显示内容",14,170,66,35,u.Strong,SnapUi.Ink);
            watermarkDetail=WatermarkSelect(host,"显示内容",86,128,TimeWatermark.Details);
            Caption(host,"时间格式",232,170,65,35,u.Strong,SnapUi.Ink);
            watermarkStyle=WatermarkSelect(host,"时间格式",303,265,TimeWatermark.Styles);

            Caption(host,"文字大小",14,223,66,35,u.Strong,SnapUi.Ink);
            watermarkPixels=WatermarkTrack(host,"水印文字大小，单位像素",223,TimeWatermark.MinPixels,TimeWatermark.MaxPixels,false);
            watermarkSizeLabel=Caption(host,"",319,223,68,35,u.Mid,SnapUi.Dark);
            watermarkSizeLabel.TextAlign=ContentAlignment.MiddleRight;
            watermarkInk=WatermarkSwatch(host,"文字颜色",223);

            Caption(host,"添加底纹",14,276,66,35,u.Strong,SnapUi.Ink);
            watermarkPlate=WatermarkSwitch(host,"添加底纹",86,281);
            watermarkPlateHint=Caption(host,"",150,276,243,35,u.Small,SnapUi.Muted);
            watermarkBackground=WatermarkSwatch(host,"底纹颜色",276);
            Caption(host,"透明度",14,329,66,35,u.Strong,SnapUi.Ink);
            watermarkTransparency=WatermarkTrack(host,"底纹透明度，0% 不透明，100% 完全透明",329,0,100,true);
            watermarkAlphaLabel=Caption(host,"",319,329,68,35,u.Mid,SnapUi.Dark);
            watermarkAlphaLabel.TextAlign=ContentAlignment.MiddleRight;
            u.Button(host,"恢复默认样式","","normal",u.R(406,329,162,35),delegate{
                SetWatermark(new TimeWatermark{Enabled=watermark.Enabled,Automatic=watermark.Automatic});
                QueueSave(0);
            });
            ConfigureWatermark(watermark);
        }

        Toggle WatermarkSwitch(Panel host,string name,int x,int y)
        {
            var toggle=new Toggle(u){AccessibleName=name,Bounds=u.R(x,y,46,25)};
            toggle.CheckedChanged+=delegate{WatermarkChanged(0);};
            host.Controls.Add(toggle);
            return toggle;
        }

        ComboBox WatermarkSelect(Panel host,string name,int x,int width,string[] values)
        {
            var box=new SnapChoice(u){AccessibleName=name,Width=u.P(width)};
            box.Items.AddRange(values);
            if(values==TimeWatermark.Styles)box.Example=delegate(int index){
                var example=watermark.Copy();
                example.Style=index;
                return example.Format(previewTime);
            };
            host.Controls.Add(box);
            box.Location=new Point(u.P(x),u.P(188)-box.Height/2);
            box.SelectedIndexChanged+=delegate{WatermarkChanged(0);};
            return box;
        }

        TrackBar WatermarkTrack(Panel host,string name,int y,int minimum,int maximum,bool reversed,Action<int> change=null)
        {
            var track=new TransparencyTrack(u){AutoSize=false,AccessibleName=name,Minimum=minimum,Maximum=maximum,
                Bounds=u.R(84,y,232,35),SmallChange=1,LargeChange=5,RightToLeft=reversed?RightToLeft.Yes:RightToLeft.No};
            track.ValueChanged+=delegate{(change??WatermarkChanged)(track.Capture?200:0);};
            track.MouseUp+=delegate{ApplyPending();};
            track.LostFocus+=delegate{ApplyPending();};
            host.Controls.Add(track);
            return track;
        }

        WatermarkColor WatermarkSwatch(Panel host,string name,int y,Action<int> change=null)
        {
            var button=new WatermarkColor(u,name){Bounds=u.R(406,y,162,35)};
            button.Click+=delegate{
                using(var picker=new ColorDialog{FullOpen=true,Color=button.Choice}){
                    if(picker.ShowDialog(this)!=DialogResult.OK)return;
                    button.Choice=picker.Color;
                    (change??WatermarkChanged)(0);
                }
            };
            host.Controls.Add(button);
            return button;
        }

        // Keep the swatch colour separate from the light/dark palette.
        sealed class WatermarkColor : SnapButton
        {
            Color choice;
            internal WatermarkColor(SnapUi ui,string name):base(ui,name,"","normal"){}
            string Hex {get{return "#"+(choice.ToArgb()&0xffffff).ToString("X6");}}
            internal Color Choice {
                get{return choice;}
                set{choice=value;AccessibleName=Text+" "+Hex;Invalidate();}
            }
            protected override void DrawContent(Graphics g,Color ink,bool rail,bool selected)
            {
                U.Box(g,U.R(11,9,17,17),4,choice,SnapUi.Muted);
                U.Text(g,Text,Font,ink,U.R(36,0,57,35));
                U.Text(g,Hex,U.KeysFont,Enabled?SnapUi.Muted:ink,U.R(94,0,58,35),ContentAlignment.MiddleRight);
            }
        }

        // Use a synthetic landscape, never a live desktop or a previous capture.
        void DrawPreviewLandscape(Graphics g,Rectangle bounds)
        {
            var state=g.Save();
            try{
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var frame=new GraphicsPath()){
                    int d=u.P(22);
                    frame.AddArc(0,0,d,d,180,90);
                    frame.AddArc(bounds.Right-d,0,d,d,270,90);
                    frame.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
                    frame.AddArc(0,bounds.Bottom-d,d,d,90,90);
                    frame.CloseFigure();
                    g.SetClip(frame,CombineMode.Intersect);
                }
                g.ScaleTransform(u.Scale,u.Scale);
                // Crop the narrower preview without stretching the sun or hills.
                if(bounds.Width<u.P(584))g.TranslateTransform(-110,0);
                using(var sky=new LinearGradientBrush(new Rectangle(-1,-1,586,152),Color.FromArgb(67,144,207),Color.FromArgb(251,221,175),68f))
                    g.FillRectangle(sky,-1,-1,586,152);
                using(var sun=new SolidBrush(Color.FromArgb(255,245,210)))g.FillEllipse(sun,437,22,48,48);
                using(var hills=new SolidBrush(Color.FromArgb(91,147,170))){
                    g.FillPolygon(hills,new[]{new Point(-2,105),new Point(95,61),new Point(139,77),new Point(239,31),
                        new Point(350,92),new Point(426,65),new Point(470,80),new Point(586,43),new Point(586,152),new Point(-2,152)});
                    hills.Color=Color.FromArgb(44,102,132);
                    g.FillPolygon(hills,new[]{new Point(-2,56),new Point(78,87),new Point(169,73),new Point(275,115),
                        new Point(344,89),new Point(445,109),new Point(586,67),new Point(586,152),new Point(-2,152)});
                    hills.Color=Color.FromArgb(19,63,94);
                    g.FillPolygon(hills,new[]{new Point(-2,89),new Point(82,119),new Point(133,112),new Point(294,142),
                        new Point(414,118),new Point(467,125),new Point(586,90),new Point(586,152),new Point(-2,152)});
                }
            }finally{g.Restore(state);}
            u.Box(g,u.R(12,12,78,25),6,Color.FromArgb(137,9,38,63),Color.Empty);
            u.Text(g,"实时预览",u.Small,Color.White,u.R(12,12,78,25),ContentAlignment.MiddleCenter);
        }

        void DrawWatermarkPreview(object sender,PaintEventArgs e)
        {
            var g=e.Graphics;
            var bounds=watermarkPreview.ClientRectangle;
            DrawPreviewLandscape(g,bounds);
            var state=g.Save();
            try{
                // Zoom out gradually for very large sizes so even a full timestamp fits.
                var preview=watermark.Copy();
                preview.Enabled=true;
                int width=584+Math.Max(0,preview.Pixels-20)*12;
                int height=(int)(150f*width/584f);
                float zoom=(float)bounds.Width/width;
                g.ScaleTransform(zoom,zoom);
                preview.Draw(g,new Rectangle(0,0,width,height),previewTime);
            }finally{g.Restore(state);}
        }
    }
}
