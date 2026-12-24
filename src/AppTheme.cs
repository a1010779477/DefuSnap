using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    // Only chrome participates in this palette. Never transform a screenshot,
    // user ink, colour swatch, sticker, clipboard image or export bitmap.
    internal static class AppTheme
    {
        internal static bool Dark { get; private set; }
        internal static Color Pick(Color light, Color night) { return Dark ? night : light; }

        // This runs on the WinForms UI thread. Snapshot the collection since
        // refreshing a layered window can change its visibility.
        internal static void SetDark(bool dark)
        {
            if (Dark == dark) return;
            Dark = dark;
            var windows = new System.Collections.Generic.List<Form>();
            foreach (Form window in Application.OpenForms) windows.Add(window);
            foreach (var window in windows)
            {
                if (window.IsDisposed || window.Disposing) continue;
                var glass = window as PinGlass;
                if (glass != null) {
                    if (glass.Visible) glass.RedrawTheme();
                }
                else if (window is SnapForm) Refresh(window);
            }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string subId);

        static void Frame(Form window)
        {
            if (!window.IsHandleCreated || window.FormBorderStyle == FormBorderStyle.None ||
                SystemInformation.HighContrast || Environment.OSVersion.Version.Major < 10) return;
            int flag = Dark ? 1 : 0;
            // Windows 10 builds before 20H1 use attribute 19. Unsupported
            // systems keep their system caption and the same client palette.
            if (DwmSetWindowAttribute(window.Handle, 20, ref flag, sizeof(int)) != 0)
                DwmSetWindowAttribute(window.Handle, 19, ref flag, sizeof(int));
        }

        static void ThemeNative(Control c)
        {
            if (!c.IsHandleCreated || SystemInformation.HighContrast || Environment.OSVersion.Version.Major < 10) return;
            SetWindowTheme(c.Handle, Dark ? (c is ComboBox ? "DarkMode_CFD" : "DarkMode_Explorer") : null, null);
        }

        static void Created(object sender, EventArgs args)
        {
            if (Dark) ThemeNative((Control)sender);
        }

        internal static void Added(object sender, ControlEventArgs e)
        {
            Control c = e.Control;
            if (c is Panel || c.HasChildren)
            {
                c.ControlAdded -= Added;
                c.ControlAdded += Added;
                foreach (Control child in c.Controls) Added(c, new ControlEventArgs(child));
            }
            if (IsNative(c))
            {
                c.HandleCreated -= Created;
                c.HandleCreated += Created;
                if (Dark) Recolor(c, false);
            }
        }

        static bool IsNative(Control c)
        {
            // Exclude the editor's CaptionBox, which previews the user's ink.
            return c is Panel || c is ScrollBar || c.GetType() == typeof(TextBox) || c is NumericUpDown ||
                c is ComboBox || c.GetType() == typeof(CheckBox);
        }

        static void Recolor(Control c, bool includeChildren)
        {
            if (c.IsDisposed || c.Disposing || c.GetType() == typeof(Button) ||
                (c is TextBox && c.GetType() != typeof(TextBox))) return;
            bool input = c is TextBox || c is NumericUpDown || c is ComboBox;
            Color back = c.BackColor, fore = c.ForeColor;
            if (Dark && input && (back == SystemColors.Window || back == SystemColors.Control)) c.BackColor = SnapUi.Surface;
            else if (back == SnapUi.SurfaceTone.Other) c.BackColor = SnapUi.Surface;
            else if (back == SnapUi.BackgroundTone.Other) c.BackColor = SnapUi.Background;
            else if (back == SnapUi.HoverTone.Other) c.BackColor = SnapUi.Hover;
            else if (back == SnapUi.AccentTone.Other) c.BackColor = SnapUi.Accent;
            if (fore == SnapUi.InkTone.Other || (Dark && input && (fore == SystemColors.WindowText || fore == SystemColors.ControlText))) c.ForeColor = SnapUi.Ink;
            else if (fore == SnapUi.MutedTone.Other) c.ForeColor = SnapUi.Muted;
            else if (fore == SnapUi.DarkTone.Other) c.ForeColor = SnapUi.Dark;
            else if (fore == SnapUi.DangerTone.Other) c.ForeColor = SnapUi.Danger;
            if (IsNative(c)) ThemeNative(c);
            if (includeChildren && !input && c.HasChildren) foreach (Control child in c.Controls) Recolor(child, true);
        }

        internal static void Refresh(Form window)
        {
            Frame(window);
            Recolor(window, true);
            window.Invalidate(true);
        }
    }

    internal class SnapForm : Form
    {
        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            AppTheme.Added(this, e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            AppTheme.Refresh(this);
        }
    }
}
