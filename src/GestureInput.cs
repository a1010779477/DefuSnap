using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class KeyWindow
    {
        // Passive Windows Raw Input. Subscribe only while the corresponding
        // shortcuts are in use. No keyboard hook and no suppression of typing.
        [StructLayout(LayoutKind.Sequential)]
        struct Device {internal ushort Page,Usage;internal uint Flags;internal IntPtr Target;}
        [StructLayout(LayoutKind.Explicit,Size=24)]
        struct Buttons {
            [FieldOffset(2)]internal ushort KeyFlags;
            [FieldOffset(4)]internal ushort MouseFlags;
            [FieldOffset(6)]internal ushort Key;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Packet {
            internal uint Type,Size;
            internal IntPtr Device,Param;
            internal Buttons Data;
        }
        [DllImport("user32.dll",SetLastError=true)]
        static extern bool RegisterRawInputDevices([In] Device[] devices,uint count,uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr input,uint command,out Packet data,ref uint bytes,uint header);
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]internal static extern int GetMessageTime();
        static readonly uint packetSize=(uint)Marshal.SizeOf(typeof(Packet));
        static readonly uint headerSize=(uint)Marshal.OffsetOf(typeof(Packet),"Data").ToInt32();

        readonly Dictionary<int,Keys> gestures=new Dictionary<int,Keys>();
        readonly HotGesture.Taps globalTaps=new HotGesture.Taps();
        readonly LocalGestures local=new LocalGestures();
        internal Func<bool> Recording;
        EditorForm watching;
        bool startingCapture;
        internal bool EscapePending {get;private set;}
        internal void PrepareEscape(bool starting){
            if(startingCapture==starting)return;
            startingCapture=starting;EscapePending=false;
            UpdateInput();
        }
        bool keyboard,mouse;
        readonly HotGesture.Click click=new HotGesture.Click();

        bool RegisterGesture(int id,Keys key){
            gestures.Add(id,key);
            if(UpdateInput())return true;
            gestures.Remove(id);UpdateInput();return false;
        }
        internal void WatchEditor(EditorForm editor){
            local.Interrupt();
            // A desktop capture keeps the foreground app focused. Also listen
            // for a short Esc press between polling ticks while it is open.
            watching=editor;
            startingCapture=false;
            if(!UpdateInput()){watching=null;UpdateInput();}
            if(editor!=null && EscapePending){
                EscapePending=false;
                editor.BeginInvoke(new Action(delegate{editor.CaptureEscape(true);}));
            }
        }
        internal void StopWatching(EditorForm editor){
            if(watching==editor)WatchEditor(null);
        }
        internal bool Delays(EditorForm editor,Keys key){
            return watching==editor && (key&Keys.Modifiers)==0 && Shortcuts.BoundIn(false,HotGesture.Twice(key));
        }
        Device Subscription(ushort usage,bool enable){
            return new Device{Page=1,Usage=usage,Flags=enable?0x100u:1u,Target=enable?Handle:IntPtr.Zero};
        }
        bool UpdateInput(){
            globalTaps.Reset();click.Reset();
            bool keys=watching!=null || startingCapture;
            foreach(var value in gestures.Values)keys|=HotGesture.Double(value);
            // A click must also interrupt a potential double Ctrl/Shift/Alt.
            bool buttons=(keys && Shortcuts.EditorDouble) || gestures.Count!=0;
            if(keys==keyboard && buttons==mouse)return true;
            var changes=new List<Device>();
            if(keys!=keyboard)changes.Add(Subscription(6,keys));
            if(buttons!=mouse)changes.Add(Subscription(2,buttons));
            if(!RegisterRawInputDevices(changes.ToArray(),(uint)changes.Count,(uint)Marshal.SizeOf(typeof(Device))))return false;
            keyboard=keys;mouse=buttons;return true;
        }
        static Keys ModifiersNow(){
            Keys mods=0;
            if(GetAsyncKeyState((int)Keys.ControlKey)<0)mods|=Keys.Control;
            if(GetAsyncKeyState((int)Keys.ShiftKey)<0)mods|=Keys.Shift;
            if(GetAsyncKeyState((int)Keys.Menu)<0)mods|=Keys.Alt;
            return mods;
        }
        Keys ReadGesture(IntPtr handle){
            if((!Shortcuts.Enabled && watching==null && !startingCapture) || (!keyboard && !mouse))return Keys.None;
            Packet packet;
            uint bytes=packetSize;
            uint n=GetRawInputData(handle,0x10000003,out packet,ref bytes,headerSize);
            if(n==uint.MaxValue || n<headerSize+16 || (packet.Type==0 && packet.Data.MouseFlags==0 && !click.Active))return Keys.None;
            if(packet.Type==1 && (watching!=null || startingCapture) && packet.Data.Key==(ushort)Keys.Escape){
                globalTaps.Reset();local.Interrupt();
                bool pressed=(packet.Data.KeyFlags&1)==0;
                if(startingCapture)EscapePending|=pressed;
                else if(!pressed || !Shortcuts.BoundIn(false,ModifiersNow()|Keys.Escape))watching.CaptureEscape(pressed);
                return Keys.None;
            }
            if(!Shortcuts.Enabled || (!Shortcuts.EditorDouble && gestures.Count==0))return Keys.None;
            if(Recording!=null && Recording()){
                globalTaps.Reset();click.Reset();return Keys.None;
            }
            int time=GetMessageTime();
            if(packet.Type==1 && keyboard){
                Keys key=HotGesture.Normalize((Keys)packet.Data.Key);
                bool down=(packet.Data.KeyFlags&1)==0;
                bool wanted=gestures.ContainsValue(HotGesture.Twice(key));
                Keys mods=(wanted || watching!=null)?ModifiersNow():Keys.None;
                if(Shortcuts.EditorDouble && watching!=null && watching.CanGesture)
                    local.Keyboard(watching,key,down,mods,time);
                return globalTaps.Step(key,down,mods,time,wanted);
            }
            if(packet.Type!=0 || !mouse)return Keys.None;
            globalTaps.Reset();
            if(watching!=null)local.Interrupt();
            int flags=packet.Data.MouseFlags;
            if((flags&0x15)!=0){
                var button=(flags&1)!=0?Keys.LButton:(flags&4)!=0?Keys.RButton:Keys.MButton;
                var key=button|ModifiersNow();
                if(gestures.ContainsValue(key))click.Press(key,time,Control.MousePosition,SystemInformation.DragSize);
                else click.Reset();
            }
            return click.Active?click.MoveOrRelease(flags,time,Control.MousePosition):Keys.None;
        }
    }
}
