using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class LogForm:SnapForm
    {
        readonly SnapUi u=new SnapUi(738,565);
        readonly TextBox box;
        readonly SnapButton all,runs,crashes,copy,save;
        AppLog.Report report;
        string contents="",note="";
        int page;
        public LogForm(){
            Text="运行日志 · 一得截图工具";StartPosition=FormStartPosition.CenterParent;
            AutoScaleMode=AutoScaleMode.None;ClientSize=u.R(0,0,738,565).Size;
            FormBorderStyle=FormBorderStyle.FixedDialog;BackColor=SnapUi.Background;
            MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;DoubleBuffered=true;
            all=u.Button(this,"全部日志","","record",u.R(22,84,110,35),delegate{SelectPage(0);});
            runs=u.Button(this,"运行与预览","","normal",u.R(140,84,144,35),delegate{SelectPage(1);});
            crashes=u.Button(this,"崩溃与异常退出","","normal",u.R(292,84,180,35),delegate{SelectPage(2);});
            u.Button(this,"一键清理","remove","normal",u.R(488,84,119,35),ClearLogs);
            u.Button(this,"刷新记录","","flat",u.R(618,84,98,35),Reload);
            box=new TextBox{ReadOnly=true,Multiline=true,WordWrap=false,MaxLength=0,ScrollBars=ScrollBars.Both,
                BackColor=SnapUi.Surface,Font=u.Mid,ForeColor=SnapUi.Ink,Bounds=u.R(22,132,694,316),
                BorderStyle=BorderStyle.FixedSingle,ShortcutsEnabled=true,AccessibleName="本页日志内容"};
            Controls.Add(box);
            copy=u.Button(this,"一键复制日志","copy","primary",u.R(562,498,154,43),Copy);
            save=u.Button(this,"导出 TXT","save","normal",u.R(423,498,127,43),Save);
            CancelButton=u.Button(this,"关闭","","flat",u.R(22,498,75,43),Close);
            AcceptButton=copy;
            Reload();
        }
        void ClearLogs(){
            bool ok=AppLog.Clear();
            Reload();
            note=ok?"已清理日志，截图和设置不受影响。":"部分记录未清除，请检查写入权限。";
            Invalidate();
        }
        void Reload(){
            report=AppLog.GetReport();
            runs.Text="运行与预览  "+report.RunCount;
            crashes.Text="崩溃与异常退出  "+report.CrashCount;
            SelectPage(page);
        }
        void SelectPage(int index){
            page=index;all.Highlight(index==0);runs.Highlight(index==1);crashes.Highlight(index==2);
            contents=index==1?report.Runs:index==2?report.Crashes:report.Combined();
            bool hasData=contents.Length>0;
            box.Text=hasData?contents:(index==2?"暂未记录到崩溃或异常退出。":"暂无运行记录。");
            box.Select(0,0);box.ScrollToCaret();
            copy.Enabled=save.Enabled=hasData;
            copy.Text=index==0?"一键复制日志":"复制本页日志";
            note=index==0?"复制和导出包含两类日志。":"只复制或导出当前分类。";
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;
            u.Text(g,"运行日志",u.Title,SnapUi.Ink,u.R(22,11,264,35));
            u.Text(g,"2.2.0   正式版",u.Mid,SnapUi.Muted,u.R(520,14,196,30),ContentAlignment.MiddleRight);
            u.Text(g,"只保留最近 10 条操作。清理会移除本机运行和异常日志，已导出的文件保留。",u.Mid,SnapUi.Muted,u.R(22,45,704,28));
            u.Text(g,AppLog.Failed?"部分日志可能无法写入或读取，请检查本机存储空间及写入权限。":
                "记录设备与运行信息，不含截图、识别内容和路径，不会自动发送。",u.Small,
                AppLog.Failed?SnapUi.Danger:SnapUi.Muted,u.R(22,455,694,26));
            u.Text(g,note,u.Small,SnapUi.Dark,u.R(110,500,305,40));
        }
        void Copy(){
            if(contents.Length==0)return;
            try{
                Clipboard.SetDataObject(contents,true,8,50);
                note=page==0?"全部日志已复制。":"本页日志已复制。";Invalidate();
            }catch(Exception ex){Program.Error("无法复制日志。"+ex.Message);}
        }
        void Save(){
            if(contents.Length==0)return;
            string prefix=page==0?"全部日志":page==1?"运行与预览":"崩溃与异常退出";
            using(var dialog=new SaveFileDialog{Filter="文本文件|*.txt",DefaultExt="txt",RestoreDirectory=true,
                FileName="一得截图_"+prefix+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt"}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{Export(dialog.FileName,contents);note="已导出 TXT 文件。";Invalidate();}
                catch(Exception ex){Program.Error("导出失败。"+ex.Message);}
            }
        }
        internal static void Export(string destination,string data){
            File.WriteAllText(destination,data,new UTF8Encoding(true));
        }
        protected override void Dispose(bool d){base.Dispose(d);if(d)u.Dispose();}
    }
}
