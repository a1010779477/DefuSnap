using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;
[assembly:AssemblyTitle("德芙截图工具")]
[assembly:AssemblyInformationalVersion("1.3.0")]
[assembly:AssemblyDescription("德芙截图工具 1.3.0 正式版")]
[assembly:AssemblyProduct("德芙截图工具")]
[assembly:AssemblyVersion("1.3.0.0")]
[assembly:AssemblyFileVersion("1.3.0.0")]

namespace DefuSnap
{
    internal static class Program
    {
        [STAThread] static void Main(string[] args)
        {
            if(args.Length==1 && args[0]==OcrWorker.Switch){OcrWorker.Serve();return;}
            bool quiet = Array.Exists(args, a=>a=="--tray");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool primary;
            using(var gate=new Mutex(true,@"Local\DefuSnap.Main.12CADBB3",out primary))
            using(var show=new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DefuSnap.Show.12CADBB3"))
            {
                if(!primary) {if(!quiet)show.Set();return;}
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                AppLog.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefuSnap"));
                Application.ThreadException += delegate(object sender,ThreadExceptionEventArgs e){
                    AppLog.Fault("界面异常",e.Exception);Error(e.Exception.Message);
                };
                try{
                    using(var monitor=new HealthMonitor())
                    using(var app=new SnapContext(show,quiet)) Application.Run(app);
                    AppLog.End();
                }catch(Exception ex){AppLog.Crash("主程序异常",ex);Error(ex.Message);}
            }
        }

        internal static void Error(string text)
        {
            AppLog.Runtime("弹出错误提示");
            MessageBox.Show(Form.ActiveForm,text,"德芙截图工具",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest,int x,int y,int w,int h,IntPtr source,int sx,int sy,uint op);
        static bool CopyWithLayers(Graphics canvas,Rectangle area){
            // CAPTUREBLT includes our per-pixel-alpha pin windows. The mouse is never drawn.
            const uint SRCCOPY=0x00CC0020, CAPTUREBLT=0x40000000;
            IntPtr screen=GetDC(IntPtr.Zero);
            if(screen==IntPtr.Zero)return false;
            try{
                IntPtr target=canvas.GetHdc();
                try{return BitBlt(target,0,0,area.Width,area.Height,screen,area.Left,area.Top,SRCCOPY|CAPTUREBLT);}
                finally{canvas.ReleaseHdc(target);}
            }finally{ReleaseDC(IntPtr.Zero,screen);}
        }
        internal static Bitmap Grab(Rectangle area)
        {
            var image = new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            try {
                using(var g=Graphics.FromImage(image))
                    if(!CopyWithLayers(g,area))g.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
                return image;
            } catch { image.Dispose();throw; }
        }

        internal static void WithImageData(Bitmap image,byte[] file,Action<DataObject> consume)
        {
            bool pngFile=file!=null && file[0]==0x89;
            using(var opaque=new Bitmap(image.Width,image.Height,PixelFormat.Format24bppRgb))
            using(var png=pngFile?new MemoryStream(file,false):new MemoryStream())
            using(var jpg=file!=null && !pngFile?new MemoryStream(file,false):null)
            {
                using(Graphics g=Graphics.FromImage(opaque)){g.Clear(Color.White);g.DrawImageUnscaled(image,0,0);}
                var data=new DataObject();
                data.SetImage(opaque);
                if(!pngFile){image.Save(png,ImageFormat.Png);png.Position=0;}
                data.SetData("PNG",false,png);
                if(jpg!=null)data.SetData("JFIF",false,jpg);
                consume(data);
            }
        }
        internal static bool Copy(Bitmap image){return Copy(image,null);}
        internal static bool Copy(Bitmap image,byte[] file)
        {
            try{
                WithImageData(image,file,d=>Clipboard.SetDataObject(d,true,8,60));
                return true;
            }catch(Exception ex){AppLog.Fault("复制图片",ex);Error("写入剪贴板失败，请稍后从历史记录重试。\n"+ex.Message);return false;}
        }
    }

    internal sealed class KeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll", SetLastError=true)]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
        [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        public event Action Pressed;
        int current;
        public bool Registered {get{return current!=0;}}
        public Keys RegisteredKeys {get;private set;}
        public KeyWindow(){
            CreateParams p=new CreateParams();p.Parent=new IntPtr(-3);CreateHandle(p);
        }
        public bool Bind(Keys keys){
            if(current!=0 && keys==RegisteredKeys) return true;
            int next=current==1?2:1;
            uint mod=0x4000;
            if((keys&Keys.Alt)!=0)mod|=1;
            if((keys&Keys.Control)!=0)mod|=2;
            if((keys&Keys.Shift)!=0)mod|=4;
            if(!RegisterHotKey(Handle,next,mod,(uint)(keys&Keys.KeyCode)))return false;
            Unbind();
            current=next;RegisteredKeys=keys;return true;
        }
        public void Unbind(){if(current!=0)UnregisterHotKey(Handle,current);current=0;}
        protected override void WndProc(ref Message m){
            if(m.Msg==0x312 && m.WParam.ToInt32()==current && current!=0) {
                if(Pressed!=null)Pressed();return;
            }
            base.WndProc(ref m);
        }
        public void Dispose(){Unbind();DestroyHandle();}
    }

    internal sealed partial class SnapContext: ApplicationContext
    {
        const string StartupPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName="DefuSnap";
        readonly KeyWindow keys=new KeyWindow();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly Icon mark=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        readonly Timer activate=new Timer();
        readonly Timer delay=new Timer();
        readonly Timer settle=new Timer{Interval=7000};
        readonly string optionsFile;
        HistoryStore store;
        readonly QuickBall ball;
        bool autoText,ballEnabled;
        ScrollPopup screenPopup;
        readonly PinShelf pins=new PinShelf();
        bool pinsEnabled=true;
        int pinStyle,pinOffset,pinPercent=100;
        Keys hotkey=Keys.Control|Keys.Alt|Keys.S;
        int limit=10;
        SettingsForm settings;
        EditorForm editor;
        LongForm rolling;
        ToolStripMenuItem snap;
        bool showingDialog,exiting,captureSession;
        string hint=null;
        bool Busy {get{return restoringMenu || countdown!=null || delay.Enabled || editor!=null || rolling!=null;}}
        string RunCommand {get{return "\""+Application.ExecutablePath+"\" --tray";}}
        bool Startup{
            get{using(var k=Registry.CurrentUser.OpenSubKey(StartupPath))return k!=null && string.Equals(k.GetValue(RunName) as string,RunCommand,StringComparison.OrdinalIgnoreCase);}
        }
        void SetStartup(bool value){
            using(var k=Registry.CurrentUser.CreateSubKey(StartupPath)){
                if(value) k.SetValue(RunName,RunCommand,RegistryValueKind.String);
                else k.DeleteValue(RunName,false);
            }
        }
        public SnapContext(EventWaitHandle show,bool quiet)
        {
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefuSnap");
            Directory.CreateDirectory(path);
            optionsFile=Path.Combine(path,"options.ini");
            ReleasePreferences.ImportNewSettings(path,optionsFile);
            store=new HistoryStore(Path.Combine(path,"History"));
            if(File.Exists(optionsFile)){
                try{
                    string[] data=File.ReadAllLines(optionsFile);
                    int code=int.Parse(data[0]),count=int.Parse(data[1]);
                    if(count<1 || count>100 || (code&65535)==0 || (code&65535)>254 ||
                       (((code&0x70000)==0) && !(code>=(int)Keys.F1 && code<=(int)Keys.F24) && code!=(int)Keys.PrintScreen))
                        throw new FormatException();
                    hotkey=(Keys)code;limit=count;
                    if(data.Length>=5){
                        pinsEnabled=data[3]!="0";
                        int style;if(int.TryParse(data[4],out style) && style>=0 && style<PinShelf.Styles.Length)pinStyle=style;
                        int position,percent;
                        if(data.Length>6 && int.TryParse(data[5],out position) && position>=0 && position<=200)pinOffset=position;
                        if(data.Length>6 && int.TryParse(data[6],out percent) && percent>=55 && percent<=180)pinPercent=percent;
                        if(data.Length>7)pins.ShowHints=data[7]!="0";
                        if(data.Length>8)pins.RackEnabled=data[8]=="1";
                        if(data.Length>9)autoText=data[9]=="1";
                        if(data.Length>10)ballEnabled=data[10]=="1";
                        if(data.Length>11 && Path.IsPathRooted(data[11]))store=new HistoryStore(data[11]);
                    }
                    int q;
                    if(data.Length>=3 && int.TryParse(data[2],out q) && q>=0 && q<=2)Exporter.Quality=q;
                }catch{hint="设置读取失败，已采用默认值。";}
            }
            store.ClearOrphanEdits();
            quick=new QuickPreferences(path);
            ball=new QuickBall(BallCommand,SaveButtons,quick.Slots);
            pins.Style=pinStyle;pins.SetLayout(pinOffset,pinPercent);
            pins.HideHintsRequested+=HideHints;
            pins.EditRequested+=delegate(int id,Bitmap bitmap){
                if(Busy || showingDialog || exiting){bitmap.Dispose();return;}
                OpenPicture(bitmap,id,false,pins.HistoryPath(id));
            };
            if(!keys.Bind(hotkey))hint=Conflict(hotkey);
            if(hint==null && AppLog.Interrupted)hint="上次运行异常结束。可在「运行日志」查看并导出记录。";
            if(hint==null && AppLog.Failed)hint="诊断日志写入受限，请检查存储空间或目录权限。";
            keys.Pressed+=delegate{
                if(settings!=null && settings.RecordingHotkey){settings.RecordCurrentHotkey();return;}
                if(rolling!=null){rolling.Finish();return;}
                if(quick.DelayHotkey)StartCountdown();
                else HotkeyCapture();
            };
            menu.Font=new Font("Microsoft YaHei UI",9.5f);
            menu.ShowImageMargin=false;menu.Padding=new Padding(4,6,4,6);
            snap=new ToolStripMenuItem("截图",null,delegate{Capture();});
            menu.Items.Add(snap);
            var timed=menu.Items.Add("延时截图",null,delegate{
                if(countdown!=null)countdown.End(false);else StartCountdown();
            });
            menu.Items.Add("历史截图",null,delegate{if(!Busy)History();});
            menu.Items.Add("设置",null,delegate{ShowSettings();});
            menu.Items.Add("使用说明",null,delegate{if(!Busy)Help();});
            menu.Items.Add("图片功能",null,delegate{if(!Busy)Pictures(null);});
            menu.Items.Add("运行日志",null,delegate{if(!Busy)Modal(new LogForm());});
            var clearPins=menu.Items.Add("关闭全部页面钉",null,delegate{pins.Clear();});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出德芙截图工具",null,delegate{ExitThread();});
            foreach (ToolStripItem i in menu.Items)if(i is ToolStripMenuItem)i.Padding=new Padding(8,6,10,6);
            menu.Opening+=delegate{
                foreach(ToolStripItem item in menu.Items){
                    if(item==clearPins)break;
                    item.Enabled=!Busy && !showingDialog;
                }
                timed.Text=countdown==null?"延时截图  "+quick.Seconds+" 秒":"取消延时截图";
                if(countdown!=null)timed.Enabled=true;
                clearPins.Visible=pinsEnabled && pins.Pages.Count>0;
                clearPins.Enabled=!Busy && !showingDialog;
            };
            tray.Icon=mark;tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left){AppLog.Write("左键托盘截图");Capture();}};
            tray.BalloonTipClicked+=delegate{ShowSettings();};
            UpdateLabel();tray.Visible=true;SyncShelf();
            delay.Interval=90;
            delay.Tick+=delegate{delay.Stop();CaptureFrame();};
            settle.Tick+=delegate{
                settle.Stop();
                if(exiting || Busy || showingDialog)return;
                bool background=settings==null || !settings.Visible || settings.WindowState==FormWindowState.Minimized;
                ThreadPool.QueueUserWorkItem(delegate{IdleMemory.AfterUse(background);});
            };
            activate.Interval=500;
            activate.Tick+=delegate{if(show.WaitOne(0))ShowSettings();};
            activate.Start();
            if(!quiet) ShowSettings();
            else if(hint!=null)tray.ShowBalloonTip(5000,"德芙截图工具",hint,ToolTipIcon.Warning);
        }
        string Conflict(Keys k){return SettingsForm.FormatHotkey(k)+" 已被占用或系统保留，请换一个组合。";}
        void UpdateLabel(){
            wordMenu.Configure(keys.Registered && (keys.RegisteredKeys & Keys.Alt)!=0 && !quick.DelayHotkey);
            string text=keys.Registered?SettingsForm.FormatHotkey(hotkey):"快捷键冲突";
            tray.Text="德芙截图工具 1.3.0 正式版  ·  "+text;
            bool timed=quick.DelayHotkey && keys.Registered;
            snap.ShortcutKeyDisplayString=keys.Registered && !timed?text:"";
            if(timed)tray.Text+="  ·  延时 "+quick.Seconds+" 秒";
        }
        static string[] Options(Keys key,int count,int quality,bool enabled,int style,int offset,int percent,bool hints,bool rack,bool copy,bool floating,string folder){
            return new string[]{((int)key).ToString(),count.ToString(),quality.ToString(),enabled?"1":"0",
                style.ToString(),offset.ToString(),percent.ToString(),hints?"1":"0",rack?"1":"0",copy?"1":"0",floating?"1":"0",folder};
        }
        void CommitSettings(string temp){
            if(File.Exists(optionsFile))File.Replace(temp,optionsFile,null);
            else File.Move(temp,optionsFile);
        }
        void HideHints(){
            if(!pins.ShowHints || showingDialog || Busy || exiting)return;
            string temp=optionsFile+".tmp";
            try{
                // Write only the committed settings. Never persist unfinished form edits.
                File.WriteAllLines(temp,Options(hotkey,limit,Exporter.Quality,pinsEnabled,pinStyle,pinOffset,pinPercent,false,pins.RackEnabled,autoText,ballEnabled,store.Folder));
                CommitSettings(temp);
                pins.ShowHints=false;
                if(settings!=null)settings.ReflectHiddenHints();
            }catch(Exception ex){
                try{File.Delete(temp);}catch{}
                Program.Error("未能保存功能提示区设置。"+ex.Message);
            }
        }
        string Apply(Keys key,bool startup,int count,int quality,bool enabled,int style)
        {
            if(count<1||count>100)return "请设置保留 1 至 100 张截图。";
            var nextStore=store;
            bool move=!string.Equals(settings.Folder,store.Folder,StringComparison.OrdinalIgnoreCase);
            if(move){
                try{
                    if(!Path.IsPathRooted(settings.Folder) || settings.Folder.IndexOfAny(new char[]{'\n','\r'})>=0)return "请选择有效的本机文件夹。";
                    Directory.CreateDirectory(settings.Folder);
                    using(var probe=new FileStream(Path.Combine(settings.Folder,".defu-"+Guid.NewGuid().ToString("N")+".tmp"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
                    nextStore=new HistoryStore(settings.Folder);
                }catch(Exception ex){AppLog.Fault("历史目录不可用",ex);return "无法写入此目录，请重新选择。";}
            }
            bool bound=keys.Registered, changedStartup=false, previous=false;
            string temp=optionsFile+".tmp";
            if(!keys.Bind(key))return Conflict(key);
            try{
                File.WriteAllLines(temp,Options(key,count,quality,enabled,style,settings.PinOffset,settings.PinPercent,settings.PinHints,settings.Rack,settings.AutoText,settings.BallEnabled,settings.Folder));
                previous=Startup;
                if(previous!=startup){SetStartup(startup);changedStartup=true;}
                CommitSettings(temp);
            }catch(Exception e){
                if(bound)keys.Bind(hotkey);else keys.Unbind();
                try{if(changedStartup)SetStartup(previous);File.Delete(temp);}catch{}
                UpdateLabel();return "设置保存失败："+e.Message;
            }
            store=nextStore;ballEnabled=settings.BallEnabled;autoText=settings.AutoText;
            pins.RackEnabled=settings.Rack;SyncShelf();AppLog.Write("保存设置"+(move?" · 切换历史目录":""));
            pinsEnabled=enabled;pinStyle=style;pins.ShowHints=settings.PinHints;
            pinOffset=settings.PinOffset;pinPercent=settings.PinPercent;
            pins.SetLayout(pinOffset,pinPercent);
            if(!enabled)pins.Clear();
            pins.Style=style;
            hotkey=key;limit=count;Exporter.Quality=quality;hint=null;UpdateLabel();
            try{if(!move)store.Trim(limit);}catch(Exception ex){Program.Error("设置已保存，部分历史未能清理："+ex.Message);}
            return null;
        }
        void ShowSettings(){
            if(exiting || showingDialog || Busy)return;
            AppLog.Write("打开设置");
            if(settings!=null){settings.WindowState=FormWindowState.Normal;settings.Show();settings.Activate();return;}
            if(!keys.Registered && keys.Bind(hotkey)){hint=null;UpdateLabel();}
            settings=new SettingsForm(hotkey,Startup,limit,Exporter.Quality,hint,Apply,Capture,History,Help,pinsEnabled,pinStyle,pinOffset,pinPercent,pins.ShowHints);
            settings.ConfigureMore(store.Folder,autoText,ballEnabled,pins.RackEnabled);
            settings.DelayRequested+=StartCountdown;
            settings.DelaySettingsRequested+=PickDelay;
            settings.ReflectDelay(quick.Seconds,quick.DelayHotkey);
            settings.LogsRequested+=delegate{if(!Busy && !showingDialog)Modal(new LogForm());};
            settings.StickersRequested+=delegate{if(!Busy && !showingDialog)Modal(new StickerPicker(true));};
            settings.PicturesRequested+=Pictures;
            settings.ContactRequested+=delegate{if(!Busy && !showingDialog)Modal(new ContactForm());};
            settings.PinSettingsRequested+=PinPreferences;
            settings.Icon=mark;
            settings.FormClosed+=delegate{settings=null;ScheduleCleanup();};
            settings.Resize+=delegate{if(settings!=null && settings.WindowState==FormWindowState.Minimized)ScheduleCleanup();};
            settings.Show();settings.Activate();
        }
        void Modal(Form f,Action completed=null){
            if(!(f is LogForm))AppLog.Write("打开 "+f.GetType().Name);
            showingDialog=true;SyncShelf();
            try{
                using(f){
                    f.Icon=mark;
                    Form owner=(Form)editor??(Form)settings;
                    if(owner!=null && owner.Visible && owner.WindowState!=FormWindowState.Minimized){ f.TopMost=owner.TopMost;f.ShowDialog(owner);}
                    else f.ShowDialog();
                    if(completed!=null && f.DialogResult==DialogResult.OK)completed();
                }
            }finally{showingDialog=false;SyncShelf();}
        }
        void ScheduleCleanup(){
            settle.Stop();
            if(!Busy && !exiting && !showingDialog)settle.Start();
        }
        void SyncShelf(){
            ScheduleCleanup();
            if(!Busy)captureSession=false;
            if(ball!=null&&!ball.IsDisposed)ball.Visible=ballEnabled && !Busy && !showingDialog && !exiting;
            pins.Suspended=exiting || (!captureSession && (Busy || showingDialog));
            pins.Capturing=captureSession && !exiting;
        }
        void Pictures(string[] files)
        {
            if(showingDialog || Busy || exiting)return;
            AppLog.Write(files==null?"打开图片功能":"拖入图片");
            Bitmap image=null;string[] collage=null;
            var picker=files==null?new ImageImportForm():new ImageImportForm(files);
            picker.EditRequested+=delegate(Bitmap b){image=b;};
            picker.CollageRequested+=delegate(string[] selection){collage=selection;};
            Modal(picker);
            if(image!=null)OpenPicture(image,null);
            else if(collage!=null && collage.Length>=2){
                var window=new CollageForm(collage);
                Bitmap output=null;
                Modal(window,delegate{output=window.TakeResult();});
                if(output==null)return;
                if(window.SavedDirectly)Publish(output,null,false,true);
                else OpenPicture(output,null,true);
            }
        }
        void History(){
            if(showingDialog || countdown!=null || delay.Enabled || rolling!=null)return;
            Bitmap edit=null;string[] selected=null;
            var dialog=new HistoryForm(store,Program.Copy){PinsEnabled=pinsEnabled};
            dialog.EditRequested+=delegate(Bitmap b){edit=b;};
            dialog.PinsRequested+=delegate(string[] files){selected=files;};
            Modal(dialog);
            if(selected!=null && pinsEnabled){
                pins.AddFiles(selected);
                // Keep any active edit intact. The shelf opens once that edit ends.
            }
            if(edit!=null){
                if(dialog.SavedDirectly)Publish(edit,null,false,true);
                else OpenPicture(edit,null,dialog.IsCollage,dialog.EditPath);
            }
        }
        void OpenPicture(Bitmap bitmap,int? pin,bool collage=false,string path=null){
            if(exiting){bitmap.Dispose();return;}
            Rectangle bounds=Screen.FromPoint(Cursor.Position).WorkingArea;
            EditorForm prepared=null;
            if(!string.IsNullOrEmpty(path)){
                try{
                    using(var project=EditArchive.Load(path,bitmap.Size))if(project!=null){
                        var background=project.Take();
                        try{prepared=new EditorForm(background,bounds,true);prepared.RestoreProject(project);}
                        catch{if(prepared!=null)prepared.Dispose();else background.Dispose();prepared=null;throw;}
                        collage=project.Lossless;bitmap.Dispose();AppLog.Write("恢复历史标注层");
                    }
                }catch(Exception ex){
                    AppLog.Fault("加载标注层",ex);
                    Program.Error("此图片的可编辑标注无法恢复，将打开已保存的成图。");
                }
            }
            if(editor==null){
                try{Edit(prepared==null?bitmap:null,bounds,true,pin,collage?"拼图编辑":pin.HasValue?"页面钉编辑":"图片编辑",collage,prepared);}
                catch(Exception ex){AppLog.Fault("打开图片编辑器",ex);SyncShelf();Program.Error(ex.Message);}
                return;
            }
            // Editing history from a live capture must not discard the active selection.
            var parent=editor;
            using(var child=prepared??new EditorForm(bitmap,bounds,true)){
                child.Icon=mark;
                Attach(child,pin,collage?"拼图编辑":"图片编辑",collage);
                editor=child;
                try{child.ShowDialog(parent);}
                finally{editor=parent;SyncShelf();}
            }
        }
        void Help(){if(!showingDialog && !Busy)Modal(new GuideForm());}
        void Capture(){Capture(false);}
        void Capture(bool instant){
            if(Busy||exiting||showingDialog)return;
            captureSession=true;
            menu.Close();delay.Start();SyncShelf();
            if(instant){delay.Stop();CaptureFrame();}
        }
        void CaptureFrame(){
            try{
                var area=SystemInformation.VirtualScreen;
                var timing=System.Diagnostics.Stopwatch.StartNew();
                var frame=Program.Grab(area);
                // Window enumeration can be slower than the compositor's next
                // frame. Freeze the pixels first, then collect hit targets.
                try{screenPopup=ScrollPopup.Snapshot();}catch{frame.Dispose();throw;}
                // Freeze first, so disk I/O does not interfere with a transient popup.
                AppLog.Stage("截图","桌面采集完成",timing.ElapsedMilliseconds,area.Width,area.Height);
                AppLog.Write(screenPopup.HasPopup?"截取下拉菜单画面":"截取桌面");
                Edit(frame,area,false);
            }catch(Exception ex){AppLog.Fault("截图启动",ex);SyncShelf();Program.Error("无法截取桌面。\n"+ex.Message);}
        }
        void Edit(Bitmap image,Rectangle bounds,bool isLong,int? pin=null,string label=null,bool collage=false,EditorForm prepared=null)
        {
            if(exiting){if(prepared!=null)prepared.Dispose();else image.Dispose();return;}
            try{editor=prepared??new EditorForm(image,bounds,isLong);if(!isLong)editor.PrepareCapture(screenPopup);}
            catch{if(editor!=null)editor.Dispose();else if(image!=null)image.Dispose();editor=null;throw;}
            editor.Icon=mark;
            Rectangle requested=Rectangle.Empty;int direction=0;
            SyncShelf();
            Attach(editor,pin,label,collage);
            editor.LongRequested+=delegate(Rectangle selected,int axis){requested=selected;direction=axis;};
            editor.FormClosed+=delegate{
                editor=null;
                try{if(!requested.IsEmpty && !exiting)StartRolling(requested,direction);}
                finally{SyncShelf();}
            };
            try{
                editor.Show();if(editor!=null&&isLong)editor.Activate();
                AppLog.Runtime(isLong?"图片编辑窗口已打开":"截图选区已打开");
            }
            catch{if(editor!=null)editor.Dispose();editor=null;throw;}
        }
        void Attach(EditorForm form,int? pin,string label,bool collage)
        {
            form.Configure(pinsEnabled,label,collage);form.AutoText=autoText;
            form.HistoryRequested+=History;
            form.Confirmed+=delegate(Bitmap result){Publish(result,pin,false,collage,form);};
            form.PinRequested+=delegate(Bitmap result){Publish(result,pin,true,collage,form);};
        }
        void Publish(Bitmap result,int? pin,bool pinNow,bool lossless,EditorForm form=null)
        {
            using(result){
                bool copied=false;string file=null;string step="成图编码";
                AppLog.Write(pinNow?"钉图并保存":"确认并复制");
                try {
                    AppLog.Runtime("成图尺寸 "+result.Width+"×"+result.Height+" · 质量 "+(lossless?0:Exporter.Quality));
                    var timing=System.Diagnostics.Stopwatch.StartNew();
                    byte[] encoded=lossless?Exporter.Png(result):Exporter.Encode(result);
                    AppLog.Stage("确认截图","编码完成",timing.ElapsedMilliseconds,result.Width,result.Height);
                    step="复制成图";AppLog.Checkpoint("开始写入剪贴板");timing.Restart();
                    if(lossless || Exporter.Quality==0)copied=Program.Copy(result,encoded);
                    else using(var stream=new MemoryStream(encoded,false))
                        using(var decoded=new Bitmap(stream))copied=Program.Copy(decoded,encoded);
                    AppLog.Stage("确认截图",copied?"剪贴板写入完成":"剪贴板写入失败",timing.ElapsedMilliseconds,result.Width,result.Height);
                    step="历史存储";AppLog.Checkpoint("开始保存历史成图");timing.Restart();
                    file=store.Add(encoded,limit);
                    AppLog.Stage("确认截图","历史成图保存完成",timing.ElapsedMilliseconds,result.Width,result.Height);
                    if(form!=null)try{
                        AppLog.Checkpoint("检查并保存可编辑标注");timing.Restart();
                        form.SaveProject(file,encoded);
                        AppLog.Stage("确认截图","标注处理完成",timing.ElapsedMilliseconds,result.Width,result.Height);
                    }
                    catch(Exception layerError){AppLog.Fault("保存图层",layerError);Program.Error("成图已保存，但未能保存可编辑标注。");}
                }catch(Exception ex){
                    AppLog.Fault(step,ex);if(!copied)copied=Program.Copy(result);
                    Program.Error((copied?"已复制，但历史未保存。":"历史未保存。")+"\n"+ex.Message);
                }
                if(pinsEnabled && (pin.HasValue || pinNow)){
                    try {
                        AppLog.Checkpoint("更新页面钉");
                        if(pin.HasValue)pins.Replace(pin.Value,(Bitmap)result.Clone(),file,lossless || Exporter.Quality==0);
                        else pins.Add((Bitmap)result.Clone(),form==null?null:form.DesktopOrigin,file,lossless || Exporter.Quality==0);
                    }catch(Exception ex){AppLog.Fault("页面钉更新",ex);Program.Error("页面钉未能更新。\n"+ex.Message);}
                }
                AppLog.Checkpoint("本次截图处理结束");
            }
        }
        void StartRolling(Rectangle area,int axis){
            Bitmap result=null;
            AppLog.Write("开始长截图 · 模式 "+axis);
            rolling=new LongForm(area,axis,screenPopup);
            rolling.Icon=mark;
            rolling.Finished+=delegate(Bitmap b){result=b;};
            rolling.FormClosed+=delegate{
                rolling=null;
                try{if(result!=null)Edit(result,Screen.FromRectangle(area).WorkingArea,true);}
                finally{SyncShelf();}
            };
            try{rolling.Show();}catch{if(rolling!=null)rolling.Dispose();rolling=null;throw;}
        }
        protected override void ExitThreadCore(){
            if(settings!=null)settings.Close();
            if(settings!=null)return;
            exiting=true;delay.Stop();
            if(countdown!=null)countdown.End(false);
            if(rolling!=null)rolling.Close();
            if(editor!=null)editor.Close();
            base.ExitThreadCore();
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                exiting=true;
                if(countdown!=null){countdown.Dispose();countdown=null;}
                wordMenu.Dispose();settle.Dispose();activate.Dispose();delay.Dispose();keys.Dispose();pins.Dispose();ball.Dispose();
                tray.Visible=false;tray.Dispose();menu.Dispose();mark.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
