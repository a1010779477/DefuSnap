using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestTheme220
    {
        const BindingFlags Local = BindingFlags.Instance | BindingFlags.NonPublic;
        static void Check(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException("Theme: " + what);
        }

        // A child Form exercises the same live update as the real settings
        // window without opening any top-level window or registering hotkeys.
        static void Toggle()
        {
            using (var host = new Panel { Size = new Size(1000, 800) })
            using (var settings = new SettingsForm(Keys.Alt|Keys.F8, false, 83, 1, null,
                    delegate { throw new Exception("Changing colours must not apply settings"); },
                    delegate {}, delegate {}, delegate {}, true, 0))
            {
                settings.TopLevel = false;
                settings.FormBorderStyle = FormBorderStyle.None;
                host.Controls.Add(settings);
                settings.Visible = true;
                settings.CreateControl();
                var pages = (Panel[])typeof(SettingsForm).GetField("pages", Local).GetValue(settings);
                var number = (TextBox)typeof(SettingsForm).GetField("number", Local).GetValue(settings);
                var label = (Label)typeof(SettingsForm).GetField("summary", Local).GetValue(settings);
                Rectangle original = number.Bounds;
                IntPtr window = settings.Handle;
                foreach (bool night in new[] { true, false, true })
                {
                    AppTheme.SetDark(night);
                    Check(settings.BackColor == SnapUi.Surface && settings.Handle == window, "live settings");
                    Check(number.Bounds == original && number.Text == "83", "input value / layout");
                    Check(number.BackColor == SnapUi.Surface && number.ForeColor == SnapUi.Ink, "hidden input");
                    Check(label.ForeColor == SnapUi.Muted, "footer caption");
                    foreach (var page in pages) Check(page.BackColor == SnapUi.Surface, "hidden page");
                }
                using (var input = new TextBox())
                {
                    pages[0].Controls.Add(input);
                    Check(input.BackColor == SnapUi.Surface && input.ForeColor == SnapUi.Ink, "new input");
                }
            }
        }

        static void Popups()
        {
            using (var ball = new QuickBall(delegate {}, delegate { return true; }, null))
            using (var menu = new ContextMenuStrip())
            {
                var flyout = typeof(QuickBall).GetField("panel", Local).GetValue(ball);
                var setup = flyout.GetType().GetMethod("Setup", Local);
                var page = setup.GetParameters()[0].ParameterType;
                var draw = flyout.GetType().GetMethod("Render", Local);
                LightMenu.Style(menu, true);
                menu.Items.Add("截图");
                menu.Items.Add("设置");
                menu.CreateControl();
                menu.Size = menu.GetPreferredSize(Size.Empty);
                menu.PerformLayout();
                foreach (bool night in new[] { false, true })
                {
                    AppTheme.SetDark(night);
                    foreach (string name in new[] { "Bar", "Menu", "Picker" })
                    {
                        setup.Invoke(flyout, new object[] { Enum.Parse(page, name), new Rectangle(10,80,50,50),
                            new Rectangle(0,0,1280,800), 1f });
                        using (var image = (Bitmap)draw.Invoke(flyout, null))
                            Check(image.GetPixel(14,28).ToArgb() == SnapUi.Surface.ToArgb(), "flyout " + name);
                    }
                    if (!SystemInformation.HighContrast)
                    using (var image = new Bitmap(menu.Width,menu.Height))
                    {
                        menu.DrawToBitmap(image, menu.ClientRectangle);
                        Check(image.GetPixel(12,menu.Height/2).ToArgb() == SnapUi.Surface.ToArgb(), "tray");
                    }
                }
            }
        }

        static void Prompts()
        {
            foreach (bool choice in new[] { false, true })
            foreach (bool cancelFirst in new[] { false, true })
            using (var host = new Panel { Size = new Size(960,800) })
            using (var prompt = new SnapPrompt.Prompt("清理？\n第二行", "删除截图",
                    choice ? MessageBoxButtons.OKCancel : MessageBoxButtons.OK,
                    MessageBoxIcon.Warning, cancelFirst ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1))
            {
                prompt.TopLevel = false;
                prompt.FormBorderStyle = FormBorderStyle.None;
                host.Controls.Add(prompt);
                prompt.Visible = true;
                prompt.CreateControl();
                var enter = choice && cancelFirst ? DialogResult.Cancel : DialogResult.OK;
                var escape = choice ? DialogResult.Cancel : DialogResult.OK;
                Check(prompt.BackColor == SnapUi.Surface && prompt.AcceptButton.DialogResult == enter &&
                      prompt.CancelButton.DialogResult == escape, "prompt default and escape buttons");
                Check(prompt.CopyText().Contains("删除截图") && prompt.CopyText().Contains("清理？\r\n第二行") &&
                      prompt.CopyText().Contains("取消") == choice, "copy prompt details");
                var key = typeof(Form).GetMethod("ProcessDialogKey", Local);
                key.Invoke(prompt, new object[] { Keys.Enter });
                Check(prompt.DialogResult == enter, "prompt Enter");
                prompt.DialogResult = DialogResult.None;
                key.Invoke(prompt, new object[] { Keys.Escape });
                Check(prompt.DialogResult == escape, "prompt Escape");
            }
        }

        public static void Run()
        {
            bool saved = AppTheme.Dark;
            try
            {
                AppTheme.SetDark(false);
                Color ink;
                using (var box = new PinTypeBox(Point.Empty, 20, true)) ink = box.Ink;
                Toggle();
                Popups();
                Prompts();
                Check(SnapUi.Surface.GetBrightness()<.25f && SnapUi.Ink.GetBrightness()>.85f &&
                      SnapUi.Muted.GetBrightness()>.60f, "dark palette");
                using (var box = new PinTypeBox(Point.Empty, 20, true))
                    Check(box.Ink == ink, "theme must not change the default pin ink");
                EditorForm.TestThemePixels();
                Console.WriteLine("PASS night mode: live settings, menus, quick ball, editor, original pixels");
            }
            finally { AppTheme.SetDark(saved); }
        }
    }

    internal sealed partial class EditorForm
    {
        internal static void TestThemePixels()
        {
            using (var form = new EditorForm(new Bitmap(96, 96)))
            using (var chrome = new Bitmap(96, 96))
            {
                using (var g = Graphics.FromImage(form.source)) g.Clear(Color.White);
                form.mode = Mode.Number;
                form.ink = Color.FromArgb(16,23,36);
                form.decals.Add(form.NewVector(new[] { new Point(48,48) }));
                using (var night = form.FlattenSelection())
                {
                    using (var g = Graphics.FromImage(chrome)) form.PanelFace(g, form.whole);
                    if (chrome.GetPixel(48,48).ToArgb() != SnapUi.Surface.ToArgb())
                        throw new InvalidOperationException("Theme: editor tool panels");
                    AppTheme.SetDark(false);
                    using (var day = form.FlattenSelection())
                    for (int y = 0; y < day.Height; y++) for (int x = 0; x < day.Width; x++)
                        if (day.GetPixel(x,y) != night.GetPixel(x,y))
                            throw new InvalidOperationException("Theme changed exported pixels");
                }
            }
        }
    }
}
