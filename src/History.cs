using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace DefuSnap
{
    internal sealed class SnapPreview : Control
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
            BackColor = Color.FromArgb(230,236,240);
            TabStop = false;
        }
        public void Set(Bitmap b, string message)
        {
            if(bitmap!=b)trace.Cancel();
            bitmap = b; Message = message; Fit();
            if(b!=null)trace.Expect();
        }
        float Ratio { get { return bitmap == null ? 1f : Math.Min((Width - 12f) / bitmap.Width, (Height - 12f) / bitmap.Height); } }
        public void Fit()
        {
            panX = panY = 0; zoom = Math.Min(1f, Ratio); UpdateView();
        }
        public string Percentage { get { return String.Format("{0:0.#}%", zoom * 100f); } }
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
                g.Clear(Color.White);
                using (var b = new SolidBrush(Color.FromArgb(235,239,242)))
                    for (int y = 0; y < Height; y += size) for (int x = (y / size % 2) * size; x < Width; x += 2 * size)
                        g.FillRectangle(b,x,y,size,size);
            }
            if (bitmap == null) { u.Text(g, Message, u.Normal, SnapUi.Muted, ClientRectangle, ContentAlignment.MiddleCenter); return; }
            float w = bitmap.Width * zoom, h = bitmap.Height * zoom, x0 = (Width - w) / 2f + panX, y0 = (Height - h) / 2f + panY;
            if (zoom >= 1f)
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                x0 = (float)Math.Round(x0); y0 = (float)Math.Round(y0);
            }
            else g.InterpolationMode = alpha ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
            float sx = Math.Max(0, (float)Math.Floor(-x0 / zoom)), sy = Math.Max(0, (float)Math.Floor(-y0 / zoom));
            float sw = Math.Min(bitmap.Width, (float)Math.Ceiling((Width - x0) / zoom)) - sx;
            float sh = Math.Min(bitmap.Height, (float)Math.Ceiling((Height - y0) / zoom)) - sy;
            g.DrawImage(bitmap, new RectangleF(x0 + sx * zoom, y0 + sy * zoom, sw * zoom, sh * zoom),
                new RectangleF(sx,sy,sw,sh), GraphicsUnit.Pixel);
        }
    }

    internal sealed class HistoryForm : Form
    {
        sealed class Record : IDisposable
        {
            public string File;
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
                        g.Clear(Color.White);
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

        readonly HistoryStore store;
        readonly Func<Bitmap, bool> copy;
        readonly SnapUi u = new SnapUi(918,624);
        readonly SnapPreview preview;
        readonly RecordList list;
        readonly SnapButton clear, copyButton, remove, save, minus, plus, fit, allButton, batch;
        readonly SnapButton edit, pin, pinBatch, collage;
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
        public HistoryForm(HistoryStore store, Func<Bitmap, bool> copy)
        {
            this.store = store; this.copy = copy;
            Text = "历史截图 · 德芙截图工具";
            AutoScaleMode = AutoScaleMode.None;
            BackColor = SnapUi.Background;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            ClientSize = new Size(u.P(918), u.P(624)); DoubleBuffered = true;
            list = new RecordList(u) { Bounds = u.R(18,66,258,444), AccessibleName = "历史截图列表" };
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
            pinBatch = u.Button(this, "批量页面钉", "", "normal", u.R(142,565,134,39), delegate { Pin(true); });
            minus = u.Button(this, "", "minus", "normal", u.R(689,20,34,34), delegate { Zoom(.8f); });
            minus.AccessibleName = "缩小";
            plus = u.Button(this, "", "plus", "normal", u.R(782,20,34,34), delegate { Zoom(1.25f); });
            plus.AccessibleName = "放大";
            fit = u.Button(this, "适应", "fit", "normal", u.R(824,20,73,34), preview.Fit);
            remove = u.Button(this, "删除", "remove", "danger", u.R(300,516,84,38), delegate { Delete(false); });
            edit = u.Button(this, "编辑", "", "normal", u.R(394,516,86,38), Edit);
            pin = u.Button(this, "页面钉", "", "normal", u.R(490,516,92,38), delegate { Pin(false); });
            save = u.Button(this, "另存为", "save", "normal", u.R(644,516,106,38), Save);
            copyButton = u.Button(this, "复制图片", "copy", "primary", u.R(761,516,126,38), Copy);
            edit.BackColor = pin.BackColor = remove.BackColor = save.BackColor = copyButton.BackColor = Color.White;
            PinsEnabled = false;
            pump.Tick += delegate { Pump(); };
            Reload(0);
        }
        void Zoom(float factor) { preview.Zoom(factor,new Point(preview.Width/2, preview.Height/2)); }
        void Reload(int index)
        {
            preview.Set(null,"");
            long from=PreviewTrace.Now;
            string[] files = store.List();
            AppLog.Stage("历史预览",files.Length==0?"历史为空":"列表已就绪",PreviewTrace.Now-from,0,0);
            var records = new List<Record>();
            foreach (string file in files) records.Add(new Record { File = file, Time = HistoryStore.Date(file) });
            list.Reset(records, index);
            UpdateBatch();
            OnSelection();
        }
        void UpdateBatch()
        {
            savedMessage = null;
            int count = list.Checked.Count;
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
            MessageBox.Show(this,ex.Message,"无法处理图片",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        void BatchSave()
        {
            var files = new List<BatchFile>();
            foreach (string path in list.Order) files.Add(new BatchFile { Source=path });
            if (files.Count==0) return;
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
            Record selected = Selected;
            foreach (var item in list.Items) if (item != selected) item.CloseImage();
            bool any = selected != null, open = any && selected.Image != null;
            clear.Enabled = remove.Enabled = any;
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
            var work = new Record { File = target.File, Time = target.Time };
            loadStart=PreviewTrace.Now;loadWarning=false;loading = true;
            Task.Run(delegate {
                work.Load(full, u.P(64), u.P(48));
                lock (guard) { if (stopped) work.Dispose(); else pending = work; loading = false; }
            });
        }
        void Copy()
        {
            if (Selected != null && Selected.Image != null && copy(Selected.Image)) { DialogResult = DialogResult.OK; Close(); }
        }
        void Delete(bool all)
        {
            if (Selected == null) return;
            if (MessageBox.Show(this, all ? "确定永久删除全部 " + list.Items.Count + " 张历史截图吗？" : "确定从历史记录中永久删除这张截图吗？",
                all ? "清空历史" : "删除截图", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try
            {
                var targets = new List<string>();
                foreach (Record r in list.Items) if (all || r == Selected) targets.Add(r.File);
                store.Delete(targets);
            }
            catch (Exception ex) { AppLog.Fault("删除历史图片",ex);MessageBox.Show(this,ex.Message,"删除失败",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            Reload(list.Index);
        }
        void Save()
        {
            var current = Selected;
            if (current == null || current.Image == null) return;
            string ext = Path.GetExtension(current.File);
            using (var dialog = new SaveFileDialog { Filter = ext == ".png" ? "PNG 图片|*.png" : "JPEG 图片|*.jpg", DefaultExt = ext.TrimStart('.'), AddExtension = true,
                RestoreDirectory = true, FileName = "截图_" + current.Time.ToString("yyyyMMdd_HHmmss") + ext })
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
                catch (Exception ex) { AppLog.Fault("保存历史图片",ex);MessageBox.Show(this,ex.Message,"保存失败",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys data)
        {
            if (data == Keys.Escape) { Close(); return true; }
            if (data == (Keys.Control | Keys.C)) { Copy(); return true; }
            if (data == (Keys.Control | Keys.E)) { Edit(); return true; }
            if (data == (Keys.Control | Keys.A)) { list.ToggleAll(); return true; }
            if (data == Keys.Space && list.ContainsFocus) { list.Toggle(list.Index); return true; }
            if (data == (Keys.Control | Keys.S)) { if(list.Checked.Count>0)BatchSave();else Save(); return true; }
            if (data == Keys.Delete) { Delete(false); return true; }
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
            u.Box(g,u.R(287,66,615,538),12,Color.White,SnapUi.Line);
            var item = Selected;
            if (item != null && item.Image != null)
            {
                u.Text(g,item.Time.ToString("yyyy-MM-dd   HH:mm:ss") + "       " + item.Size.Width + " × " + item.Size.Height + " px",u.Mid,SnapUi.Muted,u.R(300,18,380,38));
                u.Text(g,preview.Percentage,u.Small,SnapUi.Ink,u.R(722,20,61,34),ContentAlignment.MiddleCenter);
            }
            string help = list.Checked.Count<2 ?
                "勾选 2 张以上可拼图。重新编辑会保留新标注，打码与遮挡贴画已永久合并。" :
                "已按勾选顺序选中 "+list.Checked.Count+" 张。拼图时可以再次调整顺序。";
            if(item!=null) u.Text(g,savedMessage ?? help,u.Mid,savedMessage==null?SnapUi.Muted:SnapUi.Dark,u.R(305,559,584,36));
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (guard) { stopped = true; if (pending != null) pending.Dispose(); pending = null; }
                pump.Dispose(); foreach (var record in list.Items) record.Dispose();
            }
            base.Dispose(disposing); if (disposing) u.Dispose();
        }
        sealed class RecordList : Control
        {
            readonly SnapUi u;
            readonly VScrollBar scroll = new VScrollBar();
            public List<Record> Items = new List<Record>();
            public int Index = -1;
            public readonly HashSet<string> Checked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Order = new List<string>();
            public event Action ChecksChanged;
            bool checkClick;
            public event Action Changed;
            public Record Selection { get { return Index < 0 ? null : Items[Index]; } }
            int Row { get { return u.P(74); } }
            int Offset { get { return scroll.Visible ? scroll.Value : 0; } }
            public RecordList(SnapUi ui)
            {
                u = ui; DoubleBuffered = true; TabStop = true; BackColor = SnapUi.Background;
                scroll.Dock = DockStyle.Right; scroll.ValueChanged += delegate { Invalidate(); }; Controls.Add(scroll);
            }
            public void Reset(List<Record> items, int chosen)
            {
                foreach (var old in Items) old.Dispose();
                Items = items; Index = -1;
                Checked.IntersectWith(items.ConvertAll(r=>r.File));
                Order.RemoveAll(f=>!Checked.Contains(f));
                scroll.Value = 0; scroll.Minimum = 0; scroll.Maximum = Math.Max(0, items.Count - 1);
                scroll.LargeChange = Math.Max(1, (int)Math.Round((double)Height / Row)); scroll.Visible = Items.Count > scroll.LargeChange;
                SelectIndex(chosen); Invalidate();
            }
            public void Toggle(int index)
            {
                if (index<0 || index>=Items.Count) return;
                string key = Items[index].File;
                if (!Uncheck(key)) { Checked.Add(key); Order.Add(key); }
                Invalidate(); if(ChecksChanged!=null)ChecksChanged();
            }
            public bool Uncheck(string file)
            {
                if(!Checked.Remove(file)) return false;
                Order.Remove(file); return true;
            }
            public void ToggleAll()
            {
                bool clear = Checked.Count == Items.Count;
                Checked.Clear(); Order.Clear();
                if (!clear) foreach (var entry in Items) { Checked.Add(entry.File); Order.Add(entry.File); }
                Invalidate(); if(ChecksChanged!=null)ChecksChanged();
            }
            protected override void OnDoubleClick(EventArgs e)
            {
                if(!checkClick)base.OnDoubleClick(e);
            }
            public void SelectIndex(int index)
            {
                if (Items.Count == 0) return;
                Index = Math.Min(Items.Count - 1, Math.Max(0,index));
                if (Index < Offset) scroll.Value = Index;
                if (Index >= Offset + scroll.LargeChange) scroll.Value = Index - scroll.LargeChange + 1;
                Invalidate(); if (Changed != null) Changed();
            }
            public Record Next()
            {
                for (int i = Offset; i < Math.Min(Offset + Height / Row + 1, Items.Count); i++)
                    if (!Items[i].Failed && Items[i].Thumb == null) return Items[i];
                return null;
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e); Focus(); int i = Offset + e.Y / Row;
                checkClick = e.X<u.P(35) || (ModifierKeys & Keys.Control)!=0;
                if (i >= Items.Count || e.Button!=MouseButtons.Left) return;
                if (checkClick && e.Clicks==1) Toggle(i);
                SelectIndex(i);
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (!scroll.Visible) return;
                scroll.Value = Math.Max(0,Math.Min(scroll.Maximum - scroll.LargeChange + 1, scroll.Value - Math.Sign(e.Delta) * 2));
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                if (Items.Count == 0)
                {
                    u.Text(g,"暂无历史截图",u.Normal,SnapUi.Muted,u.R(0,4,242,68),ContentAlignment.MiddleCenter);
                    return;
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = Offset, y = 0; i < Items.Count && y < Height; i++, y+=Row)
                {
                    Record r = Items[i]; bool active = i == Index;
                    u.Box(g, new Rectangle(0,y,Width-(scroll.Visible ? scroll.Width+u.P(4) : 0),Row-u.P(8)),
                        10, active ? SnapUi.Mint : Color.White, active ? SnapUi.Accent : SnapUi.Line);
                    bool tick = Checked.Contains(r.File);
                    int order = tick ? Order.IndexOf(r.File)+1 : 0;
                    var box = order>=100 ? u.R(6,24,26,18) : u.R(10,24,18,18); box.Y+=y;
                    u.Box(g,box,4,tick?SnapUi.Accent:Color.White,tick?SnapUi.Accent:Color.FromArgb(150,172,181));
                    if(tick)u.Text(g,order.ToString(),u.Small,Color.White,box,ContentAlignment.MiddleCenter);
                    if (r.Thumb != null) g.DrawImageUnscaled(r.Thumb,u.P(35),y+u.P(9));
                    else u.Glyph(g,"snap",SnapUi.Muted,u.P(67),y+u.P(33),22);
                    string date = r.Time.Date == DateTime.Today ? "今天" : r.Time.ToString("MM-dd");
                    u.Text(g,date + "   " + r.Time.ToString("HH:mm:ss"),u.Mid,active ? SnapUi.Dark : SnapUi.Ink,new Rectangle(u.P(107),y+u.P(10),u.P(121),u.P(23)));
                    string dimensions = r.Failed ? "无法读取" : r.Thumb == null ? "正在打开…" : r.Size.Width + " × " + r.Size.Height;
                    u.Text(g,dimensions,u.Small,SnapUi.Muted,new Rectangle(u.P(107),y+u.P(34),u.P(121),u.P(21)));
                }
            }
        }
    }
}
