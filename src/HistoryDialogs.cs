using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    // Retain the native range, keyboard and accessibility provider. High contrast
    // delegates painting and marquee handling to the system progress control.
    internal sealed class SnapProgress : ProgressBar
    {
        readonly Timer pulse;
        public SnapProgress(string label,bool marquee)
        {
            AccessibleName=label;
            if(marquee)Style=ProgressBarStyle.Marquee;
            if(SystemInformation.HighContrast)return;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            BackColor=SnapUi.Surface;
            if(!marquee)return;
            MarqueeAnimationSpeed=0;
            pulse=new Timer { Interval=32 };
            pulse.Tick+=delegate{Invalidate();};
            VisibleChanged+=delegate{SyncMotion();};
            HandleCreated+=delegate{SyncMotion();};
            HandleDestroyed+=delegate{pulse.Stop();};
        }
        void SyncMotion()
        {
            pulse.Enabled=Visible && IsHandleCreated && !Disposing && SystemInformation.UIEffectsEnabled;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if(!GetStyle(ControlStyles.UserPaint)){base.OnPaint(e);return;}
            var g=e.Graphics;
            g.Clear(BackColor);
            using(var track=new SolidBrush(SnapUi.Mint))g.FillRectangle(track,ClientRectangle);
            int x=0,w=(int)Math.Round(Width*(double)(Value-Minimum)/Math.Max(1,Maximum-Minimum));
            if(pulse!=null){
                w=Math.Max(1,Width/3);
                x=pulse.Enabled?(int)((Width-w)*(.5-.5*Math.Cos(Environment.TickCount*.004))):(Width-w)/2;
            }
            using(var fill=new SolidBrush(SnapUi.Primary))g.FillRectangle(fill,x,0,w,Height);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && pulse!=null)pulse.Stop();
            base.Dispose(disposing);
            if(disposing && pulse!=null)pulse.Dispose();
        }
    }

    internal sealed partial class HistoryStore
    {
        internal bool ConfirmTrim(IWin32Window owner,int limit,Migration migration=null)
        {
            CheckLimit(limit);
            if(limit==0)return true;
            try {
                int count=migration==null?List().Length:migration.CombinedCount;
                string prefix=migration==null?"此目录有 ":"合并新旧目录后共有 ";
                return count<=limit || SnapPrompt.Show(owner,prefix+count+" 张历史截图，保存后将永久删除最早的 "+
                    (count-limit)+" 张及其可编辑标注。确定继续吗？","调整历史保留数量",
                    MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK;
            }catch(Exception ex){
                AppLog.Fault("检查历史上限",ex);
                SnapPrompt.Show(owner,"历史目录无法读取。请检查目录权限或更换保存位置。","历史截图",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return false;
            }
        }

        // Called only on the UI thread after the clipboard has been handled.
        // Cancelling skips history; it must not cancel a clipboard copy or pin.
        internal string AddInteractive(byte[] bytes,int limit,IWin32Window owner,Action<int> saveLimit)
        {
            CheckLimit(limit);
            if(limit==0)return null;
            while(!AutoTrim){
                int count=List().Length;
                if(count<limit)break;
                using(var prompt=new HistoryCapacity(count,limit)){
                    var answer=prompt.ShowDialog(owner);
                    if(answer==DialogResult.Retry){
                        using(var manage=new HistoryForm(this,null,true))manage.ShowDialog(owner);
                        continue;
                    }
                    if(answer==DialogResult.Yes){
                        int requested=prompt.NewLimit;
                        saveLimit(requested);
                        limit=requested;
                    }else if(answer==DialogResult.OK){
                        if(prompt.Remember)Configure("",RuleFor(""),false,false,true);
                    }else return null;
                }
                break;
            }
            return Add(bytes,limit);
        }
    }

    // A modal progress window keeps the settings form responsive while copying
    // large histories. Do not let a second screenshot edit either index.
    internal sealed class HistoryTransfer : SnapForm
    {
        readonly HistoryStore.Migration move;
        readonly Action commit;
        readonly ProgressBar bar;
        readonly Label text;
        readonly Timer tick=new Timer{Interval=100};
        bool finished;
        Exception failure;
        HistoryTransfer(HistoryStore.Migration migration,Action commitSettings)
        {
            move=migration;commit=commitSettings;
            Text="迁移历史截图";
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            ShowInTaskbar=ControlBox=false;
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
            ClientSize=new Size(398,100);
            BackColor=SnapUi.Surface;
            text=new Label{Bounds=new Rectangle(20,16,358,27),ForeColor=SnapUi.Ink,TextAlign=ContentAlignment.MiddleLeft};
            bar=new SnapProgress("历史截图迁移进度",false){Bounds=new Rectangle(20,60,358,8),Maximum=Math.Max(1,move.Count)};
            Controls.Add(text);Controls.Add(bar);
            tick.Tick+=delegate{UpdateProgress();};
            UpdateProgress();
        }
        void UpdateProgress()
        {
            bar.Value=move.Progress;
            bar.Invalidate();
            text.Text=bar.Value<move.Count?"正在迁移历史截图和标注   "+bar.Value+" / "+move.Count:"正在校验历史并更新设置…";
        }
        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);tick.Start();
            try{await System.Threading.Tasks.Task.Run(delegate{move.Execute(commit);});}
            catch(Exception ex){failure=ex;}
            finally{tick.Stop();finished=true;Close();}
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(!finished)e.Cancel=true;
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing){if(disposing)tick.Dispose();base.Dispose(disposing);}
        internal static void Run(IWin32Window owner,HistoryStore.Migration migration,Action commitSettings)
        {
            using(var window=new HistoryTransfer(migration,commitSettings)){
                window.ShowDialog(owner);
                if(window.failure!=null)throw window.failure;
                if(!window.finished)throw new IOException("未能开始迁移。");
            }
        }
    }

    internal sealed class HistoryCapacity : SnapForm
    {
        readonly SnapUi u=new SnapUi(488,308);
        readonly CheckBox remember;
        readonly NumericUpDown limit;
        internal int NewLimit { get{return (int)limit.Value;} }
        internal bool Remember { get{return remember.Checked;} }
        internal HistoryCapacity(int count,int maximum)
        {
            AutoScaleMode=AutoScaleMode.None;
            ClientSize=u.R(0,0,488,308).Size;
            Text="历史截图";FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterScreen;
            ShowInTaskbar=MinimizeBox=MaximizeBox=false;
            BackColor=SnapUi.Surface;
            LabelAt("历史截图已达上限",u.Title,18,13,455,37);
            LabelAt("已保留 "+count+" 张，上限 "+maximum+" 张。这次保存需要清理最早的 "+(count+1-maximum)+" 张。",u.Normal,19,56,454,29);
            LabelAt((count<HistoryStore.MaxCount?"可提高上限":"已达最大上限")+"，也可设为 0 停止新增，保留已有截图和标注。",u.Mid,19,85,455,28);
            LabelAt("保留上限",u.Mid,19,129,110,30);
            limit=new NumericUpDown{Minimum=0,Maximum=HistoryStore.MaxCount,
                Value=Math.Min(HistoryStore.MaxCount,Math.Max(count+1,maximum*2)),Font=u.Normal,
                Bounds=u.R(137,129,110,31),AccessibleName="更改历史保留上限，设为 0 停止新增"};
            Controls.Add(limit);
            var apply=u.Button(this,"应用新上限","","normal",u.R(263,123,201,40),delegate{
                if(NewLimit==0 || NewLimit>count)DialogResult=DialogResult.Yes;
            });
            remember=new CheckBox{Text="以后自动清理最早的截图，不再弹窗",Font=u.Mid,ForeColor=SnapUi.Ink,Bounds=u.R(20,178,451,37),Cursor=Cursors.Hand};
            remember.MouseEnter+=delegate{remember.ForeColor=SnapUi.Dark;};
            remember.MouseLeave+=delegate{remember.ForeColor=SnapUi.Ink;};
            Controls.Add(remember);
            CancelButton=u.Button(this,"本次不保存","","flat",u.R(16,245,121,41),delegate{DialogResult=DialogResult.Cancel;});
            u.Button(this,"手动清理","","normal",u.R(150,245,122,41),delegate{DialogResult=DialogResult.Retry;});
            var cleanup=u.Button(this,"清理最早并保存","","primary",u.R(283,245,181,41),delegate{DialogResult=DialogResult.OK;});
            // Track typed input as well as the arrows. At the 1000-image
            // ceiling, zero is still available without deleting anything.
            Action update=delegate{
                int n;
                bool valid=Int32.TryParse(limit.Text,out n) && n>=0 && n<=HistoryStore.MaxCount;
                bool pause=valid && n==0;
                apply.Text=pause?"停止新增历史":"更改上限并保存";
                apply.Enabled=valid && (pause || n>count);
                remember.Enabled=cleanup.Enabled=!pause;
            };
            limit.TextChanged+=delegate{update();};
            update();
        }
        void LabelAt(string text,Font font,int x,int y,int w,int h)
        {
            Controls.Add(new Label{Text=text,Font=font,ForeColor=font==u.Mid?SnapUi.Muted:SnapUi.Ink,TextAlign=ContentAlignment.MiddleLeft,
                UseMnemonic=false,Bounds=u.R(x,y,w,h)});
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using(var pen=new Pen(SnapUi.Line))e.Graphics.DrawLine(pen,0,u.P(227),Width,u.P(227));
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)u.Dispose();}
    }

    internal sealed class HistoryRules : SnapForm
    {
        readonly SnapUi u=new SnapUi(550,510);
        readonly TextBox name,pattern;
        readonly ComboBox groups;
        readonly CheckBox inherit,activate,automatic;
        readonly Label sample,caption;
        readonly SnapButton remove,createGroup;
        readonly Label feedback;
        internal bool Updated {get;private set;}
        HistoryStore store;
        internal void SetStore(HistoryStore value){store=value;Preview();}
        readonly string[] custom;
        readonly Panel tokens;
        bool loading;
        bool NewGroup {get{return groups.SelectedIndex==custom.Length+1;}}
        bool Daily {get{return groups.SelectedIndex==0;}}
        string NameKey {get{return Daily?"":NewGroup?name.Text.Trim():custom[groups.SelectedIndex-1];}}
        string Rule {get{return !Daily&&inherit.Checked?"":pattern.Text;}}
        internal HistoryRules(HistoryStore store,bool create,string initial=null)
        {
            this.store=store;custom=store.CustomGroups();
            AutoScaleMode=AutoScaleMode.None;
            ClientSize=u.R(0,0,550,510).Size;Text="历史组与命名规则";
            BackColor=SnapUi.Surface;StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            ShowInTaskbar=MinimizeBox=MaximizeBox=false;
            LabelAt("历史组",u.Strong,22,18,84,33);
            groups=new ComboBox{Font=u.Normal,ForeColor=SnapUi.Ink,Cursor=Cursors.Hand,DropDownStyle=ComboBoxStyle.DropDownList,Bounds=u.R(109,20,418,31),AccessibleName="选择历史组"};
            groups.Items.Add("按日期自动分组  ·  全局命名规则");
            foreach(string g in custom)groups.Items.Add(g);
            groups.Items.Add("＋ 新建历史组");
            Controls.Add(groups);
            name=new TextBox{Font=u.Normal,MaxLength=36,Bounds=u.R(119,68,398,26),AccessibleName="新组名称"};
            Controls.Add(name);
            StyleField(name);
            caption=LabelAt("组名",u.Mid,22,62,82,31);
            activate=Check("接下来的截图保存到此组",22,107,493);
            LabelAt("文件命名",u.Strong,22,154,117,32);
            inherit=Check("跟随全局规则",330,153,197);
            pattern=new TextBox{Font=u.Normal,MaxLength=100,Bounds=u.R(32,198,485,24),AccessibleName="规则，可直接输入自定义文字"};
            Controls.Add(pattern);
            StyleField(pattern);
            tokens=new Panel{Bounds=u.R(22,231,505,77)};
            Controls.Add(tokens);
            int i=0;
            foreach(string field in new[]{"日期","时间","序号","数字","组名","年","月","日","_","-","·","恢复默认"}){
                string token=field;
                int x=i%6*84,y=i/6*39;
                u.Button(tokens,field,"","normal",u.R(x,y,79,33),delegate{
                    if(token=="恢复默认")pattern.Text=HistoryStore.DefaultRule;
                    else pattern.SelectedText=token=="_"||token=="-"||token=="·"?token:"{"+token+"}";
                    pattern.Focus();
                });
                i++;
            }
            sample=LabelAt("",u.Strong,22,310,505,33);
            sample.BackColor=SnapUi.Hover;sample.Padding=new Padding(u.P(9),0,0,0);
            LabelAt("可混排文字和字段。序号从 001 开始，数字从 1 开始，每组单独计数。",u.Small,22,345,508,24);
            feedback=LabelAt("",u.Small,22,371,508,25);
            automatic=Check("达到上限时自动清理最早的截图，不再弹窗",22,401,504);
            automatic.Checked=store.AutoTrim;
            remove=u.Button(this,"删除空组","","danger",u.R(14,451,112,40),Forget);
            CancelButton=u.Button(this,"关闭","","normal",u.R(285,451,99,40),Close);
            createGroup=u.Button(this,"新建历史组","check","primary",u.R(394,451,133,40),delegate{Save(false);});
            groups.SelectedIndexChanged+=delegate{UpdateGroup();};
            inherit.CheckedChanged+=delegate{if(!loading){loading=true;try{if(inherit.Checked)pattern.Text=store.RuleFor("");}finally{loading=false;}ApplyRule();}};
            pattern.TextChanged+=delegate{ApplyRule();};name.TextChanged+=delegate{Preview();};
            activate.CheckedChanged+=delegate{ApplyRule();};
            automatic.CheckedChanged+=delegate{
                if(loading)return;
                try{
                    store.Configure("",store.RuleFor(""),false,false,automatic.Checked);
                    Updated=true;
                }catch(Exception ex){
                    loading=true;automatic.Checked=!automatic.Checked;loading=false;
                    feedback.ForeColor=SnapUi.Danger;feedback.Text="自动清理未更改。"+ex.Message;
                }
            };
            groups.SelectedIndex=create?groups.Items.Count-1:1+Array.IndexOf(custom,initial??store.Active);
            Shown+=delegate{if(NewGroup)name.Focus();};
        }
        void StyleField(TextBox field)
        {
            field.BorderStyle=BorderStyle.None;
            field.ForeColor=SnapUi.Ink;
            field.MouseEnter+=delegate{if(!field.Focused)field.BackColor=SnapUi.Hover;Invalidate();};
            field.MouseLeave+=delegate{field.BackColor=SnapUi.Surface;Invalidate();};
            field.GotFocus+=delegate{field.BackColor=SnapUi.Surface;Invalidate();};
            field.LostFocus+=delegate{Invalidate();};
        }
        void PaintField(Graphics g,TextBox field,Rectangle bounds)
        {
            if(!field.Visible)return;
            u.Box(g,bounds,7,field.BackColor,field.Focused?SnapUi.Accent:SnapUi.Line);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var pen=new Pen(SnapUi.Line)){
                g.DrawLine(pen,u.P(22),u.P(145),Width-u.P(22),u.P(145));
                g.DrawLine(pen,0,u.P(440),Width,u.P(440));
            }
            PaintField(g,name,u.R(109,61,418,34));
            PaintField(g,pattern,u.R(22,191,505,34));
        }
        Label LabelAt(string text,Font font,int x,int y,int w,int h)
        {
            var label=new Label{Text=text,Font=font,AutoEllipsis=true,ForeColor=font==u.Small?SnapUi.Muted:SnapUi.Ink,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,Bounds=u.R(x,y,w,h)};
            Controls.Add(label);return label;
        }
        CheckBox Check(string text,int x,int y,int w)
        {
            var box=new CheckBox{Text=text,Font=u.Mid,ForeColor=SnapUi.Ink,Bounds=u.R(x,y,w,32),Cursor=Cursors.Hand};
            box.MouseEnter+=delegate{box.ForeColor=SnapUi.Dark;};
            box.MouseLeave+=delegate{box.ForeColor=SnapUi.Ink;};
            Controls.Add(box);return box;
        }
        void UpdateGroup()
        {
            loading=true;
            name.Visible=NewGroup;
            Invalidate();
            caption.Bounds=u.R(22,62,NewGroup?84:502,31);
            caption.Text=NewGroup?"组名":Daily?"每天创建日期组，新组默认沿用此规则。":"当前组「"+NameKey+"」  ·  可单独设置或跟随全局规则";
            if(NewGroup)name.Clear();
            remove.Visible=!NewGroup&&!Daily;
            createGroup.Visible=NewGroup;
            AcceptButton=NewGroup?(IButtonControl)createGroup:CancelButton;
            feedback.ForeColor=SnapUi.Muted;
            feedback.Text=NewGroup?"填好组名和规则，点「新建历史组」创建。":"修改有效的命名规则或切换保存组后自动生效。";
            activate.Text=Daily?"接下来的截图按日期自动分组":"接下来的截图保存到此组";
            activate.Checked=NewGroup||store.Active==NameKey;
            activate.Enabled=NewGroup||store.Active!=NameKey;
            string value=NewGroup?"":store.RuleFor(NameKey);
            inherit.Visible=!Daily;inherit.Checked=!Daily&&value=="";
            pattern.Text=value==""?store.RuleFor(""):value;
            loading=false;Preview();
        }
        void Preview()
        {
            if(loading)return;
            // A capture disables the whole window. An inherited Enabled=false
            // must not discard a partially typed rule when the list refreshes.
            bool own=Daily||!inherit.Checked;
            pattern.Enabled=tokens.Enabled=own;
            if(!own)pattern.Text=store.RuleFor("");
            try{
                string key=Daily?HistoryStore.Day(DateTime.Now):NameKey;
                if(key=="")key="新组";
                string value=HistoryStore.Render(pattern.Text,key,DateTime.Now,store.Next(key));
                sample.ForeColor=SnapUi.Dark;
                sample.Text="示例   "+value+".png";
            }catch(ArgumentException ex){sample.ForeColor=SnapUi.Danger;sample.Text=ex.Message;}
        }
        void ApplyRule(){
            if(loading)return;
            Preview();
            if(NewGroup)return;
            try{
                if((Daily || !inherit.Checked) && pattern.Text.Length==0)throw new ArgumentException("请输入文件命名规则。");
                store.Configure(NameKey,Rule,activate.Checked,false,automatic.Checked);
                activate.Enabled=store.Active!=NameKey;
                Updated=true;
                feedback.ForeColor=SnapUi.Muted;feedback.Text="已自动保存，下一张截图使用当前保存组的规则。";
            }catch(Exception ex){
                loading=true;
                try{activate.Checked=store.Active==NameKey;}finally{loading=false;}
                feedback.ForeColor=SnapUi.Danger;feedback.Text="仍用上次的设置。"+ex.Message;
            }
        }
        void Forget()
        {
            if(SnapPrompt.Show(this,"删除此空组的命名设置？若它是当前组，之后将自动按日期分组。","删除空组",
                MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK)Save(true);
        }
        void Save(bool forget)
        {
            try{
                if(NewGroup&&Array.Exists(custom,s=>String.Equals(s,NameKey,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("这个组名已被使用。");
                if(NewGroup&&!HistoryStore.CustomName(NameKey))throw new ArgumentException("请输入有效组名。不可留空，也不能与日期组名称相同。");
                if((Daily||!inherit.Checked)&&pattern.Text.Length==0&&!forget)throw new ArgumentException("请输入文件命名规则。");
                store.Configure(NameKey,Rule,activate.Checked,forget,automatic.Checked);
                Updated=true;
                DialogResult=DialogResult.OK;
                if(!Modal)Close();
            }catch(Exception ex){SnapPrompt.Show(this,ex.Message,"历史组设置未保存",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)u.Dispose();}
    }
}
