using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SettingsForm : Form
    {
        readonly Bitmap logo = Brand.DrawIcon(128);
        readonly SnapUi u = new SnapUi(810, 600);
        readonly Func<Keys, bool, int, int, bool, int, string> apply;
        readonly KeyBox key;
        readonly Toggle auto,pinToggle;
        int pinStyle,savedOffset,savedPercent;
        bool savedHints;
        internal bool PinHints {get;private set;}
        internal void ReflectHiddenHints(){
            // A click on the shelf is saved independently of unapplied form changes.
            savedHints=PinHints=false; UpdateState();
        }
        internal int PinOffset {get;private set;}
        internal int PinPercent {get;private set;}
        internal int PinStyle {get{return pinStyle;}}
        public event Action PinSettingsRequested;
        internal void ReflectPinSettings(PinSettingsForm dialog){
            PinTopmost=dialog.PinTopmost;PinToRack=dialog.PinToRack;
            savedRack=Rack=dialog.RackEnabled;
            savedHints=PinHints=dialog.ShowHints;
            savedStyle=pinStyle=dialog.StyleIndex;
            savedOffset=PinOffset=dialog.TopOffset;
            savedPercent=PinPercent=dialog.ScalePercent;
            savedExtra=DesktopPinOptions.ApplyPinSettings(savedExtra,dialog);
            pinOptions=DesktopPinOptions.Parse(savedExtra.Split('|'));
            savedPins=pinToggle.Checked=true;
            pinToggle.Parent.Invalidate();
            notice="钉图设置已保存并生效。";
            UpdateState();
            if(Dirty && !RecordingHotkey)summary.Text="钉图设置已生效。其他修改请点「保存设置」。";
        }
        bool savedPins;
        int savedStyle;
        readonly TextBox number;
        readonly Label summary;
        string warning;
        int savedLimit, savedQuality, quality;
        readonly SnapButton[] choices = new SnapButton[3];
        Keys savedKey;
        bool savedAuto;
        string notice = "";
        public event Action DelayRequested;
        public event Action DelaySettingsRequested;
        int seconds=3;
        bool useDelay;
        readonly SnapButton timed;
        SnapButton delaySettings;
        internal void ReflectDelay(int value,bool hotkey){
            seconds=value;useDelay=hotkey;
            timed.AccessibleDescription="立即开始 "+seconds+" 秒倒计时，结束后选择截图区域。";
            delaySettings.Text="延时设置  "+seconds+" 秒";
            delaySettings.AccessibleName="延时设置，当前 "+seconds+" 秒";
            if(delayCaption!=null)delayCaption.Text=hotkey?"快捷键也会倒计时":"快捷键仍为立即截图";
        }
        public event Action StickersRequested;
        public event Action ContactRequested;
        public event Action GroupRequested;
        public event Action<string[]> PicturesRequested;
        void Pictures(string[] files) {if(PicturesRequested!=null)PicturesRequested(files);}
        public SettingsForm(Keys hotkey, bool startup, int limit, int quality, string warning, Func<Keys, bool, int, int, bool, int, string> apply, Action capture, Action history, Action help, bool enablePins, int pinStyle,int offset=0,int percent=100,bool hints=true)
        {
            this.apply = apply;
            savedHints=PinHints=hints;
            savedPins=enablePins; savedStyle=this.pinStyle=pinStyle;
            savedOffset=PinOffset=offset;savedPercent=PinPercent=percent;
            this.warning = warning;
            savedKey = hotkey; savedAuto = startup; savedLimit = limit; savedQuality = this.quality = quality;
            Text = "一得截图工具 · 2.1.0 正式版";
            AutoScaleMode=AutoScaleMode.None;Font=u.Normal;BackColor=Color.White;
            StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;ClientSize=u.R(0,0,810,600).Size;DoubleBuffered=true;
            var rail=new SettingsPanel{BackColor=SnapUi.Background,Bounds=u.R(0,0,176,600)};
            Controls.Add(rail);
            rail.Paint+=delegate(object o,PaintEventArgs e){
                e.Graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(logo,u.R(14,20,44,44));
                u.Text(e.Graphics,"一得截图工具",u.Strong,SnapUi.Ink,u.R(65,18,107,25));
                u.Text(e.Graphics,"2.1.0  正式版",u.Small,SnapUi.Muted,u.R(65,43,107,20));
                using(var line=new Pen(SnapUi.Line,Math.Max(1,u.Scale))){
                    e.Graphics.DrawLine(line,rail.Width-1,0,rail.Width-1,rail.Height);
                    e.Graphics.DrawLine(line,u.P(19),u.P(382),u.P(157),u.P(382));
                }
            };
            string[] sections={"通用设置","截图与识别","快捷键","钉图与悬浮球","历史与存储"};
            string[] symbols={"sliders","snap","keys","pin","history"};
            for(int i=0;i<sections.Length;i++){
                int n=i;
                pages[i]=new SettingsPanel{BackColor=Color.White,Bounds=u.R(201,94,584,428),Visible=false,AutoScroll=true};
                Controls.Add(pages[i]);
                nav[i]=u.Button(rail,sections[i],symbols[i],"nav",u.R(12,96+49*i,152,41),delegate{ShowPage(n);});
                nav[i].Font=u.Normal;
            }
            u.Button(rail,"运行日志","info","link",u.R(12,396,152,38),delegate{if(LogsRequested!=null)LogsRequested();});
            u.Button(rail,"使用说明","help","link",u.R(12,439,152,38),help);
            u.Button(rail,"加入群聊","group","link",u.R(12,482,152,38),delegate{if(GroupRequested!=null)GroupRequested();});
            u.Button(rail,"联系作者","contact","link",u.R(12,526,152,38),delegate{if(ContactRequested!=null)ContactRequested();});
            u.Button(this,"开始截图","snap","primary",u.R(202,21,113,48),capture);
            timed=u.Button(this,"延时截图","timer","secondary",u.R(322,21,111,48),delegate{if(DelayRequested!=null)DelayRequested();});
            u.Button(this,"历史截图","history","secondary",u.R(440,21,110,48),history);
            var pictures=u.Button(this,"图片功能","picture","secondary",u.R(557,21,110,48),delegate{Pictures(null);});
            u.Button(this,"管理贴画","sticker","secondary",u.R(674,21,110,48),delegate{if(StickersRequested!=null)StickersRequested();});
            AllowDrop=true;
            DragEnter+=delegate(object sender,DragEventArgs e){
                bool files=e.Data.GetDataPresent(DataFormats.FileDrop);
                e.Effect=files?DragDropEffects.Copy:DragDropEffects.None;
                pictures.Highlight(files);
            };
            DragLeave+=delegate{pictures.Highlight(false);};
            DragDrop+=delegate(object sender,DragEventArgs e){
                pictures.Highlight(false);
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files!=null && files.Length>0)BeginInvoke(new Action(delegate{Pictures(files);}));
            };

            var general=pages[0];
            Header(general,"通用设置");
            Card(general,46,345,120,194,268);
            Row(general,56,"开机自启动","登录 Windows 后在系统托盘中运行");
            auto=Switch(general,66,"开机自启动",startup);
            Row(general,130,"截图快捷键","单击右侧录入新的全局快捷键",355);
            key=new KeyBox(u,hotkey){Bounds=u.R(355,139,221,38),AccessibleName="全局截图快捷键"};
            key.Changed+=Changed;general.Controls.Add(key);
            Row(general,204,"延时截图","");delayCaption=Caption(general,"",14,234,330,21,u.Small,SnapUi.Muted);
            delaySettings=u.Button(general,"延时设置","timer","normal",u.R(397,213,179,38),delegate{if(DelaySettingsRequested!=null)DelaySettingsRequested();});
            Row(general,278,"图像质量","另存时也可指定图片格式",273);
            string[] qualities={"原画无损","清晰均衡","小巧易读"};
            for (int i=0;i<3;i++){
                int j=i;
                choices[i]=u.Button(general,qualities[i],"",i==quality?"record":"normal",u.R(273+103*i,288,97,38),delegate{
                    this.quality=j;for(int k=0;k<3;k++)choices[k].Highlight(j==k);Changed();});
            }
            Note(general,"原画无损保留细线和小字。均衡与小巧模式会优先减小文件体积。",360);
            var storage=pages[4];
            Header(storage,"历史与存储");
            Card(storage,45,314,119,241);
            Row(storage,55,"保留历史截图","所有历史组共用 1–1000 张，达到上限时提醒");
            u.Button(storage,"","minus","normal",u.R(413,66,36,34),delegate{Step(-1);}).AccessibleName="减少保留张数";
            number=new TextBox{Text=limit.ToString(),Font=u.Strong,MaxLength=4,BorderStyle=BorderStyle.FixedSingle,
                TextAlign=HorizontalAlignment.Center,ForeColor=SnapUi.Ink,ImeMode=ImeMode.Disable,
                Bounds=u.R(455,69,78,32),AccessibleName="历史保留张数，1 到 1000"};
            storage.Controls.Add(number);
            u.FrameInput(number,u.R(455,66,78,34));
            number.TextChanged+=delegate{Changed();};number.Enter+=delegate{number.SelectAll();};
            number.KeyPress+=delegate(object sender,KeyPressEventArgs e){if(!Char.IsControl(e.KeyChar)&&!char.IsDigit(e.KeyChar))e.Handled=true;};
            number.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Up ||e.KeyCode==Keys.Down){Step(e.KeyCode==Keys.Up?1:-1);e.SuppressKeyPress=true;}};
            u.Button(storage,"","plus","normal",u.R(540,66,36,34),delegate{Step(1);}).AccessibleName="增加保留张数";
            Row(storage,248,"历史组与命名","按天归档，或在历史截图中新建分组和设置命名");
            u.Button(storage,"管理历史组","history","normal",u.R(426,257,150,38),history);
            Note(storage,"普通标注可以再次编辑。马赛克和遮挡贴画在确认后永久合并。",329);
            var pin=pages[3];Header(pin,"钉图与悬浮球");
            Card(pin,44,389,117,188,258,307,343);
            Row(pin,54,"启用钉图","可从截图工具栏或历史记录钉到桌面或晾衣架");
            pinToggle=Switch(pin,64,"启用钉图",enablePins);
            Row(pin,127,"钉图方式与晾衣架","置顶、阴影、保存历史、截图时隐藏和钉图去向");
            u.Button(pin,"钉图设置","pin","normal",u.R(428,134,148,39),delegate{if(PinSettingsRequested!=null)PinSettingsRequested();});
            var save=u.Button(this,"保存设置","check","primary",u.R(664,541,120,40),delegate{Save();});
            AcceptButton=save;
            summary=Caption(this,"",230,535,423,51,u.Mid,SnapUi.Muted);
            CreateMore(storage);
            ReflectDelay(seconds,useDelay);
            ShowPage(0);
            UpdateState();
        }
        readonly Panel[] pages=new Panel[5];
        readonly SnapButton[] nav=new SnapButton[5];
        Label delayCaption;
        void ShowPage(int i){
            for(int j=0;j<pages.Length;j++){pages[j].Visible=j==i;nav[j].Highlight(i==j);}
            pages[i].BringToFront();pages[i].AutoScrollPosition=Point.Empty;
        }
        sealed class SettingsPanel : Panel
        {
            internal SettingsPanel() { DoubleBuffered=true; }
        }
        void Header(Panel host,string label){Caption(host,label,2,3,391,36,u.Title,SnapUi.Ink);}
        // Paint behind the existing controls, keeping keyboard order and native hit tests intact.
        void Card(Panel host,int top,int bottom,params int[] dividers){
            int width=host==pages[2]?558:584;
            host.Paint+=delegate(object sender,PaintEventArgs e){
                var r=u.R(0,top,width,bottom-top);
                r.Width=Math.Min(host.ClientSize.Width,r.Width);
                r.Offset(host.AutoScrollPosition);
                if(!r.IntersectsWith(e.ClipRectangle))return;
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                u.Box(g,r,11,Color.White,SnapUi.Line);
                using(var line=new Pen(SnapUi.Line,Math.Max(1,u.Scale*.8f))){
                    foreach(int y in dividers){
                        int pos=u.P(y)+host.AutoScrollPosition.Y;
                        g.DrawLine(line,r.Left+u.P(10),pos,r.Right-u.P(10),pos);
                    }
                }
            };
        }
        void Note(Panel host,string text,int top){
            Caption(host,text,27,top,554,28,u.Small,SnapUi.Muted);
            host.Paint+=delegate(object sender,PaintEventArgs e){
                u.Glyph(e.Graphics,"info",SnapUi.Primary,u.P(11),u.P(top+14)+host.AutoScrollPosition.Y,16);
            };
        }
        Label Caption(Control host,string text,int x,int y,int w,int h,Font font,Color color){
            var l=new Label{Text=text,Bounds=u.R(x,y,w,h),Font=font,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true};
            host.Controls.Add(l);return l;
        }
        Toggle Switch(Control host,int y,string name,bool initial){
            var t=new Toggle(u){AccessibleName=name,Bounds=u.R(528,y,46,25),Checked=initial};
            t.CheckedChanged+=delegate{Changed();};host.Controls.Add(t);return t;
        }
        void Row(Control host,int y,string name,string note,int controlStart=413){
            // WinForms labels paint their entire rectangles, including blank space.
            // Keep both label bounds inside their column, even at fractional DPI.
            int available=controlStart-14-14;
            Caption(host,name,14,y+2,Math.Min(240,available),26,u.Strong,SnapUi.Ink);
            if(note.Length>0)Caption(host,note,14,y+29,available,23,u.Small,SnapUi.Muted);
        }
        internal void ReflectLimit(int n){savedLimit=n;number.Text=n.ToString();UpdateState();}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            u.Glyph(e.Graphics,"mouse",SnapUi.Muted,u.P(211),u.P(560),17);
            using(var pen=new Pen(SnapUi.Line)){
                e.Graphics.DrawLine(pen,u.P(176),u.P(85),Width,u.P(85));
                e.Graphics.DrawLine(pen,u.P(176),u.P(526),Width,u.P(526));
            }
        }
        void Changed() { notice = ""; if(key!=null && key.Parent!=null)key.Parent.Invalidate();UpdateState(); }
        void UpdateState()
        {
            if (summary == null) return;
            if (RecordingHotkey) { summary.ForeColor = SnapUi.Dark; summary.Text = "按单键或组合键，按 Esc 取消录入。"; }
            else if (Dirty) { summary.ForeColor = SnapUi.Dark; summary.Text = "修改未保存，请点击右侧「保存设置」。"; }
            else if (!String.IsNullOrEmpty(warning) && !Dirty) { summary.ForeColor = SnapUi.Danger; summary.Text = warning; }
            else if (!String.IsNullOrEmpty(notice)) { summary.ForeColor = SnapUi.Dark; summary.Text = notice; }
            else { summary.ForeColor = SnapUi.Muted; summary.Text = "左键点托盘图标截图，右键进入设置或历史。"; }
            Invalidate();
        }
        int Limit
        {
            get { int n; return Int32.TryParse(number.Text, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0; }
        }
        bool Dirty { get { return number != null && (Limit != savedLimit || key.Value != savedKey || auto.Checked != savedAuto || savedQuality != quality || savedPins != pinToggle.Checked || savedStyle!=pinStyle || savedOffset!=PinOffset || savedPercent!=PinPercent || savedHints!=PinHints || MoreDirty || (savedAccess!=null && savedAccess!=Access.Encode())); } }
        void Step(int d) { number.Text = Math.Min(1000, Math.Max(1, Limit + d)).ToString(); }
        bool Save()
        {
            int n = Limit;
            if (n < 1 || n > 1000)
            {
                MessageBox.Show(this, "请输入 1 到 1000 之间的整数。", "保留历史截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
                number.Focus(); number.SelectAll(); return false;
            }
            string error=Shortcuts.Validate(Bindings,key.Value,ActiveClipboardKey,Access.ActiveHistory,Access.ActiveRack);
            if(error!=null){MessageBox.Show(this,error,"请调整快捷键");return false;}
            try { error = apply(key.Value, auto.Checked, n, quality, pinToggle.Checked, pinStyle); }
            catch (Exception ex) { error = ex.Message; }
            if (!String.IsNullOrEmpty(error))
            {
                MessageBox.Show(this, error, "设置未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            SaveMoreState();savedAccess=Access.Encode();
            savedPins=pinToggle.Checked; savedStyle=pinStyle;savedOffset=PinOffset;savedPercent=PinPercent;savedHints=PinHints;
            savedLimit = n; savedAuto = auto.Checked; savedKey = key.Value; savedQuality = quality;
            number.Text = n.ToString(); warning = ""; notice = "设置已保存。"; UpdateState(); return true;
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && Dirty)
            {
                var answer = MessageBox.Show(this, "设置有改动，是否保存？", "一得截图工具", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel || (answer == DialogResult.Yes && !Save())) e.Cancel = true;
            }
            base.OnFormClosing(e);
        }
        public bool RecordingHotkey { get { return RecordingBox!=null; } }
        public void RecordCurrentHotkey(Keys actual) { if (RecordingHotkey) RecordingBox.Stop(actual); }
        protected override bool ProcessCmdKey(ref Message msg, Keys data)
        {
            if (RecordingHotkey)
            {
                var k = data & Keys.KeyCode;
                if (k == Keys.Escape || (k == Keys.Tab && (data & Keys.Modifiers) == Keys.None)) { RecordingBox.Stop(RecordingBox.Value); return true; }
                if(Shortcuts.IsModifier(k))return true;
                if(!Shortcuts.Valid(data)){
                    summary.ForeColor=SnapUi.Danger;
                    summary.Text="请使用单键或最多两个修饰键的组合，避开系统保留键。";return true;
                }
                RecordingBox.Stop(data);
                return true;
            }
            if (data == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, data);
        }

        public static string FormatHotkey(Keys data)
        {
            if (data == Keys.None) return "未设置";
            string mods = ((data & Keys.Control) != 0 ? "Ctrl + " : "") + ((data & Keys.Alt) != 0 ? "Alt + " : "") + ((data & Keys.Shift) != 0 ? "Shift + " : "");
            var k = data & Keys.KeyCode; string name = k.ToString();
            if (k >= Keys.D0 && k <= Keys.D9) name = ((int)k - (int)Keys.D0).ToString();
            switch(k)
            {
                case Keys.PrintScreen: name = "PrtSc"; break;
                case Keys.Return: name = "Enter"; break;
                case Keys.OemMinus: name = "-"; break;
                case Keys.Oemplus: name = "="; break;
                case Keys.Oemcomma: name = ","; break;
                case Keys.OemPeriod: name = "."; break;
                case Keys.Oem2: name = "/"; break;
                case Keys.Oem3: name = "`"; break;
                case Keys.Oem1: name = ";"; break;
                case Keys.Oem4: name = "["; break;
                case Keys.Oem5: name = "\\"; break;
                case Keys.Oem6: name = "]"; break;
                case Keys.Oem7: name = "'"; break;
                case Keys.Next: name = "PgDn"; break;
                case Keys.Prior: name = "PgUp"; break;
                case Keys.Back: name = "Backspace"; break;
            }
            return mods + name;
        }

        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { logo.Dispose(); u.Dispose(); } }

        sealed class KeyBox : SnapButton
        {
            public bool Recording;
            public Keys Value;
            public event Action Changed;
            public KeyBox(SnapUi u, Keys value) : base(u, FormatHotkey(value), "", "key") { Value = value; }
            protected override void DrawContent(Graphics g,Color ink,bool rail,bool selected)
            {
                if (Recording || Value == Keys.None || !Enabled) { base.DrawContent(g,ink,rail,selected); return; }
                var names=Text.Split(new[]{" + "},StringSplitOptions.None);
                int gap=U.P(20),total=gap*(names.Length-1),h=U.P(24);
                var widths=new int[names.Length];
                for(int i=0;i<names.Length;i++){
                    int text=TextRenderer.MeasureText(names[i],U.KeysFont,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix).Width;
                    widths[i]=Math.Max(U.P(30),text+U.P(16));
                    total+=widths[i];
                }
                if(total>Width-U.P(8)){base.DrawContent(g,ink,rail,selected);return;}
                int x=(Width-total)/2;
                for(int i=0;i<names.Length;i++){
                    if(i>0)U.Text(g,"+",U.Mid,SnapUi.Muted,new Rectangle(x-gap,0,gap,Height),ContentAlignment.MiddleCenter);
                    var r=new Rectangle(x,(Height-h)/2,widths[i],h);
                    U.Box(g,r,5,Color.White,SnapUi.Line);
                    U.Text(g,names[i],U.KeysFont,ink,r,ContentAlignment.MiddleCenter);
                    x+=widths[i]+gap;
                }
            }
            protected override void OnClick(EventArgs e)
            {
                Focus();
                Recording = true; Text = "请按下快捷键…"; StyleName = "record";
                Changed(); Invalidate(); base.OnClick(e);
            }
            public void Stop(Keys value)
            {
                Value = value; Recording = false; Text = FormatHotkey(value); StyleName = "key";
                Changed(); Invalidate();
            }
            protected override void OnLostFocus(EventArgs e) { if (Recording) Stop(Value); base.OnLostFocus(e); }
        }
        internal sealed class Toggle : CheckBox
        {
            readonly SnapUi u;
            readonly SnapHover hover;
            public Toggle(SnapUi ui) { u = ui; hover=new SnapHover(this); AutoSize = false; Cursor = Cursors.Hand; DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
                var fill=Checked ? SnapUi.Mix(SnapUi.Accent,SnapUi.Primary,hover.Value)
                    : SnapUi.Mix(SnapUi.Muted,SnapUi.Ink,hover.Value);
                var ring=Focused && ShowFocusCues?SnapUi.Dark:SnapUi.Mix(BackColor,SnapUi.Mint,hover.Value);
                u.Box(g,ClientRectangle,14,ring,Color.Empty);
                int inset=Math.Max(1,u.P(2));
                u.Box(g,Rectangle.Inflate(ClientRectangle,-inset,-inset),12,Enabled?fill:SnapUi.Line,Color.Empty);
                int pad = inset+u.P(3), s = Height - 2*pad;
                g.FillEllipse(Brushes.White, Checked ? Width - Height + pad : pad, pad, s, s);
            }
        }
    }
}
