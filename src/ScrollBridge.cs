using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    // Route wheel messages only while the capture bar is open. Track the
    // target by its window, never by moving the user's pointer or focus.
    internal sealed class ScrollBridge:IDisposable
    {
        const int WM_MOUSEWHEEL=0x20A,WM_MOUSEHWHEEL=0x20E,WM_HSCROLL=0x114;
        const int wheelHook=14;
        [StructLayout(LayoutKind.Sequential)]
        struct MouseData{public Point pt; public uint mouseData,flags,time;public IntPtr extra;}
        delegate IntPtr LowProc(int code,IntPtr w,IntPtr l);
        [DllImport("user32.dll")]static extern IntPtr SetWindowsHookEx(int id,LowProc proc,IntPtr module,uint tid);
        [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr h,int n,IntPtr w,IntPtr l);
        [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll")]static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point pt);
        [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr win,int ancestor);
        [DllImport("user32.dll")]static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")]internal static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
        [DllImport("user32.dll")]internal static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll")]internal static extern bool SetWindowDisplayAffinity(IntPtr hwnd,int flag);
        [DllImport("dwmapi.dll")]internal static extern int DwmFlush();
        readonly Rectangle area;
        readonly IntPtr host;
        readonly LowProc proc;
        IntPtr handle,root,dest;
        Point anchor;
        public bool Horizontal;
        public int Method;
        public bool Hooked {get{return handle!=IntPtr.Zero;}}
        public ScrollBridge(Rectangle rect, IntPtr bar,int axis)
        {
            area=rect;host=bar;
            anchor=new Point(rect.Left+rect.Width/2,rect.Top+rect.Height/2);
            // Avoid a floating button that happens to coincide with the centre.
            for(int i=0;i<9;i++){
                if(i>0)anchor=new Point(rect.Left+rect.Width*(i%3+1)/4,rect.Top+rect.Height*(i/3+1)/4);
                dest=WindowFromPoint(anchor);
                root=GetAncestor(dest,2);
                if(dest!=IntPtr.Zero && root!=host)break;
            }
            if(axis!=0){
                proc=Wheel;handle=SetWindowsHookEx(wheelHook,proc,GetModuleHandle(null),0);
            }
        }
        IntPtr Wheel(int n,IntPtr w,IntPtr l)
        {
            if(n>=0 && w.ToInt32()==WM_MOUSEWHEEL && Horizontal &&
                GetAsyncKeyState(17)>=0 && GetAsyncKeyState(16)>=0 && GetAsyncKeyState(18)>=0){
                var data=(MouseData)Marshal.PtrToStructure(l,typeof(MouseData));
                if(area.Contains(data.pt)){
                    var win=WindowFromPoint(data.pt);
                    if(win!=IntPtr.Zero && GetAncestor(win,2)==root && root!=host &&
                        Route(win,data.pt,true,-(short)(data.mouseData>>16)))return new IntPtr(1);
                }
            }
            return CallNextHookEx(handle,n,w,l);
        }
        bool Route(IntPtr win,Point pt,bool horizontal,int delta){
            int msg=horizontal?WM_MOUSEHWHEEL:WM_MOUSEWHEEL;
            int flags=0;
            if(horizontal && Method==1){msg=WM_MOUSEWHEEL;delta=-delta;flags=4;}
            if(horizontal && Method==2)return PostMessage(win,WM_HSCROLL,new IntPtr(delta>0?1:0),IntPtr.Zero);
            IntPtr w=new IntPtr(unchecked((delta<<16)|flags));
            IntPtr l=new IntPtr(unchecked((pt.Y<<16)|(pt.X&65535)));
            return PostMessage(win,msg,w,l);
        }
        public bool Step(bool horizontal,int sign)
        {
            if(root==host || root==IntPtr.Zero || !IsWindow(dest))return false;
            IntPtr hit=WindowFromPoint(anchor);
            IntPtr top=GetAncestor(hit,2);
            if(top!=root && top!=host)return false;
            return Route(dest,anchor,horizontal,(horizontal?1:-1)*sign*120);
        }
        public void Dispose(){
            if(handle!=IntPtr.Zero){UnhookWindowsHookEx(handle);handle=IntPtr.Zero;}
        }
    }

    internal sealed class Outline:Form
    {
        public Outline(Rectangle area,int thickness)
        {
            ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
            BackColor=Color.FromArgb(10,190,145);
            var b=area;b.Inflate(thickness,thickness);Bounds=b;
            Region=new Region(ClientRectangle);
            Region.Exclude(new Rectangle(thickness,thickness,area.Width,area.Height));
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x20;return p;}
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x84){m.Result=new IntPtr(-1);return;}base.WndProc(ref m);
        }
    }
}
