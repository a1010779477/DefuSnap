using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestGlobalHotkeys
    {
        static int checks;
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("GlobalHotkeys "+message);checks++;
        }
        const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
        static object Read(SettingsForm f,string field){return typeof(SettingsForm).GetField(field,Flags).GetValue(f);}
        static void Registration(){
            // Simulate Windows registrations without stealing real shortcuts.
            var os=new Dictionary<int,Keys>();
            var keys=new GlobalHotkeys(delegate(int id,Keys k){
                if(k==Keys.F7 || os.ContainsValue(k))return false;
                os.Add(id,k);return true;
            },id=>{if(!os.Remove(id))throw new Exception("unexpected release");});
            Keys shot=Keys.Alt|Keys.A,failed;
            Check(keys.Change(shot,Keys.None,out failed),"capture only");
            Check(!keys.Change(shot,Keys.F7,out failed) && failed==Keys.F7 && keys.Capture==shot && os.Count==1,"pin busy at startup");
            Check(keys.Change(shot,Keys.F3,out failed) && os.Count==2,"register both");
            int shotId=0,pinId=0;
            foreach(var pair in os)if(pair.Value==shot)shotId=pair.Key;else pinId=pair.Key;
            Check(keys.Resolve(shotId)==shot && keys.Resolve(pinId)==Keys.F3 && keys.Resolve(0)==Keys.None,"dispatch");
            Check(!keys.Change(shot,shot,out failed) && keys.Pin==Keys.F3,"duplicate");
            bool committed=false;
            Check(!keys.Change(Keys.F9,Keys.F7,out failed,delegate{committed=true;}) && !committed,"fail second registration");
            Check(keys.Capture==shot && keys.Pin==Keys.F3 && os.Count==2 && !os.ContainsValue(Keys.F9),"rollback staged");
            try{
                keys.Change(Keys.F8,Keys.F10,out failed,delegate{
                    Check(os.Count==4 && keys.Resolve(shotId)==shot,"hold old keys during write");
                    throw new IOException("test save failure");
                });
                throw new InvalidOperationException("missing failure");
            }catch(IOException){}
            Check(os.Count==2 && keys.Capture==shot && keys.Pin==Keys.F3,"save rollback");
            Check(keys.Change(Keys.F3,shot,out failed,delegate{committed=true;}) && committed,"swap");
            Check(keys.Capture==Keys.F3 && keys.Pin==shot && os.Count==2 && keys.Resolve(shotId)==shot,"swap in place");
            Check(keys.Change(Keys.F3,Keys.None,out failed) && os.Count==1 && keys.Resolve(shotId)==Keys.None,"release and ignore stale");
            Check(keys.Change(Keys.None,Keys.None,out failed) && os.Count==0,"dispose");
            Check(keys.Change(Keys.None,Keys.F3,out failed) && keys.Capture==Keys.None && keys.Pin==Keys.F3,"pin alone");
        }
        static void Configuration(){
            var defaults=Shortcuts.Defaults();
            var shot=Keys.Control|Keys.Alt|Keys.F8;
            Check(Shortcuts.Validate(defaults,shot,Keys.F3)==null,"default validation");
            Check(Shortcuts.Validate(defaults,Keys.F3,Keys.F3)!=null,"duplicate global");
            Check(Shortcuts.Validate(defaults,shot,Keys.F2)!=null,"duplicate local");
            Check(Shortcuts.Validate(defaults,shot,Keys.Control|Keys.V)!=null && !Shortcuts.ValidClipboardKey(Keys.A),"protect editing");
            Check(Shortcuts.Validate(defaults,shot,Keys.Control|Keys.Shift|Keys.K)==null,"custom combination");
            foreach(string old in new[]{"1|0|0|0|0|","1|0|29|0|0||1"}){
                var legacy=DesktopPinOptions.Parse(old.Split('|'));
                Check(legacy.Key==Keys.F3 && legacy.Enabled && legacy.Transparency==0,"old preview");
            }
            var invalid=DesktopPinOptions.Parse("1|0|0|1|0||0|66|0|350".Split('|'));
            Check(!invalid.Enabled && invalid.Key==Keys.F3 && invalid.Transparency==100,"invalid profile");
            int commits=0;
            using(var f=new SettingsForm(shot,false,10,0,null,delegate{commits++;return null;},delegate{},delegate{},delegate{},true,0)){
                var path=AppDomain.CurrentDomain.BaseDirectory;
                f.ConfigureMore(path,false,true,true,true,true,28,0,true);
                Check(f.ActiveClipboardKey==Keys.F3 && f.Extra.EndsWith("|1|114|1|0|1|1|0"),"settings default");
                var pinFade=(TrackBar)Read(f,"pinFade");
                int preview=-1;
                f.PinTransparencyPreview+=delegate(int v){preview=v;};
                pinFade.Value=100;
                Check(preview==100 && f.BallTransparency==28 && f.Extra.EndsWith("|1|114|1|100|1|1|0"),"transparent preview independent");
                pinFade.Value=43;
                var box=Read(f,"clipboardBox");
                box.GetType().GetField("Recording").SetValue(box,true);
                Check(f.RecordingHotkey,"record mode");
                var custom=Keys.Control|Keys.Alt|Keys.F6;
                f.RecordCurrentHotkey(custom);
                Check(!f.RecordingHotkey && f.ActiveClipboardKey==custom,"record actual key");
                var toggle=(CheckBox)Read(f,"clipboardToggle");
                toggle.Checked=false;
                Check(!((Control)box).Enabled && f.ActiveClipboardKey==Keys.None,"toggle off");
                Check((bool)typeof(SettingsForm).GetMethod("Save",Flags).Invoke(f,null) && commits==1,"apply");
                var prefs=DesktopPinOptions.Parse(f.Extra.Split('|'));
                Check(prefs.Key==custom && !prefs.Enabled && prefs.Transparency==43,"persist disabled and opacity");
                f.ConfigureMore(path,false,true,true,true,true,28,0,true,prefs);
                Check(f.ActiveClipboardKey==Keys.None && pinFade.Value==43 && f.BallTransparency==28,"read saved");
                toggle.Checked=true;
                Check(f.ActiveClipboardKey==custom,"restore hotkey");
                ((CheckBox)Read(f,"pinToggle")).Checked=false;
                Check(f.ActiveClipboardKey==Keys.None,"master off");
            }
        }
        static void CaptureDetection(){
            Check(SnapContext.ReadAutoDetect(new string[15]),"legacy capture defaults on");
            var lines=new string[16];
            lines[15]="bad";
            Check(SnapContext.ReadAutoDetect(lines),"invalid detection preference defaults on");
            var path=AppDomain.CurrentDomain.BaseDirectory;
            SettingsForm current=null;
            int commits=0;
            Func<Keys,bool,int,int,bool,int,string> apply=delegate{
                commits++;lines[15]=current.AutoDetect?"1":"0";return null;
            };
            var save=typeof(SettingsForm).GetMethod("Save",Flags);
            using(var f=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,apply,delegate{},delegate{},delegate{},true,0)){
                current=f;
                var dirty=typeof(SettingsForm).GetProperty("Dirty",Flags);
                var toggle=(CheckBox)Read(f,"detectToggle");
                f.ConfigureMore(path,false,true,true,alpha:28,mode:2);
                var extra=f.Extra;
                Check(f.AutoDetect && !(bool)dirty.GetValue(f,null),"default window and control detection");
                toggle.Checked=false;
                Check(!f.AutoDetect && (bool)dirty.GetValue(f,null) && f.Extra==extra,"detection edit is independent of extra settings");
                toggle.Checked=true;
                Check(!(bool)dirty.GetValue(f,null) && commits==0,"reverting the draft does not save");
                toggle.Checked=false;
                Check((bool)save.Invoke(f,null) && commits==1 && !SnapContext.ReadAutoDetect(lines) &&
                    !(bool)dirty.GetValue(f,null),"save manual selection");
            }
            using(var reopened=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,apply,delegate{},delegate{},delegate{},true,0)){
                current=reopened;
                reopened.ConfigureMore(path,false,true,true,autoDetect:SnapContext.ReadAutoDetect(lines));
                var toggle=(CheckBox)Read(reopened,"detectToggle");
                Check(!reopened.AutoDetect && !toggle.Checked,"reopen manual selection");
                toggle.Checked=true;
                Check((bool)save.Invoke(reopened,null) && commits==2 && SnapContext.ReadAutoDetect(lines),"restore detection");
            }
        }
        internal static int Run(){checks=0;Registration();Configuration();CaptureDetection();return checks;}
    }
}
