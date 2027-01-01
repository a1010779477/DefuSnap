using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    // Import only. The original files are always opened for reading and are
    // never held by the editor, modified or removed by any of these actions.
    internal sealed class ImageImportForm : SnapForm
    {
        readonly SnapUi u=new SnapUi(838,616);
        readonly List<Entry> items=new List<Entry>();
        readonly Panel list;
        readonly SnapButton choose,all,clear,edit,collage;
        readonly SnapHover dropHover;
        readonly ToolTip tips=new ToolTip();
        int selected;
        bool busy,drag,disposed,warning;
        string message;
        public event Action<Bitmap> EditRequested;
        public event Action<string[]> CollageRequested;

        sealed class Entry : Panel
        {
            public readonly string PathName;
            public readonly CheckBox Check;
            public readonly SnapButton Up,Down,Remove;
            readonly Bitmap thumb;
            bool rendered;
            readonly string detail;
            readonly SnapUi u;
            public int Index;

            public Entry(ImageImportForm owner,string path,Bitmap image,Size size)
            {
                u=owner.u;PathName=path;thumb=image;
                detail=size.Width+" × "+size.Height+" px     ·     "+Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
                DoubleBuffered=true;BackColor=SnapUi.Surface;Size=u.R(0,0,754,77).Size;
                Check=new CheckBox {Checked=true,AutoSize=false,Bounds=u.R(10,24,25,28),
                    Cursor=Cursors.Hand,AccessibleName="选择 "+Path.GetFileName(path)};
                Check.CheckedChanged+=delegate{Invalidate();owner.RefreshActions();};
                Controls.Add(Check);
                Up=u.Button(this,"前移","","flat",u.R(489,21,56,35),delegate{owner.Shift(this,-1);});
                Down=u.Button(this,"后移","","flat",u.R(548,21,56,35),delegate{owner.Shift(this,1);});
                u.Button(this,"编辑","","normal",u.R(618,21,62,35),delegate{owner.Open(this);});
                Remove=u.Button(this,"移除","","danger",u.R(692,21,60,35),delegate{owner.Remove(this);});
                owner.tips.SetToolTip(this,path);
                owner.tips.SetToolTip(Remove,"从列表移除，保留原文件");
                MouseClick+=delegate(object sender,MouseEventArgs e){
                    if(e.Button==MouseButtons.Left)Check.Checked=!Check.Checked;
                };
                Cursor=Cursors.Hand;
                MouseEnter+=RowHover;
                MouseLeave+=RowHover;
                foreach(Control child in Controls){
                    child.MouseEnter+=RowHover;
                    child.MouseLeave+=RowHover;
                }
            }
            void RowHover(object sender,EventArgs e)
            {
                if(IsHandleCreated && !Disposing)
                    BackColor=ClientRectangle.Contains(PointToClient(MousePosition))?SnapUi.Hover:SnapUi.Surface;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(Index>0)using(var pen=new Pen(SnapUi.Line))g.DrawLine(pen,0,0,Width-1,0);
                if(Check.Checked)u.Box(g,u.R(0,22,4,33),2,SnapUi.Accent,Color.Empty);
                u.Text(g,(Index+1).ToString("00"),u.Small,Check.Checked?SnapUi.Dark:SnapUi.Muted,u.R(36,10,32,57),ContentAlignment.MiddleCenter);
                var box=u.R(78,10,90,57);
                u.Box(g,box,7,SnapUi.Background,SnapUi.Line);
                long from=PreviewTrace.Now;
                try{
                    g.DrawImageUnscaled(thumb,box.Left+(box.Width-thumb.Width)/2,box.Top+(box.Height-thumb.Height)/2);
                    if(!rendered)AppLog.Stage("图片导入预览","绘制成功",PreviewTrace.Now-from,thumb.Width,thumb.Height);
                    rendered=true;
                }catch{
                    AppLog.Stage("图片导入预览","绘制失败",PreviewTrace.Now-from,box.Width,box.Height);
                    throw;
                }
                u.Text(g,Path.GetFileName(PathName),u.Strong,SnapUi.Ink,u.R(183,10,298,30));
                u.Text(g,detail,u.Mid,SnapUi.Muted,u.R(183,39,298,25));
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing)thumb.Dispose();
                base.Dispose(disposing);
            }
        }

        internal ImageImportForm() : this(null) {}
        internal ImageImportForm(string[] files)
        {
            Text="图片功能 · 一得截图工具";
            FormBorderStyle=FormBorderStyle.FixedDialog;
            AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;MaximizeBox=MinimizeBox=false;
            DoubleBuffered=true;BackColor=SnapUi.Background;
            ClientSize=u.R(0,0,838,616).Size;
            choose=u.Button(this,"选择图片","plus","primary",u.R(595,86,154,44),Browse);
            choose.BackColor=SnapUi.Surface;
            dropHover=new SnapHover(this,false);
            choose.MouseEnter+=delegate{dropHover.Set(true);};
            choose.MouseLeave+=delegate{dropHover.Set(false);};
            all=u.Button(this,"全选","","normal",u.R(642,175,74,33),Toggle);
            clear=u.Button(this,"清空列表","","flat",u.R(720,175,94,33),ClearList);
            tips.SetToolTip(clear,"仅清空本页列表，保留原文件");
            list=new Panel{AutoScroll=true,Bounds=u.R(31,219,777,307),BackColor=SnapUi.Surface};
            list.Paint+=delegate(object sender,PaintEventArgs e){
                if(items.Count!=0)return;
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                u.Box(g,u.R(352,81,72,72),18,SnapUi.Hover,Color.Empty);
                DrawPhoto(g,u.P(388),u.P(117),u.P(50),SnapUi.Symbol);
                u.Text(g,"尚未添加图片",u.Strong,SnapUi.Ink,u.R(14,151,749,31),ContentAlignment.MiddleCenter);
                u.Text(g,"添加后可调整顺序，或直接编辑单张图片",u.Mid,SnapUi.Muted,u.R(14,185,749,29),ContentAlignment.MiddleCenter);
            };
            Controls.Add(list);
            edit=u.Button(this,"编辑图片","edit","secondary",u.R(535,552,124,41),EditOne);
            collage=u.Button(this,"拼图","","primary",u.R(669,552,146,41),Combine);
            AllowDrop=true;
            DragEnter+=delegate(object sender,DragEventArgs e){
                drag=!busy && WindowImageDrop.ReadFiles(e).Length>0;
                e.Effect=drag?DragDropEffects.Copy:DragDropEffects.None; Invalidate();
            };
            DragLeave+=delegate{drag=false;Invalidate();};
            DragDrop+=delegate(object sender,DragEventArgs e){
                drag=false;Invalidate();
                var dropped=busy?null:WindowImageDrop.ReadFiles(e);
                e.Effect=dropped!=null && dropped.Length>0?DragDropEffects.Copy:DragDropEffects.None;
                if(e.Effect==DragDropEffects.Copy)ImportFiles(dropped,items.Count==0);
            };
            MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left && DropBox.Contains(e.Location))Browse();};
            MouseMove+=delegate(object sender,MouseEventArgs e){
                bool over=!busy && DropBox.Contains(e.Location);
                Cursor=over?Cursors.Hand:Cursors.Default;
                dropHover.Set(over);
            };
            MouseLeave+=delegate{dropHover.Set(false);};
            RefreshActions();
            if(files!=null && files.Length>0)Shown+=delegate{Import(files);};
        }

        Rectangle DropBox {get{return u.R(22,55,794,106);}}
        void DrawPhoto(Graphics g,int cx,int cy,int size,Color color)
        {
            var state=g.Save();
            g.TranslateTransform(cx,cy);g.ScaleTransform(size/40f,size/40f);
            using(var pen=new Pen(color,1.8f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
            {
                g.DrawRectangle(pen,-16,-12,32,24);g.DrawEllipse(pen,4,-7,5,5);
                g.DrawLines(pen,new[]{new Point(-15,7),new Point(-6,-3),new Point(3,6),new Point(8,2),new Point(15,9)});
            }
            g.Restore(state);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"图片功能",u.Title,SnapUi.Ink,u.R(24,9,100,37));
            u.Text(g,"单张编辑  /  多张拼图",u.Mid,SnapUi.Muted,u.R(128,10,416,37));
            u.Text(g,"原文件不会被修改",u.Mid,SnapUi.Muted,u.R(557,10,257,37),ContentAlignment.MiddleRight);
            var drop=DropBox;
            float emphasis=drag?1:busy?0:dropHover.Value;
            Color fill=drag?SnapUi.Mint:SnapUi.Mix(SnapUi.Surface,SnapUi.Hover,emphasis);
            if(choose.BackColor!=fill)choose.BackColor=fill;
            u.Box(g,drop,13,fill,Color.Empty);
            using(var p=new Pen(drag?SnapUi.Dark:SnapUi.Accent,Math.Max(1,u.Scale*(1.2f+.45f*emphasis))){DashPattern=new float[]{5,4}})
            using(var path=new GraphicsPath()){
                int r=u.P(23);drop.Inflate(-1,-1);
                path.AddArc(drop.Left,drop.Top,r,r,180,90);path.AddArc(drop.Right-r,drop.Top,r,r,270,90);
                path.AddArc(drop.Right-r,drop.Bottom-r,r,r,0,90);path.AddArc(drop.Left,drop.Bottom-r,r,r,90,90);
                path.CloseFigure();g.DrawPath(p,path);
            }
            u.Box(g,u.R(74,80,58,56),13,SnapUi.Mix(SnapUi.Mint,SnapUi.Primary,emphasis),Color.Empty);
            DrawPhoto(g,u.P(103),u.P(108),u.P(37),emphasis>.6f?Color.White:SnapUi.Dark);
            string hint=items.Count==0?"拖一张直接编辑，拖多张直接拼图":"将一张或多张图片拖到这里";
            if(drag)hint=items.Count==0?"松开鼠标，单张编辑，多张拼图":"松开鼠标，添加图片";
            u.Text(g,hint,u.Strong,SnapUi.Ink,u.R(153,77,430,31));
            u.Text(g,"PNG、JPG、BMP、GIF、TIFF    ·    动图和多页图片取首帧",u.Mid,SnapUi.Muted,u.R(153,107,434,29));
            u.Text(g,"图片列表",u.Strong,SnapUi.Ink,u.R(24,173,78,37));
            u.Text(g,"共 "+items.Count+" 张    ·    已选 "+selected+" 张",u.Mid,SnapUi.Dark,u.R(105,173,380,37));
            u.Box(g,u.R(22,214,794,317),11,SnapUi.Surface,SnapUi.Line);
            string note=selected>1 ? "按列表顺序拼图，可前移或后移调整位置。" : "勾选 1 张编辑，勾选 2 张及以上拼图。";
            u.Text(g,message??note,u.Mid,warning?SnapUi.Danger:SnapUi.Muted,u.R(25,551,497,43));
        }
        void RefreshActions()
        {
            selected=0;
            foreach(var item in items)if(item.Check.Checked)selected++;
            int n=items.Count;
            all.Text=selected==n && n>0?"全不选":"全选";
            all.Enabled=clear.Enabled=n>0 && !busy;
            choose.Enabled=!busy;
            edit.Enabled=!busy && selected==1;
            collage.Enabled=!busy && selected>=2;
            collage.Text=selected>=2 ? "拼图  "+selected+" 张" : "拼图";
            Invalidate();
        }
        void LayoutRows()
        {
            list.SuspendLayout();
            int scroll=list.AutoScrollPosition.Y;
            for(int i=0;i<items.Count;i++){
                Entry item=items[i];
                item.Index=i;item.Top=i*item.Height+scroll;
                item.Up.Enabled=i>0;item.Down.Enabled=i<items.Count-1;item.Invalidate();
                item.TabIndex=i;
            }
            list.ResumeLayout(true);list.Invalidate();RefreshActions();
        }
        void Toggle()
        {
            bool state=items.Count!=selected;
            foreach(var item in items)item.Check.Checked=state;
            RefreshActions();
        }
        void ClearList()
        {
            foreach(var item in items){tips.SetToolTip(item,null);tips.SetToolTip(item.Remove,null);item.Dispose();}
            items.Clear();message=null;warning=false;LayoutRows();
        }
        void Shift(Entry entry,int delta)
        {
            int to=entry.Index+delta;
            if(to<0 || to>=items.Count || busy)return;
            items.Remove(entry);items.Insert(to,entry);
            LayoutRows();list.ScrollControlIntoView(entry);
        }
        void Remove(Entry entry)
        {
            if(busy)return;
            items.Remove(entry);tips.SetToolTip(entry,null);tips.SetToolTip(entry.Remove,null);entry.Dispose();
            LayoutRows();
        }
        void Browse()
        {
            if(busy)return;
            using(var dialog=new OpenFileDialog{
                Title="选择一张或多张图片",Multiselect=true,CheckFileExists=true,RestoreDirectory=true,
                Filter="图片文件|*.png;*.jpg;*.jpeg;*.jpe;*.jfif;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*"
            }){
                if(dialog.ShowDialog(this)==DialogResult.OK)Import(dialog.FileNames);
            }
        }

        internal static void ValidateSize(Size size)
        {
            if(size.Width>60000 || size.Height>60000 || (long)size.Width*size.Height>64000000)
                throw new InvalidDataException("图片过大，请使用总像素不超过 6400 万且单边不超过 60000 的图片。");
        }
        static Bitmap Decode(string path,int width,int height,out Size size)
        {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var image=new Bitmap(stream))
            {
                ValidateSize(image.Size);
                PictureIO.Orient(image);
                size=image.Size;
                float scale=width==0 ? 1f : Math.Min(1f,Math.Min((float)width/image.Width,(float)height/image.Height));
                var copy=new Bitmap(Math.Max(1,(int)Math.Round(image.Width*scale)),Math.Max(1,(int)Math.Round(image.Height*scale)),PixelFormat.Format32bppArgb);
                try{
                    using(var g=Graphics.FromImage(copy)){
                        g.CompositingMode=CompositingMode.SourceCopy;
                        if(scale==1)g.DrawImageUnscaled(image,0,0);
                        else{
                            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                            g.PixelOffsetMode=PixelOffsetMode.Half;
                            g.DrawImage(image,new Rectangle(Point.Empty,copy.Size),0,0,image.Width,image.Height,GraphicsUnit.Pixel);
                        }
                    }
                    return copy;
                }catch{copy.Dispose();throw;}
            }
        }
        void SetBusy(bool value)
        {
            busy=value;list.Enabled=!value;
            if(value){warning=false;message=null;}
            RefreshActions();
        }
        void Import(string[] files){ImportFiles(files,false);}
        async void ImportFiles(string[] files,bool openAfter)
        {
            if(busy || disposed || files==null || files.Length==0)return;
            SetBusy(true);
            int skipped=0,failed=0;
            AppLog.Stage("图片导入预览","开始加载",-1,0,0);
            var existing=new HashSet<string>(items.ConvertAll(x=>x.PathName),StringComparer.OrdinalIgnoreCase);
            try{
                int count=0;
                foreach(string file in files){
                    if(disposed)return;
                    message="正在读取图片  "+(++count)+" / "+files.Length;Invalidate();
                    string path;
                    Size size=Size.Empty;
                    Bitmap thumb;
                    try{
                        path=Path.GetFullPath(file);
                        if(!existing.Add(path)){skipped++;continue;}
                        int width=u.P(84),height=u.P(51);
                        long from=PreviewTrace.Now;
                        thumb=await Task.Run(delegate{return Decode(path,width,height,out size);});
                        AppLog.Stage("图片导入预览","加载并生成缩略图",PreviewTrace.Now-from,size.Width,size.Height);
                    }catch(Exception ex){
                        if(ex is InvalidDataException)message=ex.Message;
                        if(failed==0)AppLog.Fault("图片导入预览 · 读取或生成",ex);
                        failed++;continue;
                    }
                    if(disposed){thumb.Dispose();return;}
                    var item=new Entry(this,path,thumb,size);
                    items.Add(item);list.Controls.Add(item);LayoutRows();
                }
                message=null;
                if(skipped>0)message="已跳过 "+skipped+" 张重复图片。";
                if(failed>0){
                    warning=true;
                    message=failed+" 项无法读取，请检查图片格式、文件状态或大小（最多 6400 万像素）。";
                }
            }finally{if(!disposed)SetBusy(false);}
            // Only a drop into an empty list is a shortcut. Browsing, opening
            // via the shell and adding to a prepared selection stay in the list.
            if(openAfter && !disposed && failed==0){
                if(selected==1)EditOne();
                else if(selected>1)Combine();
            }
        }
        void EditOne(){if(selected==1)Open(items.Find(x=>x.Check.Checked));}
        internal static Task<Bitmap> ReadForEdit(string path)
        {
            return Task.Run(delegate{Size size;return Decode(path,0,0,out size);});
        }
        async void Open(Entry item)
        {
            if(busy || disposed || item==null || EditRequested==null)return;
            SetBusy(true);message="正在打开图片…";Invalidate();
            Bitmap image=null;
            try{
                string path=item.PathName;
                long from=PreviewTrace.Now;
                image=await ReadForEdit(path);
                AppLog.Stage("图片导入","加载原图",PreviewTrace.Now-from,image.Width,image.Height);
                if(disposed)return;
                EditRequested(image);image=null;DialogResult=DialogResult.OK;Close();
            }catch(Exception ex){AppLog.Fault("图片导入 · 打开原图",ex);message="无法打开图片，请确认文件仍然存在且未被占用。";warning=true;}
            finally{if(image!=null)image.Dispose();if(!disposed)SetBusy(false);}
        }
        void Combine()
        {
            if(busy || selected<2 || CollageRequested==null)return;
            string[] paths=items.FindAll(x=>x.Check.Checked).ConvertAll(x=>x.PathName).ToArray();
            if(Array.Exists(paths,path=>!File.Exists(path))){
                message="部分图片已被移走或删除，请重新添加。";warning=true;Invalidate();return;
            }
            CollageRequested(paths);DialogResult=DialogResult.OK;Close();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==Keys.Escape){Close();return true;}
            if(key==(Keys.Control|Keys.O)){Browse();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !disposed){disposed=true;tips.Dispose();u.Dispose();}
            base.Dispose(disposing);
        }
    }
}
