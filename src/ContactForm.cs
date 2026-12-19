using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class ContactForm : Form
    {
        const string Id = "152366112";
        const string LabelText = "作者抖音号：";
        const string Note = "有软件修改建议可以联系作者，如果其他方面的合作请说明来意。";
        readonly SnapUi u = new SnapUi(440, 184);
        readonly Bitmap logo = Brand.DrawIcon(128);
        readonly SnapButton copy;
        readonly TextBox number;

        public ContactForm()
        {
            Text = "联系作者";
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;
            BackColor = Color.White;
            DoubleBuffered = true;
            ClientSize = u.R(0,0,440,184).Size;
            AccessibleDescription = LabelText + Id + "。" + Note;
            copy = u.Button(this,"复制号码","copy","primary",u.R(306,31,112,39),CopyNumber);
            AcceptButton = copy;
            number = new TextBox {
                ReadOnly=true, Text=Id, BackColor=Color.White, ForeColor=SnapUi.Dark,
                BorderStyle=BorderStyle.None, Font=u.Title, Width=u.P(134), Left=u.P(162),
                AccessibleName=LabelText+Id, ShortcutsEnabled=true
            };
            number.Top=u.P(50)-number.Height/2;
            Controls.Add(number);
        }

        void CopyNumber()
        {
            try {
                Clipboard.SetDataObject(Id,true,5,60);
                copy.Text="已复制";
            } catch (System.Runtime.InteropServices.ExternalException) {
                number.Focus(); number.SelectAll();
                copy.Text="重试复制";
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys data)
        {
            if (data==Keys.Escape) { Close(); return true; }
            if (data==(Keys.Control|Keys.C) && (!number.Focused || number.SelectionLength==0)) {
                CopyNumber(); return true;
            }
            return base.ProcessCmdKey(ref msg,data);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(logo,u.R(19,26,48,48));
            u.Text(g,LabelText,u.Normal,SnapUi.Ink,u.R(77,26,85,48));
            u.Box(g,u.R(21,92,397,73),10,SnapUi.Background,SnapUi.Line);
            u.Glyph(g,"info",SnapUi.Dark,u.P(47),u.P(128),21);
            int split=Note.IndexOf('，')+1;
            u.Text(g,Note.Substring(0,split),u.Normal,SnapUi.Ink,u.R(70,104,330,24));
            u.Text(g,Note.Substring(split),u.Normal,SnapUi.Ink,u.R(70,129,330,24));
        }

        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if (disposing) { logo.Dispose(); u.Dispose(); }
        }
    }
}
