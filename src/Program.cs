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
[assembly:AssemblyDescription("桌面截图、标注与全向长截图")]
[assembly:AssemblyProduct("德芙截图工具")]
[assembly:AssemblyVersion("1.0.1.0")]
[assembly:AssemblyFileVersion("1.0.1.0")]

namespace DefuSnap
{
    internal static class Program
    {
        [STAThread] static void Main(string[] args)
        {
            bool quiet = Array.Exists(args, a=>a=="--tray");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool primary;
            using(var gate=new Mutex(true,@"Local\DefuSnap.Main.12CADBB3",out primary))
            using(var show=new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DefuSnap.Show.12CADBB3"))
            {
                if(!primary) {if(!quiet)show.Set();return;}
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender,ThreadExceptionEventArgs e){Error(e.Exception.Message);};
                try{using(var app=new SnapContext(show,quiet)) Application.Run(app);}
                catch(Exception ex){Error(ex.Message);}
            }
        }

        internal static void Error(string text)
        {
            MessageBox.Show(Form.ActiveForm,text,"德芙截图工具",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }

        internal static Bitmap Grab(Rectangle area)
        {
            var image = new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            try {
                using(var g=Graphics.FromImage(image))
                    g.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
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
            }catch(Exception ex){Error("写入剪贴板失败，请稍后从历史记录重试。\n"+ex.Message);return false;}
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

    internal sealed class SnapContext: ApplicationContext
    {
        const string StartupPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName="DefuSnap";
        readonly KeyWindow keys=new KeyWindow();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly Icon mark=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        readonly Timer activate=new Timer();
        readonly Timer delay=new Timer();
        readonly string optionsFile;
        readonly HistoryStore store;
        Keys hotkey=Keys.Control|Keys.Alt|Keys.S;
        int limit=10;
        SettingsForm settings;
        EditorForm editor;
        LongForm rolling;
        ToolStripMenuItem snap;
        bool showingDialog,exiting;
        string hint=null;
        bool Busy {get{return delay.Enabled || editor!=null || rolling!=null;}}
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
            store=new HistoryStore(Path.Combine(path,"History"));
            if(File.Exists(optionsFile)){
                try{
                    string[] data=File.ReadAllLines(optionsFile);
                    int code=int.Parse(data[0]),count=int.Parse(data[1]);
                    if(count<1 || count>100 || (code&65535)==0 || (code&65535)>254 ||
                       (((code&0x70000)==0) && !(code>=(int)Keys.F1 && code<=(int)Keys.F24) && code!=(int)Keys.PrintScreen))
                        throw new FormatException();
                    hotkey=(Keys)code;limit=count;
                    int q;
                    if(data.Length>=3 && int.TryParse(data[2],out q) && q>=0 && q<=2)Exporter.Quality=q;
                }catch{hint="设置读取失败，已采用默认值。";}
            }
            try{store.Trim(limit);}catch(Exception ex){hint="历史清理失败："+ex.Message;}
            if(!keys.Bind(hotkey))hint=Conflict(hotkey);
            keys.Pressed+=delegate{
                if(settings!=null && settings.RecordingHotkey){settings.RecordCurrentHotkey();return;}
                if(rolling!=null){rolling.Finish();return;}
                Capture();
            };
            menu.Font=new Font("Microsoft YaHei UI",9.5f);
            menu.ShowImageMargin=false;menu.Padding=new Padding(4,6,4,6);
            snap=new ToolStripMenuItem("截图",null,delegate{Capture();});
            menu.Items.Add(snap);
            menu.Items.Add("历史截图",null,delegate{if(!Busy)History();});
            menu.Items.Add("设置",null,delegate{ShowSettings();});
            menu.Items.Add("使用说明",null,delegate{if(!Busy)Help();});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出德芙截图工具",null,delegate{ExitThread();});
            foreach (ToolStripItem i in menu.Items)if(i is ToolStripMenuItem)i.Padding=new Padding(8,6,10,6);
            menu.Opening+=delegate{
                for(int i=0;i<4;i++)menu.Items[i].Enabled=!Busy && !showingDialog;
            };
            tray.Icon=mark;tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)ShowSettings();};
            tray.BalloonTipClicked+=delegate{ShowSettings();};
            UpdateLabel();tray.Visible=true;
            delay.Interval=205;
            delay.Tick+=delegate{
                delay.Stop();
                try{
                    Rectangle area=SystemInformation.VirtualScreen;
                    Edit(Program.Grab(area),area,false);
                }catch(Exception ex){Program.Error("无法截取桌面。\n"+ex.Message);}
            };
            activate.Interval=500;
            activate.Tick+=delegate{if(show.WaitOne(0))ShowSettings();};
            activate.Start();
            if(!quiet) ShowSettings();
            else if(hint!=null)tray.ShowBalloonTip(5000,"德芙截图工具",hint,ToolTipIcon.Warning);
        }
        string Conflict(Keys k){return SettingsForm.FormatHotkey(k)+" 已被占用或系统保留，请换一个组合。";}
        void UpdateLabel(){
            string text=keys.Registered?SettingsForm.FormatHotkey(hotkey):"快捷键冲突";
            tray.Text="德芙截图工具  ·  "+text;
            snap.ShortcutKeyDisplayString=keys.Registered?text:"";
        }
        string Apply(Keys key,bool startup,int count,int quality)
        {
            if(count<1||count>100)return "请设置保留 1 至 100 张截图。";
            bool bound=keys.Registered, changedStartup=false, previous=false;
            string temp=optionsFile+".tmp";
            if(!keys.Bind(key))return Conflict(key);
            try{
                File.WriteAllLines(temp,new string[]{((int)key).ToString(),count.ToString(),quality.ToString()});
                previous=Startup;
                if(previous!=startup){SetStartup(startup);changedStartup=true;}
                if(File.Exists(optionsFile))File.Replace(temp,optionsFile,null);
                else File.Move(temp,optionsFile);
            }catch(Exception e){
                if(bound)keys.Bind(hotkey);else keys.Unbind();
                try{if(changedStartup)SetStartup(previous);File.Delete(temp);}catch{}
                UpdateLabel();return "设置保存失败："+e.Message;
            }
            hotkey=key;limit=count;Exporter.Quality=quality;hint=null;UpdateLabel();
            try{store.Trim(limit);}catch(Exception ex){Program.Error("设置已保存，部分历史未能清理："+ex.Message);}
            return null;
        }
        void ShowSettings(){
            if(exiting || showingDialog || Busy)return;
            if(settings!=null){settings.WindowState=FormWindowState.Normal;settings.Show();settings.Activate();return;}
            if(!keys.Registered && keys.Bind(hotkey)){hint=null;UpdateLabel();}
            settings=new SettingsForm(hotkey,Startup,limit,Exporter.Quality,hint,Apply,Capture,History,Help);
            settings.StickersRequested+=delegate{if(!showingDialog)Modal(new StickerPicker(true));};
            settings.Icon=mark;
            settings.FormClosed+=delegate{settings=null;};
            settings.Show();settings.Activate();
        }
        void Modal(Form f){
            showingDialog=true;
            try{
                using(f){
                    f.Icon=mark;
                    Form owner=(Form)editor??(Form)settings;
                    if(owner!=null && owner.Visible){ f.TopMost=owner.TopMost;f.ShowDialog(owner);}
                    else f.ShowDialog();
                }
            }finally{showingDialog=false;}
        }
        void History(){if(!showingDialog)Modal(new HistoryForm(store,Program.Copy));}
        void Help(){if(!showingDialog)Modal(new GuideForm());}
        void Capture(){
            if(Busy||exiting||showingDialog)return;
            if(settings!=null)settings.Close();
            if(settings!=null)return;
            menu.Close();delay.Start();
        }
        void Edit(Bitmap image,Rectangle bounds,bool isLong)
        {
            if(exiting){image.Dispose();return;}
            try{editor=new EditorForm(image,bounds,isLong);}
            catch{image.Dispose();throw;}
            editor.Icon=mark;
            Rectangle requested=Rectangle.Empty;int direction=0;
            editor.HistoryRequested+=History;
            editor.Confirmed+=delegate(Bitmap result){
                using(result){
                    bool ok=false;
                    try{
                        byte[] encoded=Exporter.Encode(result);
                        if(Exporter.Quality==0)ok=Program.Copy(result,encoded);
                        else using(var stream=new MemoryStream(encoded,false))
                             using(var decoded=new Bitmap(stream))ok=Program.Copy(decoded,encoded);
                        store.Add(encoded,limit);
                    }catch(Exception ex){
                        if(!ok)ok=Program.Copy(result);
                        Program.Error((ok?"已复制，但历史未保存。":"历史未保存。")+"\n"+ex.Message);
                    }
                }
            };
            editor.LongRequested+=delegate(Rectangle selected,int axis){requested=selected;direction=axis;};
            editor.FormClosed+=delegate{
                editor=null;
                if(!requested.IsEmpty && !exiting)StartRolling(requested,direction);
            };
            try{editor.Show();if(editor!=null)editor.Activate();}
            catch{if(editor!=null)editor.Dispose();editor=null;throw;}
        }
        void StartRolling(Rectangle area,int axis){
            Bitmap result=null;
            rolling=new LongForm(area,axis);
            rolling.Icon=mark;
            rolling.Finished+=delegate(Bitmap b){result=b;};
            rolling.FormClosed+=delegate{
                rolling=null;
                if(result!=null)Edit(result,Screen.FromRectangle(area).WorkingArea,true);
            };
            try{rolling.Show();}catch{if(rolling!=null)rolling.Dispose();rolling=null;throw;}
        }
        protected override void ExitThreadCore(){
            if(settings!=null)settings.Close();
            if(settings!=null)return;
            exiting=true;
            if(rolling!=null)rolling.Close();
            if(editor!=null)editor.Close();
            base.ExitThreadCore();
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                activate.Dispose();delay.Dispose();keys.Dispose();
                tray.Visible=false;tray.Dispose();menu.Dispose();mark.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
