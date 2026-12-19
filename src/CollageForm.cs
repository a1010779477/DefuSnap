using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class CollageForm : Form
    {
        const int BaseWidth=1020, BaseHeight=654;
        readonly SnapUi u=new SnapUi(BaseWidth,BaseHeight);
        readonly string[] paths;
        readonly CollagePreview preview;
        readonly CollageStrip strip;
        readonly SnapButton horizontal,vertical,free,undo,reset,before,after,finish,cancel,equal,trim;
        readonly SnapButton quality,crop,restore,save;
        public bool SavedDirectly { get; private set; }
        readonly Panel sidebar,linearTools,freeTools;
        readonly CancellationTokenSource cancelWork=new CancellationTokenSource();
        readonly List<CollageSheet> history=new List<CollageSheet>();
        List<CollageSource> photos;
        CollageSheet sheet;
        CollageLayout layout;
        Bitmap result;
        bool busy, disposed;

        public CollageForm(string[] files)
        {
            paths=files;
            Text="拼图 · 德芙截图工具";
            AutoScaleMode=AutoScaleMode.None;
            BackColor=SnapUi.Background; DoubleBuffered=ResizeRedraw=true;
            ShowInTaskbar=false; StartPosition=FormStartPosition.CenterParent;
            MinimizeBox=false;
            ClientSize=u.R(0,0,BaseWidth,BaseHeight).Size;
            MinimumSize=Size;
            horizontal=u.Button(this,"横向拼图","","normal",u.R(162,18,105,38),delegate { SetMode(CollageMode.Horizontal); });
            vertical=u.Button(this,"竖向拼图","","normal",u.R(274,18,105,38),delegate { SetMode(CollageMode.Vertical); });
            free=u.Button(this,"自由拼图","","normal",u.R(386,18,105,38),delegate { SetMode(CollageMode.Free); });
            undo=u.Button(this,"撤销","","normal",u.R(811,18,82,38),Undo);
            reset=u.Button(this,"重置布局","","normal",u.R(901,18,99,38),ResetLayout);
            undo.Anchor=reset.Anchor=AnchorStyles.Right|AnchorStyles.Top;
            preview=new CollagePreview(u,Remember,RefreshTransform,Choose) {
                Bounds=u.R(20,74,724,496),Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right
            };
            Controls.Add(preview);
            preview.CropChanged+=RefreshPage;
            quality=u.Button(this,"原图清晰度","","normal",u.R(507,18,106,38),delegate{
                Remember();sheet.HighDetail=!sheet.HighDetail;RefreshPage();
            });
            crop=u.Button(this,"裁剪画布","","normal",u.R(620,18,88,38),delegate{
                preview.SetCropping(!preview.Cropping);preview.Focus();
            });
            restore=u.Button(this,"恢复画布","","normal",u.R(715,18,88,38),delegate{
                Remember();sheet.Crop=RectangleF.Empty;preview.SetCropping(false);
            });
            sidebar=new Panel {BackColor=Color.White,Bounds=u.R(764,78,232,488),
                Anchor=AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom};
            Controls.Add(sidebar);
            sidebar.Paint+=PaintSidebar;
            strip=new CollageStrip(u,Choose) {Bounds=u.R(10,42,212,196), Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Bottom};
            sidebar.Controls.Add(strip);
            before=u.Button(sidebar,"前移","","normal",u.R(10,249,101,33),delegate { Shift(-1); });
            after=u.Button(sidebar,"后移","","normal",u.R(120,249,102,33),delegate { Shift(1); });
            before.Anchor=after.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;

            linearTools=AddTools();
            linearTools.Paint+=PaintLinear;
            u.Button(linearTools,"","minus","normal",u.R(95,15,34,32),delegate{StepGap(-1);}).AccessibleName="减小间距";
            u.Button(linearTools,"","plus","normal",u.R(188,15,34,32),delegate{StepGap(1);}).AccessibleName="增大间距";
            u.Button(linearTools,"无间距","","normal",u.R(10,56,67,31),delegate{SetGap(0);});
            u.Button(linearTools,"8 px","","normal",u.R(83,56,67,31),delegate{SetGap(8);});
            u.Button(linearTools,"16 px","","normal",u.R(156,56,66,31),delegate{SetGap(16);});
            equal=u.Button(linearTools,"统一高度","","normal",u.R(10,102,212,35),delegate{
                Remember();sheet.EqualSize=!sheet.EqualSize;RefreshPage();
            });

            freeTools=AddTools();
            freeTools.Paint+=PaintFree;
            u.Button(freeTools,"","minus","normal",u.R(83,13,34,32),delegate{ScaleItem(1/1.1f);}).AccessibleName="缩小图片";
            u.Button(freeTools,"","plus","normal",u.R(188,13,34,32),delegate{ScaleItem(1.1f);}).AccessibleName="放大图片";
            u.Button(freeTools,"−15°","","normal",u.R(70,54,48,32),delegate{Rotate(-15);});
            u.Button(freeTools,"+15°","","normal",u.R(174,54,48,32),delegate{Rotate(15);});
            u.Button(freeTools,"还原尺寸和角度","","normal",u.R(10,98,212,35),delegate{
                Remember(); sheet.Current.Scale=1; sheet.Current.Angle=0; RefreshPage();
            });
            trim=u.Button(freeTools,"收紧画布","","normal",u.R(10,142,212,35),delegate{
                Remember();sheet.Trim=!sheet.Trim;RefreshPage();
            });
            cancel=u.Button(this,"取消","","normal",u.R(649,592,82,41),delegate{Close();});
            save=u.Button(this,"保存 PNG","save","normal",u.R(740,592,106,41),delegate{Export(true);});
            finish=u.Button(this,"下一步 · 编辑","","primary",u.R(855,592,145,41),Complete);
            finish.Anchor=save.Anchor=cancel.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            SetBusy(true);
        }

        Panel AddTools() {
            var panel=new Panel {
                Bounds=u.R(0,295,232,191),BackColor=Color.White,
                Anchor=AnchorStyles.Left|AnchorStyles.Bottom,Visible=false
            };
            sidebar.Controls.Add(panel); return panel;
        }

        void SetBusy(bool value) {
            busy=value;
            SetActions();
            UseWaitCursor=busy;
            Invalidate();
        }
        void SetActions() {
            bool ready=!busy && layout!=null, selecting=preview.Cropping;
            horizontal.Enabled=vertical.Enabled=free.Enabled=reset.Enabled=save.Enabled=finish.Enabled=quality.Enabled=ready && !selecting;
            crop.Enabled=preview.Enabled=ready;
            sidebar.Enabled=ready && !selecting && !layout.Cropped;
            undo.Enabled=ready && !selecting && history.Count>0;
            restore.Enabled=ready && layout.Cropped;
        }

        protected override async void OnShown(EventArgs e) {
            base.OnShown(e);
            try {
                var token=cancelWork.Token;
                var loaded=await Task.Run(delegate{return CollageSource.Load(paths,token);});
                if(disposed){foreach(var source in loaded)source.Dispose();return;}
                photos=loaded;
                sheet=new CollageSheet(photos); RefreshPage(); preview.Focus();
            }
            catch(OperationCanceledException) {}
            catch(Exception ex){
                if(!disposed)MessageBox.Show(this,ex.Message,"无法拼图",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally{
                if(!disposed){
                    SetBusy(false);
                    if(sheet==null || cancelWork.IsCancellationRequested)Close();
                }
            }
        }

        void Complete() { Export(false); }
        async void Export(bool savePng) {
            if (busy || sheet==null || preview.Cropping)return;
            preview.EndDrag();
            SetBusy(true);
            try {
                var token=cancelWork.Token;
                var frame=layout;
                var bitmap=await Task.Run(delegate{return frame.Render(token);});
                try {
                    if(disposed || token.IsCancellationRequested)return;
                    if(savePng) {
                        UseWaitCursor=false;
                        if(!Exporter.SaveAs(this,bitmap,true))return;
                        SavedDirectly=true;
                    }
                    result=bitmap;bitmap=null;
                }
                finally { if(bitmap!=null)bitmap.Dispose(); }
            }
            catch(OperationCanceledException) {}
            catch(Exception ex) {
                if(!disposed)MessageBox.Show(this,"拼图未能生成。请减少图片数量或缩小图片后再试。"+
                    Environment.NewLine+ex.Message,"无法拼图",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally{
                if(!disposed){
                    SetBusy(false);
                    if(result!=null){DialogResult=DialogResult.OK;Close();}
                    else if(cancelWork.IsCancellationRequested)Close();
                }
            }
        }

        public Bitmap TakeResult() {
            if(result==null)throw new InvalidOperationException("尚未生成拼图。");
            var value=result;result=null;return value;
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if(busy && e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;
                cancelWork.Cancel();cancel.Enabled=false;Invalidate();
            }
            base.OnFormClosing(e);
        }

        void Choose(int index) {
            if(busy || sheet==null || sheet.Selected==index)return;
            sheet.Selected=index;
            RefreshPage();
        }

        void SetMode(CollageMode mode) {
            if(busy || sheet.Mode==mode)return;
            preview.EndDrag(); Remember(); sheet.Mode=mode; sheet.Crop=RectangleF.Empty; RefreshPage();
        }
        void Remember() {
            if(history.Count>=60)history.RemoveAt(0);
            history.Add(sheet.Copy()); undo.Enabled=true;
        }
        void Undo() {
            if(busy || history.Count==0)return;
            preview.EndDrag();
            int last=history.Count-1;
            sheet=history[last];history.RemoveAt(last);RefreshPage();
        }
        void ResetLayout() {
            Remember();
            var mode=sheet.Mode;
            sheet=new CollageSheet(photos){Mode=mode,HighDetail=sheet.HighDetail}; RefreshPage();
        }
        void Shift(int direction) {
            int index=sheet.Free ? (direction>0?sheet.Pieces.Count-1:0) : sheet.Selected+direction;
            Remember();sheet.Move(index);RefreshPage();
        }
        void StepGap(int direction) { SetGap(sheet.Gap+direction); }
        void SetGap(int value) {
            value=Math.Max(0,Math.Min(240,value));
            if(sheet.Gap==value)return;
            Remember();sheet.Gap=value;RefreshPage();
        }
        void ScaleItem(float factor) {
            Remember();sheet.Current.Scale=CollageSheet.ClampScale(sheet.Current.Scale*factor);RefreshPage();
        }
        void Rotate(float step) {
            Remember();sheet.Current.Angle=CollageSheet.Wrap(sheet.Current.Angle+step);RefreshPage();
        }

        void RefreshTransform() {
            layout=sheet.Layout();
            preview.ShowLayout(sheet,layout);
            freeTools.Invalidate();
            Invalidate(new Rectangle(0,cancel.Top-u.P(8),cancel.Left,u.P(56)));
        }

        void RefreshPage() {
            RefreshTransform();
            horizontal.Highlight(sheet.Mode==CollageMode.Horizontal);
            vertical.Highlight(sheet.Mode==CollageMode.Vertical);
            free.Highlight(sheet.Free);
            quality.Highlight(sheet.HighDetail);
            crop.Highlight(preview.Cropping);
            crop.Text=preview.Cropping?"取消裁剪":"裁剪画布";
            SetActions();
            equal.Highlight(sheet.EqualSize); trim.Highlight(sheet.Trim);
            linearTools.Visible=!sheet.Free;
            freeTools.Visible=sheet.Free;
            before.Text=sheet.Free?"置于底层":"前移";
            after.Text=sheet.Free?"置于顶层":"后移";
            before.Enabled=sheet.Selected>0;
            after.Enabled=sheet.Selected<sheet.Pieces.Count-1;
            equal.Text=sheet.Horizontal?"统一高度":"统一宽度";
            strip.Bind(sheet);
            linearTools.Invalidate();freeTools.Invalidate();sidebar.Invalidate();Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key) {
            if(key==Keys.Escape) {
                if(preview.Cropping){preview.SetCropping(false);return true;}
                if(preview.Dragging){preview.EndDrag();return true;}
                Close();return true;
            }
            if(busy || sheet==null)return true;
            if(preview.Cropping)return base.ProcessCmdKey(ref msg,key);
            if(key==(Keys.Control|Keys.Z)){Undo();return true;}
            if(preview.Dragging)return true;
            if(key==(Keys.Control|Keys.Enter)){Complete();return true;}
            if(key==(Keys.Control|Keys.S)){Export(true);return true;}
            if(layout.Cropped)return base.ProcessCmdKey(ref msg,key);
            int dx=0,dy=0;
            switch(key & Keys.KeyCode) {
                case Keys.Left:dx=-1;break;
                case Keys.Up:dy=-1;break;
                case Keys.Right:dx=1;break;
                case Keys.Down:dy=1;break;
                default:return base.ProcessCmdKey(ref msg,key);
            }
            if(strip.ContainsFocus || !sheet.Free)Choose(Math.Max(0,Math.Min(sheet.Pieces.Count-1,sheet.Selected+dx+dy)));
            else {
                int n=(key&Keys.Shift)!=0?10:1;
                Remember();sheet.Current.X+=dx*n;sheet.Current.Y+=dy*n;RefreshPage();
            }
            return true;
        }

        void PaintSidebar(object sender,PaintEventArgs e) {
            Graphics g=e.Graphics;
            u.Text(g,sheet!=null && sheet.Free?"图片图层":"图片顺序",u.Strong,SnapUi.Ink,u.R(12,1,116,39));
            if(sheet==null)return;
            string item=(sheet.Selected+1)+" / "+paths.Length;
            u.Text(g,item,u.Mid,SnapUi.Muted,u.R(128,1,91,39),ContentAlignment.MiddleRight);
            using(var line=new Pen(SnapUi.Line))
                g.DrawLine(line,u.P(10),linearTools.Top,u.P(222),linearTools.Top);
        }

        void PaintLinear(object sender,PaintEventArgs e) {
            if(sheet==null)return;
            Graphics g=e.Graphics;
            u.Text(g,"图片间距",u.Mid,SnapUi.Ink,u.R(11,15,78,32));
            u.Text(g,sheet.Gap+" px",u.Mid,SnapUi.Ink,u.R(130,15,58,32),ContentAlignment.MiddleCenter);
            u.Text(g,sheet.EqualSize?(sheet.Horizontal?"等比缩小到最矮一张的高度":"等比缩小到最窄一张的宽度"):
                "保留图片原尺寸，居中对齐",u.Small,SnapUi.Muted,u.R(5,142,222,35),ContentAlignment.MiddleCenter);
        }

        void PaintFree(object sender,PaintEventArgs e) {
            if(sheet==null)return;
            Graphics g=e.Graphics;
            var p=sheet.Current;
            u.Text(g,"缩放",u.Mid,SnapUi.Ink,u.R(11,13,60,32));
            string scale=(p.Scale*100f).ToString(p.Scale<.1f?"0.#":"0")+"%";
            u.Text(g,scale,u.Mid,SnapUi.Ink,u.R(117,13,71,32),ContentAlignment.MiddleCenter);
            u.Text(g,"旋转",u.Mid,SnapUi.Ink,u.R(11,54,58,32));
            u.Text(g,p.Angle.ToString("0")+"°",u.Mid,SnapUi.Ink,u.R(119,54,54,32),ContentAlignment.MiddleCenter);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"拼图",u.Title,SnapUi.Ink,u.R(22,16,60,43));
            u.Box(g,u.R(79,25,62,24),10,SnapUi.Mint,Color.Empty);
            u.Text(g,paths.Length+" 张",u.Mid,SnapUi.Dark,u.R(79,25,62,24),ContentAlignment.MiddleCenter);
            u.Box(g,Rectangle.Inflate(sidebar.Bounds,u.P(4),u.P(4)),10,Color.White,SnapUi.Line);
            int y=cancel.Top-u.P(7),width=cancel.Left-u.P(38);
            if(busy) {
                string wait=cancelWork.IsCancellationRequested?"正在取消…":sheet==null?"正在加载截图…":"正在生成拼图…";
                u.Text(g,wait,u.Mid,SnapUi.Dark,new Rectangle(u.P(21),y,width,u.P(51)));return;
            }
            if(layout==null)return;
            string summary="成图  "+layout.Output.Width+" × "+layout.Output.Height+" px";
            if(layout.Limited && layout.Ratio<1.9999f)summary+="  ·  受 6400 万像素或单边 60000 限制，输出 "+(layout.Ratio*100).ToString("0.#")+"%";
            else if(layout.Limited)summary+="  ·  已达 2 倍上限，过小的图片会损失细节";
            else if(layout.Ratio>1.0001f)summary+="  ·  按原图渲染，分辨率提升至 "+layout.Ratio.ToString("0.##")+" 倍";
            else summary+="  ·  无损保存或继续裁剪、标注和打码";
            u.Text(g,summary,u.Strong,layout.Limited?Color.FromArgb(163,90,21):SnapUi.Ink,
                new Rectangle(u.P(21),y,width,u.P(25)));
            string hint=preview.Cropping?"按住左键框选要保留的区域，松开完成裁剪。按 Esc 取消。":
                layout.Cropped?"已裁剪。点「恢复画布」可接着排版，按 Ctrl + Z 可撤销。":
                sheet.Free?"拖动移动，拉角或滚轮缩放，上方圆点旋转，方向键微调。按 Ctrl + Z 撤销。":
                "单击图片，使用右侧的「前移」「后移」调整顺序。按 Ctrl + Z 撤销。";
            u.Text(g,hint,u.Mid,SnapUi.Muted,new Rectangle(u.P(21),y+u.P(25),width,u.P(25)));
        }

        protected override void Dispose(bool disposing) {
            if(disposing && !disposed) {
                disposed=true; cancelWork.Cancel();cancelWork.Dispose();
                if(result!=null)result.Dispose();
                if(photos!=null)foreach(var item in photos)item.Dispose();
                u.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
