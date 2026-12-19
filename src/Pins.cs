using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class PinShelf : IDisposable
    {
        public static readonly string[] Styles = {"木夹晾绳","雾蓝磁贴","星夜灯串","樱花信笺","胶片暗房"};
        public event Action<int,Bitmap> EditRequested;
        public event Action HideHintsRequested;
        internal readonly List<PinnedPage> Pages = new List<PinnedPage>();
        readonly Dictionary<int,PinWindow> windows = new Dictionary<int,PinWindow>();
        readonly Timer clock = new Timer { Interval = 16 };
        readonly PinDrops drops = new PinDrops();
        readonly PinStrip strip;
        readonly ContextMenuStrip menu = new ContextMenuStrip { ShowImageMargin = false };
        bool suspended, disposed, reveal, dragging, beforeSuspend, resume;
        int nextId, style;
        bool showHints = true, capturing;
        public bool ShowHints {
            get { return showHints; }
            set {
                if (disposed || showHints==value) return;
                showHints=value;
                if (Active && !capturing && strip.Visible) strip.UpdateHints();
            }
        }
        internal void RequestHideHints()
        {
            if (!Active || capturing || PreviewOnly) return;
            var handler = HideHintsRequested;
            if (handler!=null) handler(); else ShowHints=false;
        }
        public bool Capturing {
            get { return capturing; }
            set {
                if (disposed || capturing==value || PreviewOnly) return;
                capturing=value;
                if (value) {
                    // Keep the current layered surfaces intact. Do not raise a
                    // window or change thumbnails while selecting the capture.
                    clock.Stop();
                    return;
                }
                if (!Active) return;
                if (reveal || resume) RefreshVisibility();
                else {
                    clock.Start();
                    if (strip.Visible) strip.ResumeAfterCapture();
                }
            }
        }
        internal bool Active { get { return !disposed && !suspended && !dragging && previewShelf == null && Pages.Count > 0; } }
        public int Style {
            get { return style; }
            set {
                if (disposed) return;
                style = Math.Max(0, Math.Min(value, Styles.Length-1));
                if (!Active || capturing) return;
                if (strip.Visible) strip.Draw();
                foreach (var window in windows.Values) window.Draw();
            }
        }
        public bool Suspended {
            get { return suspended; }
            set {
                if (disposed || suspended == value) return;
                beforeSuspend = value && strip.Visible;
                if (beforeSuspend && strip.Held) resume = true;
                suspended = value;
                RefreshVisibility();
            }
        }
        public PinShelf() : this(false) {}
        PinShelf(bool demo)
        {
            PreviewOnly = demo;
            strip = new PinStrip(this);
            if (demo) clock.Interval = 32;
            else strip.VisibleChanged += delegate {
                if (!disposed) clock.Interval = strip.Visible ? 50 : 16;
            };
            clock.Tick += delegate {
                if (!Active || menu.Visible || capturing) return;
                if (previewPending) { previewPending = false; strip.Draw(); }
                else strip.Poll();
            };
            menu.Closed += delegate { if (Active) strip.Delay(700); };
        }
        void RefreshVisibility()
        {
            if (disposed) return;
            if (Active) {
                // Add/Replace can run before the editor closes. Consume the
                // pending reveal only when the capture has actually ended.
                if (capturing) return;
                clock.Start();
                foreach (var window in windows.Values) window.Draw();
                if (reveal || resume) {
                    bool first = reveal;
                    reveal = resume = false;
                    strip.Open(first);
                }
            } else {
                clock.Stop();
                if (menu.Visible) menu.Close();
                strip.Collapse();
                foreach (var window in windows.Values) window.Hide();
            }
        }
        public void Add(Bitmap image)
        {
            using (image) {
                if (disposed || image == null) return;
                Pages.Insert(0, new PinnedPage(++nextId,image));
            }
            reveal = true; RefreshVisibility();
        }
        public void AddFiles(string[] files)
        {
            if (disposed || files == null) return;
            int failed = 0, added = 0;
            foreach (var path in files) {
                try { Pages.Insert(added, new PinnedPage(++nextId,path)); ++added; }
                catch { ++failed; }
            }
            if (added > 0) { strip.WarmFirst(); reveal = true; RefreshVisibility(); }
            if (failed > 0) Program.Error("有 " + failed + " 张历史图片已移除或无法读取。");
        }
        public void Replace(int id, Bitmap image)
        {
            using (image) {
                if (disposed || image == null) return;
                int at = Pages.FindIndex(p => p.Id == id);
                if (at == -1) return;
                var item = new PinnedPage(id, image);
                var old = Pages[at];
                Pages[at] = item;
                strip.Forget(old);
                PinWindow window;
                if (windows.TryGetValue(id, out window)) window.UpdatePage(item);
                old.Dispose();
                reveal = true;
                RefreshVisibility();
                strip.RevealPage(item);
            }
        }
        internal bool Floating(PinnedPage page) { return windows.ContainsKey(page.Id); }
        internal void Toggle(PinnedPage page)
        {
            if (!Active || !Pages.Contains(page)) return;
            PinWindow window;
            if (windows.TryGetValue(page.Id,out window)) {
                windows.Remove(page.Id);
                window.Dispose();
            } else {
                window = new PinWindow(this,page,windows.Count);
                try { window.Draw(); windows.Add(page.Id,window); }
                catch { window.Dispose(); throw; }
            }
            strip.CancelPreview();
            if (strip.Visible) strip.Draw();
        }
        internal void Remove(PinnedPage page)
        {
            if (!Pages.Remove(page)) return;
            PinWindow window;
            if (windows.TryGetValue(page.Id,out window)) {
                windows.Remove(page.Id);
                window.Dispose();
            }
            strip.Forget(page);
            page.Dispose();
            if (Pages.Count == 0) RefreshVisibility();
            else if (strip.Visible) strip.Draw();
        }
        internal void Menu(PinnedPage page, PinGlass sender, Point position)
        {
            if (!Active || !Pages.Contains(page)) return;
            while (menu.Items.Count > 0) {
                var item = menu.Items[0]; menu.Items.RemoveAt(0); item.Dispose();
            }
            menu.Items.Add("复制图片",null,delegate { Copy(page); });
            menu.Items.Add("编辑图片",null,delegate { Edit(page); });
            menu.Items.Add(Floating(page) ? "收回浮图" : "固定为桌面浮图",null,delegate { Toggle(page); });
            if (sender == strip) {
                menu.Items.Add(new ToolStripSeparator());
                if (strip.CanPrev || strip.CanNext) {
                    menu.Items.Add("上一页",null,delegate { strip.Turn(-1); }).Enabled=strip.CanPrev;
                    menu.Items.Add("下一页",null,delegate { strip.Turn(1); }).Enabled=strip.CanNext;
                }
                menu.Items.Add(strip.Held ? "取消常驻" : "常驻晾衣架",null,delegate { strip.ToggleHold(); });
                menu.Items.Add("收起晾衣架",null,delegate { strip.Dismiss(); });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("移除这张页面钉",null,delegate { Remove(page); });
            if (Pages.Count > 1) menu.Items.Add("移除全部页面钉",null,delegate {
                if (MessageBox.Show(sender,"移除当前所有页面钉？历史截图不受影响。","页面钉",
                       MessageBoxButtons.OKCancel,MessageBoxIcon.Question) == DialogResult.OK) Clear();
            });
            foreach (ToolStripItem item in menu.Items) if (item is ToolStripMenuItem) item.Padding = new Padding(10,5,10,5);
            menu.Show(sender,position);
        }
        internal void Edit(PinnedPage page)
        {
            var handler = EditRequested;
            if (!Active || !Pages.Contains(page) || handler == null) return;
            try {
                var bitmap = page.Read(Size.Empty);
                strip.Collapse();
                try { handler(page.Id, bitmap); }
                catch { bitmap.Dispose(); throw; }
            } catch (Exception ex) { Program.Error("无法编辑这张页面钉。\n" + ex.Message); }
        }
        internal void Copy(PinnedPage page)
        {
            if (!Active || !Pages.Contains(page)) return;
            try {
                using (var image = page.Read(Size.Empty))
                    if (Program.Copy(image)) strip.Copied();
            } catch (Exception ex) { Program.Error("无法复制这张页面钉。\n" + ex.Message); }
        }
        internal void Drag(PinnedPage page, PinGlass sender)
        {
            if (!Active || !Pages.Contains(page)) return;
            if (strip.Visible && strip.Held) resume = true;
            dragging = true;
            try {
                RefreshVisibility();
                using (var image = page.Read(Size.Empty)) {
                    drops.Prepare(image, delegate(DataObject data) {
                        sender.DoDragDrop(data, DragDropEffects.Copy);
                    });
                }
            } catch (Exception ex) { Program.Error("未能拖出图片，请右键选择「复制图片」。\n" + ex.Message); }
            finally { dragging = false; RefreshVisibility(); }
        }
        public void Clear()
        {
            if (disposed) return;
            ClosePreview();
            foreach (var window in windows.Values) window.Dispose();
            windows.Clear();
            if (!borrowed) foreach (var page in Pages) page.Dispose();
            Pages.Clear();
            reveal = resume = beforeSuspend = false; RefreshVisibility();
        }
        public void Dispose()
        {
            if (disposed) return;
            Clear();
            disposed = true;
            clock.Dispose(); menu.Dispose(); strip.Dispose(); drops.Dispose();
        }
    }
}
