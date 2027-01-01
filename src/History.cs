using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace DefuSnap
{
    internal class SnapPreview : Control
    {
        readonly SnapUi u;
        readonly bool alpha;
        readonly PreviewTrace trace;
        public string Message = "正在打开…";
        Bitmap bitmap;
        float zoom, panX, panY;
        Point last;
        public event Action ZoomChanged;
        public SnapPreview(SnapUi ui, bool transparent, string module="历史预览")
        {
            trace=new PreviewTrace(this,module);
            u = ui; alpha = transparent; DoubleBuffered = true; ResizeRedraw = true;
            BackColor = SnapUi.Background;
            TabStop = false;
        }
        public void Set(Bitmap b, string message)
        {
            if(bitmap!=b)trace.Cancel();
            bitmap = b; Message = message; Fit();
            if(b!=null)trace.Expect();
        }
        float Ratio { get { return bitmap == null ? 1f : Math.Min((Width - 12f) / bitmap.Width, (Height - 12f) / bitmap.Height); } }
        protected float ScaleFactor {get{return zoom;}}
        protected PointF ImageOrigin {
            get {
                float x=(Width-bitmap.Width*zoom)/2f+panX,y=(Height-bitmap.Height*zoom)/2f+panY;
                return zoom<1f?new PointF(x,y):new PointF((float)Math.Round(x),(float)Math.Round(y));
            }
        }
        public void Fit()
        {
            panX = panY = 0; zoom = Math.Min(1f, Ratio); UpdateView();
        }
        public string Percentage { get { return String.Format("{0:0.#}%", zoom * 100f); } }
        public void Zoom(float factor) { Zoom(factor,new Point(Width/2,Height/2)); }
        public void Zoom(float factor, Point center)
        {
            if (bitmap == null || alpha) return;
            float next = factor == 0 ? 1f : Math.Max(Math.Min(.04f, Ratio), Math.Min(8f, zoom * factor));
            float fx = center.X - Width / 2f, fy = center.Y - Height / 2f;
            panX = fx + (panX - fx) * next / zoom;
            panY = fy + (panY - fy) * next / zoom;
            zoom = next; UpdateView();
        }
        void UpdateView()
        {
            if (bitmap != null)
            {
                float mx = Math.Max(0f, (bitmap.Width * zoom - Width) / 2f);
                float my = Math.Max(0f, (bitmap.Height * zoom - Height) / 2f);
                panX = Math.Max(-mx, Math.Min(mx, panX)); panY = Math.Max(-my, Math.Min(my, panY));
                Cursor = mx > 0 || my > 0 ? Cursors.Hand : Cursors.Default;
            }
            Invalidate(); if (ZoomChanged != null) ZoomChanged();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && !alpha) { Focus(); Capture = true; last = e.Location; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left && !alpha)
            {
                panX += e.X - last.X; panY += e.Y - last.Y; last = e.Location; UpdateView();
            }
        }
        protected override void OnMouseUp(MouseEventArgs e) { Capture = false; base.OnMouseUp(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { Zoom(e.Delta > 0 ? 1.25f : .8f, e.Location); }
        protected override void OnDoubleClick(EventArgs e)
        {
            if (zoom == 1) Fit(); else Zoom(0, PointToClient(Cursor.Position));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            long start=PreviewTrace.Now;
            try {
                PaintContent(e.Graphics);
                if(bitmap!=null)trace.Painted(start,Width,Height);
            }catch{trace.Failed(start);throw;}
        }
        void PaintContent(Graphics g)
        {
            if (alpha)
            {
                int size = u.P(10);
                g.Clear(SnapUi.Surface);
                using (var b = new SolidBrush(SnapUi.Line))
                    for (int y = 0; y < Height; y += size) for (int x = (y / size % 2) * size; x < Width; x += 2 * size)
                        g.FillRectangle(b,x,y,size,size);
            }
            if (bitmap == null) { u.Text(g, Message, u.Normal, SnapUi.Muted, ClientRectangle, ContentAlignment.MiddleCenter); return; }
            var origin=ImageOrigin;
            float x0=origin.X,y0=origin.Y;
            if (zoom >= 1f)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
            }
            else g.InterpolationMode = alpha ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
            float sx = Math.Max(0, (float)Math.Floor(-x0 / zoom)), sy = Math.Max(0, (float)Math.Floor(-y0 / zoom));
            float sw = Math.Min(bitmap.Width, (float)Math.Ceiling((Width - x0) / zoom)) - sx;
            float sh = Math.Min(bitmap.Height, (float)Math.Ceiling((Height - y0) / zoom)) - sy;
            g.DrawImage(bitmap, new RectangleF(x0 + sx * zoom, y0 + sy * zoom, sw * zoom, sh * zoom),
                new RectangleF(sx,sy,sw,sh), GraphicsUnit.Pixel);
        }
    }

    internal sealed partial class HistoryForm : SnapForm
    {
        sealed class Record : IDisposable
        {
            public string File, Group;
            public DateTime Time;
            public Bitmap Image, Thumb;
            public Size Size;
            public bool Failed;
            FileStream source;
            public void Load(bool full, int width, int height)
            {
                string module=full?"历史预览":"历史缩略图";
                string step="读取图片";
                if(full)AppLog.Stage(module,"开始加载",-1,0,0);
                long start=PreviewTrace.Now;
                try
                {
                    source = new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    step="解码图片";
                    Image = new Bitmap(source);
                    Size = Image.Size;
                    if(full || PreviewTrace.Now-start>=150)
                        AppLog.Stage(module,"加载成功",PreviewTrace.Now-start,Size.Width,Size.Height);
                    step="生成缩略图";start=PreviewTrace.Now;
                    Thumb = new Bitmap(width, height);
                    using (var g = Graphics.FromImage(Thumb))
                    {
                        g.Clear(Color.Transparent);
                        float scale = Math.Min((float)width / Image.Width, (float)height / Image.Height);
                        float w = Math.Max(1, Image.Width * scale), h = Math.Max(1,Image.Height * scale);
                        g.DrawImage(Image, (width-w)/2, (height-h)/2, w,h);
                    }
                    if(full || PreviewTrace.Now-start>=150)
                        AppLog.Stage(module,"缩略图生成成功",PreviewTrace.Now-start,width,height);
                    if (!full) CloseImage();
                }
                catch(Exception ex) {
                    Dispose(); Failed = true;
                    AppLog.Stage(module,step+"失败",PreviewTrace.Now-start,Size.Width,Size.Height);
                    AppLog.Fault(module+" · "+step,ex);
                }
            }
            public void CloseImage()
            {
                if (Image != null) { Image.Dispose(); Image = null; }
                if (source != null) { source.Dispose(); source = null; }
            }
            public void Dispose()
            {
                CloseImage(); if (Thumb != null) { Thumb.Dispose(); Thumb = null; }
            }
        }

        HistoryStore store;
        readonly bool managing;
        readonly Func<Bitmap, bool> copy;
        readonly SnapUi u = new SnapUi(918,624);
        readonly SnapPreview preview;
        readonly RecordList list;
        readonly SnapButton clear, copyButton, remove, save, minus, plus, fit, allButton, batch;
        readonly SnapButton edit, ocr, pin, pinBatch, collage, rename;
        internal Func<bool> DirectOcr;
        internal Action<CollageForm> PrepareCollage;
        System.Threading.CancellationTokenSource recognizing;
        public event Action<Bitmap> EditRequested;
        internal string EditPath {get;private set;}
        internal bool IsCollage {get;private set;}
        internal bool SavedDirectly {get;private set;}
        public event Action<string[]> PinsRequested;
        bool pinsEnabled;
        internal bool PinsEnabled {
            get { return pinsEnabled; }
            set {
                pinsEnabled=value;
                pinBatch.Visible=pin.Visible=value;
                collage.Bounds=u.R(18,565,value?116:258,39);
                UpdateBatch();
            }
        }
        string savedMessage;
        readonly Timer pump = new Timer { Interval = 46 };
        readonly object guard = new object();
        Record pending;
        bool stopped;
        volatile bool loading;
        bool loadWarning;
        long loadStart;
        Record Selected { get { return list.Selection; } }
        public HistoryForm(HistoryStore store, Func<Bitmap, bool> copy, bool managing=false)
        {
            this.store = store; this.copy = copy;this.managing=managing;
            Text = "历史截图 · 一得截图工具";
            AutoScaleMode = AutoScaleMode.None;
            BackColor = SnapUi.Background;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            ClientSize = new Size(u.P(918), u.P(624)); DoubleBuffered = true;
            list = new RecordList(u) { Bounds = u.R(18,132,258,378), AccessibleName = "历史截图列表，单击组名展开或收起，右键更改设置" };
            if(!managing){
                u.Button(this,"新建历史组","plus","normal",u.R(18,61,127,36),delegate{Rules(true,null);});
                u.Button(this,"分组与命名","folder","normal",u.R(153,61,123,36),delegate{Rules(false,null);});
                list.Configure+=delegate(string name){Rules(false,name);};
            }else list.Bounds=u.R(18,99,258,411);
            list.Changed += OnSelection;
            list.ChecksChanged += UpdateBatch;
            list.DoubleClick += delegate { Copy(); };
            Controls.Add(list);
            preview = new SnapPreview(u,false) { Bounds = u.R(302,81,585,413), AccessibleName = "预览，滚动缩放，拖动查看" };
            preview.ZoomChanged += delegate { Invalidate(); };
            Controls.Add(preview);
            clear = u.Button(this, "清空历史", "remove", "danger", u.R(165,20,106,36), delegate { Delete(true); });
            allButton = u.Button(this, "全选", "", "normal", u.R(18,519,83,39), list.ToggleAll);
            batch = u.Button(this, "批量保存", "save", "normal", u.R(109,519,167,39), BatchSave);
            collage = u.Button(this, "拼图", "", "primary", u.R(18,565,116,39), Collage);
            pinBatch = u.Button(this, "批量钉图", "pin", "normal", u.R(142,565,134,39), delegate { Pin(true); });
            minus = u.Button(this, "", "minus", "flat", u.R(689,20,34,34), delegate { preview.Zoom(.8f); });
            minus.AccessibleName = "缩小";
            plus = u.Button(this, "", "plus", "flat", u.R(782,20,34,34), delegate { preview.Zoom(1.25f); });
            plus.AccessibleName = "放大";
            fit = u.Button(this, "适应", "fit", "normal", u.R(824,20,73,34), preview.Fit);
            remove = u.Button(this, "删除", "remove", "danger", u.R(300,516,managing?79:70,38), delegate { Delete(false); });
            edit = u.Button(this, "编辑", "edit", "normal", u.R(379,516,70,38), Edit);
            ocr = u.Button(this, "文字识别", "", "normal", u.R(458,516,78,38), RecognizeSelected);
            pin = u.Button(this, "钉图", "pin", "normal", u.R(managing?477:545,516,managing?80:70,38), delegate { Pin(false); });
            rename = u.Button(this, "改名", "", "normal", u.R(624,516,55,38), RenameSelected);
            rename.AccessibleName="重命名当前图片 F2";
            save = u.Button(this, "另存为", "save", "normal", u.R(688,516,85,38), Save);
            copyButton = u.Button(this, "复制图片", "copy", "primary", u.R(782,516,105,38), Copy);
            minus.BackColor=plus.BackColor=fit.BackColor=SnapUi.Surface;
            ocr.BackColor = rename.BackColor = edit.BackColor = pin.BackColor = remove.BackColor = save.BackColor = copyButton.BackColor = SnapUi.Surface;
            PinsEnabled=false;
            if(managing){
                Text="手动清理历史截图";
                ocr.Visible=rename.Visible=edit.Visible=save.Visible=collage.Visible=copyButton.Visible=false;
                batch.Visible=false;
                u.Button(this,"删除勾选","","normal",u.R(109,519,167,39),delegate{if(list.Checked.Count>0)Delete(true);});
                u.Button(this,"返回，继续保存","","primary",u.R(18,565,258,39),delegate{Close();});
            }
            pump.Tick += delegate { Pump(); };
            Reload(0);
        }
        void Rules(bool create,string group)
        {
            try{
                if(Modal){
                    using(var options=new HistoryRules(store,create,group))
                        {options.ShowDialog(this);if(options.Updated)Reload(0);}
                }else OpenRules(create,group);
            }catch(Exception ex){Problem(ex);}
        }
        void Reload(int index)
        {
            if(recognizing!=null)recognizing.Cancel();
            preview.Set(null,"");
            long from=PreviewTrace.Now;
            string[] files;
            try{files=store.List();}
            catch(Exception ex){
                AppLog.Fault("读取历史列表",ex);
                preview.Set(null,"无法读取历史目录。请检查目录权限和历史索引。");
                ocr.Enabled=list.Enabled=rename.Enabled=clear.Enabled=remove.Enabled=edit.Enabled=save.Enabled=copyButton.Enabled=pin.Enabled=allButton.Enabled=batch.Enabled=false;
                return;
            }
            list.Enabled=true;
            AppLog.Stage("历史预览",files.Length==0?"历史为空":"列表已就绪",PreviewTrace.Now-from,0,0);
            var records = new List<Record>();
            foreach(string file in files)records.Add(new Record{File=file,Time=store.Timestamp(file),Group=store.GroupOf(file)});
            list.Reset(records,index,store);
            UpdateBatch();
            OnSelection();
        }
        void UpdateBatch()
        {
            savedMessage = null;
            int count = list.Checked.Count;
            clear.Text=count>0?"删除勾选":"清空历史";
            allButton.Enabled = list.Items.Count>0;
            allButton.Text = count>0 && count==list.Items.Count ? "取消全选" : "全选";
            batch.Text = count>0 ? "批量保存  "+count+" 张" : "批量保存";
            batch.Enabled = count>0;
            pinBatch.Enabled = count>0;
            collage.Enabled = count>=2;
            collage.Text = count>=2 ? "拼图  "+count+" 张" : "拼图";
            Invalidate();
        }
        void Edit()
        {
            Record selected = Selected;
            if (selected == null || selected.Image == null || EditRequested == null) return;
            try { EditPath=selected.File; OpenEditor(new Bitmap(selected.Image)); }
            catch (Exception ex) { Problem(ex); }
        }
        async void RecognizeSelected()
        {
            var selected=Selected;
            if(managing || recognizing!=null || selected==null || selected.Image==null)return;
            try{
                // A modeless history window can refresh even during a modal
                // proofreading dialog. Keep an independent copy until finished.
                using(var image=new Bitmap(selected.Image)){
                    if(DirectOcr==null || !DirectOcr()){
                        using(var dialog=new OcrForm(image){TopMost=TopMost})dialog.ShowDialog(this);
                        return;
                    }
                    var cancel=recognizing=new System.Threading.CancellationTokenSource();
                    ocr.Text="识别中…";ocr.Enabled=false;
                    try{
                        var value=await Task.Run(delegate{return OcrWorker.Recognize(image,cancel.Token);});
                        if(stopped || cancel.IsCancellationRequested || selected!=Selected)return;
                        if(string.IsNullOrWhiteSpace(value)){
                            savedMessage="没有识别到文字，剪贴板未更改";Invalidate();return;
                        }
                        OcrClipboard.Copy(value,8,50);
                        CopyNotice.Display(Screen.FromControl(this).WorkingArea);
                    }
                    finally{
                        recognizing=null;cancel.Dispose();
                        if(!stopped){
                            ocr.Text="文字识别";
                            ocr.Enabled=list.Enabled && Selected!=null && Selected.Image!=null;
                        }
                    }
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex){if(!stopped)Problem(ex);}
        }
        void OpenEditor(Bitmap image)
        {
            try {
                if (EditRequested == null) return;
                EditRequested(image);
                image = null;
                DialogResult = DialogResult.OK;
                Close();
            }
            finally { if (image != null) image.Dispose(); }
        }
        void Collage()
        {
            if (list.Order.Count < 2 || EditRequested == null) return;
            try {
                using (var dialog = new CollageForm(list.Order.ToArray()) { Icon=Icon, TopMost=TopMost }) {
                    if(PrepareCollage!=null)PrepareCollage(dialog);
                    if (dialog.ShowDialog(this) == DialogResult.OK) {
                        EditPath=null;IsCollage=true;
                        SavedDirectly=dialog.SavedDirectly;
                        OpenEditor(dialog.TakeResult());
                    }
                }
            }
            catch (Exception ex) { Problem(ex); }
        }
        void Pin(bool many)
        {
            if (!PinsEnabled || PinsRequested == null || Selected == null) return;
            string[] files = many ? list.Order.ToArray() : new string[]{ Selected.File };
            if (files.Length == 0) return;
            try {
                PinsRequested(files);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { Problem(ex); }
        }
        void Problem(Exception ex)
        {
            AppLog.Fault("历史图片处理",ex);
            SnapPrompt.Show(this,ex.Message,"无法处理图片",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        void BatchSave()
        {
            var files = new List<BatchFile>();
            foreach (string path in list.Order) files.Add(new BatchFile { Source=path });
            if (files.Count==0 || managing) return;
            using (var dialog = new BatchSaveForm(files))
            {
                dialog.ShowDialog(this);
                int saved = 0;
                foreach (string path in dialog.Saved)
                    if (list.Uncheck(path)) saved++;
                if (saved>0)
                {
                    UpdateBatch();
                    savedMessage = "已保存 "+saved+" 张图片";
                    list.Invalidate(); Invalidate();
                }
            }
        }
        void OnSelection()
        {
            if(recognizing!=null)recognizing.Cancel();
            Record selected = Selected;
            foreach (var item in list.Items) if (item != selected) item.CloseImage();
            bool any = selected != null, open = any && selected.Image != null;
            rename.Enabled = clear.Enabled = remove.Enabled = any;
            ocr.Enabled=open && recognizing==null;
            edit.Enabled = pin.Enabled = copyButton.Enabled = save.Enabled = minus.Enabled = plus.Enabled = fit.Enabled = open;
            preview.Set(open ? selected.Image : null, !any ? "完成截图后，可在这里预览和复制。" :
                selected.Failed ? "图片已损坏或无法打开" : "正在打开…");
            Invalidate(); pump.Start();
        }
        // Only one decoder runs at a time. Keep only the selected full-size image and the tiny previews.
        void Pump()
        {
            if(stopped)return;
            if(loading){
                // A stuck decoder can leave a responsive UI on "正在打开…".
                long elapsed=PreviewTrace.Now-loadStart;
                if(elapsed>=5000 && !loadWarning && Visible && Enabled && WindowState!=FormWindowState.Minimized){
                    loadWarning=true;
                    AppLog.Stage("历史预览","等待后台加载",elapsed,0,0);
                    AppLog.Fault("历史预览 · 后台加载已超过 5 秒",null);
                }
                return;
            }
            Record loaded;
            lock (guard) { loaded = pending; pending = null; }
            if (loaded != null)
            {
                if(loadWarning)AppLog.Stage("历史预览","后台任务已返回",PreviewTrace.Now-loadStart,loaded.Size.Width,loaded.Size.Height);
                int idx = list.Items.FindIndex(delegate(Record r) { return r.File == loaded.File; });
                if (idx < 0) loaded.Dispose();
                else
                {
                    bool current = idx == list.Index;
                    list.Items[idx].Dispose();
                    if (!current) loaded.CloseImage();
                    list.Items[idx] = loaded;
                    if (current) OnSelection();
                    list.Invalidate();
                }
            }
            if (Selected == null) return;
            bool full = !Selected.Failed && Selected.Image == null;
            Record target = full ? Selected : list.Next();
            if (target == null) return;
            var work = new Record { File = target.File, Time = target.Time,Group=target.Group };
            loadStart=PreviewTrace.Now;loadWarning=false;loading = true;
            Task.Run(delegate {
                work.Load(full, u.P(64), u.P(48));
                lock (guard) { if (stopped) work.Dispose(); else pending = work; loading = false; }
            });
        }
        void Copy()
        {
            if (copy != null && Selected != null && Selected.Image != null && copy(Selected.Image)) { DialogResult = DialogResult.OK; Close(); }
        }
        void Delete(bool all)
        {
            if (Selected == null) return;
            bool checkedOnly=all&&list.Checked.Count>0;
            var targets = new List<string>();
            foreach (Record r in list.Items) if (checkedOnly?list.Checked.Contains(r.File):all || r == Selected) targets.Add(r.File);
            string prompt=checkedOnly?"确定永久删除勾选的 "+list.Checked.Count+" 张截图及其可编辑标注吗？":
                all?"确定永久删除所有组的 "+list.Items.Count+" 张历史截图及其可编辑标注吗？":"确定永久删除这张历史截图及其可编辑标注吗？";
            if(SnapPrompt.Show(this,prompt,checkedOnly?"删除勾选":all?"清空历史":"删除截图", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try
            {
                store.Delete(targets);
            }
            catch (Exception ex) { AppLog.Fault("删除历史图片",ex);SnapPrompt.Show(this,ex.Message,"删除失败",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            Reload(list.Index);
        }
        void Save()
        {
            var current = Selected;
            if (managing || current == null || current.Image == null) return;
            string ext = Path.GetExtension(current.File);
            using (var dialog = new SaveFileDialog { Filter = ext == ".png" ? "PNG 图片|*.png" : "JPEG 图片|*.jpg", DefaultExt = ext.TrimStart('.'), AddExtension = true,
                RestoreDirectory = true, FileName = HistoryStore.ExportName(current.File) + ext })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (!String.Equals(Path.GetExtension(dialog.FileName), ext, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("请使用原始文件扩展名 " + ext + " 保存。");
                    if (list.Items.Exists(delegate(Record r) { return String.Equals(r.File,dialog.FileName,StringComparison.OrdinalIgnoreCase); }))
                        throw new IOException("请另选文件，以免覆盖历史记录。");
                    File.Copy(current.File, dialog.FileName, true);
                }
                catch (Exception ex) { AppLog.Fault("保存历史图片",ex);SnapPrompt.Show(this,ex.Message,"保存失败",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys data)
        {
            if (data == Keys.Escape) { Close(); return true; }
            if (data == Keys.F2) { RenameSelected(); return true; }
            if (data == (Keys.Control | Keys.C)) { Copy(); return true; }
            if (data == (Keys.Control | Keys.E)) { Edit(); return true; }
            if (data == (Keys.Control | Keys.A)) { list.ToggleAll(); return true; }
            if (data == Keys.Space && list.ContainsFocus) { list.Toggle(list.Index); return true; }
            if (data == (Keys.Control | Keys.S)) { if(list.Checked.Count>0)BatchSave();else Save(); return true; }
            if (data == Keys.Delete) { Delete(list.Checked.Count>0); return true; }
            if (data == Keys.Up || data == Keys.Down) { list.SelectIndex(list.Index + (data == Keys.Up ? -1 : 1)); return true; }
            if (data == Keys.Enter && !(ActiveControl is Button)) { Copy(); return true; }
            return base.ProcessCmdKey(ref msg, data);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            u.Text(g,"历史截图",u.Title,SnapUi.Ink,u.R(23,14,99,44));
            u.Box(g,u.R(119,25,37,23),8,SnapUi.Mint,Color.Empty);
            u.Text(g,list.Items.Count.ToString(),u.Small,SnapUi.Dark,u.R(119,25,37,23),ContentAlignment.MiddleCenter);
            if(list.Enabled)u.Text(g,managing?"勾选多张或整组后删除":"保存到   "+store.ActiveName,u.Small,SnapUi.Dark,
                u.R(22,managing?61:100,252,29));
            int split=u.P(287);
            using(var panel=new SolidBrush(SnapUi.Surface))g.FillRectangle(panel,split,0,ClientSize.Width-split,ClientSize.Height);
            using(var edge=new Pen(SnapUi.Line))g.DrawLine(edge,split,0,split,ClientSize.Height);
            u.Box(g,Rectangle.Inflate(preview.Bounds,u.P(5),u.P(5)),10,preview.BackColor,SnapUi.Line);
            var item = Selected;
            if (item != null && item.Image != null)
            {
                u.Text(g,HistoryStore.ExportName(item.File)+Path.GetExtension(item.File),u.Strong,SnapUi.Ink,u.R(300,9,378,25));
                u.Text(g,item.Time.ToString("yyyy-MM-dd   HH:mm:ss")+"       "+item.Size.Width+" × "+item.Size.Height+" px",u.Small,SnapUi.Muted,u.R(300,33,380,25));
                u.Text(g,preview.Percentage,u.Small,SnapUi.Ink,u.R(722,20,61,34),ContentAlignment.MiddleCenter);
            }
            string help = list.Checked.Count<2 ?
                "勾选 2 张以上可拼图。重新编辑会保留新标注，打码与遮挡贴画已永久合并。" :
                "已按勾选顺序选中 "+list.Checked.Count+" 张。拼图时可以再次调整顺序。";
            if(managing)help="删除前请确认所选图片。删除后点击左下角返回，继续保存新截图。";
            else if(list.Checked.Count==0)help="点组名展开或收起，点「···」设为保存组。勾选多张可拼图或批量保存。";
            if(item!=null) {
                u.Glyph(g,"info",SnapUi.Symbol,u.P(310),u.P(577),17);
                u.Text(g,savedMessage ?? help,u.Mid,savedMessage==null?SnapUi.Muted:SnapUi.Dark,u.R(325,559,565,36));
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (guard) { stopped = true; if (pending != null) pending.Dispose(); pending = null; }
                if(recognizing!=null)recognizing.Cancel();
                pump.Dispose(); foreach (var record in list.Items) record.Dispose();
            }
            base.Dispose(disposing); if (disposing) u.Dispose();
        }
        sealed class RecordList : Control
        {
            sealed class Section
            {
                public string Name;
                public int Top;
                public readonly List<int> Members=new List<int>();
            }
            readonly SnapUi u;
            readonly VScrollBar scroll=new VScrollBar();
            readonly List<Section> sections=new List<Section>();
            readonly HashSet<string> expanded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly List<int> top=new List<int>();
            readonly SnapHover hover;
            Point pointer=new Point(-1,-1);
            int hotTop=-1;
            bool overMore;
            string destination;
            public List<Record> Items=new List<Record>();
            public int Index=-1;
            public readonly HashSet<string> Checked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Order=new List<string>();
            public event Action ChecksChanged;
            public event Action<string> Configure;
            bool checkClick;
            public event Action Changed;
            public Record Selection {get{return Index<0?null:Items[Index];}}
            int Row {get{return u.P(74);}}
            int Header {get{return u.P(41);}}
            int Offset {get{return scroll.Value;}}
            int RightEdge {get{return Width-(scroll.Enabled?scroll.Width+u.P(3):0);}}
            public RecordList(SnapUi ui)
            {
                u=ui;DoubleBuffered=true;TabStop=true;BackColor=SnapUi.Background;
                hover=new SnapHover(this,false);
                scroll.Dock=DockStyle.Right;
                scroll.ValueChanged+=delegate{DropInvisible();UpdateHover();Invalidate();};
                Controls.Add(scroll);
            }
            public void Reset(List<Record> items,int chosen,HistoryStore store)
            {
                foreach(var old in Items)old.Dispose();
                Items=items;Index=-1;destination=store.ActiveName;
                Checked.IntersectWith(items.ConvertAll(r=>r.File));
                Order.RemoveAll(f=>!Checked.Contains(f));
                var byName=new Dictionary<string,Section>(StringComparer.OrdinalIgnoreCase);
                sections.Clear();top.Clear();
                AddGroup(byName,destination);
                for(int i=0;i<items.Count;i++){
                    AddGroup(byName,items[i].Group).Members.Add(i);
                    top.Add(-1);
                }
                foreach(string g in store.CustomGroups())AddGroup(byName,g);
                expanded.IntersectWith(byName.Keys);expanded.Add(destination);
                if(items.Count>0){
                    int current=Math.Min(items.Count-1,Math.Max(0,chosen));
                    if(chosen==0&&sections[0].Members.Count>0)current=sections[0].Members[0];
                    Index=current;expanded.Add(items[current].Group);
                }
                scroll.Value=0;Arrange();
                if(Index>=0)EnsureVisible(Index);
                Invalidate();
            }
            Section AddGroup(Dictionary<string,Section> map,string name)
            {
                Section group;
                if(!map.TryGetValue(name,out group)){
                    group=new Section{Name=name};map.Add(name,group);sections.Add(group);
                }
                return group;
            }
            void Arrange()
            {
                int y=0;
                foreach(var group in sections){
                    group.Top=y;y+=Header;
                    bool show=expanded.Contains(group.Name);
                    foreach(int index in group.Members){
                        top[index]=show?y:-1;
                        if(show)y+=Row;
                    }
                }
                scroll.LargeChange=Math.Max(1,Height);scroll.SmallChange=Header;
                scroll.Maximum=Math.Max(Height,y)-1;
                scroll.Enabled=scroll.Visible=y>Height;
                scroll.Value=Math.Min(scroll.Value,Math.Max(0,y-Height));
                DropInvisible();UpdateHover();Invalidate();
            }
            // A thousand captures must not leave a thousand high-DPI bitmaps alive.
            void DropInvisible()
            {
                for(int i=0;i<Items.Count;i++){
                    if(i==Index||Items[i].Thumb==null)continue;
                    if(top[i]<0||top[i]+Row*3<Offset||top[i]>Offset+Height+Row*2)Items[i].Dispose();
                }
            }
            public void Toggle(int index)
            {
                if(index<0||index>=Items.Count)return;
                string key=Items[index].File;
                if(!Uncheck(key)){Checked.Add(key);Order.Add(key);}
                Invalidate();if(ChecksChanged!=null)ChecksChanged();
            }
            bool IsChecked(int index){return Checked.Contains(Items[index].File);}
            void ToggleGroup(Section section)
            {
                bool remove=section.Members.TrueForAll(IsChecked);
                foreach(int i in section.Members){
                    string key=Items[i].File;
                    if(remove)Uncheck(key);else if(Checked.Add(key))Order.Add(key);
                }
                Invalidate();if(ChecksChanged!=null)ChecksChanged();
            }
            public bool Uncheck(string file)
            {
                if(!Checked.Remove(file))return false;
                Order.Remove(file);return true;
            }
            public void ToggleAll()
            {
                bool clear=Checked.Count==Items.Count;
                Checked.Clear();Order.Clear();
                if(!clear)foreach(var entry in Items){Checked.Add(entry.File);Order.Add(entry.File);}
                Invalidate();if(ChecksChanged!=null)ChecksChanged();
            }
            protected override void OnDoubleClick(EventArgs e){if(!checkClick)base.OnDoubleClick(e);}
            void EnsureVisible(int index)
            {
                if(top[index]<0){expanded.Add(Items[index].Group);Arrange();}
                int y=top[index];
                if(y<Offset)scroll.Value=Math.Max(0,y-Header);
                else if(y+Row>Offset+Height)scroll.Value=Math.Min(y+Row-Height,scroll.Maximum-Height+1);
            }
            public void SelectIndex(int index)
            {
                if(Items.Count==0)return;
                Index=Math.Min(Items.Count-1,Math.Max(0,index));EnsureVisible(Index);
                Invalidate();if(Changed!=null)Changed();
            }
            public Record Next()
            {
                for(int i=0;i<Items.Count;i++)
                    if(top[i]>=0&&top[i]+Row>Offset&&top[i]<Offset+Height&&!Items[i].Failed&&Items[i].Thumb==null)return Items[i];
                return null;
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);Focus();checkClick=true;
                int y=e.Y+Offset;
                foreach(var group in sections){
                    if(y<group.Top||y>=group.Top+Header)continue;
                    if(e.Clicks>1)return;
                    if((e.Button==MouseButtons.Right||e.X>=RightEdge-u.P(32))&&Configure!=null)Configure(group.Name);
                    else if(e.Button==MouseButtons.Left){
                        if(e.X<u.P(33)&&group.Members.Count>0)ToggleGroup(group);
                        else if(group.Members.Count==0){if(Configure!=null)Configure(group.Name);}
                        else{
                            if(!expanded.Remove(group.Name))expanded.Add(group.Name);
                            Arrange();
                        }
                    }
                    return;
                }
                if(e.Button!=MouseButtons.Left)return;
                for(int i=0;i<Items.Count;i++){
                    if(top[i]<0||y<top[i]||y>=top[i]+Row)continue;
                    checkClick=e.X<u.P(35)||(ModifierKeys&Keys.Control)!=0;
                    if(checkClick&&e.Clicks==1)Toggle(i);
                    SelectIndex(i);return;
                }
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if(!scroll.Enabled)return;
                scroll.Value=Math.Max(0,Math.Min(scroll.Maximum-scroll.LargeChange+1,scroll.Value-Math.Sign(e.Delta)*Row));
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                pointer=e.Location;
                UpdateHover();
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                pointer=new Point(-1,-1);
                UpdateHover();
            }
            void UpdateHover()
            {
                // Rows have a fixed pitch inside each group. Avoid visiting every thumbnail on mouse move.
                int next=-1, y=pointer.Y+Offset;
                bool more=false;
                if(ClientRectangle.Contains(pointer) && pointer.X<RightEdge){
                    foreach(var group in sections){
                        if(y<group.Top)break;
                        if(y<group.Top+Header){
                            next=group.Top;
                            more=pointer.X>=RightEdge-u.P(32) && Configure!=null;
                            break;
                        }
                        int first=group.Top+Header;
                        if(expanded.Contains(group.Name) && y<first+group.Members.Count*Row){
                            next=first+(y-first)/Row*Row;
                            break;
                        }
                    }
                }
                if(hotTop==next && overMore==more)return;
                hotTop=next;overMore=more;
                Cursor=next>=0?Cursors.Hand:Cursors.Default;
                hover.Set(next>=0);
                Invalidate();
            }
            void Box(Graphics g,int y,bool tick,string text,int logicalWidth=18)
            {
                var box=u.R(logicalWidth>18?3:9,0,logicalWidth,18);box.Y=y;
                u.Box(g,box,5,tick?SnapUi.Primary:SnapUi.Surface,tick?SnapUi.Primary:SnapUi.Muted);
                if(tick)u.Text(g,text,u.Small,Color.White,box,ContentAlignment.MiddleCenter);
            }
            void PaintHeader(Graphics g,Section group,int y)
            {
                bool active=String.Equals(group.Name,destination,StringComparison.OrdinalIgnoreCase);
                bool hot=group.Top==hotTop;
                if(hot)u.Box(g,new Rectangle(0,y+u.P(2),RightEdge,Header-u.P(4)),8,
                    SnapUi.Mix(BackColor,SnapUi.Mint,hover.Value),Color.Empty);
                int total=group.Members.Count;
                int checkedCount=0;
                foreach(int i in group.Members)if(IsChecked(i))checkedCount++;
                if(total>0)Box(g,y+u.P(10),checkedCount>0,checkedCount==total?"✓":"−");
                using(var pen=new Pen(hot?SnapUi.Symbol:SnapUi.Muted,Math.Max(1.4f,1.6f*u.Scale))
                    {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                    int cx=u.P(42),cy=y+Header/2,d=u.P(4),r=u.P(2);
                    g.DrawLines(pen,expanded.Contains(group.Name)?
                        new[]{new Point(cx-d,cy-r),new Point(cx,cy+r),new Point(cx+d,cy-r)}:
                        new[]{new Point(cx-r,cy-d),new Point(cx+r,cy),new Point(cx-r,cy+d)});
                }
                int room=RightEdge-u.P(116);
                u.Text(g,group.Name,u.Strong,active||hot?SnapUi.Dark:SnapUi.Ink,new Rectangle(u.P(53),y,room,Header));
                u.Text(g,total.ToString(),u.Small,SnapUi.Muted,new Rectangle(RightEdge-u.P(65),y,u.P(34),Header),ContentAlignment.MiddleCenter);
                if(Configure!=null){
                    var more=new Rectangle(RightEdge-u.P(31),y+u.P(6),u.P(29),Header-u.P(12));
                    if(hot && overMore)u.Box(g,more,7,SnapUi.Surface,SnapUi.Line);
                    u.Text(g,"···",u.Strong,hot?SnapUi.Symbol:SnapUi.Muted,more,ContentAlignment.MiddleCenter);
                }
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                foreach(var group in sections){
                    int y=group.Top-Offset;
                    if(y<Height&&y+Header>0)PaintHeader(g,group,y);
                }
                if(Items.Count==0&&sections.Count==1)u.Text(g,"暂无历史截图",u.Normal,SnapUi.Muted,u.R(0,55,242,60),ContentAlignment.MiddleCenter);
                for(int i=0;i<Items.Count;i++){
                    int y=top[i]-Offset;
                    if(top[i]<0||y>=Height||y+Row<=0)continue;
                    Record r=Items[i];bool active=i==Index;
                    bool hot=top[i]==hotTop;
                    Color fill=active?SnapUi.Mint:SnapUi.Surface;
                    if(hot)fill=SnapUi.Mix(fill,active?AppTheme.Pick(Color.FromArgb(205,228,255),Color.FromArgb(39,76,115)):SnapUi.Hover,hover.Value);
                    u.Box(g,new Rectangle(0,y,RightEdge,Row-u.P(8)),9,fill,
                        active?SnapUi.Accent:hot?SnapUi.Mix(SnapUi.Line,SnapUi.Accent,.55f*hover.Value):SnapUi.Line);
                    if(active)u.Box(g,new Rectangle(0,y+u.P(18),u.P(4),u.P(30)),2,SnapUi.Primary,Color.Empty);
                    bool tick=Checked.Contains(r.File);
                    int order=tick?Order.IndexOf(r.File)+1:0;
                    Box(g,y+u.P(24),tick,order.ToString(),order>=100?31:18);
                    if(r.Thumb!=null)g.DrawImageUnscaled(r.Thumb,u.P(35),y+u.P(9));
                    else u.Glyph(g,"snap",SnapUi.Muted,u.P(67),y+u.P(33),22);
                    u.Text(g,HistoryStore.ExportName(r.File),active?u.Strong:u.Mid,active||hot?SnapUi.Dark:SnapUi.Ink,
                        new Rectangle(u.P(107),y+u.P(9),RightEdge-u.P(112),u.P(24)));
                    string detail=r.Failed?"无法读取":r.Time.ToString("HH:mm:ss");
                    u.Text(g,detail,u.Small,SnapUi.Muted,new Rectangle(u.P(107),y+u.P(34),RightEdge-u.P(112),u.P(21)));
                }
            }
        }
    }
}
