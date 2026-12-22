using System;
using System.Windows.Forms;

namespace DefuSnap
{
    // Keep disabled combinations so switching either action back on restores its last key.
    internal sealed class AccessKeys
    {
        internal readonly Keys History, Rack;
        internal readonly bool UseHistory, UseRack;
        internal Keys ActiveHistory { get { return UseHistory ? History : Keys.None; } }
        internal Keys ActiveRack { get { return UseRack ? Rack : Keys.None; } }
        internal AccessKeys(Keys history=Keys.Control|Keys.Alt|Keys.F9, bool useHistory=true,
                            Keys rack=Keys.Control|Keys.Alt|Keys.F10, bool useRack=true){
            History=history;UseHistory=useHistory;Rack=rack;UseRack=useRack;
        }
        internal string Encode(){
            return (int)History+"|"+(UseHistory?"1":"0")+"|"+(int)Rack+"|"+(UseRack?"1":"0");
        }
        internal static AccessKeys Parse(string raw){
            var parts=raw.Split('|');
            int history,rack;
            if(parts.Length!=4 || !Int32.TryParse(parts[0],out history) || !Int32.TryParse(parts[2],out rack))
                return new AccessKeys();
            var defaults=new AccessKeys();
            return new AccessKeys(Shortcuts.ValidClipboardKey((Keys)history)?(Keys)history:defaults.History,parts[1]=="1",
                                  Shortcuts.ValidClipboardKey((Keys)rack)?(Keys)rack:defaults.Rack,parts[3]=="1");
        }
    }

    internal sealed partial class SettingsForm
    {
        KeyBox historyBox,rackBox;
        Toggle historyToggle,rackToggle;
        string savedAccess;
        internal AccessKeys Access {
            get{return new AccessKeys(historyBox.Value,historyToggle.Checked,rackBox.Value,rackToggle.Checked);}
        }
        internal void ConfigureAccess(AccessKeys keys){
            SetAccess(keys);
            savedAccess=Access.Encode();
            UpdateState();
        }
        void SetAccess(AccessKeys keys){
            historyBox.Stop(keys.History);historyToggle.Checked=keys.UseHistory;
            rackBox.Stop(keys.Rack);rackToggle.Checked=keys.UseRack;
        }
        KeyBox GlobalRow(Panel host,string label,int y,Keys value,out Toggle toggle){
            Caption(host,label,9,y,213,34,u.Strong,SnapUi.Ink);
            var box=new KeyBox(u,value){Bounds=u.R(246,y,226,36),AccessibleName=label+"全局快捷键"};
            box.Changed+=Changed;host.Controls.Add(box);
            var enable=new Toggle(u){AccessibleName="启用"+label+"快捷键",Bounds=u.R(500,y+5,46,25),Checked=true};
            enable.CheckedChanged+=delegate{box.Enabled=enable.Checked;Changed();};
            host.Controls.Add(enable);toggle=enable;
            return box;
        }
    }

    internal sealed partial class SnapContext
    {
        AccessKeys access=new AccessKeys();
        void RegisterAccess(){
            var b=keys.Bindings;
            Keys failed;
            var map=Shortcuts.Snapshot();
            foreach(bool rack in new[]{false,true}){
                Keys target=rack?access.ActiveRack:access.ActiveHistory;
                if(target==Keys.None)continue;
                Keys history=rack?b.History:target,shelf=rack?target:b.Rack;
                string error=Shortcuts.AccessConflict(map,hotkey,pinsEnabled&&desktopPins.Enabled?desktopPins.Key:Keys.None,history,shelf);
                if(error==null && !b.Change(b.Capture,b.Pin,history,shelf,out failed))
                    error=AccessWarning(failed,rack);
                if(shortcutWarning==null)shortcutWarning=error;
            }
        }
        static string AccessWarning(Keys key,bool rack){
            return (rack?"晾衣架 ":"历史截图 ")+SettingsForm.FormatHotkey(key)+" 已被占用，请在「快捷键」更改或关闭。";
        }
        void RevealRack(){
            if(Busy || showingDialog || exiting)return;
            if(!pinsEnabled || !pins.RackEnabled || !pins.RevealRack())
                tray.ShowBalloonTip(3200,"晾衣架",!pinsEnabled || !pins.RackEnabled?
                    "请先在「钉图设置」开启晾衣架。":"还没有挂图，请先把图片挂上晾衣架。",ToolTipIcon.Info);
        }
    }
}
