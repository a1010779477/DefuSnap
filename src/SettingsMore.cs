using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Drawing2D;
namespace DefuSnap {
    internal sealed partial class SettingsForm {
        internal bool Rack {get;private set;}
        internal string Folder {get;private set;}
        internal bool AutoText {get;private set;}
        internal bool BallEnabled {get{return ballToggle!=null && ballToggle.Checked;}}
        internal event Action LogsRequested;
        internal static string DefaultFolder{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefuSnap","History");}}
        bool savedBall,savedRack,savedText;
        string savedFolder;
        SnapButton pref,moreTab,textManual,textAuto;
        Panel other;
        Toggle ballToggle;
        TextBox path;
        bool MoreDirty {get{return savedBall!=BallEnabled || savedRack!=Rack || savedText!=AutoText || !string.Equals(savedFolder,Folder,StringComparison.OrdinalIgnoreCase);}}
        void SaveMoreState(){savedBall=BallEnabled;savedRack=Rack;savedText=AutoText;savedFolder=Folder;}
        internal void ConfigureMore(string location,bool copy,bool ball,bool rack){
            Folder=location;
            path.Text=location;path.Select(0,0);
            Rack=rack;ballToggle.Checked=ball;
            SelectOCR(copy);SaveMoreState();UpdateState();
        }
        void SelectOCR(bool copy){
            AutoText=copy;textManual.Highlight(!copy);textAuto.Highlight(copy);
            other.Invalidate();Changed();
        }
        void CreateMore(Panel general){
            other=new Panel{BackColor=Color.White,Bounds=general.Bounds,Visible=false};Controls.Add(other);other.Paint+=DrawMore;
            Action<bool> page=delegate(bool showMore){
                pref.Highlight(!showMore);moreTab.Highlight(showMore);
                other.Visible=showMore;general.Visible=!showMore;
                if(showMore)other.BringToFront();else general.BringToFront();
                Invalidate();
            };
            pref=u.Button(this,"常规设置","","record",u.R(28,148,90,36),delegate{page(false);});
            moreTab=u.Button(this,"识别、存储与悬浮球","","normal",u.R(126,148,155,36),delegate{page(true);});
            u.Button(this,"运行日志","info","flat",u.R(289,148,103,36),delegate{if(LogsRequested!=null)LogsRequested();});
            delaySettings=u.Button(this,"延时设置","timer","normal",u.R(400,148,136,36),delegate{if(DelaySettingsRequested!=null)DelaySettingsRequested();});
            textManual=u.Button(other,"逐字选择","","record",u.R(252,21,104,38),delegate{SelectOCR(false);});
            textAuto=u.Button(other,"直接复制","","normal",u.R(365,21,112,38),delegate{SelectOCR(true);});
            ballToggle=new Toggle(u){Bounds=u.R(431,111,46,25),AccessibleName="悬浮球"};
            ballToggle.CheckedChanged+=delegate{Changed();};other.Controls.Add(ballToggle);
            Folder=savedFolder=DefaultFolder;
            path=new TextBox{ReadOnly=true,BorderStyle=BorderStyle.None,Font=u.Mid,BackColor=SnapUi.Background,ForeColor=SnapUi.Ink,
                AccessibleName="截图历史保存路径",Text=Folder,Bounds=u.R(28,240,441,28)};
            other.Controls.Add(path);path.Top=u.P(250)-path.Height/2;
            u.Button(other,"更改路径","","normal",u.R(372,182,105,36),PickFolder);
            u.Button(other,"恢复默认","","flat",u.R(267,182,96,36),delegate{ChooseFolder(DefaultFolder);});
        }
        void ChooseFolder(string folder){
            Folder=Path.GetFullPath(folder);path.Text=Folder;
            path.Select(path.TextLength,0);path.ScrollToCaret();Changed();
        }
        void PickFolder(){
            using(var d=new FolderBrowserDialog{Description="选择历史图片保存位置。原目录中的历史保持不变。",SelectedPath=Folder,ShowNewFolderButton=true}){
                if(d.ShowDialog(this)==DialogResult.OK)ChooseFolder(d.SelectedPath);
            }
        }
        void DrawMore(object sender,PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var p=new Pen(SnapUi.Line))foreach(int y in new[]{81,165,303})g.DrawLine(p,u.P(18),u.P(y),u.P(478),u.P(y));
            u.Text(g,"文字识别",u.Strong,SnapUi.Ink,u.R(17,13,230,27));
            u.Text(g,AutoText?"识别完成自动复制全部文字":"识别后挑选文字，支持反选",u.Small,SnapUi.Muted,u.R(17,40,233,25));
            u.Text(g,"悬浮球",u.Strong,SnapUi.Ink,u.R(17,96,230,28));
            u.Text(g,"悬停展开 3 个快捷功能，点「…」可替换",u.Small,SnapUi.Muted,u.R(17,123,380,25));
            u.Text(g,"历史截图保存路径",u.Strong,SnapUi.Ink,u.R(17,185,230,30));
            u.Box(g,u.R(17,230,460,40),7,SnapUi.Background,SnapUi.Line);
            u.Text(g,"切换后只显示所选目录的记录，不会移动或删除原目录的截图。",u.Small,SnapUi.Muted,u.R(17,274,465,24));
            u.Text(g,"再次编辑",u.Strong,SnapUi.Ink,u.R(17,318,80,25));
            u.Text(g,"标注可以修改，打码和贴画会永久合并。",u.Small,SnapUi.Muted,u.R(111,318,368,25));
        }
    }
}
