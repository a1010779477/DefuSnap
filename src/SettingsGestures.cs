using System;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed partial class SettingsForm
    {
        // RegisterHotKey uses MOD_NOREPEAT. Windows sends one notification
        // per press, but the focused button may never get a matching key-up.
        internal void RegisteredKey(Keys value,int time){
            if((value&Keys.Modifiers)!=0 || HotGesture.Special(value)){RecordCurrentHotkey(value);return;}
            var box=RecordingBox;
            if(box==null)return;
            box.KeyEvent(value,true,time);
            box.KeyEvent(value,false,time);
        }

        // Only the recording button listens, only to this form's messages.
        // A short delay leaves time for a second press of an unmodified key.
        sealed partial class KeyBox : IMessageFilter
        {
            readonly HotGesture.Taps taps=new HotGesture.Taps();
            Timer single;
            Keys candidate,mouseCandidate;
            bool listening;
            void BeginRecording(){
                EndRecording();
                listening=true;
                Application.AddMessageFilter(this);
            }
            void EndRecording(){
                if(listening){Application.RemoveMessageFilter(this);listening=false;}
                if(single!=null){single.Dispose();single=null;}
                taps.Reset();candidate=mouseCandidate=Keys.None;
            }
            protected override void Dispose(bool disposing){
                if(disposing)EndRecording();
                base.Dispose(disposing);
            }
            void SaveSingle(){
                if(Recording && candidate!=Keys.None)Stop(candidate);
            }
            internal void KeyEvent(Keys data,bool down,int time){
                if(!Recording || !Enabled)return;
                Keys key=HotGesture.Normalize(data),mods=data&HotGesture.Mods;
                if(down && (key==Keys.Escape || (key==Keys.Tab && mods==0))){Stop(Value);return;}
                if(down && !Shortcuts.IsModifier(key)){
                    if(!Shortcuts.Valid(data)){
                        Text="此键不可用，请重试";
                        return;
                    }
                    if(mods!=0){Stop(data);return;}
                    if(candidate!=Keys.None && candidate!=key){SaveSingle();return;}
                    if(single==null){
                        candidate=key;
                        Text=FormatHotkey(key)+"  ·  可再按一次";
                        single=new Timer{Interval=HotGesture.Interval};
                        single.Tick+=delegate{SaveSingle();};
                    }
                }
                if(down && single!=null && taps.Pending==key)single.Stop();
                Keys match=taps.Step(key,down,mods,time,HotGesture.Valid(HotGesture.Twice(key)));
                if(match!=Keys.None){Stop(match);return;}
                if(!down && single!=null && key==candidate && mouseCandidate==Keys.None){
                    if(taps.Pending==key)single.Start();
                    else SaveSingle();
                }
            }
            public bool PreFilterMessage(ref Message m){
                if(!Recording || IsDisposed || !Enabled || !IsHandleCreated)return false;
                if(m.HWnd==Handle && HotGesture.KeyMessage(m.Msg)){
                    KeyEvent((Keys)m.WParam.ToInt32()|ModifierKeys,(m.Msg&1)==0,KeyWindow.GetMessageTime());
                    return true;
                }
                if(HotGesture.MouseKey(m.Msg)!=Keys.None){
                    var target=Control.FromChildHandle(m.HWnd);
                    if(target==null || target.FindForm()!=FindForm())return false;
                }else if(mouseCandidate==Keys.None)return false;
                return MouseEvent(m.Msg,ModifierKeys);
            }
            internal bool MouseEvent(int message,Keys mods){
                if(!Recording || !Enabled)return false;
                Keys button=HotGesture.MouseKey(message);
                if(button!=Keys.None && mods!=Keys.None){
                    mouseCandidate=button|mods;
                    if(single!=null)single.Stop();
                    taps.Reset();
                    return true;
                }
                if(mouseCandidate!=Keys.None && (message==0x202 || message==0x205 || message==0x208)
                    && HotGesture.MouseKey(message-1)==(mouseCandidate&Keys.KeyCode)){
                    Stop(mouseCandidate);return true;
                }
                return false;
            }
        }
    }
}
