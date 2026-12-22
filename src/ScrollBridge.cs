using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DefuSnap
{
    // A capture owns exactly one top-level destination. The hook records wheel
    // detents only. The capture timer chooses when to post each individual step.
    internal sealed partial class ScrollBridge : IDisposable
    {
        internal const int Automatic=3;
        const int WM_MOUSEWHEEL=0x20A, WM_MOUSEHWHEEL=0x20E, WM_HSCROLL=0x114;
        const int WM_QUIT=0x12, WH_MOUSE_LL=14, GA_ROOT=2, GWL_STYLE=-16;
        const int WS_HSCROLL=0x00100000, MK_SHIFT=4, WHEEL_DELTA=120;
        [StructLayout(LayoutKind.Sequential)]
        struct MouseData { public Point pt; public uint mouseData, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct NativeMessage
        {
            public IntPtr window;
            public uint message;
            public IntPtr wParam, lParam;
            public uint time;
            public Point pt;
            public uint reserved;
        }
        delegate IntPtr LowProc(int code,IntPtr w,IntPtr l);
        [DllImport("user32.dll")]static extern IntPtr SetWindowsHookEx(int id,LowProc proc,IntPtr module,uint tid);
        [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr h,int n,IntPtr w,IntPtr l);
        [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll")]static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]static extern bool PeekMessage(out NativeMessage msg,IntPtr hwnd,uint min,uint max,uint flags);
        [DllImport("user32.dll")]static extern int GetMessage(out NativeMessage msg,IntPtr hwnd,uint min,uint max);
        [DllImport("user32.dll")]static extern bool PostThreadMessage(uint thread,uint msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point pt);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out Rectangle rect);
        [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr win,int ancestor);
        [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr win);
        [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder text,int size);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32.dll",SetLastError=true)]static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("oleacc.dll")]static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint id,
            ref Guid guid,[MarshalAs(UnmanagedType.IDispatch)] out object result);
        [DllImport("user32.dll")]internal static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
        [DllImport("user32.dll")]internal static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll")]internal static extern bool SetWindowDisplayAffinity(IntPtr hwnd,int flag);
        [DllImport("dwmapi.dll")]internal static extern int DwmFlush();

        // Single producer (hook) / single consumer (capture UI). Saturating a
        // burst cannot produce an unbounded series of future scroll operations.
        internal sealed class WheelBuffer
        {
            const int Slots=13;
            readonly int[] directions=new int[Slots];
            readonly Point[] points=new Point[Slots];
            volatile int head,tail;
            int fraction, previous=-1;
            uint lastTime;
            public int Count { get { return (tail-head+Slots)%Slots; } }
            public bool ChangedDirection(int direction){return previous!=direction && Count!=0;}
            public void Push(int direction,int units,Point point,uint time)
            {
                if(previous!=direction || unchecked(time-lastTime)>800)fraction=0;
                previous=direction; lastTime=time;
                fraction+=units;
                int steps=fraction/WHEEL_DELTA;
                fraction%=WHEEL_DELTA;
                while(steps-->0){
                    int index=tail,next=(index+1)%Slots;
                    if(next==head)break;
                    directions[index]=direction;
                    points[index]=point;
                    tail=next;
                }
            }
            public int Pop(ref Point point)
            {
                int index=head;
                if(index==tail)return -1;
                int d=directions[index];
                point=points[index];
                head=(index+1)%Slots;
                return d;
            }
        }

        readonly Rectangle area;
        readonly IntPtr host,root;
        readonly uint targetPid,targetThread;
        readonly int axis;
        readonly Point centre;
        readonly LowProc proc;
        WheelBuffer queue=new WheelBuffer();
        volatile uint hookThread;
        volatile bool disposed,hooked,denied,pace=true;
        Point anchor;
        public volatile bool Horizontal;
        int method=Automatic,chosen=-1,lastMethod=-1;
        public int Method {
            get{return method;}
            set{method=value;chosen=lastMethod=-1;}
        }
        internal bool CanRetry {get{return Method==Automatic && chosen<0 && lastMethod>=0;}}
        internal void Matched(){if(CanRetry)chosen=lastMethod;}
        public bool Hooked { get { return hooked && !disposed && !denied; } }
        public bool Pace
        {
            get { return pace; }
            set { if(value==pace)return; pace=false; ClearQueue(); pace=value; }
        }
        public int Pending { get { return Volatile.Read(ref queue).Count; } }
        public int Dequeue() { return Volatile.Read(ref queue).Pop(ref anchor); }
        // Optional, per-session map alignment. Only the two endpoints of a
        // left drag in the selected window are needed. Never consume clicks.
        sealed class MapStroke {
            internal readonly Point point;
            internal readonly bool done;
            internal readonly int time;
            internal MapStroke(Point point,bool done){
                this.point=point;this.done=done;time=Environment.TickCount;
            }
        }
        volatile bool mapDrag;
        MapStroke stroke;
        internal bool MapDrag{
            get{return mapDrag;}
            set{mapDrag=false;Interlocked.Exchange(ref stroke,null);mapDrag=value && axis==2;}
        }
        internal static Point MapOffset(Point first,Point last,Size view){
            int x=first.X-last.X,y=first.Y-last.Y;
            if(Math.Max(Math.Abs(x),Math.Abs(y))<10 ||
                 Math.Abs(x)*10>view.Width*9 || Math.Abs(y)*10>view.Height*9)return Point.Empty;
            return new Point(x,y);
        }
        void MapButton(bool down,MouseData data){
            MapStroke start=Interlocked.Exchange(ref stroke,null);
            if((data.flags&3)!=0 || !area.Contains(data.pt) || !SameWindow(WindowFromPoint(data.pt)))return;
            if(down)Interlocked.Exchange(ref stroke,new MapStroke(data.pt,false));
            else if(start!=null && !start.done){
                var delta=MapOffset(start.point,data.pt,area.Size);
                if(!delta.IsEmpty)Interlocked.Exchange(ref stroke,new MapStroke(delta,true));
            }
        }
        internal bool WaitForMap(out Point estimate){
            estimate=Point.Empty;
            var s=Volatile.Read(ref stroke);
            if(s==null || !mapDrag)return false;
            int age=unchecked(Environment.TickCount-s.time);
            if(!s.done && (GetAsyncKeyState(1)<0 || age<70))return true;
            if(s.done && age<170)return true;
            if(Interlocked.CompareExchange(ref stroke,null,s)!=s)return true;
            if(s.done && age<1400)estimate=s.point;
            return false;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ScrollInfo { public int size,mask,min,max,page,pos,track; }
        [DllImport("user32.dll")]static extern bool GetScrollInfo(IntPtr hwnd,int bar,ref ScrollInfo info);
        [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr hwnd,out Rectangle bounds);
        internal struct Metric {
            internal IntPtr window;
            internal int page,unit,min,max,position;
            internal bool? AtEnd(int sign){
                if(window==IntPtr.Zero || page<=0 || (long)max-min+1<page)return null;
                return sign<0?position<=min:(long)position+page-1>=max;
            }
            internal int Delta(Metric from){
                if(window==IntPtr.Zero || window!=from.window || page!=from.page || unit!=from.unit ||
                   min!=from.min || max!=from.max)return 0;
                long value=((long)position-from.position)*unit;
                return Math.Abs(value)>60000?0:(int)value;
            }
        }
        internal struct NativeView {
            internal Metric columns,rows;
            internal Point Since(NativeView from){return new Point(columns.Delta(from.columns),rows.Delta(from.rows));}
            internal bool? AtEnd(int direction){
                return (direction%2==0?rows:columns).AtEnd(direction<2?1:-1);
            }
        }
        // Only use scroll positions with known units. For owner-drawn lists
        // and browsers, normal visual registration remains the default.
        Metric Measure(IntPtr window,bool horizontal,int span){
            var info=new ScrollInfo {size=Marshal.SizeOf(typeof(ScrollInfo)),mask=7};
            if(span<30 || !GetScrollInfo(window,horizontal?0:1,ref info) || info.page<=0 ||
               info.page>(long)info.max-info.min || info.page>span)return new Metric();
            int unit=info.page==span?1:0;
            if(!horizontal && unit==0 && info.page>=2 && span%info.page==0 && span/info.page>=8 &&
                WindowClass(window)=="ComboLBox")unit=span/info.page;
            // Unknown units can still tell us if the thumb is at its limit.
            // Delta returns zero for these, never a guess in pixels.
            return new Metric {window=window,page=info.page,unit=unit,min=info.min,max=info.max,position=info.pos};
        }
        internal NativeView ReadView(){
#if TEST_LAYOUT
            if(testBridge)return TestReadView();
#endif
            var result=new NativeView();
            IntPtr hit=WindowFromPoint(centre);
            if(!SameWindow(hit))return result;
            for(int depth=0;depth<20 && hit!=IntPtr.Zero;depth++){
                int style=GetWindowLong(hit,GWL_STYLE);Rectangle r;
                if((style&0x00300000)!=0 && GetClientRect(hit,out r)){
                    if(axis!=0 && (style&WS_HSCROLL)!=0 && result.columns.window==IntPtr.Zero)
                        result.columns=Measure(hit,true,r.Width);
                    if(axis!=1 && (style&0x00200000)!=0 && result.rows.window==IntPtr.Zero)
                        result.rows=Measure(hit,false,r.Height);
                }
                if(hit==root || (style&0x40000000)==0)break;
                hit=GetParent(hit);
            }
            return result;
        }
        public void ClearQueue() { Interlocked.Exchange(ref queue,new WheelBuffer()); anchor=centre; }

        public ScrollBridge(Rectangle rect,IntPtr bar,int axis,IntPtr popup=default(IntPtr))
        {
            this.axis=axis; area=rect; host=bar; Horizontal=axis==1;
            // Prefer the centre. Avoid the capture bar if a short viewport
            // forces it to overlap the selection.
            for(int i=0;i<9;i++){
                int k=(4+i)%9;
                Point point=new Point(rect.Left+rect.Width*(k%3+1)/4,rect.Top+rect.Height*(k/3+1)/4);
                IntPtr hit=WindowFromPoint(point);
                IntPtr top=GetAncestor(hit,GA_ROOT);
                if(popup!=IntPtr.Zero && top!=popup)continue;
                if(top==IntPtr.Zero || top==host || !IsWindowVisible(top) || !IsWindowEnabled(top))continue;
                uint pid;
                uint tid=GetWindowThreadProcessId(top,out pid);
                if(pid==0 || tid==0)continue;
                root=top; targetPid=pid; targetThread=tid; centre=anchor=point;
                break;
            }
            if(root==IntPtr.Zero)return;
            proc=Wheel;
            // WH_MOUSE_LL is delivered on its installing thread. Keep the
            // message loop independent of capture, stitching and modal UI.
            var worker=new Thread(Listen) {IsBackground=true,Name="DefuSnap.Scroll"};
            worker.Start();
        }

        void Listen()
        {
            NativeMessage msg;
            PeekMessage(out msg,IntPtr.Zero,0,0,0);
            hookThread=GetCurrentThreadId();
            IntPtr hook=IntPtr.Zero;
            try{
                if(disposed)return;
                hook=SetWindowsHookEx(WH_MOUSE_LL,proc,GetModuleHandle(null),0);
                if(hook==IntPtr.Zero)return;
                hooked=true;
                while(!disposed && GetMessage(out msg,IntPtr.Zero,0,0)>0) { }
            }finally{
                hooked=false; hookThread=0;
                if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);
            }
        }
        bool SameWindow(IntPtr win)
        {
            uint pid;
            return root!=IntPtr.Zero && root!=host && win!=IntPtr.Zero &&
                GetAncestor(win,GA_ROOT)==root && GetWindowThreadProcessId(root,out pid)==targetThread &&
                pid==targetPid && IsWindowEnabled(root) && IsWindowVisible(root) && !IsIconic(root);
        }
        IntPtr Wheel(int n,IntPtr w,IntPtr l)
        {
            if(n==0 && mapDrag && !disposed && (w.ToInt32()==0x201 || w.ToInt32()==0x202))
                MapButton(w.ToInt32()==0x201,(MouseData)Marshal.PtrToStructure(l,typeof(MouseData)));
            if(n==0 && pace && !disposed && !denied){
                int msg=w.ToInt32();
                if(msg==WM_MOUSEWHEEL || msg==WM_MOUSEHWHEEL){
                    var data=(MouseData)Marshal.PtrToStructure(l,typeof(MouseData));
                    // Precision touchpads and vendor wheel drivers can synthesize
                    // their own detents. We only post window messages, never input.
                    if((data.flags&2)==0 && area.Contains(data.pt) &&
                        GetAsyncKeyState(17)>=0 && GetAsyncKeyState(18)>=0 &&
                        GetAsyncKeyState(91)>=0 && GetAsyncKeyState(92)>=0 &&
                        BufferWheel(msg,data,GetAsyncKeyState(16)<0))return new IntPtr(1);
                }
            }
            return CallNextHookEx(IntPtr.Zero,n,w,l);
        }
        internal static int MapWheel(int mode,bool across,bool side,bool shift,int delta){
            if(delta==0 || (side && mode==0))return -1;
            bool horizontal=side || (mode==1 || (mode==2 && (across^shift)));
            // WM_MOUSEHWHEEL has the opposite sign convention to a regular
            // wheel mapped to horizontal scrolling.
            bool forward=side ? delta>0 : delta<0;
            return (horizontal?1:0)+(forward?0:2);
        }
        bool BufferWheel(int msg,MouseData data,bool shift)
        {
            var current=Volatile.Read(ref queue);
            int delta=unchecked((short)(data.mouseData>>16));
            int direction=MapWheel(axis,Horizontal,msg==WM_MOUSEHWHEEL,shift,delta);
            if(direction<0 || !SameWindow(WindowFromPoint(data.pt)))return false;
            if(!pace || disposed || denied || current!=Volatile.Read(ref queue))return false;
            // Do not replay a stale burst downwards after a turn to the right.
            if(current.ChangedDirection(direction)){
                var fresh=new WheelBuffer();
                if(Interlocked.CompareExchange(ref queue,fresh,current)!=current)return false;
                current=fresh;
            }
            current.Push(direction,Math.Abs(delta),data.pt,data.time);
            return true;
        }

        static string WindowClass(IntPtr hwnd)
        {
            var text=new System.Text.StringBuilder(64);
            GetClassName(hwnd,text,text.Capacity);
            return text.ToString();
        }
        IntPtr ScrollOwner(IntPtr hit,out IntPtr control)
        {
            control=IntPtr.Zero;
            IntPtr candidate=hit;
            for(int depth=0;depth<32 && candidate!=IntPtr.Zero;depth++){
                int style=GetWindowLong(candidate,GWL_STYLE);
                if((style&WS_HSCROLL)!=0)return candidate;
                if(candidate==root)break;
                IntPtr parent=GetParent(candidate);
                if((style&1)==0 && String.Equals(WindowClass(candidate),"ScrollBar",StringComparison.OrdinalIgnoreCase)){
                    control=candidate;
                    return parent;
                }
                candidate=parent;
            }
            // Some custom controls implement WM_HSCROLL without WS_HSCROLL.
            return hit;
        }
        internal string LastFailure {get;private set;}
        internal bool TargetCovered(){
#if TEST_LAYOUT
            if(testBridge)return testCovered;
#endif
            if(root==IntPtr.Zero)return false;
            IntPtr hit=WindowFromPoint(centre);
            return hit!=host && !SameWindow(hit);
        }
        public bool Step(bool horizontal,int sign,bool retry=false,bool fine=false)
        {
            LastFailure=null;ResetWordStep();
#if TEST_LAYOUT
            if(testBridge)return TestStep(horizontal,sign,retry,fine);
#endif
            if(disposed || denied || root==IntPtr.Zero || sign==0)return false;
            Point pt=anchor;
            IntPtr hit=WindowFromPoint(pt);
            if(hit==host && pt==centre){
                // An expanded preview may hide the centre. Do not redirect a
                // physical wheel point or target another top-level window.
                for(int i=0;i<9;i++){
                    var alt=new Point(area.Left+area.Width*(i%3+1)/4,area.Top+area.Height*(i/3+1)/4);
                    IntPtr other=WindowFromPoint(alt);
                    if(SameWindow(other)){pt=alt;hit=other;break;}
                }
            }
            // Refresh the child under the original wheel point (web views can
            // recreate it), but never follow an unrelated window or process.
            if(!SameWindow(hit) || !IsWindowEnabled(hit) || IsHungAppWindow(hit))return false;
            if(WindowClass(hit)=="_WwG"){
                var moved=TryWord(hit,pt,horizontal,sign,fine || retry);
                if(moved.HasValue){lastMethod=-1;return moved.Value;}
                if(fine || retry)return false;
            }
            if(disposed || WindowFromPoint(pt)!=hit)return false;
            IntPtr destination=hit,w,l;
            int msg;
            int use=Method;
            if(horizontal && Method==Automatic){
                if(retry && CanRetry)use=lastMethod==0?2:0;
                else if(chosen>=0)use=chosen;
                else{
                    IntPtr control;
                    var owner=ScrollOwner(hit,out control);
                    use=control!=IntPtr.Zero || (GetWindowLong(owner,GWL_STYLE)&WS_HSCROLL)!=0?2:0;
                }
            }
            lastMethod=horizontal?use:-1;
            if(horizontal && use==2){
                msg=WM_HSCROLL;
                destination=ScrollOwner(hit,out l);
                w=new IntPtr(sign>0?1:0);
            }else{
                bool shifted=horizontal && use==1;
                msg=horizontal && !shifted ? WM_MOUSEHWHEEL : WM_MOUSEWHEEL;
                int delta=(msg==WM_MOUSEHWHEEL?1:-1)*Math.Sign(sign)*(fine?WHEEL_DELTA/3:WHEEL_DELTA);
                w=new IntPtr(unchecked((delta<<16)|(shifted?MK_SHIFT:0)));
                l=new IntPtr(unchecked((pt.Y<<16)|(pt.X&65535)));
            }
            if(!SameWindow(destination) || !IsWindowEnabled(destination) || WindowFromPoint(pt)!=hit)return false;
            if(PostMessage(destination,msg,w,l))return true;
            // UIPI can reject messages to elevated apps. Let native wheel
            // events through after a rejection. Never replay global input.
            if(Marshal.GetLastWin32Error()==5){denied=true;ClearQueue();}
            return false;
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;ResetWordStep();
            uint tid=hookThread;
            if(tid!=0)PostThreadMessage(tid,WM_QUIT,IntPtr.Zero,IntPtr.Zero);
            ClearQueue();
        }
    }

    internal sealed class Outline:Form
    {
        public Outline(Rectangle area,int thickness)
        {
            ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
            BackColor=SnapUi.Accent;
            var b=area;b.Inflate(thickness,thickness);Bounds=b;
            Region=new Region(ClientRectangle);
            Region.Exclude(new Rectangle(thickness,thickness,area.Width,area.Height));
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x08000008|0x80|0x20;return p;}
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x84){m.Result=new IntPtr(-1);return;}base.WndProc(ref m);
        }
    }
}
