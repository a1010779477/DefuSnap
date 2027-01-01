using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class CollageForm : SnapForm
    {
        const int BaseWidth=1020, BaseHeight=674;
        readonly SnapUi u=new SnapUi(BaseWidth,BaseHeight);
        readonly string[] paths;
        internal bool FromDrop;
        internal TimeWatermark PieceClock;
        internal CustomWatermark PieceMark;
        readonly CollagePreview preview;
        readonly CollageStrip strip;
        readonly SnapButton horizontal,vertical,free,undo,reset,before,after,finish,cancel,equal,trim;
        readonly SnapButton quality,crop,restore,save,edit;
        public bool SavedDirectly { get; private set; }
        readonly Panel sidebar,linearTools,freeTools,borderTools;
        readonly SnapButton noBorder,whiteBorder,blackBorder,customBorder,applyBorder,thinner,thicker;
        const int MaxBorder=128;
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
            Text="拼图 · 一得截图工具";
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
                Bounds=u.R(20,74,724,516),Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right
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
            sidebar=new Panel {BackColor=SnapUi.Surface,Bounds=u.R(764,78,232,508),
                Anchor=AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom};
            Controls.Add(sidebar);
            sidebar.Paint+=PaintSidebar;
            strip=new CollageStrip(u,Choose) {Bounds=new Rectangle(u.P(10),u.P(42),u.P(212),3*u.P(49)), Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Bottom};
            sidebar.Controls.Add(strip);
            edit=u.Button(sidebar,"编辑单张","","normal",u.R(144,4,78,32),EditCurrent);
            strip.EditRequested+=QueueEdit;
            preview.EditRequested+=QueueEdit;
            before=u.Button(sidebar,"前移","","normal",u.R(10,198,101,33),delegate { Shift(-1); });
            after=u.Button(sidebar,"后移","","normal",u.R(120,198,102,33),delegate { Shift(1); });
            before.Anchor=after.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;

            linearTools=AddTools();
            linearTools.Paint+=PaintLinear;
            u.Button(linearTools,"","minus","normal",u.R(95,4,34,32),delegate{StepGap(-1);}).AccessibleName="减小间距";
            u.Button(linearTools,"","plus","normal",u.R(188,4,34,32),delegate{StepGap(1);}).AccessibleName="增大间距";
            u.Button(linearTools,"无间距","","normal",u.R(10,43,67,31),delegate{SetGap(0);});
            u.Button(linearTools,"8 px","","normal",u.R(83,43,67,31),delegate{SetGap(8);});
            u.Button(linearTools,"16 px","","normal",u.R(156,43,66,31),delegate{SetGap(16);});
            equal=u.Button(linearTools,"自动等高","","normal",u.R(10,81,212,32),delegate{
                Remember();sheet.EqualSize=!sheet.EqualSize;RefreshPage();
            });

            freeTools=AddTools();
            freeTools.Paint+=PaintFree;
            u.Button(freeTools,"","minus","normal",u.R(83,4,34,32),delegate{ScaleItem(1/1.1f);}).AccessibleName="缩小图片";
            u.Button(freeTools,"","plus","normal",u.R(188,4,34,32),delegate{ScaleItem(1.1f);}).AccessibleName="放大图片";
            u.Button(freeTools,"−15°","","normal",u.R(70,43,48,32),delegate{Rotate(-15);});
            u.Button(freeTools,"+15°","","normal",u.R(174,43,48,32),delegate{Rotate(15);});
            u.Button(freeTools,"还原大小/角度","","normal",u.R(10,81,101,32),delegate{
                Remember(); sheet.Current.Scale=1; sheet.Current.Angle=0; RefreshPage();
            });
            trim=u.Button(freeTools,"收紧画布","","normal",u.R(120,81,102,32),delegate{
                Remember();sheet.Trim=!sheet.Trim;RefreshPage();
            });
            borderTools=AddTools(385,122);
            borderTools.Paint+=PaintBorder;
            applyBorder=u.Button(borderTools,"应用到全部","","normal",u.R(120,3,102,32),ApplyBorder);
            noBorder=u.Button(borderTools,"无边框","","normal",u.R(10,43,56,32),delegate{SetBorder(0,sheet.Current.BorderColor);});
            whiteBorder=u.Button(borderTools,"白色","","normal",u.R(71,43,43,32),delegate{PickBorder(Color.White);});
            blackBorder=u.Button(borderTools,"黑色","","normal",u.R(119,43,43,32),delegate{PickBorder(Color.Black);});
            customBorder=u.Button(borderTools,"自定义","","normal",u.R(167,43,55,32),delegate{
                using(var dialog=new ColorDialog{FullOpen=true,Color=sheet.Current.BorderColor}) {
                    if(dialog.ShowDialog(this)==DialogResult.OK)PickBorder(dialog.Color);
                }
            });
            thinner=u.Button(borderTools,"","minus","normal",u.R(95,83,34,32),delegate{StepBorder(-1);});
            thicker=u.Button(borderTools,"","plus","normal",u.R(188,83,34,32),delegate{StepBorder(1);});
            thinner.AccessibleName="减小边框线宽";
            thicker.AccessibleName="增大边框线宽";
            cancel=u.Button(this,"取消","","normal",u.R(649,612,82,41),delegate{Close();});
            save=u.Button(this,"保存 PNG","save","normal",u.R(740,612,106,41),delegate{Export(true);});
            finish=u.Button(this,"下一步 · 编辑","edit","primary",u.R(855,612,145,41),Complete);
            finish.Anchor=save.Anchor=cancel.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            SetBusy(true);
        }

        Panel AddTools(int top=241,int height=139) {
            var panel=new Panel {
                Bounds=u.R(0,top,232,height),BackColor=SnapUi.Surface,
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

        // A drop is an independent open request. A modal loop here can pick
        // up the transient taskbar window as an implicit native owner.
        internal void ShowDropped(){
            FromDrop=true;
            ShowInTaskbar=true;
            StartPosition=FormStartPosition.Manual;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            Location=new Point(area.Left+Math.Max(0,(area.Width-Width)/2),
                area.Top+Math.Max(0,(area.Height-Height)/2));
            Show();
            if(!IsDisposed && Visible){
                // Raise just once. Do not pin the collage above other apps.
                TopMost=true;
                try{BringToFront();Activate();}
                finally{if(!IsDisposed)TopMost=false;}
            }
        }
        protected override async void OnShown(EventArgs e) {
            base.OnShown(e);
            AppLog.Stage("拼图预览","开始加载",-1,0,0);
            long start=PreviewTrace.Now;
            try {
                var token=cancelWork.Token;
                var loaded=await Task.Run(delegate{return CollageSource.Load(paths,token,FromDrop);});
                if(disposed){foreach(var source in loaded)source.Dispose();return;}
                photos=loaded;
                sheet=new CollageSheet(photos); RefreshPage(); preview.Focus();
                if(FromDrop)AppLog.Runtime("拖入拼图 · 已就绪 "+sheet.Pieces.Count+" 张");
                AppLog.Stage("拼图预览","加载并生成布局",PreviewTrace.Now-start,layout.Output.Width,layout.Output.Height);
            }
            catch(OperationCanceledException) {AppLog.Stage("拼图预览","取消加载",PreviewTrace.Now-start,0,0);}
            catch(Exception ex){
                AppLog.Stage("拼图预览","加载失败",PreviewTrace.Now-start,0,0);
                AppLog.Fault("拼图预览 · 加载或生成",ex);
                if(!disposed)SnapPrompt.Show(this,ex.Message,"无法拼图",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally{
                if(!disposed){
                    SetBusy(false);
                    if(sheet==null || cancelWork.IsCancellationRequested)Close();
                }
            }
        }

        void QueueEdit(){
            // Leave the double-click handler before opening the modal image editor.
            BeginInvoke((MethodInvoker)EditCurrent);
        }
        void EditCurrent(){
            if(disposed || busy || sheet==null || preview.Cropping || layout.Cropped)return;
            preview.EndDrag();
            try{
                using(var child=CreatePieceEditor())child.ShowDialog(this);
            }catch(Exception ex){
                AppLog.Fault("拼图 · 打开单张编辑",ex);
                if(!disposed)SnapPrompt.Show(this,"无法编辑这张图片。"+Environment.NewLine+ex.Message,"拼图");
            }
        }
        EditorForm CreatePieceEditor(){
            var piece=sheet.Current;
            var image=piece.Image.ReadForEdit();
            EditorForm child=null;
            try{
                child=new EditorForm(image,Screen.FromControl(this).WorkingArea,true);
                child.Icon=Icon;
                child.MakeImageWindow();
                child.TopMost=TopMost;
                child.SaveHistory=false;
                child.ApplyToCollage=delegate(Bitmap pixels){
                    if(disposed || sheet.Current!=piece)throw new InvalidOperationException("拼图中的选中图片已改变。");
                    var updated=CollageSource.FromEdit(piece.Image,pixels,paths.Length);
                    try{
                        Remember();
                        photos.Add(updated);
                        piece.Image=updated;
                    }catch{updated.Dispose();throw;}
                    RefreshPage();
                    ReleaseUnusedPhotos();
                };
                // Offer the same manual watermark tools, never auto-stamp an
                // existing photo or change the user's screenshot preferences.
                var clock=PieceClock==null?new TimeWatermark():PieceClock.Copy();
                clock.Automatic=false;
                child.SetWatermarkPreset(clock,PieceMark??new CustomWatermark(),DateTime.Now);
                child.Configure(false,"单张编辑",true);
                return child;
            }catch{
                if(child!=null)child.Dispose();else image.Dispose();
                throw;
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
                AppLog.Stage("拼图成图","开始渲染",-1,frame.Output.Width,frame.Output.Height);
                long start=PreviewTrace.Now;
                var bitmap=await Task.Run(delegate{return frame.Render(token);});
                AppLog.Stage("拼图成图","渲染成功",PreviewTrace.Now-start,bitmap.Width,bitmap.Height);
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
            catch(OperationCanceledException) {AppLog.Write("拼图 · 取消成图");}
            catch(Exception ex) {
                AppLog.Fault("拼图成图 · 生成或保存",ex);
                if(!disposed)SnapPrompt.Show(this,"拼图未能生成。请减少图片数量或缩小图片后再试。"+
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
            preview.EndDrag(); Remember(); sheet.Mode=mode; sheet.EqualSize=true; sheet.Crop=RectangleF.Empty; RefreshPage();
        }
        void Remember() {
            history.Add(sheet.Copy()); undo.Enabled=true;
            if(history.Count>60){history.RemoveAt(0);ReleaseUnusedPhotos();}
        }
        void Undo() {
            if(busy || history.Count==0)return;
            preview.EndDrag();
            int last=history.Count-1;
            sheet=history[last];history.RemoveAt(last);RefreshPage();
            ReleaseUnusedPhotos();
        }
        void ReleaseUnusedPhotos(){
            if(photos.Count==paths.Length)return;
            var live=new HashSet<CollageSource>();
            foreach(var p in sheet.Pieces)live.Add(p.Image);
            // Layout changes share the same images. Bound the extra previews held
            // for earlier revisions while always retaining the last undo.
            long budget=Environment.Is64BitProcess?24000000:12000000;
            for(int i=history.Count-1;i>=0;i--){
                foreach(var p in history[i].Pieces)if(!live.Contains(p.Image))
                    budget-=(long)p.Image.Preview.Width*p.Image.Preview.Height;
                if(budget<0 && i<history.Count-1){history.RemoveRange(0,i+1);break;}
                foreach(var p in history[i].Pieces)live.Add(p.Image);
            }
            photos.RemoveAll(delegate(CollageSource source){
                if(live.Contains(source))return false;
                source.Dispose();
                return true;
            });
        }
        void ResetLayout() {
            Remember();
            var mode=sheet.Mode;
            var current=sheet.Pieces.ConvertAll(p=>p.Image);
            current.Sort((a,b)=>a.OriginalIndex.CompareTo(b.OriginalIndex));
            sheet=new CollageSheet(current){Mode=mode,HighDetail=sheet.HighDetail}; RefreshPage();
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

        void PickBorder(Color color) {
            SetBorder(sheet.Current.BorderWidth==0?4:sheet.Current.BorderWidth,color);
        }
        void StepBorder(int direction) {
            var p=sheet.Current;
            SetBorder(p.BorderWidth+direction*((ModifierKeys&Keys.Shift)!=0?10:1),p.BorderColor);
        }
        void SetBorder(int width,Color color) {
            var p=sheet.Current;
            width=Math.Max(0,Math.Min(MaxBorder,width));
            if(p.BorderWidth==width && p.BorderColor.ToArgb()==color.ToArgb())return;
            Remember();
            p.BorderWidth=width;p.BorderColor=color;
            RefreshPage();
        }
        bool SameBorder(CollageSheet.Piece p) {
            var current=sheet.Current;
            return p.BorderWidth==current.BorderWidth &&
                   (p.BorderWidth==0 || p.BorderColor.ToArgb()==current.BorderColor.ToArgb());
        }
        void ApplyBorder() {
            Remember();
            var current=sheet.Current;
            foreach(var p in sheet.Pieces) {
                p.BorderWidth=current.BorderWidth;
                p.BorderColor=current.BorderColor;
            }
            RefreshPage();
        }
        void RefreshBorder() {
            var p=sheet.Current;
            bool frame=p.BorderWidth>0;
            int color=p.BorderColor.ToArgb();
            noBorder.Highlight(!frame);
            whiteBorder.Highlight(frame && color==Color.White.ToArgb());
            blackBorder.Highlight(frame && color==Color.Black.ToArgb());
            customBorder.Highlight(frame && color!=Color.White.ToArgb() && color!=Color.Black.ToArgb());
            applyBorder.Enabled=!sheet.Pieces.TrueForAll(SameBorder);
            thinner.Enabled=frame;thicker.Enabled=p.BorderWidth<MaxBorder;
            borderTools.Invalidate();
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
            equal.Text=sheet.Horizontal?"自动等高":"自动等宽";
            borderTools.Visible=true;
            RefreshBorder();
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
            u.Text(g,sheet!=null && sheet.Free?"图片图层":"图片顺序",u.Strong,SnapUi.Ink,u.R(10,1,72,39));
            if(sheet==null)return;
            string item=(sheet.Selected+1)+" / "+paths.Length;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var counter=u.R(80,8,61,25);
            u.Box(g,counter,10,SnapUi.Hover,Color.Empty);
            u.Text(g,item,u.Small,SnapUi.Dark,counter,ContentAlignment.MiddleCenter);
            using(var line=new Pen(SnapUi.Line)) {
                foreach(int y in new[]{linearTools.Top-u.P(5),borderTools.Top-u.P(3)})
                    g.DrawLine(line,u.P(10),y,u.P(222),y);
            }
        }

        void PaintBorder(object sender,PaintEventArgs e) {
            if(sheet==null)return;
            var g=e.Graphics;
            var p=sheet.Current;
            u.Text(g,"第 "+(sheet.Selected+1)+" 张边框",u.Mid,SnapUi.Ink,u.R(11,3,84,32));
            if(p.BorderWidth>0) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                u.Box(g,u.R(95,11,16,16),4,p.BorderColor,SnapUi.Muted);
            }
            u.Text(g,"边框线宽",u.Mid,SnapUi.Ink,u.R(11,83,78,32));
            u.Text(g,p.BorderWidth+" px",u.Mid,SnapUi.Dark,u.R(130,83,58,32),ContentAlignment.MiddleCenter);
        }

        void PaintLinear(object sender,PaintEventArgs e) {
            if(sheet==null)return;
            Graphics g=e.Graphics;
            u.Text(g,"图片间距",u.Mid,SnapUi.Ink,u.R(11,4,78,32));
            u.Text(g,sheet.Gap+" px",u.Mid,SnapUi.Dark,u.R(130,4,58,32),ContentAlignment.MiddleCenter);
            u.Text(g,sheet.EqualSize?(sheet.Horizontal?"按含边框的最大高度等比缩放":"按含边框的最大宽度等比缩放"):
                "保留图片原尺寸，居中对齐",u.Small,SnapUi.Muted,u.R(5,114,222,24),ContentAlignment.MiddleCenter);
        }

        void PaintFree(object sender,PaintEventArgs e) {
            if(sheet==null)return;
            Graphics g=e.Graphics;
            var p=sheet.Current;
            u.Text(g,"缩放",u.Mid,SnapUi.Ink,u.R(11,4,60,32));
            string scale=(p.Scale*100f).ToString(p.Scale<.1f?"0.#":"0")+"%";
            u.Text(g,scale,u.Mid,SnapUi.Dark,u.R(117,4,71,32),ContentAlignment.MiddleCenter);
            u.Text(g,"旋转",u.Mid,SnapUi.Ink,u.R(11,43,58,32));
            u.Text(g,p.Angle.ToString("0")+"°",u.Mid,SnapUi.Dark,u.R(119,43,54,32),ContentAlignment.MiddleCenter);
            u.Text(g,"Shift + 滚轮微调角度",u.Small,SnapUi.Muted,u.R(5,114,222,24),ContentAlignment.MiddleCenter);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"拼图",u.Title,SnapUi.Ink,u.R(22,16,60,43));
            u.Box(g,u.R(79,25,62,24),10,SnapUi.Mint,Color.Empty);
            u.Text(g,paths.Length+" 张",u.Mid,SnapUi.Dark,u.R(79,25,62,24),ContentAlignment.MiddleCenter);
            u.Box(g,Rectangle.Inflate(preview.Bounds,u.P(4),u.P(4)),9,SnapUi.Surface,SnapUi.Line);
            u.Box(g,Rectangle.Inflate(sidebar.Bounds,u.P(4),u.P(4)),12,SnapUi.Surface,SnapUi.Line);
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
            u.Text(g,summary,u.Strong,layout.Limited?AppTheme.Pick(Color.FromArgb(163,90,21),Color.FromArgb(255,193,115)):SnapUi.Ink,
                new Rectangle(u.P(21),y,width,u.P(25)));
            string hint=preview.Cropping?"按住左键框选要保留的区域，松开完成裁剪。按 Esc 取消。":
                layout.Cropped?"已裁剪。点「恢复画布」可接着排版，按 Ctrl + Z 可撤销。":
                sheet.Free?"双击编辑单张。拖动移动，拉角或滚轮缩放，上方圆点旋转，方向键微调。Ctrl + Z 撤销。":
                "双击编辑单张，或选中后点右侧「编辑单张」。用「前移」「后移」调整顺序。Ctrl + Z 撤销。";
            u.Text(g,hint,u.Mid,SnapUi.Muted,new Rectangle(u.P(21),y+u.P(25),width,u.P(25)));
        }

        protected override void Dispose(bool disposing) {
            if(disposing && !disposed) {
                if(FromDrop && sheet==null && !cancelWork.IsCancellationRequested)
                    AppLog.Runtime("拖入拼图 · 预览就绪前窗口已释放");
                disposed=true; cancelWork.Cancel();cancelWork.Dispose();
                if(result!=null)result.Dispose();
                if(photos!=null)foreach(var item in photos)item.Dispose();
                u.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
