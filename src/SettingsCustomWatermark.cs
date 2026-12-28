using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SettingsForm
    {
        CustomWatermark other=new CustomWatermark();
        string savedOther;
        bool loadingOther,draggingOther;
        PointF otherGrab;
        Label otherStatus,otherSizeLabel,otherAngleLabel,otherAlphaLabel,otherTotal;
        SnapButton otherTextMode,otherPictureMode,otherRemove,otherCenter;
        SettingsPanel otherTextRow,otherImageRow;
        TextBox otherText;
        WatermarkColor otherInk;
        TrackBar otherScale,otherAngle,otherTransparency;
        SnapChoice otherImageList,otherColumns,otherRows;
        string[] otherKeys=new string[0];
        Bitmap otherPicture;
        readonly CustomWatermark.Tile otherTile=new CustomWatermark.Tile();
        StampPreview otherPreview;

        internal CustomWatermark OtherWatermark {get{return other.Copy();}}
        bool OtherDirty {get{return savedOther!=null && savedOther!=other.Encode();}}
        internal void FlushWatermark(){if(OtherDirty || WatermarkDirty)ApplyPending();}

        internal void ConfigureOtherWatermark(CustomWatermark value)
        {
            savedOther=value.Encode();
            SetOther(value);
            DisplayWatermarkPreset();
            UpdateState();
        }

        void SetOther(CustomWatermark value)
        {
            other=value.Copy();
            loadingOther=true;
            try{
                otherText.Text=other.Text;
                otherInk.Choice=other.Ink;
                otherAngle.Value=other.Angle;
                otherScale.Value=other.Scale;
                otherTransparency.Value=other.Transparency;
                otherColumns.SelectedIndex=other.Spacing>=0?-1:other.Columns-1;
                otherRows.SelectedIndex=other.Spacing>=0?-1:other.Rows-1;
                if(other.UseImage)RefreshImageList();
                else SetPreviewImage(null);
                ShowOtherSource();
                RefreshOther();
            }finally{loadingOther=false;}
        }

        void OtherChanged(int delay)
        {
            if(loadingOther || applying)return;
            other.Text=otherText.Text;
            other.Ink=otherInk.Choice;
            other.Scale=otherScale.Value;
            other.Angle=otherAngle.Value;
            other.Transparency=otherTransparency.Value;
            other.Columns=Math.Max(1,otherColumns.SelectedIndex+1);
            other.Rows=Math.Max(1,otherRows.SelectedIndex+1);
            RefreshOther();
            QueueSave(delay);
        }

        void RefreshOther()
        {
            string kind=other.UseImage?"图片":"文字";
            string hint=(watermark.Enabled?"时间和":"")+kind+"水印";
            if(other.Transparency==100)hint="水印已完全透明";
            if(other.UseImage && otherPicture==null)
                hint=other.ImageKey!=""?"请重新选择图片":"请先导入或选择图片";
            else if(!other.UseImage && String.IsNullOrWhiteSpace(other.Text))
                hint="请先输入水印文字";
            otherStatus.Text=hint;
            otherSizeLabel.Text=other.Scale+(other.Spacing>=0?" px":"%");
            otherAngleLabel.Text=other.Angle+"°";
            otherAlphaLabel.Text=other.Transparency+"%";
            int total=other.Columns*other.Rows;
            otherTotal.Text=other.Spacing>=0?"自动平铺 · 间距 "+other.Spacing:total==1?"共 1 个水印":"共 "+total+" 个 · 均匀排列";
            if(otherRemove!=null)otherRemove.Enabled=other.ImageKey!="" && Array.IndexOf(otherKeys,other.ImageKey)>=0;
            otherPreview.Invalidate();
        }

        [DllImport("user32.dll",EntryPoint="SendMessageW",CharSet=CharSet.Unicode)]
        static extern IntPtr SetWatermarkHint(IntPtr h,int message,IntPtr show,string text);

        SnapChoice GridCount(Panel host,string name,int y)
        {
            Caption(host,name,13,y-17,70,34,u.Strong,SnapUi.Ink);
            var box=new SnapChoice(u){AccessibleName="其他水印"+name,Width=u.P(74),EmptyText="自动"};
            for(int n=1;n<=CustomWatermark.MaxCount;n++)box.Items.Add(n.ToString());
            host.Controls.Add(box);
            box.Location=new Point(u.P(85),u.P(y)-box.Height/2);
            box.SelectedIndexChanged+=delegate{
                if(loadingOther || applying)return;
                if(other.Spacing>=0){
                    other.Spacing=-1;
                    loadingOther=true;
                    try{
                        if(otherRows.SelectedIndex<0)otherRows.SelectedIndex=0;
                        if(otherColumns.SelectedIndex<0)otherColumns.SelectedIndex=0;
                    }finally{loadingOther=false;}
                }
                CenterWatermark();
            };
            return box;
        }

        void CreateOtherBody(Panel host)
        {
            otherPreview=new StampPreview{Bounds=u.R(0,0,400,150),AccessibleName="其他水印实时预览",
                Cursor=Cursors.SizeAll,AllowDrop=true};
            host.Controls.Add(otherPreview);
            otherPreview.Paint+=DrawOtherPreview;
            otherPreview.MouseDown+=StartPreviewDrag;
            otherPreview.MouseMove+=MovePreview;
            otherPreview.MouseUp+=delegate{EndPreviewDrag();};
            otherPreview.MouseCaptureChanged+=delegate{if(!otherPreview.Capture)EndPreviewDrag();};
            otherPreview.MouseWheel+=ZoomPreview;
            otherPreview.DragEnter+=delegate(object sender,DragEventArgs e){
                e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
            };
            otherPreview.DragDrop+=delegate(object sender,DragEventArgs e){
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files!=null && files.Length>0)BeginInvoke(new Action(delegate{ImportWatermarks(files);}));
            };
            otherPreview.Disposed+=delegate{SetPreviewImage(null);};
            var grid=new SettingsPanel{Bounds=u.R(412,0,172,150)};
            host.Controls.Add(grid);
            Card(grid,0,150);
            otherColumns=GridCount(grid,"每行个数",27);
            otherRows=GridCount(grid,"行数",70);
            otherTotal=Caption(grid,"",6,94,160,25,u.Mid,SnapUi.Dark);
            otherTotal.TextAlign=ContentAlignment.MiddleCenter;
            Caption(grid,"过大时自动缩小",6,119,160,23,u.Small,SnapUi.Muted).TextAlign=ContentAlignment.MiddleCenter;
            Caption(host,"整组拖动  ·  滚轮统一缩放  ·  Shift + 滚轮统一旋转  ·  可拖入图片",6,151,570,31,u.Small,SnapUi.Muted);
            Card(host,183,375,234,281,328);

            otherTextMode=u.Button(host,"文字","","normal",u.R(12,191,56,35),delegate{SetOtherMode(false);});
            otherPictureMode=u.Button(host,"图片","","normal",u.R(72,191,56,35),delegate{SetOtherMode(true);});
            otherTextRow=new SettingsPanel{Bounds=u.R(139,188,259,41)};
            host.Controls.Add(otherTextRow);
            otherText=new TextBox{Font=u.Normal,MaxLength=CustomWatermark.MaxText,ForeColor=SnapUi.Ink,
                BackColor=SnapUi.Surface,AccessibleName="水印文字"};
            otherTextRow.Controls.Add(otherText);
            u.FrameInput(otherText,u.R(1,3,257,35));
            otherText.HandleCreated+=delegate{SetWatermarkHint(otherText.Handle,0x1501,new IntPtr(1),"输入水印文字");};
            otherText.TextChanged+=delegate{OtherChanged(400);};
            otherText.Leave+=delegate{FlushWatermark();};
            otherInk=WatermarkSwatch(host,"文字颜色",191,OtherChanged);

            otherImageRow=new SettingsPanel{Bounds=u.R(139,188,435,41)};
            host.Controls.Add(otherImageRow);
            otherImageList=new SnapChoice(u){Width=u.P(251),AccessibleName="水印图片"};
            otherImageRow.Controls.Add(otherImageList);
            otherImageList.Location=new Point(u.P(1),(otherImageRow.Height-otherImageList.Height)/2);
            otherImageList.SelectedIndexChanged+=delegate{
                int index=otherImageList.SelectedIndex;
                if(loadingOther || index<0 || index>=otherKeys.Length)return;
                other.ImageKey=otherKeys[index];
                LoadPreviewImage();
                OtherChanged(0);
            };
            u.Button(otherImageRow,"导入图片","plus","normal",u.R(259,3,100,35),ChooseWatermarks);
            otherRemove=u.Button(otherImageRow,"移除","","danger",u.R(364,3,66,35),RemoveWatermark);

            otherScale=OtherTrack(host,"大小",240,CustomWatermark.MinScale,CustomWatermark.MaxScale,out otherSizeLabel);
            otherAngle=OtherTrack(host,"旋转",287,-180,180,out otherAngleLabel);
            otherTransparency=OtherTrack(host,"透明度",334,0,100,out otherAlphaLabel,true);
            otherCenter=u.Button(host,"一键居中","","normal",u.R(406,240,162,35),CenterWatermark);
            u.Button(host,"角度归零","","normal",u.R(406,287,162,35),delegate{otherAngle.Value=0;});
            u.Button(host,"恢复默认样式","","normal",u.R(406,334,162,35),delegate{
                SetOther(new CustomWatermark{Enabled=other.Enabled,Text=other.Text,ImageKey=other.ImageKey,UseImage=other.UseImage});
                QueueSave(0);
            });
            ConfigureOtherWatermark(other);
        }

        TrackBar OtherTrack(Panel host,string name,int y,int min,int max,out Label amount,bool reversed=false)
        {
            Caption(host,name,14,y,66,35,u.Strong,SnapUi.Ink);
            amount=Caption(host,"",319,y,68,35,u.Mid,SnapUi.Dark);
            amount.TextAlign=ContentAlignment.MiddleRight;
            return WatermarkTrack(host,"其他水印"+name,y,min,max,reversed,OtherChanged);
        }

        void ShowOtherSource()
        {
            otherTextMode.Highlight(!other.UseImage);
            otherPictureMode.Highlight(other.UseImage);
            otherTextRow.Visible=otherInk.Visible=!other.UseImage;
            otherImageRow.Visible=other.UseImage;
        }

        void SetOtherMode(bool image)
        {
            other.UseImage=image;
            if(image)RefreshImageList();
            else SetPreviewImage(null);
            ShowOtherSource();
            OtherChanged(0);
            if(!image)otherText.Focus();
        }

        void SetPreviewImage(Bitmap next)
        {
            otherTile.Dispose();
            if(otherPicture!=null)otherPicture.Dispose();
            otherPicture=next;
        }

        void LoadPreviewImage()
        {
            Bitmap next=null;
            if(other.ImageKey!=""){
                try{next=WatermarkImages.Load(other.ImageKey);}
                catch(Exception){ /* Show the unavailable image state; keep its settings. */ }
            }
            SetPreviewImage(next);
        }

        void RefreshImageList()
        {
            bool previous=loadingOther;
            loadingOther=true;
            otherImageList.BeginUpdate();
            try{
                otherImageList.Items.Clear();
                bool unavailable=false;
                try{otherKeys=WatermarkImages.List();}
                catch(Exception){otherKeys=new string[0];unavailable=true;}
                foreach(string key in otherKeys)otherImageList.Items.Add(WatermarkImages.LabelFor(key));
                otherImageList.EmptyText=unavailable?"无法打开水印库":other.ImageKey!=""?"图片不可用":
                    otherKeys.Length!=0?"选择水印图片":"请先导入图片";
                otherImageList.SelectedIndex=Array.IndexOf(otherKeys,other.ImageKey);
                otherImageList.Enabled=otherKeys.Length>0;
            }finally{
                otherImageList.EndUpdate();
                loadingOther=previous;
            }
            LoadPreviewImage();
        }

        void ChooseWatermarks()
        {
            using(var picker=new OpenFileDialog{Title="导入一张或多张水印图片",Multiselect=true,RestoreDirectory=true,
                Filter="图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff"}){
                if(picker.ShowDialog(this)==DialogResult.OK)ImportWatermarks(picker.FileNames);
            }
        }

        void ImportWatermarks(string[] paths)
        {
            string first=null;
            var failures=new List<string>();
            UseWaitCursor=true;
            try{
                foreach(var path in paths){
                    try{
                        var key=WatermarkImages.Import(path);
                        if(first==null)first=key;
                    }catch(Exception ex){failures.Add(Path.GetFileName(path)+" · "+ex.Message);}
                }
                if(first!=null){
                    other.ImageKey=first;
                    SetOtherMode(true);
                }
            }finally{UseWaitCursor=false;}
            if(failures.Count>0)SnapPrompt.Show(this,"有 "+failures.Count+" 张水印图片未能导入。\n"+
                String.Join("\n",failures.GetRange(0,Math.Min(failures.Count,3)).ToArray()),"导入水印图片",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }

        void RemoveWatermark()
        {
            var key=other.ImageKey;
            if(key=="" || SnapPrompt.Show(this,"从水印库移除「"+WatermarkImages.LabelFor(key)+"」？原始文件和已有截图都会保留。",
                "移除水印图片",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            // Do not remove a file still referenced by the last committed settings.
            other.ImageKey="";
            OtherChanged(0);
            if(other.ImageKey!="" || OtherDirty)return;
            try{WatermarkImages.Remove(key);}
            catch(Exception ex){SnapPrompt.Show(this,ex.Message,"移除失败",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            RefreshImageList();
            RefreshOther();
        }

        void CenterWatermark()
        {
            other.X=other.Y=500;
            OtherChanged(0);
        }

        sealed class StampPreview : Panel
        {
            internal StampPreview(){
                DoubleBuffered=true;
                SetStyle(ControlStyles.Selectable,true);
                TabStop=true;
            }
        }

        void StartPreviewDrag(object sender,MouseEventArgs e)
        {
            if(e.Button!=MouseButtons.Left)return;
            otherPreview.Focus();
            var area=other.Placement(otherPreview.ClientRectangle,otherPicture);
            if(area.IsEmpty)return;
            // The bounds cover every copy, so a drag from an outer cell preserves
            // the offset to the group centre. A click outside repositions the group.
            otherGrab=area.Contains(e.Location)?new PointF(e.X-area.Left-area.Width/2,e.Y-area.Top-area.Height/2):PointF.Empty;
            draggingOther=true;
            if(otherPreview.IsHandleCreated)otherPreview.Capture=true;
            MovePreview(sender,e);
        }

        static int StampPosition(float pixel,int length)
        {
            return Math.Min(1000,Math.Max(0,(int)Math.Round(pixel*1000/Math.Max(1,length))));
        }

        void MovePreview(object sender,MouseEventArgs e)
        {
            if(!draggingOther)return;
            other.X=StampPosition(e.X-otherGrab.X,otherPreview.ClientSize.Width);
            other.Y=StampPosition(e.Y-otherGrab.Y,otherPreview.ClientSize.Height);
            otherPreview.Invalidate();
        }

        void EndPreviewDrag()
        {
            if(!draggingOther)return;
            draggingOther=false;
            if(otherPreview.Capture)otherPreview.Capture=false;
            OtherChanged(0);
        }

        void ZoomPreview(object sender,MouseEventArgs e)
        {
            var track=(ModifierKeys&Keys.Shift)!=0?otherAngle:otherScale;
            int steps=Math.Sign(e.Delta)*Math.Max(1,Math.Abs(e.Delta/120));
            track.Value=Math.Min(track.Maximum,Math.Max(track.Minimum,track.Value+steps*(track==otherAngle?5:3)));
            var handled=e as HandledMouseEventArgs;
            if(handled!=null)handled.Handled=true;
        }
        void DrawOtherPreview(object sender,PaintEventArgs e)
        {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var bounds=otherPreview.ClientRectangle;
            DrawPreviewLandscape(g,bounds);
            var stamp=other.Copy();
            stamp.Enabled=true;
            var area=stamp.Draw(g,bounds,otherPicture,null,otherTile);
            if(draggingOther && !area.IsEmpty){
                using(var pen=new Pen(SnapUi.Accent,Math.Max(1,u.Scale))){
                    pen.DashStyle=DashStyle.Dash;
                    g.DrawRectangle(pen,area.X,area.Y,area.Width,area.Height);
                }
            }
        }
    }
}
