using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    // The text shipped with the installer and the in-app manual have one source.
    internal sealed class GuideForm : SnapForm
    {
        readonly SnapUi u=new SnapUi(854,622);
        readonly List<Topic> topics=new List<Topic>();
        readonly Panel navigation,body;
        readonly TextBox query;
        readonly Label status;
        int page;
        sealed class Topic {
            internal string Name;
            internal SnapButton Button;
            internal readonly List<string> Lines=new List<string>();
            internal bool Hit(string text){
                return Name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0 ||
                    Lines.Exists(s=>s.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0);
            }
        }
        void LoadGuide(){
            using(var source=typeof(GuideForm).Assembly.GetManifestResourceStream("Defu.Guide.txt"))
            using(var reader=new StreamReader(source)){
                string line;Topic current=null;
                while((line=reader.ReadLine())!=null){
                    line=line.Trim();
                    if(line.Length==0)continue;
                    if(line.StartsWith("【") && line.EndsWith("】")){
                        current=new Topic{Name=line.Substring(1,line.Length-2)};
                        topics.Add(current);
                    }else if(current!=null)current.Lines.Add(line);
                }
            }
            foreach(var item in topics)
                if(item.Lines.Count==0 || item.Lines.Count%2!=0)throw new InvalidDataException("请检查使用说明的标题和内容。");
        }
        public GuideForm(){
            Text="使用说明 · 一得截图工具";
            StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            AutoScaleMode=AutoScaleMode.None;ClientSize=u.R(0,0,854,622).Size;
            MinimizeBox=MaximizeBox=ShowInTaskbar=false;DoubleBuffered=true;BackColor=SnapUi.Background;
            LoadGuide();
            LabelAt(this,"使用说明",u.Title,SnapUi.Ink,u.R(22,10,175,52));
            LabelAt(this,"搜索功能",u.Mid,SnapUi.Muted,u.R(241,15,73,44));
            query=new TextBox{Font=u.Normal,BorderStyle=BorderStyle.FixedSingle,AccessibleName="查找功能或快捷键",MaxLength=70};
            query.Width=u.P(283);query.Location=new Point(u.P(317),u.P(37)-query.Height/2);Controls.Add(query);
            u.Button(this,"清空","","flat",u.R(610,16,65,41),delegate{query.Clear();query.Focus();});
            CancelButton=u.Button(this,"关闭","","normal",u.R(729,16,103,41),Close);
            navigation=new Panel{AutoScroll=true,Bounds=u.R(18,75,210,532),BackColor=SnapUi.Background};
            body=new Panel{AutoScroll=true,Bounds=u.R(238,75,596,495),BackColor=SnapUi.Surface};
            Controls.Add(navigation);Controls.Add(body);
            status=LabelAt(this,"",u.Mid,SnapUi.Muted,u.R(246,573,582,38));
            for(int i=0;i<topics.Count;i++){
                int index=i;
                var item=topics[i];
                item.Button=u.Button(navigation,item.Name,"","normal",u.R(0,i*33,186,30),delegate{SelectTopic(index);});
            }
            query.TextChanged+=delegate{Filter();};
            Filter();
        }
        Label LabelAt(Control host,string text,Font font,Color ink,Rectangle bounds){
            var label=new Label{Text=text,Font=font,ForeColor=ink,UseMnemonic=false,Bounds=bounds,
                AutoSize=false,BackColor=host.BackColor,TextAlign=ContentAlignment.MiddleLeft};
            host.Controls.Add(label);return label;
        }
        void Filter(){
            var key=query.Text.Trim();int first=-1,found=0;
            navigation.SuspendLayout();
            navigation.AutoScrollPosition=Point.Empty;
            for(int i=0;i<topics.Count;i++){
                var item=topics[i];bool hit=item.Hit(key);
                item.Button.Visible=hit;
                if(hit){
                    if(first<0)first=i;
                    item.Button.Top=u.P(found++*33);
                }
            }
            navigation.ResumeLayout(true);
            status.Text=key.Length==0?"Ctrl + F 查找功能。说明采用默认按键，已修改时以设置为准。":
                "找到 "+found+" 个相关章节。清空搜索可显示完整目录。";
            SelectTopic(first);
        }
        void SelectTopic(int index){
            page=index;
            for(int i=0;i<topics.Count;i++)topics[i].Button.Highlight(i==page);
            body.SuspendLayout();
            try{
                body.AutoScrollPosition=Point.Empty;body.AutoScrollMinSize=Size.Empty;
                while(body.Controls.Count>0)body.Controls[0].Dispose();
                if(page<0){
                    LabelAt(body,"没有找到相关功能。试试「钉图」「延时」或「文字」。",u.Normal,SnapUi.Muted,u.R(25,15,532,66));
                    return;
                }
                var topic=topics[page];
                LabelAt(body,topic.Name,u.Title,SnapUi.Ink,u.R(23,14,526,39));
                int top=u.P(66),width=u.P(528);
                string key=query.Text.Trim();
                bool all=topic.Name.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0;
                for(int i=0;i<topic.Lines.Count;i+=2){
                    string title=topic.Lines[i],text=topic.Lines[i+1];
                    if(!all && (title+text).IndexOf(key,StringComparison.OrdinalIgnoreCase)<0)continue;
                    LabelAt(body,title,u.Strong,SnapUi.Dark,new Rectangle(u.P(25),top,width,u.P(26)));
                    top+=u.P(30);
                    var size=TextRenderer.MeasureText(text,u.Normal,new Size(width-u.P(10),Int32.MaxValue),
                        TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl);
                    int height=size.Height+u.P(6);
                    LabelAt(body,text,u.Normal,SnapUi.Ink,new Rectangle(u.P(25),top,width,height)).TextAlign=ContentAlignment.TopLeft;
                    top+=height+u.P(18);
                }
                body.AutoScrollMinSize=new Size(0,top);
            }finally{body.ResumeLayout(true);}
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys data){
            if(data==(Keys.Control|Keys.F)){query.Focus();query.SelectAll();return true;}
            if(data==Keys.Escape && query.Text.Length!=0){query.Clear();return true;}
            return base.ProcessCmdKey(ref msg,data);
        }
        protected override void Dispose(bool d){base.Dispose(d);if(d)u.Dispose();}
    }
}
