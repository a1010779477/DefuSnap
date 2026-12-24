using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace DefuSnap
{
    // Keep old registrations live until the new keys and preferences commit.
    // Swapping actions only changes dispatch, without a release/rebind gap.
    internal sealed class GlobalHotkeys
    {
        readonly Func<int,Keys,bool> register;
        readonly Action<int> release;
        Dictionary<Keys,int> active=new Dictionary<Keys,int>();
        int serial;
        internal Keys Capture {get;private set;}
        internal Keys Pin {get;private set;}
        internal Keys History {get;private set;}
        internal Keys Rack {get;private set;}
        internal Keys Ocr {get;private set;}
        internal GlobalHotkeys(Func<int,Keys,bool> register,Action<int> release){
            this.register=register;this.release=release;
        }
        internal bool Change(Keys capture,Keys pin,out Keys failed,Action commit=null){
            return Change(capture,pin,History,Rack,Ocr,out failed,commit);
        }
        internal bool Change(Keys capture,Keys pin,Keys history,Keys rack,out Keys failed,Action commit=null){
            return Change(capture,pin,history,rack,Ocr,out failed,commit);
        }
        internal bool Change(Keys capture,Keys pin,Keys history,Keys rack,Keys ocr,out Keys failed,Action commit=null){
            failed=Keys.None;
            var next=new Dictionary<Keys,int>();
            try{
                foreach(Keys key in new[]{capture,pin,history,rack,ocr}){
                    if(key==Keys.None)continue;
                    if(next.ContainsKey(key)){failed=key;return false;}
                    int id;
                    if(!active.TryGetValue(key,out id)){
                        do{serial=serial%0xbfff+1;}while(active.ContainsValue(serial) || next.ContainsValue(serial));
                        id=serial;
                        if(!register(id,key)){failed=key;return false;}
                    }
                    next.Add(key,id);
                }
                if(commit!=null)commit();
                var old=active;active=next;next=old;
                Capture=capture;Pin=pin;History=history;Rack=rack;Ocr=ocr;
                return true;
            }finally{
                foreach(var pair in next)if(!active.ContainsKey(pair.Key))release(pair.Value);
            }
        }
        internal Keys Resolve(int id){
            foreach(var pair in active)if(pair.Value==id)return pair.Key;
            return Keys.None;
        }
    }

    internal sealed class KeyWindow : NativeWindow, IDisposable
    {
        [DllImport("user32.dll", SetLastError=true)]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
        internal readonly GlobalHotkeys Bindings;
        internal event Action<Keys> Pressed;
        internal KeyWindow(){
            Bindings=new GlobalHotkeys(Register,id=>ScrollBridge.UnregisterHotKey(Handle,id));
            CreateParams p=new CreateParams();p.Parent=new IntPtr(-3);CreateHandle(p);
        }
        internal static uint Modifiers(Keys keys){
            uint mod=0x4000; // MOD_NOREPEAT
            if((keys&Keys.Alt)!=0)mod|=1;
            if((keys&Keys.Control)!=0)mod|=2;
            if((keys&Keys.Shift)!=0)mod|=4;
            return mod;
        }
        bool Register(int id,Keys keys){
            return RegisterHotKey(Handle,id,Modifiers(keys),(uint)(keys&Keys.KeyCode));
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x312){
                Keys key=Bindings.Resolve(m.WParam.ToInt32());
                if(key!=Keys.None && Pressed!=null)Pressed(key);
                return;
            }
            base.WndProc(ref m);
        }
        public void Dispose(){Keys ignored;Bindings.Change(Keys.None,Keys.None,Keys.None,Keys.None,Keys.None,out ignored);DestroyHandle();}
    }
}
