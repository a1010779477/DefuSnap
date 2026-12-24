using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class SnapPrompt
    {
        internal static DialogResult Show(IWin32Window owner, string text, string caption,
            MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
            MessageBoxDefaultButton first = MessageBoxDefaultButton.Button1)
        {
            if (!AppTheme.Dark || SystemInformation.HighContrast ||
                Thread.CurrentThread.GetApartmentState() != ApartmentState.STA ||
                (buttons != MessageBoxButtons.OK && buttons != MessageBoxButtons.OKCancel))
                return MessageBox.Show(owner, text, caption, buttons, icon, first);

            using (var dialog = new Prompt(text, caption, buttons, icon, first))
            {
                if (owner == null) dialog.StartPosition = FormStartPosition.CenterScreen;
                DialogResult result = dialog.ShowDialog(owner);
                // The native OK-only box also returns OK for Esc and the title-bar X.
                return buttons == MessageBoxButtons.OK ? DialogResult.OK : result;
            }
        }

        internal sealed class Prompt : SnapForm
        {
            readonly SnapUi ui = new SnapUi(470, 380);
            readonly TextBox body;
            readonly Icon symbol;
            readonly bool choice;

            internal Prompt(string text, string caption, MessageBoxButtons buttons,
                            MessageBoxIcon icon, MessageBoxDefaultButton first)
            {
                Text = caption;
                AutoScaleMode = AutoScaleMode.None;
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MinimizeBox = MaximizeBox = ShowInTaskbar = ShowIcon = false;
                BackColor = SnapUi.Surface;
                AccessibleRole = AccessibleRole.Alert;
                choice = buttons == MessageBoxButtons.OKCancel;
                if (icon == MessageBoxIcon.Warning) symbol = SystemIcons.Warning;
                else if (icon == MessageBoxIcon.Question) symbol = SystemIcons.Question;
                else if (icon == MessageBoxIcon.Error) symbol = SystemIcons.Error;
                else if (icon == MessageBoxIcon.Information) symbol = SystemIcons.Information;

                string message = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
                int left = ui.P(symbol == null ? 22 : 70);
                int width = ui.P(470) - left - ui.P(22);
                int measured = TextRenderer.MeasureText(message, ui.Normal, new Size(width-ui.P(8), Int32.MaxValue),
                    TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
                int height = Math.Max(ui.P(38), Math.Min(ui.P(264), measured+ui.P(8)));
                int top = ui.P(24);
                body = new TextBox {
                    Text = message, Multiline = true, ReadOnly = true, WordWrap = true,
                    BorderStyle = BorderStyle.None, Font = ui.Normal, TabStop = false,
                    AccessibleName = caption, ForeColor = SnapUi.Ink, BackColor = SnapUi.Surface,
                    ScrollBars = measured+ui.P(8)>height ? ScrollBars.Vertical : ScrollBars.None,
                    Bounds = new Rectangle(left, top, width, height)
                };
                Controls.Add(body);
                int y = body.Bottom + ui.P(18);
                ClientSize = new Size(ui.P(470), y + ui.P(57));
                bool cancelFirst = choice && first == MessageBoxDefaultButton.Button2;
                var ok = AddButton("确定", choice ? 244 : 350, y, DialogResult.OK, !cancelFirst);
                var cancel = choice ? AddButton("取消", 350, y, DialogResult.Cancel, cancelFirst) : ok;
                CancelButton = cancel;
                AcceptButton = cancelFirst ? cancel : ok;
                ActiveControl = (Control)AcceptButton;
            }

            SnapButton AddButton(string caption, int x, int y, DialogResult result, bool primary)
            {
                var button = new SnapButton(ui, caption, "", primary ? "primary" : "normal") {
                    Bounds = new Rectangle(ui.P(x), y, ui.P(98), ui.P(37)), DialogResult = result
                };
                Controls.Add(button);
                return button;
            }

            internal string CopyText()
            {
                const string rule = "\r\n---------------------------\r\n";
                return "---------------------------\r\n" + Text + rule + body.Text + rule +
                    (choice ? "确定   取消" : "确定") + rule;
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData != (Keys.Control | Keys.C)) return base.ProcessCmdKey(ref msg,keyData);
                try { Clipboard.SetDataObject(body.SelectionLength > 0 ? body.SelectedText : CopyText(), true, 5, 50); }
                catch (System.Runtime.InteropServices.ExternalException) { /* Clipboard is busy. */ }
                return true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (symbol != null) e.Graphics.DrawIcon(symbol, ui.R(22,20,32,32));
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing) ui.Dispose();
            }
        }
    }
}
