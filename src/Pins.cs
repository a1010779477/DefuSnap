using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class PinShelf : IDisposable
    {
        public static readonly string[] Styles = {"木夹晾绳","雾蓝磁贴","星夜灯串","樱花信笺","胶片暗房"};
        public event Action<int,Bitmap> EditRequested;
        public event Action HideHintsRequested;
        internal event Action DragLinkRequested;
        internal event Func<bool,bool> HoldRequested;
        internal bool LinkDrag;
        internal readonly List<PinnedPage> Pages = new List<PinnedPage>();
        readonly Dictionary<int,PinWindow> windows = new Dictionary<int,PinWindow>();
        readonly Timer clock = new Timer { Interval = 16 };
        readonly PinDrops drops = new PinDrops();
        readonly PinStrip strip;
        readonly ContextMenuStrip menu = new ContextMenuStrip { ShowImageMargin = false };
        bool suspended, disposed, reveal, dragging, beforeSuspend, resume;
        int nextId, style, pendingFocus;
        bool showHints = true, capturing, rackEnabled, allowEmptyRack;
        bool topmost = true, pinToRack;
        internal bool ShowShadow=true;
        internal PinBorder Border=new PinBorder();
        internal void ApplyAppearance(DesktopPinOptions options){
            ShowShadow=options.Shadow;
            Border=options.Border;
        }
        internal bool ToRack {get{return RackEnabled && pinToRack;}}
        int pinTransparency;
        internal int PinTransparency {
            get { return pinTransparency; }
            set {
                int next=Math.Max(0,Math.Min(100,value));
                if(disposed || next==pinTransparency)return;
                pinTransparency=next;
                foreach(var window in windows.Values)window.RefreshTransparency();
            }
        }
        internal byte PinAlpha {get{return (byte)(((100-pinTransparency)*255+50)/100);}}
        internal void SetDefaults(bool onTop, bool toRack)
        {
            pinToRack = toRack;
            // An unrelated preference save must not undo per-image overrides.
            if (disposed || topmost==onTop) return;
            topmost = onTop;
            foreach (var item in Pages) item.OnTop = onTop;
            foreach (var window in windows.Values) window.RefreshTopmost();
        }
        public string HistoryPath(int id){
            var page=Pages.Find(p=>p.Id==id);
            return page==null ? null : page.HistoryPath;
        }
        public bool RackEnabled {
            get {return rackEnabled;}
            set {
                if (disposed || PreviewOnly || rackEnabled==value) return;
                rackEnabled=value;
                if(!value){
                    reveal=resume=beforeSuspend=false;
                    // The settings preview may still be borrowing the rack pages.
                    ClosePreview();
                    strip.Held=false;
                    strip.Collapse();
                    Pages.RemoveAll(page=>{
                        if(Floating(page))return false;
                        strip.Forget(page);
                        page.Dispose();
                        return true;
                    });
                } else if(Pages.Count>0) {
                    strip.WarmFirst();
                    reveal=true;
                }
                RefreshVisibility();
            }
        }
        // The desktop app may be started in the tray with no pages. An enabled
        // rack must still accept the hot edge and shortcut. No images are restored.
        internal void EnableEmptyRack(bool enabled,bool? restoreHold=null)
        {
            if(disposed || PreviewOnly || (enabled==allowEmptyRack && !restoreHold.HasValue))return;
            allowEmptyRack=enabled;
            if(!enabled || !RackEnabled)strip.Held=false;
            else if(restoreHold.HasValue)strip.Held=restoreHold.Value;
            RefreshVisibility();
        }
        internal bool RackHeld {get{return strip.Held;}}
        internal bool RequestHold(bool value)
        {
            if(!Active || !RackEnabled || capturing || PreviewOnly)return false;
            var handler=HoldRequested;
            return handler==null || handler(value);
        }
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
        internal void RequestDragLink()
        {
            if(!Active || !RackEnabled || capturing || PreviewOnly)return;
            var handler=DragLinkRequested;
            if(handler!=null)handler(); else LinkDrag=!LinkDrag;
            AppLog.Write(LinkDrag?"晾衣架 · 拖动钉图开":"晾衣架 · 拖动钉图关");
            if(strip.Visible)strip.UpdateHints();
        }
        public bool Capturing {
            get { return capturing; }
            set {
                if (disposed || capturing==value || PreviewOnly) return;
                capturing=value;
                // A settings preview may be borrowing real pins. Hide those
                // thumbnails too, without discarding the preview or its page.
                if (previewShelf!=null && previewShelf.borrowed) {
                    previewShelf.Suspended=value && suspended;
                    if (!value && !previewShelf.strip.Visible) previewShelf.strip.Open(false);
                }
                if (value) {
                    SyncPinKeyHook(false);
                    // Keep the current layered surfaces intact. Do not raise a
                    // window or change thumbnails while selecting the capture.
                    clock.Stop();
                    strip.CancelDrag();
                    foreach(var window in windows.Values) window.FreezeInput();
                    return;
                }
                if (!Active) return;
                if (strip.Visible) strip.ResumeAfterCapture();
                RefreshVisibility();
            }
        }
        internal bool Active { get { return !disposed && !suspended && !dragging && previewShelf == null &&
            (Pages.Count>0 || (allowEmptyRack && RackEnabled)); } }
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
            PreviewOnly = demo; rackEnabled=demo;
            LightMenu.Style(menu,true);
            strip = new PinStrip(this);
            if (demo) clock.Interval = 32;
            else strip.VisibleChanged += delegate {
                if (!disposed) SetPollInterval();
            };
            clock.Tick += delegate {
                if (!Active || !RackEnabled || menu.Visible || capturing) return;
                if (previewPending) { previewPending = false; strip.Draw(); }
                else strip.Poll();
            };
            menu.Closed += delegate { if (Active) strip.Delay(700); };
        }
        void SetPollInterval(){clock.Interval=strip.Visible?50:Pages.Count==0?100:16;}
        void RefreshVisibility()
        {
            if (disposed) return;
            if (Active) {
                // Add/Replace can run before the editor closes. Consume the
                // pending reveal only when the capture has actually ended.
                if (capturing) return;
                foreach (var window in windows.Values) window.ShowIfNeeded();
                SyncPinKeyHook(windows.Count > 0);
                if(pendingFront!=0){
                    PinWindow latest;
                    if(windows.TryGetValue(pendingFront,out latest))latest.RaiseWithoutFocus();
                    pendingFront=0;
                }
                if(pendingFocus!=0){
                    PinWindow focusWin;
                    if(windows.TryGetValue(pendingFocus,out focusWin))focusWin.FocusPin();
                    pendingFocus=0;
                }
                if (!RackEnabled) { clock.Stop(); return; }
                if(!PreviewOnly)SetPollInterval();
                clock.Start();
                if (reveal || resume || (strip.Held && !strip.Visible)) {
                    bool first = reveal;
                    reveal = resume = false;
                    strip.Open(first);
                }
            } else {
                SyncPinKeyHook(false);
                clock.Stop();
                if (menu.Visible) menu.Close();
                strip.Collapse();
                foreach (var window in windows.Values) {window.HideTools();window.Hide();}
            }
        }
        void Float(PinnedPage page, Rectangle? bounds, int slot, int slots,bool stack=false)
        {
            var window = new PinWindow(this,page,bounds,slot,slots,stack);
            if(stack)pendingFront=page.Id;
            windows.Add(page.Id,window);
        }
        static PinnedPage Source(int id,Bitmap image,string historyPath,bool lossless,string plainText=null){
            if(lossless && !string.IsNullOrEmpty(historyPath)){
                // Share the immutable history PNG, even when history later
                // prunes its filename. Never substitute a lossy export.
                try{
                    var page=new PinnedPage(id,historyPath);
                    if(page.Size==image.Size)return page;
                    page.Dispose();
                }catch{ /* A disconnected history folder still permits pinning. */ }
            }
            return new PinnedPage(id,image,historyPath,plainText);
        }
        internal bool RevealRack()
        {
            if (!Active || !RackEnabled || capturing || PreviewOnly) return false;
            strip.Open(false);
            strip.BringToFront();
            strip.Delay(3700);
            return true;
        }
        public void Add(Bitmap image, Rectangle? origin=null, string historyPath=null,bool lossless=false,string plainText=null,bool forceOrigin=false)
        {
            using (image) {
                if (disposed || image == null) return;
                var item=Source(++nextId,image,historyPath,lossless,plainText);
                item.OnTop=topmost;
                item.DesktopOnly=!ToRack;
                try {
                    if (ToRack && !forceOrigin) {
                        item.LastBounds=origin;
                        item.RequestThumbnail();
                        reveal=true;
                    } else {
                        Float(item,origin,0,1,!forceOrigin && StackPins);
                        pendingFocus=item.Id;
                    }
                }
                catch {item.Dispose();throw;}
                Pages.Insert(0,item);
            }
            if (ToRack && strip.Visible) {strip.CancelPreview();strip.First=0;strip.Draw();}
            RefreshVisibility();
        }
        public void AddFiles(string[] files)
        {
            if (disposed || files == null) return;
            AppLog.Write(ToRack?"历史钉图 · 挂入晾衣架":"历史钉图 · 桌面");
            int failed = 0, added = 0;
            foreach (var path in files) {
                try { Pages.Insert(added, new PinnedPage(++nextId,path){OnTop=topmost,DesktopOnly=!ToRack}); ++added; }
                catch (Exception ex) { ++failed; AppLog.Fault("历史钉图",ex); }
            }
            if (added > 0) {
                if(ToRack){strip.WarmFirst();reveal = true;}
                else for(int i=0;i<added;i++)Float(Pages[i],null,i,added);
                RefreshVisibility();
            }
            if (failed > 0) Program.Error("有 " + failed + " 张历史图片已移除或无法读取。");
        }
        public void Replace(int id, Bitmap image, string historyPath=null,bool lossless=false)
        {
            using (image) {
                if (disposed || image == null) return;
                int at = Pages.FindIndex(p => p.Id == id);
                if (at == -1) return;
                var item = Source(id,image,historyPath,lossless);
                var old = Pages[at];
                item.OnTop=old.OnTop;
                item.DesktopOnly=old.DesktopOnly;
                Pages[at] = item;
                if(item.Size==old.Size)item.LastBounds=old.LastBounds;
                strip.Forget(old);
                PinWindow window;
                if (windows.TryGetValue(id, out window)) window.UpdatePage(item);
                else if(RackEnabled){reveal=true;strip.RevealPage(item);}
                old.Dispose();
                RefreshVisibility();
            }
        }
        internal bool Floating(PinnedPage page) { return windows.ContainsKey(page.Id); }
        bool CanDragCards { get { return Active && RackEnabled && !capturing && !PreviewOnly; } }
        internal void TrackRackDrop(Point? at)
        {
            if (CanDragCards && LinkDrag) strip.TrackDrop(at);
        }
        internal bool DropOnRack(PinnedPage page, Point at, Rectangle previous)
        {
            if (!CanDragCards || !LinkDrag || !Floating(page) || !Pages.Contains(page) || !strip.AcceptsDrop(at)) return false;
            Hang(page,previous);
            return true;
        }
        internal void DropOnDesktop(PinnedPage page,Point at)
        {
            if (!CanDragCards || page.DesktopOnly || !Pages.Contains(page) || strip.AcceptsDrop(at)) return;
            try {
                if(LinkDrag)Detach(page,at);
                else SaveDesktopImage(page);
                strip.Forget(page);
                strip.Delay(1000);
                if(strip.Visible){strip.Draw();strip.BringToFront();}
                AppLog.Write(LinkDrag?"晾衣架 · 拖出钉图":"晾衣架 · 保存图片到桌面");
            } catch(Exception ex) {
                AppLog.Fault(LinkDrag?"拖出钉图":"保存图片到桌面",ex);
                Program.Error((LinkDrag?"未能把图片钉到桌面。":"未能把图片保存到桌面。")+ex.Message);
            }
        }
#if TEST_LAYOUT
        internal string TestDesktop;
#endif
        void SaveDesktopImage(PinnedPage page)
        {
#if TEST_LAYOUT
            string folder=TestDesktop;
#else
            string folder=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
#endif
            if(!Directory.Exists(folder))throw new DirectoryNotFoundException("找不到桌面文件夹。");
            string stem=HistoryStore.NextSaveName();
            string temp=Path.Combine(folder,".yide-"+Guid.NewGuid().ToString("N")+".tmp");
            // Publish the complete PNG only. File.Move never overwrites a concurrent drop.
            using(var image=page.Read(Size.Empty)){
                var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                try{
                    using(output)image.Save(output,System.Drawing.Imaging.ImageFormat.Png);
                    for(int i=1;;i++){
                        string name=stem+(i==1?"":" ("+i+")")+".png";
                        string target=Path.Combine(folder,name);
                        try{File.Move(temp,target);return;}
                        catch(IOException){if(!File.Exists(target) && !Directory.Exists(target))throw;}
                    }
                }catch{
                    try{File.Delete(temp);}catch{}
                    throw;
                }
            }
        }
        void Detach(PinnedPage target,Point at)
        {
            PinWindow window;
            bool create=!windows.TryGetValue(target.Id,out window);
            try {
                if(create)window=new PinWindow(this,target,target.LastBounds,0,1);
                window.PlaceDrop(at);
                // Commit only after a successful render. A bad history file
                // must not make its original card disappear from the rack.
                window.ShowIfNeeded();
                window.RaiseWithoutFocus();
                if(create)windows.Add(target.Id,window);
                target.DesktopOnly=true;
            }catch{
                if(create && window!=null){windows.Remove(target.Id);window.Dispose();}
                throw;
            }
        }
        void Hang(PinnedPage page, Rectangle previous)
        {
            AppLog.Write("钉图 · 挂到晾衣架");
            var window=windows[page.Id];
            page.DesktopOnly=false;
            page.LastBounds=previous;
            windows.Remove(page.Id);
            window.Dispose();
            strip.CancelPreview();
            strip.RevealPage(page);
            if(!Active || capturing)return;
            if(!strip.Visible)strip.Open(false);
            strip.BringToFront();
            strip.Delay(2600);
        }
        internal void StampChanged(PinnedPage page)
        {
            if (!RackEnabled || disposed || !Pages.Contains(page)) return;
            strip.Forget(page);
            if (strip.Visible) strip.Draw();
        }
        internal void Toggle(PinnedPage page)
        {
            if (!Active || !RackEnabled || capturing || !Pages.Contains(page)) return;
            PinWindow window;
            if (windows.TryGetValue(page.Id,out window)) {
                Hang(page,window.ImageBounds);
            } else {
                strip.CancelPreview();
                AppLog.Write("钉图 · 移到桌面");
                Float(page,page.LastBounds,0,1);
                RefreshVisibility();
                if (strip.Visible) strip.Draw();
            }
        }
        internal void Remove(PinnedPage page)
        {
            if (!Pages.Remove(page)) return;
            AppLog.Write("钉图 · 关闭单张");
            PinWindow window;
            if (windows.TryGetValue(page.Id,out window)) {
                windows.Remove(page.Id);
                window.Dispose();
            }
            strip.Forget(page);
            page.Dispose();
            if (Pages.Count == 0) {strip.Collapse();RefreshVisibility();}
            else if (strip.Visible) strip.Draw();
        }
        internal void Menu(PinnedPage page, PinGlass sender, Point position)
        {
            if (!Active || capturing || !Pages.Contains(page)) return;
            while (menu.Items.Count > 0) {
                var item = menu.Items[0]; menu.Items.RemoveAt(0); item.Dispose();
            }
            var desktop=sender as PinWindow;
            if(desktop!=null){
                var top=(ToolStripMenuItem)menu.Items.Add(page.OnTop?"取消这张置顶":"置顶这张钉图",null,delegate{desktop.ToggleTopmost();});
                top.Checked=page.OnTop;
                var noBorder=(ToolStripMenuItem)menu.Items.Add("无边框",null,delegate{desktop.ToggleBorderless();});
                noBorder.Checked=desktop.Borderless;
                if(StackPins)menu.Items.Add("把这里设为重叠位置",null,delegate{RememberDrop(desktop.ImageBounds,true);});
                menu.Items.Add("划选文字和标记",null,delegate{desktop.SelectWords();});
                menu.Items.Add("直接加字",null,delegate{desktop.AddText();});
                menu.Items.Add("撤销钉图标记",null,delegate{desktop.UndoStamp();}).Enabled=page.HasStamps;
                menu.Items.Add(new ToolStripSeparator());
            }
            menu.Items.Add("编辑图片",null,delegate { Edit(page); });
            if(page.PlainText!=null)menu.Items.Add("复制原文",null,delegate { CopyOriginalText(page); });
            menu.Items.Add("复制原图",null,delegate { Copy(page); });
            menu.Items.Add("另存为…",null,delegate { Save(page,sender); });
            if(desktop!=null){
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("恢复原始大小",null,delegate{desktop.ResetSize();});
                menu.Items.Add("按住 Ctrl 拖出图片").Enabled=false;
            }
            if(RackEnabled)
                menu.Items.Add(Floating(page) ? "挂上晾衣架" : "钉到桌面",null,delegate { Toggle(page); });
            if (sender == strip) {
                menu.Items.Add(new ToolStripSeparator());
                var link=(ToolStripMenuItem)menu.Items.Add("拖动钉图",null,delegate{RequestDragLink();});
                link.Checked=LinkDrag;
                menu.Items.Add("按住 Ctrl 拖到其他应用").Enabled=false;
                if (strip.CanPrev || strip.CanNext) {
                    menu.Items.Add("上一页",null,delegate { strip.Turn(-1); }).Enabled=strip.CanPrev;
                    menu.Items.Add("下一页",null,delegate { strip.Turn(1); }).Enabled=strip.CanNext;
                }
                menu.Items.Add(strip.Held ? "取消常驻" : "常驻晾衣架",null,delegate { strip.ToggleHold(); });
                menu.Items.Add("收起晾衣架",null,delegate { strip.Dismiss(); });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("关闭这张钉图",null,delegate { Remove(page); });
            menu.Items.Add("关闭全部钉图",null,delegate {
                if (SnapPrompt.Show(sender,"关闭所有钉图？历史截图不受影响。","钉图",
                       MessageBoxButtons.OKCancel,MessageBoxIcon.Question) == DialogResult.OK) Clear();
            });
            menu.Show(sender,position);
        }
        internal void Edit(PinnedPage page)
        {
            var handler = EditRequested;
            if (!Active || capturing || !Pages.Contains(page) || handler == null) return;
            AppLog.Write("钉图 · 编辑");
            try {
                var bitmap = page.Read(Size.Empty);
                strip.Collapse();
                try { handler(page.Id, bitmap); }
                catch { bitmap.Dispose(); throw; }
            } catch (Exception ex) { AppLog.Fault("钉图编辑",ex); Program.Error("无法编辑这张钉图。\n" + ex.Message); }
        }
        void CopyOriginalText(PinnedPage page)
        {
            // Check again at click time. A menu can outlive a page replacement.
            if (!Active || capturing || !Pages.Contains(page)) return;
            var text=page.PlainText;
            if(text==null)return;
            try{
                Program.CopyText(text);
                strip.Copied();
            }catch(Exception){Program.Error("复制原文失败，请稍后重试。");}
        }
        internal bool Copy(PinnedPage page)
        {
            if (!Active || capturing || !Pages.Contains(page)) return false;
            AppLog.Write("钉图 · 复制原图");
            try {
                using (var image = page.Read(Size.Empty))
                    if (Program.Copy(image)) {strip.Copied();return true;}
            } catch (Exception ex) { AppLog.Fault("钉图复制",ex); Program.Error("无法复制这张钉图。\n" + ex.Message); }
            return false;
        }
        internal bool Save(PinnedPage page, IWin32Window owner)
        {
            if(!Active || capturing || !Pages.Contains(page)) return false;
            AppLog.Write("钉图 · 另存为");
            try {
                using(var image=page.Read(Size.Empty))return Exporter.SaveAs(owner,image);
            }catch(Exception ex){AppLog.Fault("钉图另存",ex);Program.Error("无法另存图片。\n"+ex.Message);return false;}
        }
        internal void Drag(PinnedPage page, PinGlass sender)
        {
            if (!Active || !Pages.Contains(page)) return;
            AppLog.Write("钉图 · 拖到其他程序");
            if (strip.Visible && strip.Held) resume = true;
            dragging = true;
            try {
                RefreshVisibility();
                using (var image = page.Read(Size.Empty)) {
                    drops.Prepare(image, delegate(DataObject data) {
                        sender.DoDragDrop(data, DragDropEffects.Copy);
                    });
                }
            } catch (Exception ex) { AppLog.Fault("钉图拖放",ex); Program.Error("未能拖出图片，请右键选择「复制图片」。\n" + ex.Message); }
            finally { dragging = false; RefreshVisibility(); }
        }
        public void Clear(){
            if(Pages.Count!=0 && !PreviewOnly)AppLog.Write("钉图 · 关闭全部");
            ClearPages();
        }
        void ClearPages()
        {
            if (disposed) return;
            ClosePreview();
            foreach (var window in windows.Values) window.Dispose();
            windows.Clear();
            if (!borrowed) foreach (var page in Pages) page.Dispose();
            Pages.Clear();
            strip.Collapse();
            reveal = resume = beforeSuspend = false; RefreshVisibility();
        }
        public void Dispose()
        {
            if (disposed) return;
            SyncPinKeyHook(false);
            allowEmptyRack=false;
            ClearPages();
            disposed = true;
            clock.Dispose(); menu.Dispose(); strip.Dispose(); drops.Dispose();
        }
    }
}
