using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class BatchSaveForm : SnapForm
    {
        readonly SnapUi u=new SnapUi(804,603);
        readonly List<BatchFile> files;
        readonly List<TextBox> names=new List<TextBox>();
        readonly List<Entry> rows=new List<Entry>();
        readonly Panel list;
        readonly TextBox folder;
        readonly SnapButton browse,save,back;
        readonly SnapHover folderHover;
        readonly Timer thumbs=new Timer {Interval=70};
        readonly Timer update=new Timer {Interval=230};
        public readonly HashSet<string> Saved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool busy,decoding,disposed,warning;
        string status;
        static string lastFolder;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr control,int message,IntPtr key,string text);

        sealed class Entry : Panel
        {
            readonly SnapUi u;
            readonly BatchFile file;
            readonly int index;
            public readonly TextBox Input;
            public Bitmap Thumb;
            public bool Loaded,Done;
            bool hover;
            public Entry(SnapUi ui,BatchFile item,int number)
            {
                u=ui;file=item;index=number;DoubleBuffered=true;BackColor=SnapUi.Surface;
                Bounds=u.R(0,0,741,86);Top=number*Height;
                Input=new TextBox {Font=u.Normal,ForeColor=SnapUi.Ink,BorderStyle=BorderStyle.None,
                    AccessibleName="第 "+(number+1)+" 张的文件名",AutoSize=true,MaxLength=255,TabIndex=0};
                Input.Bounds=u.R(263,17,387,22);
                Input.HandleCreated+=delegate{SendMessage(Input.Handle,0x1501,new IntPtr(1),item.DefaultName);};
                Input.GotFocus+=delegate{Invalidate();};Input.LostFocus+=delegate{Invalidate();};
                Input.MouseEnter+=delegate{hover=true;Invalidate();};
                Input.MouseLeave+=delegate{hover=false;Invalidate();};
                Controls.Add(Input);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                bool active=Input.Focused,hot=hover && Input.Enabled;
                if(active || hot)u.Box(g,Rectangle.Inflate(ClientRectangle,0,-u.P(2)),9,active?SnapUi.Hover:SnapUi.Background,Color.Empty);
                if(active)u.Box(g,u.R(0,26,4,34),2,SnapUi.Accent,Color.Empty);
                if(index>0)using(var line=new Pen(SnapUi.Line))g.DrawLine(line,u.P(13),0,Width-u.P(8),0);
                u.Text(g,(index+1).ToString("00"),u.Small,active?SnapUi.Dark:SnapUi.Muted,u.R(3,24,37,37),ContentAlignment.MiddleCenter);
                var box=u.R(42,12,91,62);
                u.Box(g,box,5,SnapUi.Background,SnapUi.Line);
                if(Thumb!=null)g.DrawImageUnscaled(Thumb,box.X+u.P(2),box.Y+u.P(2));
                else u.Glyph(g,"snap",SnapUi.Muted,box.Left+box.Width/2,box.Top+box.Height/2,19);
                var time=HistoryStore.Date(file.Source);
                u.Text(g,time.ToString("HH:mm:ss"),u.Strong,SnapUi.Ink,u.R(150,15,99,28));
                u.Text(g,time.ToString("yyyy-MM-dd"),u.Small,SnapUi.Muted,u.R(150,43,99,23));
                bool error=!String.IsNullOrEmpty(file.Error);
                u.Box(g,u.R(252,9,478,36),8,SnapUi.Surface,error?SnapUi.Danger:active || hot?SnapUi.Accent:SnapUi.Line);
                u.Text(g,Path.GetExtension(file.Source),u.Mid,SnapUi.Muted,u.R(653,9,62,36),ContentAlignment.MiddleRight);
                string note=error?file.Error:!String.IsNullOrEmpty(file.Output)?
                    (Done?"已保存  ":"保存为  ")+Path.GetFileName(file.Output):"留空使用默认文件名";
                u.Text(g,note,u.Small,error?SnapUi.Danger:Done?SnapUi.Dark:SnapUi.Muted,u.R(255,48,473,25));
            }
            protected override void Dispose(bool disposing){
                if(disposing && Thumb!=null){Thumb.Dispose();Thumb=null;}
                base.Dispose(disposing);
            }
        }

        public BatchSaveForm(List<BatchFile> selection)
        {
            files=selection;
            Text="批量保存 · 一得截图工具";StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;AutoScaleMode=AutoScaleMode.None;
            MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;
            ClientSize=u.R(0,0,804,603).Size;BackColor=SnapUi.Background;DoubleBuffered=true;
            folder=new TextBox {Font=u.Normal,ForeColor=SnapUi.Ink,AccessibleName="保存文件夹",
                BorderStyle=BorderStyle.None,Bounds=u.R(119,78,513,22)};
            folder.Text=Directory.Exists(lastFolder)?lastFolder:Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if(!Directory.Exists(folder.Text))folder.Text=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            Controls.Add(folder);
            folderHover=new SnapHover(this,false);
            folder.MouseEnter+=delegate{folderHover.Set(true);};
            folder.MouseLeave+=delegate{folderHover.Set(false);};
            folder.GotFocus+=delegate{Invalidate();};
            folder.LostFocus+=delegate{Invalidate();};
            browse=u.Button(this,"选择文件夹","folder","normal",u.R(648,68,131,39),Browse);
            list=new Panel {Bounds=u.R(22,125,760,400),AutoScroll=true,BackColor=SnapUi.Surface,TabStop=false};
            Controls.Add(list);list.SuspendLayout();
            for(int i=0;i<files.Count;i++){
                Entry row=new Entry(u,files[i],i){TabIndex=i};
                names.Add(row.Input);rows.Add(row);list.Controls.Add(row);
                row.Input.TextChanged+=Schedule;
                int k=i;
                row.Input.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.KeyCode!=Keys.Enter)return;
                    e.Handled=e.SuppressKeyPress=true;
                    int j=k;
                    do{j+=e.Shift?-1:1;}while(j>=0 && j<names.Count && rows[j].Done);
                    if(j>=0 && j<names.Count){list.ScrollControlIntoView(rows[j]);names[j].Focus();names[j].SelectAll();}
                    else if(e.Shift)folder.Focus();else save.Focus();
                };
            }
            list.ResumeLayout(true);
            back=u.Button(this,"取消","","normal",u.R(519,544,90,39),delegate{Close();});
            save=u.Button(this,"保存 "+files.Count+" 张","save","primary",u.R(620,544,160,39),Save);
            CancelButton=back;
            folder.TextChanged+=Schedule;
            folder.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.Handled=e.SuppressKeyPress=true;names[0].Focus();}};
            update.Tick+=delegate{update.Stop();Plan(false);};
            thumbs.Tick+=delegate{LoadNext();};
            Shown+=delegate{Plan(false);thumbs.Start();browse.Focus();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        }
        void Schedule(object sender,EventArgs args){
            if(busy)return;
            update.Stop();update.Start();
        }
        async void LoadNext(){
            if(decoding || busy || disposed)return;
            Entry row=rows.Find(x=>!x.Loaded && x.Bottom>0 && x.Top<list.ClientSize.Height);
            if(row==null)return;
            row.Loaded=true;decoding=true;
            string source=files[rows.IndexOf(row)].Source;
            int width=u.P(87),height=u.P(58);
            Bitmap thumbnail=await Task.Run(delegate{
                Bitmap result=null;
                try{
                    using(var file=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                    using(var image=Image.FromStream(file)){
                        result=new Bitmap(width,height);
                        using(var g=Graphics.FromImage(result)){
                            g.Clear(SnapUi.Background);
                            float scale=Math.Min(width/(float)image.Width,height/(float)image.Height);
                            float w=image.Width*scale,h=image.Height*scale;
                            g.DrawImage(image,(width-w)/2,(height-h)/2,w,h);
                        }
                    }
                    return result;
                }catch{if(result!=null)result.Dispose();return null;}
            });
            decoding=false;
            if(disposed){if(thumbnail!=null)thumbnail.Dispose();return;}
            row.Thumb=thumbnail;row.Invalidate();
        }
        void Browse(){
            using(var dialog=new FolderBrowserDialog {Description="选择批量保存截图的文件夹",ShowNewFolderButton=true}){
                if(Directory.Exists(folder.Text))dialog.SelectedPath=folder.Text;
                if(dialog.ShowDialog(this)==DialogResult.OK)folder.Text=dialog.SelectedPath;
            }
        }
        string Destination {get{return folder.Text.Trim().Trim('"');}}
        List<BatchFile> Pending(){
            var todo=new List<BatchFile>();
            for(int i=0;i<files.Count;i++){
                if(rows[i].Done)continue;
                files[i].Name=names[i].Text;
                todo.Add(files[i]);
            }
            return todo;
        }
        void Feedback(string text,bool error){
            status=text;warning=error;Invalidate();
            foreach(var row in rows)row.Invalidate();
        }
        bool Plan(bool focus){
            if(busy || disposed)return false;
            try{
                var todo=Pending();
                BatchExport.Plan(Destination,todo);
                int index=files.FindIndex(f=>!String.IsNullOrEmpty(f.Error));
                if(index>=0){
                    Feedback("请检查第 "+(index+1)+" 张  ·  "+files[index].Error,true);
                    if(focus){
                        list.ScrollControlIntoView(rows[index]);names[index].Focus();names[index].SelectAll();
                    }
                    return false;
                }
                Feedback("保留图片原格式，同名文件自动加序号。",false);return true;
            }catch(Exception ex){Feedback(ex.Message,true);return false;}
        }
        async void Save(){
            if(busy)return;
            update.Stop();
            if(!Plan(true))return;
            string path=Destination;
            var todo=Pending();
            // Never expose a row's object to both the painter and the writer.
            var jobs=todo.ConvertAll(x=>new BatchFile {Source=x.Source,Name=x.Name});
            busy=true;
            save.Enabled=back.Enabled=browse.Enabled=folder.Enabled=list.Enabled=false;
            Feedback("正在保存 "+jobs.Count+" 张图片…",false);
            try{
                await Task.Run(delegate{BatchExport.Save(path,jobs);});
                if(disposed)return;
                for(int i=0;i<jobs.Count;i++){
                    var item=todo[i];var job=jobs[i];
                    item.Output=job.Output;item.Error=job.Error;
                    if(!String.IsNullOrEmpty(job.Error) || String.IsNullOrEmpty(job.Output))continue;
                    Saved.Add(item.Source);
                    int k=files.IndexOf(item);rows[k].Done=true;names[k].ReadOnly=true;
                }
                if(Saved.Count>0)lastFolder=path;
            }catch(Exception ex){if(!disposed)Feedback(ex.Message,true);return;}
            finally{
                busy=false;
                if(!disposed)save.Enabled=back.Enabled=browse.Enabled=folder.Enabled=list.Enabled=true;
            }
            int failed=files.Count-Saved.Count;
            if(failed==0){DialogResult=DialogResult.OK;Close();return;}
            save.Text="重试 "+failed+" 张";
            var first=rows.Find(row=>!row.Done);
            list.ScrollControlIntoView(first);
            Feedback("已保存 "+Saved.Count+" 张，另有 "+failed+" 张未保存。请检查下方提示。",true);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"批量保存",u.Title,SnapUi.Ink,u.R(24,15,112,39));
            u.Text(g,"共 "+files.Count+" 张    ·    名称留空沿用历史文件名，按 Enter 编辑下一张",u.Mid,SnapUi.Muted,u.R(140,15,639,39));
            u.Text(g,"保存位置",u.Strong,SnapUi.Ink,u.R(25,66,79,42));
            u.Box(g,u.R(106,68,535,39),8,SnapUi.Surface,folder.Focused?SnapUi.Accent:SnapUi.Mix(SnapUi.Line,SnapUi.Accent,folderHover.Value));
            u.Box(g,u.R(19,120,766,409),10,SnapUi.Surface,SnapUi.Line);
            u.Text(g,status??"",u.Mid,warning?SnapUi.Danger:SnapUi.Muted,u.R(24,544,482,39));
        }
        protected override void Dispose(bool disposing){
            if(disposing && !disposed){disposed=true;thumbs.Dispose();update.Dispose();u.Dispose();}
            base.Dispose(disposing);
        }
    }
}
