using System;
using System.Windows.Forms;

namespace DefuSnap
{
    // Only messages sent to our drawing surface or the pin itself are eligible.
    // Native text controls and dialogs retain their normal keyboard semantics.
    internal sealed class LocalGestures : IMessageFilter,IDisposable
    {
        readonly HotGesture.Taps taps=new HotGesture.Taps();
        readonly Timer single=new Timer{Interval=HotGesture.Interval};
        Form owner;
        IntPtr clicked;
        int release;
        internal LocalGestures(){single.Tick+=delegate{Flush();};}
        public void Dispose(){single.Dispose();owner=null;}
        internal void Interrupt(){single.Stop();owner=null;taps.Reset();}
        static bool Ready(Form target,bool mouse=false){
            if(!Shortcuts.Enabled || target==null || target.IsDisposed || !target.Enabled || !target.Visible)return false;
            var editor=target as EditorForm;
            if(editor!=null)return editor.CanGesture;
            // Ctrl-click on a pin deliberately leaves focus in the source app.
            return target is PinWindow && ((PinWindow)target).CanGesture && (mouse || target.ContainsFocus);
        }
        static bool Invoke(Form target,Keys key){
            if(!Ready(target,HotGesture.Mouse(key)) || !Shortcuts.BoundIn(target is PinWindow,key))return false;
            var editor=target as EditorForm;
            if(editor!=null)return editor.ApplyGesture(key);
            return ((PinWindow)target).ApplyGesture(key);
        }
        void Flush(){
            var target=owner;var key=taps.Pending;
            Interrupt();
            if(key!=Keys.None)Invoke(target,key);
        }
        internal bool Keyboard(Form target,Keys key,bool down,Keys mods,int time){
            key=HotGesture.Normalize(key);
            if(owner!=null && owner!=target)Interrupt();
            if(down && taps.Pending!=Keys.None && taps.Pending!=key)Flush();
            bool wanted=Shortcuts.BoundIn(target is PinWindow,HotGesture.Twice(key)) &&
                (mods&~HotGesture.Modifier(key))==0;
            if(!wanted){if(down)Interrupt();return false;}
            owner=target;
            if(down)single.Stop();
            var result=taps.Step(key,down,mods,time,true);
            if(result!=Keys.None){Interrupt();Invoke(target,result);}
            else if(!down){
                if(taps.Pending!=Keys.None)single.Start();
                else Interrupt();
            }
            return !Shortcuts.IsModifier(key);
        }
        public bool PreFilterMessage(ref Message m){
            if(!Shortcuts.HasGestures || !Shortcuts.Enabled){
                if(owner!=null)Interrupt();
                return false;
            }
            if(m.HWnd==clicked && m.Msg==release && release!=0){release=0;return true;}
            Keys button=HotGesture.MouseKey(m.Msg);
            if(button==Keys.None && !HotGesture.KeyMessage(m.Msg))return false;
            var target=Control.FromHandle(m.HWnd) as Form;
            if(!Ready(target,button!=Keys.None)){Interrupt();return false;}
            if(button!=Keys.None){
                Interrupt();
                if(button==Keys.LButton)return false; // the surface distinguishes a left click from a drag
                var key=button|Control.ModifierKeys;
                if(!Shortcuts.BoundIn(target is PinWindow,key))return false;
                clicked=m.HWnd;
                release=button==Keys.RButton?0x205:0x208;
                return Invoke(target,key);
            }
            // A protected desktop overlay does not own keyboard focus. It gets
            // its events via the short-lived subscription in StartCaptureKeys.
            var editor=target as EditorForm;
            if(editor!=null && editor.ProtectedCapture)return false;
            return Keyboard(target,(Keys)m.WParam.ToInt32(),(m.Msg&1)==0,Control.ModifierKeys,KeyWindow.GetMessageTime());
        }
    }

    internal sealed partial class EditorForm
    {
        readonly HotGesture.Click shortcutClick=new HotGesture.Click();
        internal KeyWindow GestureWindow;
        internal bool ProtectedCapture {get{return protecting;}}
        internal bool CanGesture {
            get{return !disposing && !consumed && !fastBusy && !selection.IsEmpty && input==null &&
                drag==Drag.None && !PickingColor && (protecting?CaptureAcceptsKeys:ContainsFocus);}
        }
        internal bool ApplyGesture(Keys key){
            if(!CanGesture)return false;
            if(protecting && !(AutoText && key==Shortcuts.Actual(Keys.O)))EnableEditing();
            var message=new Message();
            return ProcessCmdKey(ref message,key);
        }
        bool RelayGesture(MouseEventArgs e){
            if(e.Button!=MouseButtons.Right)return false;
            var key=Keys.RButton|ModifierKeys;
            return Shortcuts.BoundIn(false,key) && ApplyGesture(key);
        }
    }
    internal sealed partial class PinWindow
    {
        readonly HotGesture.Click shortcutClick=new HotGesture.Click();
        internal bool CanGesture {get{return Shelf.Active && !Shelf.Capturing && !samplingColor && !pressed && !picking;}}
        internal bool ApplyGesture(Keys key){
            if(!CanGesture)return false;
            var message=new Message();
            return ProcessCmdKey(ref message,key);
        }
    }
}
