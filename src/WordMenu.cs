using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace DefuSnap {
    // Word closes the font list on Alt-down, before Windows dispatches the
    // Alt+letter hotkey. Keep only the handle and bounds of that transient
    // window. No keyboard hook, background frame, window title or document text.
    internal sealed class WordMenuGuard : IDisposable {
        [StructLayout(LayoutKind.Sequential)]struct R{public int L,T,Rt,B;}
        delegate void Listener(IntPtr hook,uint evt,IntPtr win,int obj,int child,uint tid,uint when);
        delegate bool WindowProc(IntPtr win,IntPtr param);
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr win,out uint pid);
        [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr win,uint type);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr win);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr win,out R r);
        [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint tid,WindowProc proc,IntPtr param);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr win,StringBuilder name,int size);
        [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,Listener callback,uint pid,uint tid,uint flags);
        [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);

        const uint Foreground=3,Shown=0x8002,Hidden=0x8003;
        readonly Listener listener;
        readonly Func<IntPtr> active;
        readonly Func<bool> altDown;
        IntPtr focusHook,popupHook,word,popup;
        uint process,hiddenAt;
        Rectangle bounds;
        volatile int generation;

        internal WordMenuGuard():this(GetForegroundWindow,()=>GetAsyncKeyState(0x12)<0){}
        internal WordMenuGuard(Func<IntPtr> foreground,Func<bool> alt){
            active=foreground;altDown=alt;listener=OnEvent;
        }
        static string Class(IntPtr win){
            var name=new StringBuilder(64);GetClassName(win,name,name.Capacity);return name.ToString();
        }
        internal void Configure(bool enabled){
            if(!enabled){Dispose();return;}
            if(focusHook!=IntPtr.Zero)return;
            focusHook=SetWinEventHook(Foreground,Foreground,IntPtr.Zero,listener,0,0,0);
            if(focusHook!=IntPtr.Zero)Attach();
        }
        void Clear(){
            generation++;
            if(popupHook!=IntPtr.Zero)UnhookWinEvent(popupHook);
            popupHook=word=popup=IntPtr.Zero;
            bounds=Rectangle.Empty;hiddenAt=process=0;
        }
        void Attach(){
            IntPtr win=active();
            if(win==word)return;
            Clear();
            if(win==IntPtr.Zero || Class(win)!="OpusApp")return;
            uint pid;
            uint tid=GetWindowThreadProcessId(win,out pid);
            if(tid==0 || pid==0)return;
            try{
                using(var app=Process.GetProcessById((int)pid))
                    if(!string.Equals(app.ProcessName,"WINWORD",StringComparison.OrdinalIgnoreCase))return;
            }catch{return;}
            popupHook=SetWinEventHook(Shown,Hidden,IntPtr.Zero,listener,pid,tid,0);
            if(popupHook==IntPtr.Zero)return;
            word=win;process=pid;
            EnumThreadWindows(tid,delegate(IntPtr h,IntPtr ignored){Remember(h);return popup==IntPtr.Zero;},IntPtr.Zero);
        }
        void Remember(IntPtr h){
            R r;
            if(GetWindow(h,4)!=word || Class(h)!="Net UI Tool Window" ||
               !IsWindowVisible(h) || !GetWindowRect(h,out r) || r.Rt-r.L<96 || r.B-r.T<80)return;
            popup=h;bounds=Rectangle.FromLTRB(r.L,r.T,r.Rt,r.B);hiddenAt=0;
        }
        void OnEvent(IntPtr hook,uint evt,IntPtr win,int obj,int child,uint tid,uint when){
            try{
                if(hook==focusHook && evt==Foreground){Attach();return;}
                if(hook!=popupHook || word==IntPtr.Zero || obj!=0 || child!=0 || win==IntPtr.Zero)return;
                if(evt==Shown)Remember(win);
                else if(evt==Hidden && win==popup){
                    popup=IntPtr.Zero;
                    if(altDown())hiddenAt=when;
                    else bounds=Rectangle.Empty;
                }
            }catch{Clear();}
        }

        internal sealed class Request {
            internal Rectangle Bounds;
            internal IntPtr Window;
            internal uint ProcessId;
            internal int Generation;
        }
        internal Request Recent(){
            if(bounds.IsEmpty || word==IntPtr.Zero || active()!=word)return null;
            // WM_HOTKEY can precede the out-of-context HIDE callback.
            if(popup!=IntPtr.Zero && IsWindowVisible(popup))return null;
            bool recent=popup!=IntPtr.Zero || unchecked((uint)Environment.TickCount-hiddenAt)<1100;
            var request=new Request{Bounds=bounds,Window=word,ProcessId=process,Generation=generation};
            bounds=Rectangle.Empty;popup=IntPtr.Zero;
            return recent?request:null;
        }
        internal bool Current(Request request){
            uint pid;
            return generation==request.Generation && active()==request.Window &&
                   GetWindowThreadProcessId(request.Window,out pid)!=0 && pid==request.ProcessId;
        }
        internal bool HoldingAlt {get{return altDown();}}
        internal bool Visible(Request request){
            return popup!=IntPtr.Zero && IsWindowVisible(popup) &&
                   Math.Abs(bounds.Left-request.Bounds.Left)<=10 &&
                   (Math.Abs(bounds.Top-request.Bounds.Top)<=10 || Math.Abs(bounds.Bottom-request.Bounds.Bottom)<=10);
        }

        // Called on an MTA worker. Only expand a matching ribbon combo. A
        // different tool window, moved ribbon or background Word is ineligible.
        internal bool Restore(Request request,Func<bool> expired){
            try{
                if(expired() || !Current(request))return false;
                var root=AutomationElement.FromHandle(request.Window);
                foreach(string id in new[]{"Font","FontSize"}){
                    if(expired() || !Current(request))return false;
                    var box=root.FindFirst(TreeScope.Descendants,new AndCondition(
                        new PropertyCondition(AutomationElement.AutomationIdProperty,id),
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ComboBox)));
                    if(box==null || box.Current.ProcessId!=request.ProcessId || box.Current.ClassName!="NetUIComboboxAnchor")continue;
                    var r=box.Current.BoundingRectangle;
                    if(r.IsEmpty || Math.Abs(r.Left-request.Bounds.Left)>10 ||
                       Math.Min(Math.Abs(r.Bottom-request.Bounds.Top),Math.Abs(r.Top-request.Bounds.Bottom))>10)continue;
                    object raw;
                    if(!box.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out raw))continue;
                    var combo=(ExpandCollapsePattern)raw;
                    var state=combo.Current.ExpandCollapseState;
                    if(state==ExpandCollapseState.Expanded)return true;
                    if(state!=ExpandCollapseState.Collapsed || expired() || !Current(request) || altDown())return false;
                    combo.Expand();
                    return true;
                }
            }catch{ /* Word may be closing or running with higher privileges. */ }
            return false;
        }
        public void Dispose(){
            if(focusHook!=IntPtr.Zero)UnhookWinEvent(focusHook);
            focusHook=IntPtr.Zero;Clear();
        }
    }

    internal sealed partial class SnapContext {
        readonly WordMenuGuard wordMenu=new WordMenuGuard();
        bool restoringMenu;
        async void HotkeyCapture(){
            if(Busy || exiting)return;
            if(showingDialog){Capture(true);return;}
            var request=wordMenu.Recent();
            if(request==null){Capture(true);return;}
            restoringMenu=true;captureSession=true;
            keys.PrepareEscape(true);
            bool expanded=false;
            try{
                SyncShelf();
                var watch=Stopwatch.StartNew();
                while(wordMenu.HoldingAlt && watch.ElapsedMilliseconds<650 && !exiting && !Program.EscapeDown && !keys.EscapePending)await Task.Delay(15);
                if(!exiting && !wordMenu.HoldingAlt && wordMenu.Current(request) && !Program.EscapeDown && !keys.EscapePending){
                    var deadline=Stopwatch.StartNew();
                    var job=Task.Run(()=>wordMenu.Restore(request,()=>deadline.ElapsedMilliseconds>=1250));
                    // Some Office builds return from Expand later than the actual
                    // SHOW event. Others spend a couple of seconds opening a list.
                    // Leave the message pump running and follow the visible window.
                    while(!exiting && wordMenu.Current(request) && deadline.ElapsedMilliseconds<3200 && !Program.EscapeDown && !keys.EscapePending){
                        if(wordMenu.Visible(request)){expanded=true;break;}
                        if(job.IsCompleted && !job.Result)break;
                        await Task.Delay(15);
                    }
                    if(expanded){
                        await Task.Delay(150);
                        try{ScrollBridge.DwmFlush();}catch{}
                        expanded=wordMenu.Visible(request);
                    }
                }
            }catch(Exception ex){AppLog.Fault("Word 字体下拉列表",ex);}
            finally{restoringMenu=false;}
            if(exiting)return;
            if(Program.EscapeDown || keys.EscapePending || !wordMenu.Current(request)){SyncShelf();return;}
            Capture(true);
            AppLog.Write(expanded?"Word 字体列表已重新展开":"未恢复 Word 列表，可使用延时截图");
        }
    }
}
