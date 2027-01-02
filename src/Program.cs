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
[assembly:AssemblyTitle("一得截图工具")]
[assembly:AssemblyInformationalVersion("2.8.0")]
[assembly:AssemblyDescription("一得截图工具 2.8.0 正式版")]
[assembly:AssemblyProduct("一得截图工具")]
[assembly:AssemblyVersion("2.8.0.0")]
[assembly:AssemblyFileVersion("2.8.0.0")]

namespace DefuSnap
{
    internal static class Program
    {
        internal static string DataFolder {
            get{return StoragePaths.Current.DataFolder;}
        }
        [STAThread] static void Main(string[] args)
        {
            if(args.Length==1 && args[0]==OcrWorker.Switch){OcrWorker.Serve();return;}
            LocalCodeReader.Register();
            bool quiet = Array.Exists(args, a=>a=="--tray");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string[] files;bool fromShell;
            try{files=ImageInbox.Parse(args,out fromShell);}
            catch(ArgumentException e){Error(e.Message);return;}
            bool direct=files!=null && ImageInbox.IsDropLaunch(args);
            bool primary;
            using(var gate=new Mutex(true,StoragePaths.Current.MutexName,out primary))
            using(var show=new EventWaitHandle(false, EventResetMode.AutoReset, StoragePaths.Current.ShowName))
            {
                if(!primary) {
                    if(files!=null){
                        if(!ImageInbox.Forward(StoragePaths.Current.RunName,files,fromShell,direct))
                            Error("未能把图片交给正在运行的一得截图工具。请稍后重试，或先退出正在运行的版本。");
                    }else if(!quiet)show.Set();
                    return;
                }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                AppLog.Start(Program.DataFolder);
                AppTheme.SetDark(SnapContext.ReadNightMode(Path.Combine(DataFolder,"options.ini")));
                Application.ThreadException += delegate(object sender,ThreadExceptionEventArgs e){
                    AppLog.Fault("界面异常",e.Exception);Error(e.Exception.Message);
                };
                try{
                    using(var inbox=new ImageInbox(StoragePaths.Current.RunName,files,fromShell,direct))
                    using(var session=new SessionWindow())
                    using(var monitor=new HealthMonitor())
                    using(var app=new SnapContext(show,quiet || files!=null,inbox)) Application.Run(app);
                    AppLog.End();
                }catch(Exception ex){AppLog.Crash("主程序异常",ex);Error(ex.Message);}
            }
        }

        // HWND_MESSAGE hotkey windows do not receive shutdown broadcasts.
        // Keep an invisible top-level window even when only the tray is open.
        internal sealed class SessionWindow : NativeWindow, IDisposable
        {
            internal SessionWindow(){CreateHandle(new CreateParams{Caption="一得截图工具 · Windows 会话",ExStyle=0x80});}
            protected override void WndProc(ref Message m){
                if(m.Msg==0x0011){ // WM_QUERYENDSESSION
                    AppLog.SessionEnding(true);m.Result=new IntPtr(1);return;
                }
                if(m.Msg==0x0016){ // WM_ENDSESSION
                    if(m.WParam==IntPtr.Zero)AppLog.SessionEnding(false);
                    else{AppLog.SessionEnding(true);AppLog.End();}
                    m.Result=IntPtr.Zero;return;
                }
                base.WndProc(ref m);
            }
            public void Dispose(){DestroyHandle();}
        }

        internal static void Error(string text)
        {
            AppLog.Runtime("弹出错误提示");
            SnapPrompt.Show(Form.ActiveForm,text,"一得截图工具",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }

        [DllImport("user32.dll")] internal static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        internal static bool EscapeDown {get{return GetAsyncKeyState((int)Keys.Escape)<0;}}
        [DllImport("user32.dll")] internal static extern int ReleaseDC(IntPtr window,IntPtr dc);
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
        internal static Bitmap Grab(Rectangle area,Bitmap reusable=null)
        {
            var image = reusable??new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            try {
                using(var g=Graphics.FromImage(image))
                    if(!CopyWithLayers(g,area))g.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
                HdrCapture.Correct(image,area);
                return image;
            } catch { image.Dispose();throw; }
        }

        internal static void CopyText(string text)
        {
            var data=new DataObject();
            data.SetText(text,TextDataFormat.UnicodeText);
            Clipboard.SetDataObject(data,true,4,30);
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
            }catch(Exception ex){AppLog.Fault("复制图片",ex);Error("写入剪贴板失败，请稍后重试。\n"+ex.Message);return false;}
        }
    }

    internal sealed partial class SnapContext: ApplicationContext
    {
        const string StartupPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        static string RunName {get{return StoragePaths.Current.RunName;}}
        readonly KeyWindow keys=new KeyWindow();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly Icon mark=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        readonly Timer activate=new Timer();
        readonly TaskbarImageDrop taskbarDrop;
        readonly ImageInbox imageInbox;
        readonly Timer delay=new Timer();
        long captureAt;
        readonly Timer settle=new Timer{Interval=7000};
        readonly string optionsFile;
        HistoryStore store;
        readonly QuickBall ball;
        bool autoText,ballEnabled,captureGuides=true,autoDetect=true,quickCapture,hoverCode;
        TimeWatermark watermark=new TimeWatermark();
        CustomWatermark otherWatermark=new CustomWatermark();
        internal static bool ReadNightMode(string file){
            try{
                if(!File.Exists(file))return false;
                var rows=File.ReadAllLines(file);
                return rows.Length>17 && rows[17]=="1";
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return false;
        }
        ScrollPopup screenPopup;
        readonly PinShelf pins=new PinShelf();
        bool pinsEnabled=true;
        int pinStyle,pinOffset,pinPercent=100;
        Keys hotkey=Keys.Control|Keys.Alt|Keys.F8;
        int limit=10,ballFade;
        bool pinTop=true,pinToRack;
        DesktopPinOptions desktopPins=new DesktopPinOptions();
        string pendingCapture;
        string committedExtra="1|0|0|0|0|";
        void LoadExtra(string raw,Keys capture,bool enablePins){
            var extras=raw.Split('|');int alpha,mode;
            if((extras.Length<6 || extras.Length>16) || !int.TryParse(extras[2],out alpha) || !int.TryParse(extras[3],out mode))return;
            desktopPins=DesktopPinOptions.Parse(extras);
            pins.ApplyAppearance(desktopPins);
            pins.PinTransparency=desktopPins.Transparency;
            pins.StackPins=extras.Length>6 && extras[6]=="1";
            if(!pins.StackPins)pins.Landing=PinPosition.Default;
            pinTop=extras[0]!="0";pinToRack=extras[1]=="1";ballFade=Math.Max(0,Math.Min(100,alpha));
            HdrCapture.Mode=Math.Max(0,Math.Min(2,mode));
            Shortcuts.Load(extras[5],extras[4]=="1",capture,enablePins && desktopPins.Enabled?desktopPins.Key:Keys.None);
            committedExtra=raw;
        }
        void ChangeLimit(int n){
            string temp=optionsFile+".tmp";
            File.WriteAllLines(temp,Options(hotkey,n,Exporter.Quality,pinsEnabled,pinStyle,pinOffset,pinPercent,pins.ShowHints,pins.RackEnabled,autoText,ballEnabled,store.Folder,committedExtra));
            CommitSettings(temp); limit=n;if(settings!=null)settings.ReflectLimit(n);
        }
        SettingsForm settings;
        EditorForm editor;
        CollageForm droppedCollage;
        LongForm rolling;
        ToolStripMenuItem snap,clipboardPin;
        bool showingDialog,exiting,captureSession,committingSettings;
        string hint=null;
        bool Busy {get{return loadingImage || committingSettings || restoringMenu || countdown!=null || delay.Enabled || editor!=null || rolling!=null;}}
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
        public SnapContext(EventWaitHandle show,bool quiet,ImageInbox inbox)
        {
            string path=Program.DataFolder;
            Directory.CreateDirectory(path);
            optionsFile=Path.Combine(path,"options.ini");
            bool rackHeld=false;
            if(!StoragePaths.Current.Portable)ReleasePreferences.ImportNewSettings(path,optionsFile);
            store=new HistoryStore(HistoryStore.InitialFolder(path));
            if(File.Exists(optionsFile)){
                try{
                    string[] data=File.ReadAllLines(optionsFile);
                    int code=int.Parse(data[0]),count=int.Parse(data[1]);
                    if(count<0 || count>HistoryStore.MaxCount || !Shortcuts.Valid((Keys)code))throw new FormatException();
                    hotkey=(Keys)code;limit=count;
                    if(hotkey==Shortcuts.ClearAllKey)Shortcuts.Load(null,false,hotkey);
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
                        if(data.Length>11){
                            string folder=StoragePaths.Current.ResolveHistory(data[11]);
                            if(folder!=null)store=new HistoryStore(folder);
                        }
                        if(data.Length>12)LoadExtra(data[12],hotkey,pinsEnabled);
                        if(pins.StackPins && data.Length>13)pins.Landing=PinPosition.Decode(data[13]);
                        autoDetect=ReadAutoDetect(data);
                        captureGuides=ReadCaptureGuides(data);
                        quickCapture=ReadQuickCapture(data);
                        pins.LinkDrag=ReadRackLink(data);
                        hoverCode=ReadHoverCode(data);
                        rackHeld=ReadRackHold(data);
                        if(data.Length>18)watermark=TimeWatermark.Parse(data[18]);
                        if(data.Length>19)otherWatermark=CustomWatermark.Parse(data[19]);
                    }
                    access=AccessKeys.Load(data.Length>14?data[14]:"",hotkey,pinsEnabled && desktopPins.Enabled?desktopPins.Key:Keys.None,Shortcuts.Snapshot());
                    int q;
                    if(data.Length>=3 && int.TryParse(data[2],out q) && q>=0 && q<=2)Exporter.Quality=q;
                }catch{hint="设置读取失败，已采用默认值。";}
            }
            if(limit==0)store.MakeCurrent();else store.ClearOrphanEdits();
            EditorForm.LoadToolbar();
            quick=new QuickPreferences(path);
            ball=new QuickBall(BallCommand,SaveButtons,quick.Slots,quick){Transparency=ballFade};
            pins.SetDefaults(pinTop,pinToRack);
            pins.Style=pinStyle;pins.SetLayout(pinOffset,pinPercent);
            StartRack(rackHeld);
            pins.PlacementRequested+=SavePlacement;
            pins.EditRequested+=delegate(int id,Bitmap bitmap){
                if(Busy || showingDialog || exiting){bitmap.Dispose();return;}
                OpenPicture(bitmap,id,false,pins.HistoryPath(id));
            };
            keys.Recording=delegate{return settings!=null && settings.RecordingHotkey;};
            RegisterHotkeys();
            if(hint==null && AppLog.Interrupted)hint="上次运行异常结束。可在「运行日志」查看并导出记录。";
            if(hint==null && AppLog.Failed)hint="诊断日志写入受限，请检查存储空间或目录权限。";
            keys.Pressed+=delegate(Keys actual){
                if(settings!=null && settings.RecordingHotkey){settings.RegisteredKey(actual,KeyWindow.GetMessageTime());return;}
                if(actual==keys.Bindings.Pin){PinClipboard();return;}
                if(committingSettings)return;
                if(actual==keys.Bindings.Ocr){BallCommand("ocr");return;}
                if(actual==keys.Bindings.History){if(!Busy)History();return;}
                if(actual==keys.Bindings.Rack){RevealRack();return;}
                if(rolling!=null){rolling.Finish();return;}
                if(quick.DelayHotkey)StartCountdown(true);
                else HotkeyCapture();
            };
            LightMenu.Style(menu,true);
            trayLayout=ToolbarLayout.Load(TrayPath,true);
            BuildTray();
            menu.Opening+=delegate{RefreshTray();};
            tray.Icon=mark;tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left){AppLog.Write("左键托盘截图");Capture();}};
            tray.BalloonTipClicked+=delegate{ShowSettings();};
            UpdateLabel();tray.Visible=true;SyncShelf();
            delay.Interval=15;
            delay.Tick+=delegate{
                if(Program.EscapeDown || keys.EscapePending){delay.Stop();pendingCapture=null;SyncShelf();return;}
                if(System.Diagnostics.Stopwatch.GetTimestamp()<captureAt)return;
                delay.Stop();CaptureFrame();
            };
            settle.Tick+=delegate{
                settle.Stop();
                if(exiting || Busy || showingDialog)return;
                bool background=settings==null || !settings.Visible || settings.WindowState==FormWindowState.Minimized;
                ThreadPool.QueueUserWorkItem(delegate{IdleMemory.AfterUse(background);});
            };
            imageInbox=inbox;
            taskbarDrop=new TaskbarImageDrop(ReceiveDrop);
            activate.Interval=inbox.Ready?15:500;
            activate.Tick+=delegate{
                activate.Interval=500;
                if(show.WaitOne(0))ShowSettings();
                WindowImageDrop.AttachOpenForms(ReceiveDrop);
                if(inbox.Ready)OpenPendingImages(inbox);
            };
            activate.Start();
            if(!quiet) ShowSettings();
            else if(shortcutWarning!=null || hint!=null)tray.ShowBalloonTip(5000,"一得截图工具",shortcutWarning??hint,ToolTipIcon.Warning);
        }
        string shortcutWarning;
        static string Conflict(Keys k,bool pin){
            return (pin?"剪切板钉图 ":"截图 ")+SettingsForm.FormatHotkey(k)+" 已被占用或系统保留，请在"+(pin?"「快捷键」更改或关闭。":"「通用设置」更改。");
        }
        void RegisterHotkeys(){
            if(!Shortcuts.Enabled){shortcutWarning=null;return;}
            // An existing capture shortcut always takes precedence over a new default.
            Keys failed;
            var bindings=keys.Bindings;
            shortcutWarning=bindings.Change(hotkey,bindings.Pin,out failed)?null:Conflict(hotkey,false);
            if(pinsEnabled && desktopPins.Enabled){
                string error=Shortcuts.ClipboardConflict(Shortcuts.Snapshot(),hotkey,desktopPins.Key);
                if(error==null && !bindings.Change(bindings.Capture,desktopPins.Key,out failed))error=Conflict(failed,true);
                if(shortcutWarning==null)shortcutWarning=error;
            }
            RegisterAccess();
        }
        bool readingClipboard;
        void PinClipboard(){
            if(exiting || readingClipboard || !pinsEnabled)return;
            if(Busy || showingDialog){
                PinNotice("请先结束当前操作，再使用剪切板钉图。");return;
            }
            readingClipboard=true;
            try{
                menu.Close();
                string original;
                var image=ClipboardPinContent.Read(Clipboard.GetDataObject(),out original);
                if(image==null){PinNotice("请先复制文字或一张图片。");return;}
                if(exiting || !pinsEnabled || Busy || showingDialog){image.Dispose();return;}
                // Add takes ownership. Avoid the capture publishing path, which
                // writes history and replaces the clipboard with a bitmap.
                pins.Add(image,plainText:original);
                if(!pins.ToRack && pins.PinTransparency==100)PinNotice("已钉到桌面。贴图透明度为 100%，可在「钉图与悬浮球」中恢复可见。");
            }catch(InvalidDataException e){PinNotice(e.Message);}
            catch(ExternalException){PinNotice("剪贴板正忙，请稍后再试。");}
            catch(Exception){PinNotice("未能钉图，请重新复制文字或图片后再试。");}
            finally{readingClipboard=false;ScheduleCleanup();}
        }
        void PinNotice(string message){
            if(!exiting)tray.ShowBalloonTip(3500,"剪切板钉图",message,ToolTipIcon.Info);
        }
        void UpdateLabel(){
            bool registered=keys.Bindings.Capture!=Keys.None;
            wordMenu.Configure(registered && !HotGesture.Special(keys.Bindings.Capture) && (keys.Bindings.Capture & Keys.Alt)!=0 && !quick.DelayHotkey);
            textOnly.ShortcutKeyDisplayString=keys.Bindings.Ocr==Keys.None?"":SettingsForm.FormatHotkey(keys.Bindings.Ocr);
            clipboardPin.ShortcutKeyDisplayString=keys.Bindings.Pin==Keys.None?"":SettingsForm.FormatHotkey(keys.Bindings.Pin);
            string text=registered?SettingsForm.FormatHotkey(hotkey):Shortcuts.Enabled?"快捷键冲突":"快捷键已关闭";
            tray.Text=AppLog.Product+"  ·  "+text;
            bool timed=quick.DelayHotkey && registered;
            snap.ShortcutKeyDisplayString=registered && !timed?text:"";
            LightMenu.FitShortcuts(menu);
            if(timed)tray.Text+="  ·  延时 "+quick.Seconds+" 秒";
        }
        void SavePlacement(PinPosition position){
            if(exiting || !pins.StackPins || position==null || !position.IsSet)return;
            string temp=optionsFile+".tmp";
            try{
                File.WriteAllLines(temp,Options(hotkey,limit,Exporter.Quality,pinsEnabled,pinStyle,pinOffset,pinPercent,pins.ShowHints,pins.RackEnabled,autoText,ballEnabled,store.Folder,committedExtra,position));
                CommitSettings(temp);
                pins.Landing=position;
                AppLog.Write("钉图 · 已记住重叠位置");
            }catch(Exception ex){
                try{File.Delete(temp);}catch{}
                AppLog.Fault("保存重叠钉图位置",ex);
                Program.Error("钉图已移动，但未能保存重叠位置。请右键钉图重新设置。");
            }
        }
        // Older settings end at the access keys. Only an explicit 0 disables detection.
        internal static bool ReadQuickCapture(string[] data){return data.Length>20 && data[20]=="1";}
        internal static bool ReadRackLink(string[] data){return data.Length>21 && data[21]=="1";}
        internal static bool ReadHoverCode(string[] data){return data.Length>22 && data[22]=="1";}
        internal static bool ReadRackHold(string[] data){return data.Length>23 && data[23]=="1";}
        internal static bool ReadCaptureGuides(string[] data){return data.Length<=16 || data[16]!="0";}
        internal static bool ReadAutoDetect(string[] data){return data.Length<=15 || data[15]!="0";}
        string[] Options(Keys key,int count,int quality,bool enabled,int style,int offset,int percent,bool hints,bool rack,bool copy,bool floating,string folder,string extra,PinPosition location=null,AccessKeys shortcuts=null,bool? detect=null,bool? guides=null,bool? night=null,TimeWatermark stamp=null,CustomWatermark other=null,bool? quickMode=null,bool? linkDrag=null,bool? hoverResult=null,bool? rackHeld=null){
            return new string[]{((int)key).ToString(),count.ToString(),quality.ToString(),enabled?"1":"0",
                style.ToString(),offset.ToString(),percent.ToString(),hints?"1":"0",rack?"1":"0",copy?"1":"0",floating?"1":"0",
                StoragePaths.Current.EncodeHistory(folder),extra,(location??pins.Landing).Encode(),(shortcuts??access).Encode(),(detect??autoDetect)?"1":"0",
                (guides??captureGuides)?"1":"0",(night??AppTheme.Dark)?"1":"0",(stamp??watermark).Encode(),(other??otherWatermark).Encode(),
                (quickMode??quickCapture)?"1":"0",(linkDrag??pins.LinkDrag)?"1":"0",(hoverResult??hoverCode)?"1":"0",
                enabled && rack && (rackHeld??pins.RackHeld)?"1":"0"};
        }
        void CommitSettings(string temp){
            if(File.Exists(optionsFile))File.Replace(temp,optionsFile,null);
            else File.Move(temp,optionsFile);
        }
        bool SaveQuickWatermark(TimeWatermark clock,CustomWatermark other){
            string temp=optionsFile+".tmp";
            try{
                File.WriteAllLines(temp,Options(hotkey,limit,Exporter.Quality,pinsEnabled,pinStyle,pinOffset,pinPercent,
                    pins.ShowHints,pins.RackEnabled,autoText,ballEnabled,store.Folder,committedExtra,stamp:clock,other:other));
                CommitSettings(temp);
            }catch(Exception ex){
                try{File.Delete(temp);}catch{}
                AppLog.Fault("保存水印",ex);return false;
            }
            watermark=clock.Copy();otherWatermark=other.Copy();
            if(settings!=null){
                settings.ConfigureWatermark(watermark);
                settings.ConfigureOtherWatermark(otherWatermark);
            }
            return true;
        }
        void StartRack(bool held){
            pins.EnableEmptyRack(pinsEnabled,held);
            pins.HideHintsRequested+=delegate{SaveRackControls(true);};
            pins.DragLinkRequested+=delegate{SaveRackControls(false);};
            pins.HoldRequested+=value=>SaveRackControls(false,value);
        }
        bool SaveRackControls(bool hideHints,bool? held=null){
            if((hideHints && !pins.ShowHints) || showingDialog || Busy || committingSettings || exiting)return false;
            bool link=hideHints || held.HasValue ? pins.LinkDrag : !pins.LinkDrag;
            string temp=optionsFile+".tmp";
            try{
                // Write only the committed settings. Never persist unfinished form edits.
                File.WriteAllLines(temp,Options(hotkey,limit,Exporter.Quality,pinsEnabled,pinStyle,pinOffset,pinPercent,!hideHints && pins.ShowHints,pins.RackEnabled,autoText,ballEnabled,store.Folder,committedExtra,linkDrag:link,rackHeld:held));
                CommitSettings(temp);
                if(hideHints){
                    pins.ShowHints=false;
                    if(settings!=null)settings.ReflectHiddenHints();
                }else pins.LinkDrag=link;
                return true;
            }catch(Exception ex){
                try{File.Delete(temp);}catch{}
                Program.Error("未能保存晾衣架设置。"+ex.Message);
                return false;
            }
        }
        string Apply(Keys key,bool startup,int count,int quality,bool enabled,int style)
        {
            if(committingSettings || countdown!=null || editor!=null || rolling!=null)return "请等当前操作结束后再更改设置。";
            committingSettings=true;
            try{return ApplyChanges(key,startup,count,quality,enabled,style);}
            finally{committingSettings=false;SyncShelf();}
        }
        string ApplyChanges(Keys key,bool startup,int count,int quality,bool enabled,int style)
        {
            if(count<0||count>HistoryStore.MaxCount)return "请设置保留 0 至 1000 张截图。";
            HistoryStore.Migration migration;
            try{migration=store.PrepareMigration(settings.Folder);}
            catch(Exception ex){AppLog.Fault("检查历史迁移",ex);return "无法切换历史目录。"+ex.Message;}
            bool move=migration!=null;
            var nextStore=move?migration.Destination:store;
            showingDialog=true;
            try{
                if(count>0 && (move || count!=limit) && !nextStore.ConfirmTrim(settings,count,migration))return move?"未迁移历史。可以先提高保留数量再切换路径。":"保留数量未更改。";
            }finally{showingDialog=false;}
            bool changedStartup=false, previous=false;
            string temp=optionsFile+".tmp";
            Keys failed,pinKey=settings.ActiveClipboardKey;
            var nextAccess=settings.Access;
            var nextWatermark=settings.Watermark;
            var nextOther=settings.OtherWatermark;
            bool nextDetect=settings.AutoDetect,trim=move || count!=limit;
            var registered=keys.Bindings;
            var oldPin=pinsEnabled && desktopPins.Enabled?desktopPins.Key:Keys.None;
            bool enableShortcuts=settings.ShortcutsEnabled;
            Func<Keys,Keys,Keys,Keys> bind=(wanted,previousKey,live)=>Shortcuts.RequestedGlobal(enableShortcuts,wanted,previousKey,live);
            try{
                if(!registered.Change(bind(key,hotkey,registered.Capture),bind(pinKey,oldPin,registered.Pin),
                    bind(nextAccess.ActiveHistory,access.ActiveHistory,registered.History),bind(nextAccess.ActiveRack,access.ActiveRack,registered.Rack),
                    bind(nextAccess.ActiveOcr,access.ActiveOcr,registered.Ocr),out failed,delegate{
                    File.WriteAllLines(temp,Options(key,count,quality,enabled,style,settings.PinOffset,settings.PinPercent,settings.PinHints,settings.Rack,settings.AutoText,settings.BallEnabled,nextStore.Folder,settings.Extra,settings.StackPins?pins.Landing:PinPosition.Default,nextAccess,nextDetect,settings.Guides,settings.Night,nextWatermark,nextOther,settings.QuickCapture,hoverResult:settings.HoverCode));
                    previous=Startup;
                    if(previous!=startup){SetStartup(startup);changedStartup=true;}
                    if(move){
                        showingDialog=true;
                        try{SyncShelf();HistoryTransfer.Run(settings,migration,delegate{CommitSettings(temp);});}
                        finally{showingDialog=false;SyncShelf();}
                    }else CommitSettings(temp);
                },resuming:enableShortcuts && !Shortcuts.Enabled))return failed==key || failed==pinKey ? Conflict(failed,failed==pinKey) : AccessWarning(failed,nextAccess);
            }catch(Exception e){
                try{if(changedStartup)SetStartup(previous);File.Delete(temp);}catch{}
                if(move)AppLog.Fault("迁移历史截图",e);
                UpdateLabel();return (move?"历史迁移失败，仍使用原目录。":"设置保存失败：")+e.Message;
            }
            if(move)foreach(var page in pins.Pages)page.RemapHistory(migration.Moved);
            access=nextAccess;autoDetect=nextDetect;captureGuides=settings.Guides;quickCapture=settings.QuickCapture;
            hoverCode=settings.HoverCode;
            watermark=nextWatermark;
            otherWatermark=nextOther;
            if(settings.Night!=AppTheme.Dark)AppTheme.SetDark(settings.Night);
            store=nextStore;store.MakeCurrent();ballEnabled=settings.BallEnabled;autoText=settings.AutoText;
            LoadExtra(settings.Extra,key,enabled);ball.Transparency=ballFade;
            pins.RackEnabled=settings.Rack;pins.SetDefaults(pinTop,pinToRack);SyncShelf();AppLog.Write("保存设置"+(move?" · 切换历史目录":""));
            pinsEnabled=enabled;pinStyle=style;pins.ShowHints=settings.PinHints;
            pins.EnableEmptyRack(enabled);
            pinOffset=settings.PinOffset;pinPercent=settings.PinPercent;
            pins.SetLayout(pinOffset,pinPercent);
            if(!enabled)pins.Clear();
            pins.Style=style;
            hotkey=key;limit=count;Exporter.Quality=quality;shortcutWarning=hint=null;
            if(Shortcuts.Enabled && (registered.Capture!=key || registered.Pin!=pinKey || registered.History!=access.ActiveHistory || registered.Rack!=access.ActiveRack || registered.Ocr!=access.ActiveOcr))RegisterHotkeys();
            settings.ShortcutWarning=shortcutWarning;
            UpdateLabel();
            if(trim && limit>0)try{store.Trim(limit);}catch(Exception ex){Program.Error("设置已保存，部分历史未能清理："+ex.Message);}
            if(move&&migration.Warning!=null)Program.Error("历史迁移已完成。"+migration.Warning);
            if(trim)RefreshHistory();
            else if(historyWindow!=null)historyWindow.PinsEnabled=enabled;
            return null;
        }
        void ShowSettings(){
            if(exiting || showingDialog || Busy)return;
            AppLog.Write("打开设置");
            if(settings!=null){settings.WindowState=FormWindowState.Normal;settings.Show();settings.Activate();return;}
            if(shortcutWarning!=null){RegisterHotkeys();UpdateLabel();}
            settings=new SettingsForm(hotkey,Startup,limit,Exporter.Quality,shortcutWarning??hint,Apply,Capture,History,Help,pinsEnabled,pinStyle,pinOffset,pinPercent,pins.ShowHints);
            settings.ConfigureMore(store.Folder,autoText,ballEnabled,pins.RackEnabled,pinTop,pinToRack,ballFade,HdrCapture.Mode,pins.StackPins,desktopPins,autoDetect);
            settings.ConfigureAccess(access);
            settings.ConfigureDisplay(captureGuides,AppTheme.Dark,quickCapture,hoverCode);
            settings.ConfigureWatermark(watermark);
            settings.ConfigureOtherWatermark(otherWatermark);
            settings.TrayRequested+=CustomizeTray;
            settings.PinTransparencyPreview+=delegate(int value){pins.PinTransparency=value;};
            settings.TransparencyPreview+=delegate(int value){ball.Transparency=value;};
            settings.ResetBallRequested+=ball.ResetPosition;
            settings.DelayRequested+=StartCountdown;
            settings.DelaySettingsRequested+=PickDelay;
            settings.ReflectDelay(quick.Seconds,quick.DelayHotkey);
            settings.LogsRequested+=delegate{if(!Busy && !showingDialog)Modal(new LogForm());};
            settings.StickersRequested+=delegate{if(!Busy && !showingDialog)Modal(new StickerPicker(true));};
            settings.PicturesRequested+=Pictures;
            settings.GroupRequested+=delegate{if(!Busy && !showingDialog)Modal(new ContactForm(true));};
            settings.ContactRequested+=delegate{if(!Busy && !showingDialog)Modal(new ContactForm());};
            settings.PinSettingsRequested+=PinPreferences;
            settings.Icon=mark;
            settings.FormClosed+=delegate{ball.Transparency=ballFade;pins.PinTransparency=desktopPins.Transparency;settings=null;ScheduleCleanup();};
            settings.Resize+=delegate{if(settings!=null && settings.WindowState==FormWindowState.Minimized)ScheduleCleanup();};
            settings.Show();settings.Activate();
        }
        void Modal(Form f,Action completed=null){
            if(!(f is LogForm))AppLog.Write("打开 "+f.GetType().Name);
            showingDialog=true;SyncShelf();
            try{
                using(f){
                    f.Icon=mark;
                    if(f is SnapForm)WindowImageDrop.Attach(f,ReceiveDrop);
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
            if(!Busy){captureSession=false;keys.PrepareEscape(false);}
            if(historyWindow!=null)historyWindow.SuspendForCapture(Busy || showingDialog || exiting);
            if(ball!=null&&!ball.IsDisposed)ball.Visible=ballEnabled && !Busy && !showingDialog && !exiting;
            pins.Suspended=exiting || (captureSession ? desktopPins.HideDuringCapture : Busy || showingDialog);
            pins.Capturing=captureSession && !exiting;
        }
        void PrepareCollage(CollageForm form){
            form.PieceClock=watermark;
            form.PieceMark=otherWatermark;
        }
        void ReceiveDrop(string[] files){
            if(exiting || files==null || files.Length==0)return;
            if(!imageInbox.Drop(files)){
                tray.ShowBalloonTip(3000,"一得截图工具","未能接收图片，请稍后再试。",ToolTipIcon.Warning);
                return;
            }
            // Return to OLE before opening any modal editor or collage.
            if(Busy || showingDialog){
                tray.ShowBalloonTip(3000,"已接收图片","结束当前操作后，将自动打开新图片。",ToolTipIcon.Info);
            }
            activate.Interval=15;
        }
        void Pictures(string[] files){
            if(files==null)ShowPictures(null,false);
            else ReceiveDrop(files);
        }
        void ShowPictures(string[] files,bool external)
        {
            if(showingDialog || Busy || exiting)return;
            AppLog.Write(external?"打开多张图片":"打开图片功能");
            Bitmap image=null;string[] collage=null;
            var picker=files==null?new ImageImportForm():new ImageImportForm(files);
            if(external){picker.ShowInTaskbar=true;picker.StartPosition=FormStartPosition.CenterScreen;}
            picker.EditRequested+=delegate(Bitmap b){image=b;};
            picker.CollageRequested+=delegate(string[] selection){collage=selection;};
            Modal(picker);
            if(image!=null)OpenPicture(image,null);
            else if(collage!=null && collage.Length>=2)OpenCollage(collage,false);
        }
        void OpenCollage(string[] collage,bool direct){
            var window=new CollageForm(collage);
            PrepareCollage(window);
            if(direct){
                ShowDroppedCollage(window);
                return;
            }
            Bitmap output=null;
            Modal(window,delegate{output=window.TakeResult();});
            if(output==null)return;
            if(window.SavedDirectly)Publish(output,null,false,true);
            else OpenPicture(output,null,true);
        }
        void ShowDroppedCollage(CollageForm window){
            AppLog.Write("打开拖入拼图");
            var parent=settings!=null && settings.Visible && settings.Enabled?settings:null;
            droppedCollage=window;
            showingDialog=true;
            Action release=delegate{
                if(droppedCollage!=window)return;
                droppedCollage=null;
                showingDialog=false;
                if(parent!=null && !parent.IsDisposed && !exiting)parent.Enabled=true;
                if(!exiting)SyncShelf();
            };
            try{
                window.Icon=mark;
                WindowImageDrop.Attach(window,ReceiveDrop);
                window.FormClosed+=delegate{
                    release();
                    if(exiting || window.DialogResult!=DialogResult.OK)return;
                    var output=window.TakeResult();
                    if(window.SavedDirectly)Publish(output,null,false,true);
                    else OpenPicture(output,null,true);
                };
                window.Disposed+=delegate{release();};
                if(parent!=null)parent.Enabled=false;
                SyncShelf();
                window.ShowDropped();
            }catch(Exception ex){
                release();
                window.Dispose();
                AppLog.Fault("拖入拼图 · 打开窗口",ex);
                if(!exiting)Program.Error("拼图窗口未能打开，请重新拖入图片。");
            }
        }
        HistoryForm historyWindow;
        void RefreshHistory(){
            if(historyWindow!=null)historyWindow.RefreshStore(store,pinsEnabled);
        }
        void History(){
            if(showingDialog || countdown!=null || delay.Enabled || rolling!=null)return;
            if(editor==null && historyWindow!=null){
                historyWindow.ShowFront();
                return;
            }
            Bitmap edit=null;string[] selected=null;
            var dialog=new HistoryForm(store,Program.Copy){PinsEnabled=pinsEnabled,Icon=mark,PrepareCollage=PrepareCollage,DirectOcr=delegate{return autoText;}};
            dialog.Renamed+=delegate(string from,string to){
                var names=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){{from,to}};
                foreach(var page in pins.Pages)page.RemapHistory(names);
            };
            dialog.EditRequested+=delegate(Bitmap b){edit=b;};
            dialog.PinsRequested+=delegate(string[] files){selected=files;};
            Action finish=delegate{
                if(exiting){if(edit!=null)edit.Dispose();return;}
                if(selected!=null && pinsEnabled)pins.AddFiles(selected);
                if(edit!=null){
                    if(dialog.SavedDirectly)Publish(edit,null,false,true);
                    else OpenPicture(edit,null,dialog.IsCollage,dialog.EditPath);
                }
            };
            if(editor!=null){
                Modal(dialog);
                RefreshHistory();
                finish();
                return;
            }
            // Only the picker opened inside a running editor needs a modal owner.
            historyWindow=dialog;
            WindowImageDrop.Attach(dialog,ReceiveDrop);
            dialog.FormClosed+=delegate{historyWindow=null;finish();ScheduleCleanup();};
            try{dialog.ShowFront();}
            catch{historyWindow=null;dialog.Dispose();throw;}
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
                try{Edit(prepared==null?bitmap:null,bounds,true,pin,collage?"拼图编辑":pin.HasValue?"钉图编辑":"图片编辑",collage,prepared);}
                catch(Exception ex){AppLog.Fault("打开图片编辑器",ex);SyncShelf();Program.Error(ex.Message);}
                return;
            }
            // Editing history from a live capture must not discard the active selection.
            var parent=editor;
            using(var child=prepared??new EditorForm(bitmap,bounds,true)){
                child.Icon=mark;
                child.MakeImageWindow();
                child.TopMost=parent.TopMost;
                Attach(child,pin,collage?"拼图编辑":"图片编辑",collage);
                editor=child;
                try{child.ShowDialog(parent);}
                finally{editor=parent;SyncShelf();}
            }
        }
        void Help(){if(!showingDialog && !Busy)Modal(new GuideForm());}
        void Capture(){Capture(false);}
        void Capture(bool fromHotkey){
            // Settings dialogs keep pumping WM_HOTKEY. Freeze their visible contents
            // without closing them, and only block overlapping capture sessions.
            if(Busy||exiting)return;
            if(settings!=null)settings.FlushWatermark();
            captureSession=true;
            keys.PrepareEscape(true);
            captureAt=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency*90/1000;
            menu.Close();delay.Start();SyncShelf();
            if(fromHotkey){delay.Stop();CaptureFrame(true);}
        }
        internal static string CaptureAction(string pending,bool fromHotkey,bool quickMode){
            return pending??(fromHotkey && quickMode?"quick":null);
        }
        void CaptureFrame(bool fromHotkey=false){
            string action=CaptureAction(pendingCapture,fromHotkey,quickCapture);pendingCapture=null;
            try{
                var area=SystemInformation.VirtualScreen;
                var timing=System.Diagnostics.Stopwatch.StartNew();
                // Instant hotkeys can capture the previous composed desktop
                // before Windows has removed the newly hidden layered pins.
                if(desktopPins.HideDuringCapture && pins.Pages.Count>0)try{ScrollBridge.DwmFlush();}catch{}
                var capturedAt=DateTime.Now;
                var frame=Program.Grab(area);
                // Window enumeration can be slower than the compositor's next
                // frame. Freeze the pixels first, then collect hit targets.
                try{screenPopup=ScrollPopup.Snapshot();}catch{frame.Dispose();throw;}
                if(Program.EscapeDown || keys.EscapePending){frame.Dispose();SyncShelf();return;}
                // Freeze first, so disk I/O does not interfere with a transient popup.
                AppLog.Stage("截图","桌面采集完成",timing.ElapsedMilliseconds,area.Width,area.Height);
                AppLog.Write(screenPopup.HasPopup?"截取下拉菜单画面":"截取桌面");
                Edit(frame,area,false,action:action,capturedAt:capturedAt);
            }catch(Exception ex){AppLog.Fault("截图启动",ex);SyncShelf();Program.Error("无法截取桌面。\n"+ex.Message);}
        }
        void Edit(Bitmap image,Rectangle bounds,bool isLong,int? pin=null,string label=null,bool collage=false,EditorForm prepared=null,string action=null,Rectangle? longRegion=null,DateTime? capturedAt=null)
        {
            if(exiting){if(prepared!=null)prepared.Dispose();else image.Dispose();return;}
            try{editor=prepared??new EditorForm(image,bounds,isLong);if(!isLong){editor.CaptureGuides=captureGuides;editor.PrepareCapture(screenPopup,action,autoDetect);}}
            catch{if(editor!=null)editor.Dispose();else if(image!=null)image.Dispose();editor=null;throw;}
            if(action=="ocr"||action=="pin"||action=="quick")editor.DirectAction=action;
            // Imports, collages and reopened pictures have no fresh capture time.
            if(capturedAt.HasValue && action!="ocr"){
                editor.SaveWatermark=SaveQuickWatermark;
                editor.SetWatermarkPreset(watermark,otherWatermark,capturedAt.Value);
            }
            editor.Icon=mark;
            Rectangle requested=Rectangle.Empty;int direction=0;
            SyncShelf();
            Attach(editor,pin,label,collage);
            if(isLong){editor.MakeImageWindow();WindowImageDrop.Attach(editor,ReceiveDrop);}
            if(longRegion.HasValue){editor.TopMost=true;editor.LongCaptureRegion=longRegion;}
            if(editor.DirectAction==null && !string.IsNullOrEmpty(action))editor.SetInitialShape(action);
            editor.LongRequested+=delegate(Rectangle selected,int axis){requested=selected;direction=axis;};
            editor.FormClosed+=delegate{
                editor=null;
                try{if(!requested.IsEmpty && !exiting)StartRolling(requested,direction);}
                finally{SyncShelf();}
            };
            try{
                editor.Show();if(editor!=null&&isLong){if(longRegion.HasValue)editor.BringToFront();editor.Activate();}
                AppLog.Runtime(isLong?"图片编辑窗口已打开":"截图选区已打开");
            }
            catch{if(editor!=null)editor.Dispose();editor=null;throw;}
        }
        void Attach(EditorForm form,int? pin,string label,bool collage)
        {
            form.GestureWindow=keys;
            form.SaveHistory=limit>0;form.Configure(pinsEnabled,label,collage);form.AutoText=autoText;
            form.HoverCode=hoverCode;
            form.HistoryRequested+=History;
            form.Confirmed+=delegate(Bitmap result){Publish(result,pin,false,collage || form.Lossless || form.IsShaped,form);};
            form.PinRequested+=delegate(Bitmap result){Publish(result,pin,true,collage || form.Lossless || form.IsShaped,form);};
        }
        internal static bool ShouldSaveHistory(int capacity,bool updatePin,bool includePins){
            return capacity>0 && (!updatePin || includePins);
        }
        void Publish(Bitmap result,int? pin,bool pinNow,bool lossless,EditorForm form=null)
        {
            using(result){
                bool copied=false;string file=null;string step="成图编码";
                bool forceOrigin=form!=null && form.PinAtOrigin;
                bool updatePin=(pinsEnabled || forceOrigin) && (pin.HasValue || pinNow);
                bool saveHistory=ShouldSaveHistory(limit,updatePin,desktopPins.AddToHistory);
                AppLog.Write(updatePin?(saveHistory?"钉图并保存":"钉图并复制，跳过历史"):"确认并复制");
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
                    if(saveHistory){
                        step="历史存储";AppLog.Checkpoint("开始保存历史成图");timing.Restart();
                        file=store.AddInteractive(encoded,limit,form,ChangeLimit);
                        AppLog.Stage("确认截图",file==null?"用户跳过历史保存":"历史成图保存完成",timing.ElapsedMilliseconds,result.Width,result.Height);
                    }
                    if(form!=null && file!=null)try{
                        AppLog.Checkpoint("检查并保存可编辑标注");timing.Restart();
                        form.SaveProject(file,encoded);
                        AppLog.Stage("确认截图","标注处理完成",timing.ElapsedMilliseconds,result.Width,result.Height);
                    }
                    catch(Exception layerError){AppLog.Fault("保存图层",layerError);Program.Error("成图已保存，但未能保存可编辑标注。");}
                }catch(Exception ex){
                    AppLog.Fault(step,ex);if(!copied)copied=Program.Copy(result);
                    Program.Error((saveHistory?(copied?"已复制，但历史未保存。":"历史未保存。"):(copied?"已复制原图，但成图处理失败。":"成图处理失败。"))+"\n"+ex.Message);
                }
                if(updatePin){
                    try {
                        AppLog.Checkpoint("更新钉图");
                        if(pin.HasValue)pins.Replace(pin.Value,(Bitmap)result.Clone(),file,lossless || Exporter.Quality==0);
                        else pins.Add((Bitmap)result.Clone(),form==null?null:form.DesktopOrigin,file,lossless || Exporter.Quality==0,null,forceOrigin);
                    }catch(Exception ex){AppLog.Fault("钉图更新",ex);Program.Error("钉图未能更新。\n"+ex.Message);}
                }
                if(saveHistory)RefreshHistory();
                AppLog.Checkpoint("本次截图处理结束");
            }
        }
        void StartRolling(Rectangle area,int axis){
            Bitmap result=null;
            AppLog.Write("开始长截图 · 模式 "+axis);
            var startedAt=DateTime.Now;
            rolling=new LongForm(area,axis,screenPopup);
            rolling.Icon=mark;
            rolling.Finished+=delegate(Bitmap b){result=b;};
            rolling.FormClosed+=delegate{
                rolling=null;
                try{if(result!=null)Edit(result,Screen.FromRectangle(area).WorkingArea,true,longRegion:area,capturedAt:startedAt);}
                finally{SyncShelf();}
            };
            try{rolling.Show();}catch{if(rolling!=null)rolling.Dispose();rolling=null;throw;}
        }
        protected override void ExitThreadCore(){
            if(settings!=null)settings.Close();
            if(settings!=null)return;
            exiting=true;delay.Stop();
            if(historyWindow!=null)historyWindow.Close();
            if(countdown!=null)countdown.End(false);
            if(rolling!=null)rolling.Close();
            if(editor!=null)editor.Close();
            base.ExitThreadCore();
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                exiting=true;
                if(countdown!=null){countdown.Dispose();countdown=null;}
                if(taskbarDrop!=null)taskbarDrop.Dispose();
                if(droppedCollage!=null)droppedCollage.Dispose();
                wordMenu.Dispose();settle.Dispose();activate.Dispose();delay.Dispose();keys.Dispose();pins.Dispose();ball.Dispose();
                tray.Visible=false;tray.Dispose();menu.Dispose();mark.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
