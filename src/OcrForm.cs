using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class OcrForm : SnapForm
    {
        readonly Bitmap source; // Borrowed from the editor for the modal dialog only.
        readonly bool fromCapture;
        readonly Action<string> writeText;
        readonly Bitmap mark;
        readonly SnapUi ui=new SnapUi(820,510);
        readonly OcrPreview preview;
        readonly ContextMenuStrip copyMenu=new ContextMenuStrip();
        readonly SnapButton smaller,larger,fit,pick,correct,all,invert,clear,copyPicked,copyAll,retry;
        readonly TextBox editor;
        readonly Font editorFont;
        readonly OcrGrid grid;
        readonly ProgressBar wait;
        readonly Label message;
        readonly System.Windows.Forms.Timer dismiss=new System.Windows.Forms.Timer{Interval=2200};
        CancellationTokenSource running;
        Rectangle left,right;
        string notice,hint;
        OcrSelection lastModel;
        bool error,disposed,editing;
        bool Ready {get{return grid.Model!=null;}}

        internal OcrForm(Bitmap image,bool fromCapture=false,Action<string> writeText=null)
        {
            source=image;
            this.fromCapture=fromCapture;
            this.writeText=writeText??(text=>OcrClipboard.Copy(text));
            mark=Brand.DrawIcon(ui.P(40));
            Text="文字识别 · 一得截图工具";ShowIcon=false;
            AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.Manual;
            BackColor=SnapUi.Background; DoubleBuffered=ResizeRedraw=true;
            MinimizeBox=false; ShowInTaskbar=false; KeyPreview=true;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=SizeFromClientSize(ui.R(0,0,820,510).Size);
            ClientSize=new Size(Math.Min(area.Width-ui.P(40),ui.P(1160)),Math.Min(area.Height-ui.P(64),ui.P(710)));
            Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);

            preview=new OcrPreview(ui){AccessibleName="截图原图，拖选文字，按住 Ctrl 拖动平移"};
            preview.ZoomChanged+=delegate{Invalidate();};
            Controls.Add(preview);
            smaller=Button("","minus","flat",delegate{preview.Zoom(.8f);}); smaller.AccessibleName="缩小原图";
            larger=Button("","plus","flat",delegate{preview.Zoom(1.25f);}); larger.AccessibleName="放大原图";
            fit=Button("","fit","flat",FitSource);fit.AccessibleName="适应窗口";

            grid=new OcrGrid(ui);
            grid.Changed+=SelectionChanged;
            grid.Hint+=delegate(string text){if(hint!=text){hint=text;Invalidate(StatArea);}};
            grid.EditRequested+=Edit;
            Controls.Add(grid);
            editorFont=new Font("Microsoft YaHei UI",ui.P(17),FontStyle.Regular,GraphicsUnit.Pixel);
            editor=new TextBox { Multiline=true, MaxLength=0, AcceptsReturn=true, ScrollBars=ScrollBars.Vertical,
                WordWrap=true, Visible=false, HideSelection=false, BorderStyle=BorderStyle.None,
                ForeColor=SnapUi.Ink, Font=editorFont, AccessibleName="编辑识别结果" };
            editor.TextChanged+=delegate{
                if(editing && grid.ReviewCount>0)grid.TrackEdit(editor.Text,editor.SelectionStart);
                UpdateButtons();
            };
            editor.KeyUp+=delegate{UpdateButtons();};
            editor.MouseUp+=delegate{UpdateButtons();};
            editor.GotFocus+=delegate{Invalidate(right);};
            editor.LostFocus+=delegate{Invalidate(right);};
            Controls.Add(editor);
            preview.Pick+=delegate(int start,int end){
                if(editing){
                    editor.Select(start,end);editor.ScrollToCaret();
                    UpdateButtons();
                }else grid.SelectFromImage(start,end);
            };
            copyMenu.Font=ui.Normal;
            LightMenu.Style(copyMenu);
            copyMenu.Items.Add("复制所选",null,delegate{Copy(false);});
            copyMenu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e){e.Cancel=SelectedCount==0;};
            preview.ContextMenuStrip=copyMenu;

            pick=Button("逐字选取","","normal",ShowGrid);
            correct=Button("文本校对","","normal",delegate{Edit(-1);});
            all=Button("全选","","normal",delegate{SelectAll();});
            invert=Button("反选","","normal",delegate{grid.Model.Invert();RefreshSelection();});
            clear=Button("清空选择","","normal",ClearSelection);
            copyPicked=Button("复制所选","copy","secondary",delegate{Copy(false,fromCapture);});
            copyAll=Button("一键复制全部","copy","primary",delegate{Copy(!fromCapture || SelectedCount==0,fromCapture);});
            message=new Label{BackColor=SnapUi.Surface,ForeColor=SnapUi.Muted,Font=ui.Normal,
                TextAlign=ContentAlignment.MiddleCenter,UseMnemonic=false,AutoEllipsis=true};
            Controls.Add(message);
            wait=new SnapProgress("文字识别进度",true);Controls.Add(wait);
            retry=Button("重新识别","","normal",Recognize);
            smaller.BackColor=larger.BackColor=fit.BackColor=pick.BackColor=correct.BackColor=retry.BackColor=SnapUi.Surface;
            dismiss.Tick+=delegate{dismiss.Stop();notice=null;Invalidate(StatusArea);};
            Arrange();
            preview.Set(source,null);
            FitSource();
            Loading(null);
        }
        void FitSource()
        {
            preview.Fit();
            float enlargement=Math.Min((preview.Width-12f)/source.Width,(preview.Height-12f)/source.Height);
            if(enlargement>1.05f)preview.Zoom(Math.Min(4f,enlargement));
        }

        SnapButton Button(string label,string icon,string style,Action click)
        {
            return ui.Button(this,label,icon,style,Rectangle.Empty,click);
        }
        void Arrange()
        {
            int w=ClientSize.Width,h=ClientSize.Height,m=ui.P(22),gap=ui.P(14);
            int top=ui.P(71),bottom=h-ui.P(76),foot=h-ui.P(57);
            left=new Rectangle(m,top,(w-m*2-gap)*50/100,bottom-top);
            right=Rectangle.FromLTRB(left.Right+gap,top,w-m,bottom);

            int y=top+ui.P(12);
            smaller.Bounds=new Rectangle(left.Right-ui.P(118),y,ui.P(32),ui.P(32));
            larger.Bounds=new Rectangle(left.Right-ui.P(82),y,ui.P(32),ui.P(32));
            fit.Bounds=new Rectangle(left.Right-ui.P(46),y,ui.P(32),ui.P(32));
            preview.Bounds=Rectangle.FromLTRB(left.Left+ui.P(10),top+ui.P(54),left.Right-ui.P(10),bottom-ui.P(10));
            FitSource();
            pick.Bounds=new Rectangle(right.Left+ui.P(15),y,ui.P(90),ui.P(32));
            correct.Bounds=new Rectangle(right.Left+ui.P(112),y,ui.P(90),ui.P(32));
            grid.Bounds=Rectangle.FromLTRB(right.Left+ui.P(4),top+ui.P(60),right.Right-ui.P(8),bottom-ui.P(11));
            editor.Bounds=Rectangle.FromLTRB(right.Left+ui.P(20),top+ui.P(69),right.Right-ui.P(12),bottom-ui.P(15));
            int middle=(top+bottom)/2;
            message.Bounds=new Rectangle(right.Left+ui.P(20),middle-ui.P(84),right.Width-ui.P(40),ui.P(100));
            wait.Bounds=new Rectangle(right.Left+right.Width/2-ui.P(84),middle+ui.P(6),ui.P(168),ui.P(5));
            retry.Bounds=new Rectangle(right.Left+right.Width/2-ui.P(58),middle+ui.P(24),ui.P(116),ui.P(38));
            all.Bounds=new Rectangle(m,foot,ui.P(66),ui.P(37));
            invert.Bounds=new Rectangle(all.Right+ui.P(9),foot,ui.P(66),ui.P(37));
            clear.Bounds=new Rectangle((editing?all:invert).Right+ui.P(9),foot,ui.P(92),ui.P(37));
            copyAll.Bounds=new Rectangle(w-m-ui.P(154),foot,ui.P(154),ui.P(39));
            copyPicked.Bounds=new Rectangle(copyAll.Left-ui.P(138),foot,ui.P(127),ui.P(39));
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if(retry!=null && WindowState!=FormWindowState.Minimized)Arrange();
        }

        void Loading(string failure)
        {
            grid.Visible=editor.Visible=false;
            message.Text=failure??"正在识别截图中的文字…";
            message.ForeColor=failure==null ? SnapUi.Muted : SnapUi.Danger;
            message.Visible=true;
            wait.Visible=failure==null; retry.Visible=failure!=null;
            UpdateButtons();
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);Recognize();
        }
        async void Recognize()
        {
            if(running!=null || disposed)return;
            Loading(null);
            var cancel=new CancellationTokenSource();
            running=cancel;
            AppLog.Stage("文字识别","开始识别",-1,source.Width,source.Height);
            long start=PreviewTrace.Now;
            try
            {
                // Closing the dialog may immediately dispose the borrowed image.
                // The worker exclusively owns and releases this independent snapshot.
                var snapshot=(Bitmap)source.Clone();
                var layout=new OcrLayout();
                string value=await Task.Run(delegate{
                    using(snapshot)
                    {
                        cancel.Token.ThrowIfCancellationRequested();
                        return OcrWorker.RecognizeWithLayout(snapshot,cancel.Token,layout);
                    }
                });
                if(disposed || cancel.IsCancellationRequested)return;
                AppLog.Stage("文字识别",String.IsNullOrWhiteSpace(value)?"未识别出文字":"识别成功",PreviewTrace.Now-start,source.Width,source.Height);
                if(String.IsNullOrWhiteSpace(value))
                {
                    Loading("未找到可识别的文字。\r\n请尝试框选更清晰的文字区域。");
                    return;
                }
                wait.Visible=retry.Visible=message.Visible=false;
                grid.SetText(value,layout);preview.Bind(layout,grid.Model);
                grid.Visible=true;UpdateButtons();grid.Focus();
            }
            catch(Exception ex)
            {
                if(!disposed && !cancel.IsCancellationRequested){
                    AppLog.Fault("文字识别 · 识别或显示",ex);
                    Loading("文字识别未完成。\r\n"+ex.Message);
                }
            }
            finally{running=null;cancel.Dispose();}
        }

        void Edit(int index)
        {
            if(!Ready || editing)return;
            editing=true;grid.Visible=false;hint=null;
            editor.Text=grid.Model.Text;
            editor.Visible=true;editor.Focus();
            if(index>=0)
            {
                editor.Select(grid.Model.Position(index),grid.Model[index].Length);
                editor.ScrollToCaret();
            }
            else editor.Select(0,0);
            UpdateButtons();
        }
        void ShowGrid()
        {
            if(!Ready || !editing)return;
            editing=false;
            if(editor.Text!=grid.Model.Text)grid.SetText(editor.Text);
            editor.Visible=false;grid.Visible=true;grid.Focus();UpdateButtons();
        }
        int SelectedCount
        {
            get{return !Ready ? 0 : editing ? editor.SelectionLength : grid.Model.SelectedCount;}
        }
        void UpdateButtons()
        {
            if(disposed)return;
            lastModel=grid.Model;
            bool ready=Ready;
            if(ready){
                if(editing)preview.SelectText(editor);
                else preview.Sync(grid.Model);
            }
            pick.Visible=correct.Visible=ready;
            pick.Highlight(!editing); correct.Highlight(editing);
            all.Visible=clear.Visible=ready; invert.Visible=ready && !editing;
            clear.Left=(editing?all:invert).Right+ui.P(9);
            UpdateCopyChoice();
            copyAll.Enabled=all.Enabled=ready && (editing ? editor.TextLength>0 : grid.Model.Count>0);
            Invalidate();
        }
        void UpdateCopyChoice()
        {
            bool selected=SelectedCount>0;
            clear.Enabled=copyPicked.Enabled=selected;
            if(fromCapture)copyAll.Text=selected?"一键复制":"一键复制全部";
        }
        Rectangle StatusArea
        {
            get { return Rectangle.FromLTRB(clear.Right+ui.P(18),copyAll.Top,copyPicked.Left-ui.P(10),copyAll.Bottom); }
        }
        Rectangle StatArea
        {
            get { return Rectangle.FromLTRB(correct.Right+ui.P(8),correct.Top,right.Right-ui.P(18),correct.Bottom); }
        }
        void SelectionChanged()
        {
            if(disposed)return;
            notice=null;dismiss.Stop();
            if(lastModel!=grid.Model){UpdateButtons();return;}
            preview.Invalidate();
            UpdateCopyChoice();
            Invalidate(StatusArea);
        }
        void RefreshSelection()
        {
            grid.Focus();
            SelectionChanged();
            // The child grid has its own HWND. Redrawing the form alone leaves
            // old highlights on screen until the next mouse move or scroll.
            grid.Invalidate();
            grid.Update();
        }
        void SelectAll()
        {
            if(editing){editor.Focus();editor.SelectAll();UpdateButtons();}
            else{grid.Model.SelectAll(true);RefreshSelection();}
        }
        void ClearSelection()
        {
            if(editing){editor.Focus();editor.SelectionLength=0;UpdateButtons();}
            else{grid.Model.SelectAll(false);RefreshSelection();}
        }
        void Copy(bool whole,bool finish=false)
        {
            if(!Ready)return;
            string text=editing ? (whole?editor.Text:editor.SelectedText) :
                (whole?grid.Model.Text:grid.Model.SelectedText());
            if(text.Length==0)return;
            try
            {
                writeText(text);
                // Only a successful footer action may end a live capture.
                // Keyboard/context copies remain available for repeated picks.
                if(finish){DialogResult=DialogResult.OK;return;}
                error=false;notice=whole?"已复制全部文字":"已复制选中文字";
            }
            catch(Exception ex){AppLog.Fault("文字识别 · 复制",ex);error=true;notice="剪贴板正忙，请再试一次";}
            dismiss.Stop();dismiss.Start();Invalidate(StatusArea);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==Keys.Escape){Close();return true;}
            if(Ready)
            {
                if(key==(Keys.Control|Keys.A)){SelectAll();return true;}
                if(key==(Keys.Control|Keys.C) || (key==Keys.Enter && !editing))
                {Copy(SelectedCount==0);return true;}
                if(key==(Keys.Control|Keys.E)){if(editing)ShowGrid();else Edit(-1);return true;}
            }
            return base.ProcessCmdKey(ref msg,key);
        }

        void PaintStats(Graphics g)
        {
            string stat=editing ? "校对后按 Ctrl + E 返回" : hint??("共 "+grid.Model.LineCount+" 行    ·    "+grid.Model.Count+" 字");
            bool review=!editing && grid.ReviewCount>0 && hint==null;
            if(review)stat=grid.ReviewCount+" 处待核对 · 右键校对";
            ui.Text(g,stat,ui.Mid,review?OcrGrid.ReviewInk:hint==null?SnapUi.Muted:SnapUi.Dark,StatArea,ContentAlignment.MiddleRight);
        }
        void PaintStatus(Graphics g)
        {
            string status=notice??(SelectedCount>0 ? "已选 "+SelectedCount+(editing?" 个字符":" 字") : "Ctrl + A 全选    ·    Ctrl + C 复制");
            ui.Text(g,status,ui.Mid,notice!=null && error ? SnapUi.Danger :
                (SelectedCount>0 || notice!=null ? SnapUi.Dark : SnapUi.Muted),StatusArea);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(disposed || retry==null)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Ready && StatusArea.Contains(e.ClipRectangle)){PaintStatus(g);return;}
            if(Ready && StatArea.Contains(e.ClipRectangle))
            {
                g.Clear(SnapUi.Surface);PaintStats(g);return;
            }
            g.DrawImageUnscaled(mark,ui.P(20),ui.P(16));
            ui.Text(g,"文字识别",ui.Title,SnapUi.Ink,ui.R(70,15,120,42));
            string tip=editing ? "原图拖选后按 Ctrl + C 复制，右侧可直接改字。按住 Ctrl 拖动原图平移。" :
                "原图拖选文字，右键复制。按住 Ctrl 拖动原图平移。右侧可分段多选、右键校对。";
            if(!Ready)tip="可滚轮缩放、拖动原图";
            ui.Text(g,tip,ui.Mid,SnapUi.Muted,new Rectangle(ui.P(190),ui.P(16),ClientSize.Width-ui.P(212),ui.P(40)),ContentAlignment.MiddleRight);
            ui.Box(g,left,13,SnapUi.Surface,SnapUi.Line);
            ui.Box(g,right,13,SnapUi.Surface,SnapUi.Line);
            using(var pen=new Pen(SnapUi.Line))
                g.DrawLine(pen,left.Left+1,left.Top+ui.P(51),left.Right-2,left.Top+ui.P(51));
            int y=left.Top+ui.P(12);
            ui.Text(g,"原图",ui.Strong,SnapUi.Ink,new Rectangle(left.Left+ui.P(17),y,ui.P(42),ui.P(32)));
            ui.Text(g,preview.Percentage,ui.Mid,SnapUi.Dark,new Rectangle(left.Left+ui.P(62),y,left.Width-ui.P(183),ui.P(32)));
            if(Ready)
            {
                if(editing)ui.Box(g,Rectangle.Inflate(editor.Bounds,ui.P(6),ui.P(6)),8,SnapUi.Surface,editor.Focused?SnapUi.Accent:SnapUi.Line);
                PaintStats(g);
                using(var pen=new Pen(SnapUi.Line))
                    g.DrawLine(pen,right.Left+1,right.Top+ui.P(54),right.Right-2,right.Top+ui.P(54));
                PaintStatus(g);
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if(!e.Cancel && running!=null)running.Cancel();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !disposed)
            {
                disposed=true;
                if(running!=null)running.Cancel();
                dismiss.Dispose();copyMenu.Dispose();
                mark.Dispose();editorFont.Dispose();ui.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
