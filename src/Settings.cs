using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class SettingsForm : Form
    {
        readonly Bitmap logo = Brand.DrawIcon(128);
        readonly SnapUi u = new SnapUi(564, 582);
        readonly Func<Keys, bool, int, int, string> apply;
        readonly KeyBox key;
        readonly Toggle auto;
        readonly TextBox number;
        readonly Label summary;
        readonly Action capture;
        string warning;
        int savedLimit, savedQuality, quality;
        readonly SnapButton[] choices = new SnapButton[3];
        Keys savedKey;
        bool savedAuto, launching;
        string notice = "";
        public event Action StickersRequested;
        public SettingsForm(Keys hotkey, bool startup, int limit, int quality, string warning, Func<Keys, bool, int, int, string> apply, Action capture, Action history, Action help)
        {
            this.apply = apply;
            this.capture = capture;
            this.warning = warning;
            savedKey = hotkey; savedAuto = startup; savedLimit = limit; savedQuality = this.quality = quality;
            Text = "德芙截图工具";
            AutoScaleMode = AutoScaleMode.None;
            Font = u.Normal;
            BackColor = SnapUi.Background;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(u.P(564), u.P(582));
            DoubleBuffered = true;
            u.Button(this, "开始截图", "snap", "primary", u.R(28, 83, 168, 51), delegate { launching = true; Close(); });
            u.Button(this, "历史截图", "history", "secondary", u.R(208, 83, 158, 51), history);
            u.Button(this, "管理贴画", "sticker", "secondary", u.R(378, 83, 158, 51), delegate { if (StickersRequested != null) StickersRequested(); });
            var card = new Panel { BackColor = Color.White, Bounds = u.R(33,199,498,288) };
            Controls.Add(card);
            card.Paint += DrawItems;
            key = new KeyBox(u, hotkey) { Bounds = u.R(285,17,192,38), AccessibleName = "截图快捷键，按回车或单击后录入" };
            key.Changed += Changed;
            card.Controls.Add(key);
            auto = new Toggle(u) { Checked = startup, Bounds = u.R(431,96,46,25), AccessibleName = "开机自启动" };
            auto.CheckedChanged += delegate { Changed(); }; card.Controls.Add(auto);
            var dec = u.Button(card, "", "minus", "normal", u.R(349,163,34,34), delegate { Step(-1); });
            dec.AccessibleName = "减少保留张数";
            number = new TextBox { Text = limit.ToString(), Font = u.Strong, MaxLength = 3, BorderStyle = BorderStyle.None,
                TextAlign = HorizontalAlignment.Center, ForeColor = SnapUi.Ink, ImeMode = ImeMode.Disable,
                BackColor = Color.White, Width = u.P(46), Left = u.P(390), AccessibleName = "历史保留张数，1 到 100" };
            card.Controls.Add(number);
            number.Top = u.P(180) - number.Height / 2;
            number.TextChanged += delegate { Changed(); };
            number.Enter += delegate { number.SelectAll(); };
            number.KeyPress += delegate(object sender, KeyPressEventArgs e)
            { if (!Char.IsControl(e.KeyChar) && (e.KeyChar < '0' || e.KeyChar > '9')) e.Handled = true; };
            number.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { Step(e.KeyCode == Keys.Up ? 1 : -1); e.SuppressKeyPress = true; }
            };
            u.Button(card, "", "plus", "normal", u.R(443,163,34,34), delegate { Step(1); }).AccessibleName = "增加保留张数";
            string[] qualities = { "原画无损", "清晰均衡", "小巧易读" };
            for (int i = 0; i < choices.Length; i++)
            {
                int j = i;
                choices[i] = u.Button(card, qualities[i], "", i == quality ? "record" : "normal", u.R(220+i*88,233,81,38), delegate {
                    this.quality = j;
                    for (int z = 0; z < choices.Length; z++) choices[z].Highlight(z == j);
                    card.Invalidate(); Changed();
                });
            }
            var save = u.Button(this, "保存设置", "", "primary", u.R(412,516,124,42), delegate { Save(); });
            AcceptButton = save;
            u.Button(this, "使用说明", "help", "flat", u.R(429,24,107,36), help);
            summary = new Label { AutoSize = false, Font = u.Mid, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true,
                Bounds = u.R(28,504,369,65), ForeColor = SnapUi.Muted };
            Controls.Add(summary);
            UpdateState();
        }

        void DrawItems(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            string[] labels = { "截图快捷键", "开机自启动", "保留历史截图", "图像质量" };
            string[] descriptions = { "点击右侧按键，按下新的组合键", "登录 Windows 后自动在后台运行", "保留最近 1–100 张，超出后删除最早的截图",
                quality == 0 ? "保留原始像素，PNG 无损" : quality == 1 ? "PNG / JPEG 择小，轻压缩" : "优化色板或 JPEG，强压缩" };
            for (int i = 0; i < 4; i++)
            {
                int y = i * 72;
                if (i > 0) using (Pen p = new Pen(SnapUi.Line)) g.DrawLine(p, u.P(17), u.P(y), u.P(478), u.P(y));
                u.Text(g, labels[i], u.Strong, SnapUi.Ink, u.R(17,y + 12,245,25));
                u.Text(g, descriptions[i], u.Small, SnapUi.Muted, u.R(17,y + 37,305,23));
            }
            u.Box(g, u.R(387,163,52,34), 7, Color.White, SnapUi.Line);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(logo,u.R(26,18,48,48));
            u.Text(g, "德芙截图工具", u.Title, SnapUi.Ink, u.R(84,19,139,44));
            u.Box(g, u.R(228,30,57,23), 7, Color.FromArgb(230,237,242), Color.Empty);
            u.Text(g, "v1.1.1", u.Small, SnapUi.Muted, u.R(228,30,57,23), ContentAlignment.MiddleCenter);
            u.Text(g, "偏好设置", u.Strong, SnapUi.Ink, u.R(28,154,244,30));
            if (Dirty) u.Text(g, "修改未保存", u.Small, Color.FromArgb(151,99,26), u.R(281,154,254,30), ContentAlignment.MiddleRight);
            u.Box(g, u.R(28,194,508,298), 13, Color.White, SnapUi.Line);
        }

        void Changed() { notice = ""; UpdateState(); }
        void UpdateState()
        {
            if (summary == null) return;
            if (RecordingHotkey) { summary.ForeColor = SnapUi.Dark; summary.Text = "按组合键或功能键，按 Esc 取消录入。"; }
            else if (!String.IsNullOrEmpty(warning) && !Dirty) { summary.ForeColor = SnapUi.Danger; summary.Text = warning; }
            else if (!String.IsNullOrEmpty(notice)) { summary.ForeColor = SnapUi.Dark; summary.Text = notice; }
            else { summary.ForeColor = SnapUi.Muted; summary.Text = "关闭窗口后，仍可从系统托盘打开。"; }
            Invalidate();
        }
        int Limit
        {
            get { int n; return Int32.TryParse(number.Text, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0; }
        }
        bool Dirty { get { return number != null && (Limit != savedLimit || key.Value != savedKey || auto.Checked != savedAuto || savedQuality != quality); } }
        void Step(int d) { number.Text = Math.Min(100, Math.Max(1, Limit + d)).ToString(); }
        bool Save()
        {
            int n = Limit;
            if (n < 1 || n > 100)
            {
                MessageBox.Show(this, "请输入 1 到 100 之间的整数。", "保留历史截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
                number.Focus(); number.SelectAll(); return false;
            }
            if (n < savedLimit && MessageBox.Show(this, "只保留最近 " + n + " 张截图，超出的旧记录会永久删除。要继续吗？", "减少保留张数", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                return false;
            string error;
            try { error = apply(key.Value, auto.Checked, n, quality); }
            catch (Exception ex) { error = ex.Message; }
            if (!String.IsNullOrEmpty(error))
            {
                MessageBox.Show(this, error, "设置未保存", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            savedLimit = n; savedAuto = auto.Checked; savedKey = key.Value; savedQuality = quality;
            number.Text = n.ToString(); warning = ""; notice = "设置已保存。"; UpdateState(); return true;
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && Dirty)
            {
                var answer = MessageBox.Show(this, "设置有改动，是否保存？", "德芙截图工具", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel || (answer == DialogResult.Yes && !Save())) e.Cancel = true;
            }
            base.OnFormClosing(e);
            if (e.Cancel) launching = false;
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (launching) capture();
        }
        public bool RecordingHotkey { get { return key != null && key.Recording; } }
        public void RecordCurrentHotkey() { if (RecordingHotkey) key.Stop(savedKey); }
        protected override bool ProcessCmdKey(ref Message msg, Keys data)
        {
            if (RecordingHotkey)
            {
                var k = data & Keys.KeyCode;
                if (k == Keys.Escape || (k == Keys.Tab && (data & Keys.Modifiers) == Keys.None)) { key.Stop(key.Value); return true; }
                if (k == Keys.ControlKey || k == Keys.Menu || k == Keys.ShiftKey || k == Keys.LWin || k == Keys.RWin ||
                    k == Keys.LControlKey || k == Keys.RControlKey || k == Keys.LMenu || k == Keys.RMenu || k == Keys.LShiftKey || k == Keys.RShiftKey) return true;
                if ((data & Keys.Modifiers) == Keys.None && !(k >= Keys.F1 && k <= Keys.F24) && k != Keys.PrintScreen)
                {
                    summary.ForeColor = SnapUi.Danger;
                    summary.Text = "请同时按住 Ctrl、Alt 或 Shift，也可单独使用功能键。";
                    return true;
                }
                key.Stop(data);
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
            public KeyBox(SnapUi u, Keys value) : base(u, FormatHotkey(value), "", "normal") { Value = value; }
            protected override void OnClick(EventArgs e)
            {
                Focus();
                Recording = true; Text = "请按下快捷键…"; StyleName = "record";
                Changed(); Invalidate(); base.OnClick(e);
            }
            public void Stop(Keys value)
            {
                Value = value; Recording = false; Text = FormatHotkey(value); StyleName = "normal";
                Changed(); Invalidate();
            }
            protected override void OnLostFocus(EventArgs e) { if (Recording) Stop(Value); base.OnLostFocus(e); }
        }
        sealed class Toggle : CheckBox
        {
            readonly SnapUi u;
            public Toggle(SnapUi ui) { u = ui; AutoSize = false; Cursor = Cursors.Hand; DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.Clear(Parent.BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
                u.Box(g, ClientRectangle, 13, Checked ? SnapUi.Accent : Color.FromArgb(183,196,206), Focused && ShowFocusCues ? SnapUi.Dark : Color.Empty);
                int pad = u.P(3), s = Height - 2*pad;
                g.FillEllipse(Brushes.White, Checked ? Width - Height + pad : pad, pad, s, s);
            }
        }
    }
}
