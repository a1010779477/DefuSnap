using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestHotkeyUi250
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool ok,string name){
            if(!ok)throw new InvalidOperationException("Shortcut editing: "+name);
            checks++;
        }
        static object Field(object obj,string name){
            return obj.GetType().GetField(name,Local).GetValue(obj);
        }
        static void CheckBoxState(Control box,bool enabled){
            var label=(Label)Field(box,"title");
            Check(box.Enabled==enabled && label.ForeColor==(enabled?SnapUi.Ink:SnapUi.Muted),
                box.AccessibleName+" enabled="+enabled);
        }
        static void CheckState(SettingsForm form,bool enabled){
            var master=(CheckBox)Field(form,"shortcutsToggle");
            Check(master.Enabled && master.Checked==enabled && ((Control)Field(form,"resetShortcuts")).Enabled==enabled,
                "only an enabled profile can reset the keys");
            Check(((Control)Field(form,"closePin")).Enabled && ((Control)Field(form,"editPin")).Enabled,
                "mouse double-click remains independent");
            CheckBoxState((Control)Field(form,"key"),enabled);
            foreach(string name in new[]{"clipboard","history","rack","ocr"}){
                var toggle=(CheckBox)Field(form,name+"Toggle");
                Check(toggle.Enabled==enabled,name+" switch");
                CheckBoxState((Control)Field(form,name+"Box"),enabled && toggle.Checked);
            }
            var boxes=(IDictionary)Field(form,"boxes");
            foreach(var item in Shortcuts.All)CheckBoxState((Control)boxes[item.Id],enabled);
        }
        static void Click(Control box){
            box.GetType().GetMethod("OnClick",Local).Invoke(box,new object[]{EventArgs.Empty});
        }
        static void Profile(){
            var capture=Keys.Control|Keys.Alt|Keys.F8;
            var custom=Shortcuts.Defaults();
            custom["box"]=Keys.Q;
            var access=new AccessKeys(useRack:false,ocr:Keys.F7);
            var desktop=new DesktopPinOptions(Keys.F6,false);
            Shortcuts.Load(Shortcuts.Encode(custom,true),true,capture);
            int writes=0;
            bool fail=false;
            SettingsForm form=null;
            Func<Keys,bool,int,int,bool,int,string> save=delegate{
                if(fail)return "write failed";
                writes++;
                Shortcuts.Load(form.Extra.Split('|')[5],true,capture);
                form.ShortcutWarning=Shortcuts.Enabled?"F7 busy":null;
                return null;
            };
            for(int pass=0;pass<2;pass++){
                using(form=new SettingsForm(capture,false,10,0,null,save,delegate{},delegate{},delegate{},true,0)){
                    form.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,false,false,desktop:desktop);
                    form.ConfigureAccess(access);
                    typeof(SettingsForm).GetMethod("OnShown",Local).Invoke(form,new object[]{EventArgs.Empty});
                    var master=(CheckBox)Field(form,"shortcutsToggle");
                    var box=(Control)((IDictionary)Field(form,"boxes"))["box"];
                    if(pass==0){
                        CheckState(form,true);
                        Click(box);
                        Check(form.RecordingHotkey,"recording before disabling");
                        master.Checked=false;
                    }
                    CheckState(form,false);
                    Click(box);
                    form.RecordCurrentHotkey(Keys.W);
                    Check(!form.RecordingHotkey && box.Text=="Q" && form.Bindings["box"]==Keys.Q &&
                        writes==1,"cancel recording and reject disabled input without writing");
                    if(pass==0)continue;
                    fail=true;master.Checked=true;
                    CheckState(form,false);
                    fail=false;master.Checked=true;
                    CheckState(form,true);
                    Check(writes==2 && ((Label)Field(form,"summary")).Text=="F7 busy","show conflicts after resume");
                    Check(form.Access.Encode()==access.Encode() && form.ActiveClipboardKey==Keys.None &&
                        form.Bindings["box"]==Keys.Q,"individual settings and keys preserved");
                    ((CheckBox)Field(form,"clipboardToggle")).Checked=true;
                    Check(form.ActiveClipboardKey==Keys.F6 && ((Control)Field(form,"clipboardBox")).Enabled,
                        "individual switch restores custom key");
                }
            }
        }
        static void BusyKeys(){
            var os=new Dictionary<int,Keys>();
            var live=new GlobalHotkeys(delegate(int id,Keys key){
                if(key==Keys.F11 || key==Keys.F8)return false;
                os.Add(id,key);return true;
            },id=>os.Remove(id));
            Keys failed;
            try{
                live.Change(Keys.F8,Keys.F3,Keys.F9,Keys.F10,Keys.F11,out failed,
                    delegate{throw new ApplicationException();},resuming:true);
                throw new InvalidOperationException("write failure ignored");
            }catch(ApplicationException){}
            Check(os.Count==0,"failed resume releases all staged keys");
            Check(live.Change(Keys.F8,Keys.F3,Keys.F9,Keys.F10,Keys.F11,out failed,resuming:true) &&
                live.Capture==Keys.None && live.Ocr==Keys.None && live.Pin==Keys.F3 && live.History==Keys.F9 &&
                live.Rack==Keys.F10 && os.Count==3,"resume available keys only");
            Check(live.Change(Keys.F6,Keys.F3,Keys.F9,Keys.F10,Keys.F7,out failed) &&
                live.Capture==Keys.F6 && live.Ocr==Keys.F7 && os.Count==5,"replace occupied keys");
        }
        internal static int Run(){
            checks=0;
            string previous=Shortcuts.Encode(Shortcuts.Snapshot());
            bool edit=Shortcuts.DoubleClickEdit;
            try{Profile();BusyKeys();return checks;}
            finally{Shortcuts.Load(previous,edit);}
        }
    }
}
