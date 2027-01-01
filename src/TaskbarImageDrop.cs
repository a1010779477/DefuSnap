using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Automation;

namespace DefuSnap
{
    // Explorer owns the taskbar. Show our own short-lived OLE target only
    // when a drag reaches our button. No registration on any shell window.
    internal sealed class TaskbarImageDrop : IDisposable
    {
        readonly Timer timer=new Timer{Interval=80};
        readonly Action<string[]> accept;
        readonly string exe=Application.ExecutablePath;
        bool outside,blocked,wasOurs,waiting;
        Point anchor;
        IntPtr bar;
        int generation,released,pendingToken,age;
        Task<Rectangle> pending;
        DropHint hint;
        string[] delivery;

        internal TaskbarImageDrop(Action<string[]> open){
            accept=open;
            timer.Tick+=Tick;
            timer.Start();
        }
        public void Dispose(){
            timer.Dispose();
            if(hint!=null)hint.Dispose();
        }
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flag);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int length);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [StructLayout(LayoutKind.Sequential)] struct Box { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Box box);

        static Rectangle BarRect(IntPtr hwnd){
            Box b;
            return hwnd!=IntPtr.Zero && IsWindowVisible(hwnd) && GetWindowRect(hwnd,out b)?
                Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom):Rectangle.Empty;
        }
        // Start the lookup on approach. Waiting until the pointer is still
        // on the button can leave OLE targeting Explorer until its next move.
        internal static IntPtr NearbyBar(Point point){
            foreach(string cls in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"}){
                IntPtr h=IntPtr.Zero;
                while((h=FindWindowEx(IntPtr.Zero,h,cls,null))!=IntPtr.Zero){
                    var r=BarRect(h);
                    if(r.Width<=2 || r.Height<=2)continue;
                    int distance=Math.Max(160,Math.Min(r.Width,r.Height)*4);
                    if(r.Width>r.Height)r.Inflate(0,distance);
                    else r.Inflate(distance,0);
                    if(r.Contains(point))return h;
                }
            }
            return IntPtr.Zero;
        }
        static IntPtr TaskbarAt(Point point){
            var root=GetAncestor(WindowFromPoint(point),2);
            if(root==IntPtr.Zero)return IntPtr.Zero;
            var name=new StringBuilder(80);
            GetClassName(root,name,name.Capacity);
            string text=name.ToString();
            return text=="Shell_TrayWnd" || text=="Shell_SecondaryTrayWnd"?root:IntPtr.Zero;
        }
        // Never identify an app by the shared product name or DefuSnap.exe
        // alone. Other previews can be running at the same time.
        internal static bool Matches(string name,string id,string program){
            if(!String.IsNullOrEmpty(id) && id.StartsWith("Appid: ",StringComparison.OrdinalIgnoreCase)){
                string path=id.Substring(7).Trim();
                if(path.Length>2 && path[1]==':')return String.Equals(path,program,StringComparison.OrdinalIgnoreCase);
            }
            if(String.IsNullOrEmpty(name))return false;
            string title=name.Split(',','，','\n')[0].Trim();
            return title=="一得截图工具 · 2.8.0 正式版" || title=="一得截图工具 2.8.0 正式版" ||
                title=="一得截图工具 (32 位) 2.8.0 正式版";
        }
        static Rectangle ReadBounds(AutomationElement button,Rectangle tray,string program){
            if(button==null)return Rectangle.Empty;
            var info=button.Current;
            if(info.IsOffscreen || (info.ControlType!=ControlType.Button && info.ClassName!="Taskbar.TaskListButtonAutomationPeer") ||
                !Matches(info.Name,info.AutomationId,program))return Rectangle.Empty;
            var r=info.BoundingRectangle;
            if(r.IsEmpty || r.Width<8 || r.Height<8)return Rectangle.Empty;
            // UIA and Cursor.Position in this per-monitor-aware process are
            // both physical pixels. Never multiply these bounds by DPI again.
            return Rectangle.Intersect(tray,Rectangle.FromLTRB((int)Math.Ceiling(r.Left),(int)Math.Ceiling(r.Top),
                (int)Math.Floor(r.Right),(int)Math.Floor(r.Bottom)));
        }
        internal static Rectangle FindButton(IntPtr handle,string program){
            // With only a tray icon, FromPoint often returns Shell_TrayWnd
            // rather than its XAML children. Resolve the *pinned* shortcut
            // using its target, independently of window activation or title.
            try{
                var tray=BarRect(handle);
                if(tray.IsEmpty)return Rectangle.Empty;
                var root=AutomationElement.FromHandle(handle);
                var identity=new PropertyCondition(AutomationElement.AutomationIdProperty,
                    "Appid: "+program,PropertyConditionFlags.IgnoreCase);
                var match=ReadBounds(root.FindFirst(TreeScope.Descendants,identity),tray,program);
                if(!match.IsEmpty)return match;
                var named=new OrCondition(
                    new PropertyCondition(AutomationElement.NameProperty,"一得截图工具 · 2.8.0 正式版"),
                    new PropertyCondition(AutomationElement.NameProperty,"一得截图工具 2.8.0 正式版"),
                    new PropertyCondition(AutomationElement.NameProperty,"一得截图工具 (32 位) 2.8.0 正式版"));
                return ReadBounds(root.FindFirst(TreeScope.Descendants,named),tray,program);
            }catch(Exception){return Rectangle.Empty;} // Explorer restarted or button removed.
        }
        internal static bool Approaching(Point point,Rectangle button,Rectangle tray){
            if(button.Width<=0 || button.Height<=0 || !tray.Contains(button))return false;
            if(button.Contains(point))return true;
            if(tray.Contains(point))return false;
            var near=button;
            if(tray.Width>tray.Height)near.Inflate(0,button.Height/2);
            else near.Inflate(button.Width/2,0);
            return near.Contains(point);
        }
        internal static bool CloseTo(Point a,Point b){
            return Math.Abs(a.X-b.X)<=8 && Math.Abs(a.Y-b.Y)<=8;
        }
        void EndHover(){
            waiting=false;
            generation++;
            age=0;
            bar=IntPtr.Zero;
        }
        void CloseHint(){
            if(hint!=null){hint.Dispose();hint=null;}
            EndHover();
            released=0;
        }
        // OnDragDrop must unwind before closing its OLE window. Deliver only
        // after the helper HWND is gone, never from its drag callback.
        internal DropHint ShowTarget(Rectangle target,int dpi){
            hint=new DropHint(target,dpi,delegate(string[] files){delivery=files;});
            hint.Show();
            return hint;
        }
        void Tick(object sender,EventArgs args){
            if(delivery!=null){
                var files=delivery;
                delivery=null;
                CloseHint();
                outside=false;blocked=false;timer.Interval=80;
                AppLog.Runtime("任务栏拖入 · 已接收 "+files.Length+" 张");
                accept(files);
                return;
            }
            // A tray-only process may not receive the foreground mouse messages.
            bool left=GetAsyncKeyState(SystemInformation.MouseButtonsSwapped?2:1)<0;
            if(!left){
                // The timer can see button-up just before OLE delivers Drop.
                if(hint!=null && hint.Receiving && ++released<5)return;
                if(hint!=null || waiting)CloseHint();
                outside=false;blocked=false;timer.Interval=80;
                return;
            }
            timer.Interval=32;
            var point=Cursor.Position;
            if(hint!=null){
                if(!hint.Visible || !hint.Covers(point)){CloseHint();blocked=true;}
                return;
            }
            IntPtr current=NearbyBar(point);
            var tray=BarRect(current);
            var foreground=GetForegroundWindow();
            bool ours=foreground!=IntPtr.Zero && Control.FromHandle(foreground) is Form;
            var target=Hover(point,current,tray,ours,FindButton);
            if(target.IsEmpty)return;
            int dpi=96;
            try{dpi=(int)GetDpiForWindow(current);}catch(EntryPointNotFoundException){}
            ShowTarget(target,dpi);
        }
        internal Rectangle Hover(Point point,IntPtr current,Rectangle tray,bool ours,Func<IntPtr,string,Rectangle> identify){
            if(current==IntPtr.Zero || !tray.Contains(point)){
                outside=true;blocked=false;
            }
            bool activated=!wasOurs && ours;
            wasOurs=ours;
            if(current==IntPtr.Zero || tray.IsEmpty){
                if(waiting)EndHover();
                return Rectangle.Empty;
            }
            if(!outside || blocked)return Rectangle.Empty;
            bool stationary=waiting && current==bar && CloseTo(anchor,point);
            if(!stationary)anchor=point;
            if(!waiting || current!=bar){
                EndHover();
                bar=current;waiting=true;
            }
            // One background lookup per approach. Refresh if Explorer moves
            // the pin while the user drags along the bar. Discard stale hits.
            if(pending==null || (pending.IsCompleted && (pendingToken!=generation || ++age>15))){
                pendingToken=generation;
                age=0;
                string path=exe;
                pending=Task.Run(delegate{return identify(current,path);});
            }
            if(pendingToken==generation && pending.Status==TaskStatus.RanToCompletion &&
                Approaching(point,pending.Result,tray))return pending.Result;
            // Older shells may expose only a generic button. Only fall back
            // if Windows actually activated a window belonging to this process.
            if(activated && stationary && tray.Contains(point) && TaskbarAt(point)==current){
                int half=Math.Max(10,Math.Min(tray.Height,tray.Width)/3);
                return Rectangle.Intersect(tray,new Rectangle(point.X-half,point.Y-half,2*half,2*half));
            }
            return Rectangle.Empty;
        }

        internal sealed class DropHint:Form
        {
            readonly int head;
            readonly Rectangle label,button;
            readonly Action<string[]> open;
            internal bool Receiving {get;private set;}
            protected override bool ShowWithoutActivation {get{return true;}}
            protected override CreateParams CreateParams {
                get{var cp=base.CreateParams;cp.ExStyle|=0x08000080;return cp;}
            }
            internal DropHint(Rectangle target,int dpi,Action<string[]> receive){
                open=receive;
                FormBorderStyle=FormBorderStyle.None;
                ShowInTaskbar=false;TopMost=true;
                AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
                double scale=Math.Max(1,dpi/96.0);
                int w=(int)(208*scale);
                head=(int)(36*scale);
                var screen=Screen.FromRectangle(target).Bounds;
                int x=Math.Max(screen.Left,Math.Min(target.Left+(target.Width-w)/2,screen.Right-w));
                int y=target.Top-head>=screen.Top ? target.Top-head:target.Bottom;
                var banner=new Rectangle(x,y,w,head);
                var all=Rectangle.Union(target,banner);
                Bounds=all;
                banner.Offset(-all.Left,-all.Top);
                target.Offset(-all.Left,-all.Top);
                button=target;label=banner;
                var shape=new Region(button);
                shape.Union(label);
                Region=shape;
                BackColor=Color.FromArgb(9,95,202);ForeColor=Color.White;
                DoubleBuffered=true;AllowDrop=true;
            }
            internal bool Covers(Point point){return Region.IsVisible(point.X-Left,point.Y-Top);}
            protected override void OnPaint(PaintEventArgs e){
                base.OnPaint(e);
                int size=Math.Max(12,head*39/100);
                using(var font=new Font("Microsoft YaHei UI",size,FontStyle.Bold,GraphicsUnit.Pixel)){
                    TextRenderer.DrawText(e.Graphics,Receiving?"松手编辑  ·  多张拼图":"拖到这里  ↑",font,label,ForeColor,
                        TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(e.Graphics,Receiving?"＋":"↑",font,button,ForeColor,
                        TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
                }
            }
            protected override void OnDragEnter(DragEventArgs e){
                Receiving=WindowImageDrop.ReadFiles(e).Length>0;
                e.Effect=Receiving?DragDropEffects.Copy:DragDropEffects.None;
                if(!Receiving)Hide();else Invalidate();
            }
            protected override void OnDragOver(DragEventArgs e){
                e.Effect=Receiving && (e.AllowedEffect&DragDropEffects.Copy)!=0?DragDropEffects.Copy:DragDropEffects.None;
            }
            protected override void OnDragLeave(EventArgs e){Receiving=false;Hide();}
            protected override void OnDragDrop(DragEventArgs e){
                var files=WindowImageDrop.ReadFiles(e);
                Receiving=false;Hide();
                e.Effect=files.Length>0?DragDropEffects.Copy:DragDropEffects.None;
                if(files.Length>0)open(files);
            }
        }
    }
}
