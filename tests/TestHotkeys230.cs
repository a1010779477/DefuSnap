using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestHotkeys230
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        internal static void Check(bool result,string detail){
            if(!result)throw new InvalidOperationException("Master shortcut switch: "+detail);
            checks++;
        }
        static void Settings(){
            var custom=Shortcuts.Defaults();
            custom["box"]=Keys.Q;
            custom["pinEdit"]=Keys.F5;
            var capture=Keys.Control|Keys.Alt|Keys.F8;
            var access=new AccessKeys(useRack:false);
            Shortcuts.Load(Shortcuts.Encode(custom,true),true,capture,Keys.F3);
            Check(Shortcuts.Enabled,"older profiles default to enabled");
            string saved=null;
            int writes=0;
            bool fail=false;
            SettingsForm form=null;
            Func<Keys,bool,int,int,bool,int,string> commit=delegate{
                if(fail)return "busy";
                saved=form.Extra.Split('|')[5];
                Shortcuts.Load(saved,true,capture,Keys.F3);
                writes++;
                return null;
            };
            for(int pass=0;pass<2;pass++){
                using(form=new SettingsForm(capture,false,10,0,null,commit,delegate{},delegate{},delegate{},true,0)){
                    form.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,false,false);
                    form.ConfigureAccess(access);
                    typeof(SettingsForm).GetMethod("OnShown",Local).Invoke(form,new object[]{EventArgs.Empty});
                    var toggle=(CheckBox)typeof(SettingsForm).GetField("shortcutsToggle",Local).GetValue(form);
                    Check(toggle.Checked==(pass==0) && writes==pass,"read committed state without saving");
                    if(pass==0){
                        toggle.Checked=false;
                        Check(writes==1 && !Shortcuts.Enabled && Shortcuts.DoubleClickEdit,"disable without changing mouse actions");
                        Check(!Shortcuts.Match(Keys.F5,"pinEdit") && !Shortcuts.Match(Keys.Escape,"pinClose"),"pause pin bindings");
                        Check(Shortcuts.Hint("方框  R")=="方框" && Shortcuts.Hint("直线  L    按住 Shift")=="直线  按住 Shift","omit disabled hints");
                        EditorForm.TestDisabledShortcuts();
                        Shortcuts.Load(null,false);
                        Shortcuts.Load(saved,true,capture,Keys.F3);
                        Check(!Shortcuts.Enabled && Shortcuts.Snapshot()["box"]==Keys.Q,"restore disabled profile");
                    }else{
                        fail=true;toggle.Checked=true;
                        Check(!toggle.Checked && !Shortcuts.Enabled && writes==1,"failed restore rolls back");
                        fail=false;toggle.Checked=true;
                        Keys pressed=Keys.Q;
                        Check(writes==2 && Shortcuts.Enabled && !Shortcuts.Translate(ref pressed) && pressed==Keys.R &&
                              Shortcuts.Match(Keys.F5,"pinEdit"),"restore custom keys");
                    }
                    Check(form.Access.Encode()==access.Encode() && form.ActiveClipboardKey==Keys.F3,"preserve individual switches");
                }
            }
        }
        static void Registration(){
            var os=new Dictionary<int,Keys>();
            bool busy=false;
            var live=new GlobalHotkeys(delegate(int id,Keys key){
                if(busy && key==Keys.F11)return false;
                os.Add(id,key);return true;
            },id=>os.Remove(id));
            Keys failed;
            Check(live.Change(Keys.F8,Keys.F3,Keys.F9,Keys.F10,Keys.F11,out failed),"bind five keys");
            Func<bool,bool> toggle=delegate(bool enable){
                Func<Keys,Keys,Keys> bind=(key,current)=>Shortcuts.RequestedGlobal(enable,key,key,current);
                return live.Change(bind(Keys.F8,live.Capture),bind(Keys.F3,live.Pin),bind(Keys.F9,live.History),
                    bind(Keys.F10,live.Rack),bind(Keys.F11,live.Ocr),out failed,
                    delegate{Shortcuts.Load(Shortcuts.Encode(Shortcuts.Snapshot(),enable),true);});
            };
            Check(toggle(false) && os.Count==0 && live.Resolve(1)==Keys.None,"release all and ignore stale messages");
            Check(Shortcuts.RequestedGlobal(false,Keys.F4,Keys.F3,Keys.None)==Keys.None,"keep new combinations inactive");
            busy=true;
            Check(!toggle(true) && !Shortcuts.Enabled && os.Count==0,"conflict does not leave partial registrations");
            busy=false;
            Check(toggle(true) && Shortcuts.Enabled && os.Count==5,"retry all keys on resume");
            Check(Shortcuts.RequestedGlobal(true,Keys.F8,Keys.F8,Keys.None)==Keys.None,"ordinary settings tolerate an existing conflict");
        }
        internal static int Run(){
            checks=0;
            string previous=Shortcuts.Encode(Shortcuts.Snapshot());
            bool edit=Shortcuts.DoubleClickEdit;
            try{Settings();Registration();return checks;}
            finally{Shortcuts.Load(previous,edit);}
        }
    }

    internal sealed partial class EditorForm
    {
        internal static void TestDisabledShortcuts(){
            using(var editor=new EditorForm(new Bitmap(800,500))){
                var keys=editor.ScopedCaptureKeys(defaultCaptureKeys);
                TestHotkeys230.Check(keys.Count==6 && keys.Contains(Keys.Escape) && keys.Contains(Keys.Enter) &&
                    keys.Contains(Keys.Tab) && keys.Contains(Keys.Shift|Keys.Tab) &&
                    keys.Contains(Keys.Control|Keys.A) && keys.Contains(Keys.Control|Keys.C),"temporary capture keys exclude all tools");
                var message=new Message();
                foreach(var key in new[]{Keys.Q,Keys.R,Keys.E,Keys.B,Keys.I,Keys.O})
                    editor.ProcessCmdKey(ref message,key);
                TestHotkeys230.Check(editor.mode==Mode.Select && !editor.IsDisposed,"suppress custom and built-in tool actions");
            }
        }
    }
}
