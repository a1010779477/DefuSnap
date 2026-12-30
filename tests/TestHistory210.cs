using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestHistory210
    {
        static int checks;
        static void Check(bool pass,string reason){
            if(!pass)throw new InvalidOperationException("History210: "+reason);
            checks++;
        }
        static void Rejected(Action operation){
            try{operation();}
            catch(IOException){checks++;return;}
            catch(ArgumentException){checks++;return;}
            throw new InvalidOperationException("Failed to reject invalid history operation");
        }
        static object Field(object form,string name){
            return form.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public).GetValue(form);
        }
        static void KeysAndSettings(){
            Keys shot=Keys.Control|Keys.Alt|Keys.F8,failed;
            var keys=new AccessKeys();
            var map=Shortcuts.Defaults();
            Check(Shortcuts.Validate(map,shot,Keys.F3,keys.ActiveHistory,keys.ActiveRack)==null,"default hotkeys");
            foreach(Keys bad in new[]{shot,Keys.F3,Keys.F2,Keys.E,keys.History}){
                Check(Shortcuts.Validate(map,shot,Keys.F3,keys.History,bad)!=null,"reject duplicate or invalid keys");
            }
            var os=new Dictionary<int,Keys>();
            var bindings=new GlobalHotkeys(delegate(int id,Keys key){
                if(key==Keys.F6)return false;
                os.Add(id,key);return true;
            },id=>os.Remove(id));
            Check(bindings.Change(shot,Keys.F3,keys.History,keys.Rack,out failed)&&os.Count==4,"register four keys");
            Check(!bindings.Change(shot,Keys.F3,Keys.F5,Keys.F6,out failed)&&failed==Keys.F6&&os.Count==4&&
                bindings.History==keys.History&&!os.ContainsValue(Keys.F5),"recover on a busy rack key");
            Check(bindings.Change(shot,Keys.F3,keys.Rack,keys.History,out failed)&&bindings.Rack==keys.History,"swap history and rack");
            Check(bindings.Change(shot,Keys.None,out failed)&&os.Count==3,"changing pins preserves access keys");
            Check(bindings.Change(Keys.None,Keys.None,Keys.None,Keys.None,out failed)&&os.Count==0,"release all keys");
            var saved=AccessKeys.Parse(new AccessKeys(Keys.F5,false,Keys.F9,true).Encode());
            Check(saved.History==Keys.F5&&saved.ActiveHistory==Keys.None&&saved.ActiveRack==Keys.F9,"preserve disabled key");
            using(var ui=new SettingsForm(shot,false,10,0,null,delegate{return null;},delegate{},delegate{},delegate{},true,0)){
                Check(ui.Text=="一得截图工具 · 2.7.0 正式版","release title");
                ui.ConfigureAccess(saved);
                Check(ui.Access.Encode()==saved.Encode(),"load global keys");
                ((CheckBox)Field(ui,"historyToggle")).Checked=true;
                Check(ui.Access.ActiveHistory==Keys.F5,"restore disabled history key");
                var box=Field(ui,"rackBox");box.GetType().GetField("Recording").SetValue(box,true);
                ui.RecordCurrentHotkey(keys.Rack);
                Check(ui.Access.Rack==keys.Rack&&!ui.RecordingHotkey,"record rack key");
            }
        }
        internal static int Run(){
            checks=0;
            KeysAndSettings();
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"history210");
            string portable=Directory.CreateDirectory(Path.Combine(root,"解压版")).FullName;
            var stable=new StoragePaths(portable);
            Check(!stable.Portable&&stable.DataFolder==Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefuSnap"),"unmarked EXE uses release settings");
            Check(stable.RunName=="DefuSnap"&&stable.MutexName==@"Local\DefuSnap.Main.12CADBB3"&&
                stable.ShowName==@"Local\DefuSnap.Show.12CADBB3","release startup and activation");
            Check(StoragePaths.InstallerKey==@"Software\DefuSnap\Installer"+(Environment.Is64BitProcess?"":"-x86"),
                "release installer registration");
            Check(stable.InstalledAt(portable+@"\")&&!stable.InstalledAt(Path.Combine(root,"preview210"))&&
                !stable.InstalledAt(null),"only the registered installation defaults to colocated history");
            string folder=Path.Combine(portable,"历史截图");
            Check(stable.EncodeHistory(folder)==folder&&stable.ResolveHistory(folder)==folder&&
                stable.ResolveHistory(@".\历史截图")==null,"release history uses absolute paths");
            File.WriteAllText(Path.Combine(portable,"DefuSnap.portable"),"");
            var paths=new StoragePaths(portable);
            Check(paths.Portable&&paths.DataFolder==Path.Combine(portable,"Data"),"isolated portable storage");
            Check(paths.RunName=="DefuSnapPortable"&&paths.MutexName!=stable.MutexName&&
                paths.ShowName!=stable.ShowName&&!paths.InstalledAt(portable),"ZIP activation and startup isolation");
            string saved=paths.EncodeHistory(paths.PortableHistory);
            var store=new HistoryStore(paths.ResolveHistory(saved));
            store.Configure("函数","",true,false,false);
            byte[] bytes;
            using(var image=new Bitmap(32,40))bytes=Exporter.Png(image);
            string current=store.Add(bytes,100);
            var when=store.Timestamp(current);
            string sidecar=EditArchive.FileFor(current);
            Directory.CreateDirectory(Path.GetDirectoryName(sidecar));
            File.WriteAllText(sidecar,"layer");
            string renamed=store.Rename(current,"第一题");
            Check(File.Exists(renamed)&&!File.Exists(current)&&File.ReadAllText(EditArchive.FileFor(renamed))=="layer"&&
                !File.Exists(sidecar)&&store.Timestamp(renamed)==when&&store.Next("函数")==2,"image and annotation rename");
            string second=store.Add(bytes,100);
            Rejected(()=>store.Rename(second,"第一题"));
            Rejected(()=>store.Rename(second,"CON"));
            Rejected(()=>store.Rename(second,@"..\逃逸"));
            Rejected(()=>store.Rename(second,"a.jpg"));
            Check(File.Exists(second)&&store.List()[0]==second,"collision preserves source and order");
            string index=Path.Combine(store.Folder,".yide-history-v1");
            using(var hold=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))
                Rejected(()=>store.Rename(renamed,"模拟写入失败"));
            Check(File.Exists(renamed)&&File.Exists(EditArchive.FileFor(renamed))&&store.List().Length==2,"index failure restores pair");
            string legacy=Path.Combine(store.Folder,"DefuSnap_202502010900000000000_"+new string('a',32)+".png");
            File.WriteAllBytes(legacy,bytes);
            string day=store.GroupOf(legacy);
            var migrated=store.Rename(legacy,"旧截图");
            Check(store.GroupOf(migrated)==day&&File.Exists(migrated)&&store.List().Length==3,"rename legacy date image");
            string moved=Path.Combine(root,"已移动");
            Directory.Move(portable,moved);
            var copy=new StoragePaths(moved);
            var movedStore=new HistoryStore(copy.ResolveHistory(saved));
            Check(movedStore.Folder==copy.PortableHistory&&movedStore.List().Length==3&&movedStore.Active=="函数","folder follows move");
            Check(File.Exists(EditArchive.FileFor(movedStore.List()[1])),"layers follow portable move");
            string custom=Path.Combine(root,"解压版外");
            Check(copy.ResolveHistory(paths.EncodeHistory(custom))==custom,"external custom path remains absolute");
            Check(copy.ResolveHistory(paths.EncodeHistory(Path.Combine(portable,"自选")))==Path.Combine(moved,"自选"),"custom local path follows move");
            try{copy.ResolveHistory(@".\..\out");throw new Exception("unexpected relative path");}
            catch(InvalidDataException){checks++;}
            // Exercise the real open/refocus path without taking desktop focus.
            using(var host=new Panel())
            using(var other=new Panel())
            using(var history=new HistoryForm(movedStore,null))
            using(var pending=new HistoryRules(movedStore,true)){
                history.TopLevel=false;
                host.Controls.Add(other);host.Controls.Add(history);host.CreateControl();
                history.ShowFront();
                Check(history.Visible&&!history.TopMost&&host.Controls[0]==history,"history comes forward without pinning");
                other.BringToFront();
                Check(host.Controls[0]==other,"another window can cover history");
                history.ShowFront();
                Check(!history.TopMost&&host.Controls[0]==history,"reopen brings existing history forward once");
                other.BringToFront();
                var list=Field(history,"list");
                ((CheckBox)Field(pending,"inherit")).Checked=false;
                var pattern=(TextBox)Field(pending,"pattern");
                pattern.Text="课堂例题_{序号}";
                pending.Enabled=false;
                history.SuspendForCapture(true);
                string next=movedStore.AddInteractive(bytes,100,null,delegate{});
                pending.SetStore(movedStore);
                pending.Enabled=true;
                Check(pattern.Text=="课堂例题_{序号}" && pattern.Enabled,"capture keeps draft rule");
                history.RefreshStore(movedStore,true);
                history.SuspendForCapture(false);
                Check(history.Enabled&&!history.TopMost&&host.Controls[0]==other&&movedStore.GroupOf(next)=="函数"&&
                    ((System.Collections.IList)Field(list,"Items")).Count==4,"capture refresh with group settings open");
                history.Enabled=false;
                typeof(HistoryForm).GetField("rules",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(history,pending);
                history.SuspendForCapture(true);
                Check(!pending.Enabled&&!history.Enabled,"capture suspends group settings");
                history.SuspendForCapture(false);
                Check(pending.Enabled&&!history.Enabled&&!pending.TopMost&&!history.TopMost,
                    "restoring group settings does not pin either window or enable its owner");
            }
            return checks;
        }
    }
}
