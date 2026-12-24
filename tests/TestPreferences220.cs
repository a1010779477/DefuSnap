using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestPreferences220
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly string root=AppDomain.CurrentDomain.BaseDirectory;
        static int checks;
        internal static void Check(bool ok,string name){
            if(!ok)throw new InvalidOperationException("Preferences 2.2: "+name);
            checks++;
        }
        static object Field(object target,string name){
            return target.GetType().GetField(name,Local).GetValue(target);
        }
        static void Settings(){
            var keys=new AccessKeys();
            var capture=Keys.Control|Keys.Alt|Keys.F8;
            Check(keys.ActiveOcr==(Keys.Control|Keys.Alt|Keys.F11),"OCR default");
            var legacy=keys.Encode().Split('|');
            Check(AccessKeys.Parse(String.Join("|",legacy,0,4)).ActiveOcr==keys.ActiveOcr,"migrate shortcuts");
            var oldMap=Shortcuts.Defaults();
            string oldHistory=(int)keys.Ocr+"|1|"+(int)keys.Rack+"|1";
            var upgraded=AccessKeys.Load(oldHistory,capture,Keys.F3,oldMap);
            Check(upgraded.ActiveHistory==keys.Ocr && upgraded.ActiveOcr==Keys.None &&
                Shortcuts.Validate(oldMap,capture,Keys.F3,upgraded.ActiveHistory,upgraded.ActiveRack,upgraded.ActiveOcr)==null,
                "legacy history shortcut takes precedence over new default");
            Check(!AccessKeys.Load("",keys.Ocr,Keys.F3,oldMap).UseOcr &&
                !AccessKeys.Load("",capture,keys.Ocr,oldMap).UseOcr,"preserve old capture and pin keys");
            oldMap["clearAll"]=keys.Ocr;
            Check(!AccessKeys.Load("",capture,Keys.F3,oldMap).UseOcr,"preserve old editor binding");
            Check(AccessKeys.Load(keys.Encode(),capture,Keys.F3,oldMap).Encode()==keys.Encode(),"retain explicit OCR choices");
            var off=AccessKeys.Parse(new AccessKeys(ocr:Keys.F6,useOcr:false).Encode());
            Check(off.Ocr==Keys.F6 && off.ActiveOcr==Keys.None,"OCR switch keeps binding");
            foreach(Keys bad in new[]{Keys.F3,Keys.O,Keys.F2,capture,keys.History,keys.Rack})
                Check(Shortcuts.Validate(Shortcuts.Defaults(),capture,Keys.F3,keys.History,keys.Rack,bad)!=null,"reject "+bad);
            var os=new Dictionary<int,Keys>();
            var b=new GlobalHotkeys(delegate(int id,Keys key){
                if(key==Keys.F6)return false;
                os.Add(id,key);return true;
            },id=>os.Remove(id));
            Keys failed;
            Check(b.Change(capture,Keys.F3,keys.History,keys.Rack,keys.ActiveOcr,out failed) && os.Count==5,"five bindings");
            Check(!b.Change(capture,Keys.F3,keys.History,keys.Rack,Keys.F6,out failed) &&
                  failed==Keys.F6 && b.Ocr==keys.Ocr && os.Count==5,"busy OCR key rolls back");
            Check(b.Change(capture,Keys.None,out failed) && b.Ocr==keys.Ocr && os.Count==4,"pin changes keep OCR");
            Check(SnapContext.ReadCaptureGuides(new string[0]) && SnapContext.ReadCaptureGuides(new string[16]),"fresh and legacy settings enable guides");
            var prefs=new string[17];prefs[16]="0";
            Check(!SnapContext.ReadCaptureGuides(prefs),"restore explicitly disabled guides");
            prefs[16]="1";
            Check(SnapContext.ReadCaptureGuides(prefs),"restore enabled guides");
            foreach(bool pin in new[]{true,false})foreach(bool includePins in new[]{true,false}){
                Check(!SnapContext.ShouldSaveHistory(0,pin,includePins),"zero suppresses history (including pin overrides)");
                Check(SnapContext.ShouldSaveHistory(1,pin,includePins)==(!pin || includePins),"positive limit honours pin setting");
            }
            int writes=0;bool allow=true;
            using(var form=new SettingsForm(capture,false,10,0,null,delegate{
                writes++;return allow?null:"写入失败";
            },delegate{},delegate{},delegate{},true,0)){
                form.ConfigureMore(root,false,false,false);
                form.ConfigureAccess(keys);Check(form.Guides,"guides switch starts on");form.ConfigureDisplay(false,false);
                typeof(SettingsForm).GetMethod("OnShown",Local).Invoke(form,new object[]{EventArgs.Empty});
                Check(writes==0,"no writes during loading");
                ((CheckBox)Field(form,"guideToggle")).Checked=true;
                ((CheckBox)Field(form,"nightToggle")).Checked=true;
                Check(writes==2 && form.Guides && form.Night,"toggles immediately saved");
                ((CheckBox)Field(form,"ocrToggle")).Checked=false;
                Check(writes==3 && form.Access.ActiveOcr==Keys.None,"disable OCR");
                ((CheckBox)Field(form,"ocrToggle")).Checked=true;
                var box=Field(form,"ocrBox");
                box.GetType().GetField("Recording").SetValue(box,true);
                form.RecordCurrentHotkey(Keys.F5);
                Check(writes==5 && form.Access.ActiveOcr==Keys.F5,"record and commit OCR hotkey");
                box.GetType().GetField("Recording").SetValue(box,true);form.RecordCurrentHotkey(Keys.F3);
                Check(writes==5 && form.Access.ActiveOcr==Keys.F5,"conflict rolls back");
                allow=false;
                ((CheckBox)Field(form,"guideToggle")).Checked=false;
                Check(writes==6 && form.Guides && form.Night,"restore committed options on write failure");
                allow=true;
                ((TextBox)Field(form,"number")).Text="22";
                Check(writes==6,"edits coalesced");
                typeof(SettingsForm).GetMethod("ApplyPending",Local).Invoke(form,null);
                Check(writes==7,"flush last edit");
                var number=(TextBox)Field(form,"number");
                var flush=typeof(SettingsForm).GetMethod("ApplyPending",Local);
                var step=typeof(SettingsForm).GetMethod("Step",Local);
                number.Text="";flush.Invoke(form,null);
                Check(writes==7 && number.Text=="22","blank cannot silently switch off history");
                number.Text="0";
                Check(writes==8 && (int)Field(form,"savedLimit")==0,"zero disables immediately");
                step.Invoke(form,new object[]{-1});
                Check(writes==8 && number.Text=="0","spinner lower bound");
                step.Invoke(form,new object[]{1});
                Check(writes==9 && number.Text=="1","resume from zero");
                step.Invoke(form,new object[]{-1});
                Check(writes==10 && number.Text=="0","spinner can disable history");
                number.Text="1000";flush.Invoke(form,null);
                step.Invoke(form,new object[]{1});
                Check(writes==11 && number.Text=="1000","maximum accepted and spinner capped");
                number.Text="1001";flush.Invoke(form,null);
                Check(writes==11 && number.Text=="1000","overflow rejected");
                allow=false;number.Text="0";
                Check(writes==12 && number.Text=="1000","failed disable restores old limit");
            }
            string file=Path.Combine(root,"tray220.ini");
            var layout=new ToolbarLayout(true);
            layout.Move(2,0);layout.Toggle(1);
            Check(layout.Save(file),"persist tray");
            var saved=ToolbarLayout.Load(file,true);
            Check(saved.Count==10 && saved.KeyAt(0)=="只识别文字" && !saved.IsVisible(1),"tray order and visibility");
            using(var dialog=new ToolbarDialog(saved,delegate(ToolbarLayout next){return next.Save(file);})){
                var tiles=(Array)Field(dialog,"tiles");
                var item=tiles.GetValue(0);
                item.GetType().GetMethod("OnClick",Local).Invoke(item,new object[]{EventArgs.Empty});
                Check(!ToolbarLayout.Load(file,true).IsVisible(0),"tray change saved before dialog closes");
            }
            var history=new HistoryStore(Path.Combine(root,"rules220"));
            history.Configure("例题","",false,false,false);
            using(var rules=new HistoryRules(history,false,"例题")){
                ((CheckBox)Field(rules,"inherit")).Checked=false;
                ((TextBox)Field(rules,"pattern")).Text="讲义_{序号}";
                ((CheckBox)Field(rules,"activate")).Checked=true;
                ((CheckBox)Field(rules,"automatic")).Checked=true;
                var reopened=new HistoryStore(history.Folder);
                Check(reopened.Active=="例题" && reopened.AutoTrim && reopened.RuleFor("例题")=="讲义_{序号}","history preferences applied");
                ((TextBox)Field(rules,"pattern")).Text="";
                Check(history.RuleFor("例题")=="讲义_{序号}","incomplete rule preserves saved value");
            }
            using(var picker=new DelayPicker(3,false,"F8")){
                int updates=0;picker.Changed+=delegate{updates++;};
                var field=(TextBox)Field(picker,"custom");
                field.Text="";field.Text="123";
                ((CheckBox)Field(picker,"useKey")).Checked=true;
                Check(updates==2 && picker.UseKey && picker.Seconds==123,"save valid delay preferences");
            }
        }
        static void Logs(){
            var dir=Path.Combine(root,"log220");
            AppLog.Start(dir);
            try{
                for(int i=1;i<=12;i++)AppLog.Write("用例-"+i.ToString("00"));
                AppLog.End();
                AppLog.Start(dir);
                AppLog.Write("用例-13");
                AppLog.Crash("示例异常",new InvalidOperationException());
                AppLog.Start(dir);
                AppLog.Write("用例-14");
                string records=AppLog.GetReport().Combined();
                Check(Regex.Matches(records,"用例-").Count==10 && !records.Contains("用例-04") &&
                      records.Contains("用例-05") && records.Contains("用例-14"),"global ten-operation budget");
                string folder=Path.Combine(dir,"Logs");
                var keep=Path.Combine(folder,"Run-user.txt");
                File.WriteAllText(keep,"外部文件");
                AppLog.Runtime("计划写入");
                Check(AppLog.Clear() && AppLog.GetReport().Combined()=="" && File.Exists(keep),"clear controlled records");
                AppLog.Write("清理后");
                records=AppLog.GetReport().Combined();
                Check(!records.Contains("用例-") && !records.Contains("计划写入") && records.Contains("清理后"),"no queued resurrection");
                AppLog.End();
            }finally{AppLog.End();}

            // Simulate termination between QUERYENDSESSION and ENDSESSION, and cancellation.
            foreach(bool cancel in new[]{false,true}){
                var location=Path.Combine(root,cancel?"cancel220":"shutdown220");
                var before=new LogStorage(location);
                before.Open();before.Write("[运行中]",false);before.SessionEnding(true);
                if(cancel)before.SessionEnding(false);
                before.Close(false);
                var after=new LogStorage(location);
                after.Open();
                try{
                    Check(!after.Failed && after.Interrupted==cancel,"shutdown vs cancelled shutdown");
                    int count;string report=after.Read(cancel,out count);
                    Check(count==1 && report.Contains(cancel?"未正常退出":"正常退出"),"recovered marker");
                }finally{after.Close(true);}
            }
            AppLog.Start(Path.Combine(root,"session220"));
            using(var window=new Program.SessionWindow()){
                var send=typeof(Program.SessionWindow).GetMethod("WndProc",Local);
                send.Invoke(window,new object[]{Message.Create(window.Handle,0x11,IntPtr.Zero,IntPtr.Zero)});
                send.Invoke(window,new object[]{Message.Create(window.Handle,0x16,new IntPtr(1),IntPtr.Zero)});
                Check(AppLog.GetReport().Runs.Contains("[正常退出]"),"tray-only shutdown message");
            }
            AppLog.End();
        }
        internal static int Run(){
            checks=0;
            Settings();EditorForm.TestCaptureGuides();Logs();
            Console.WriteLine("PASS 2.2 preferences, crosshair, shortcuts, tray, session and logs: "+checks);
            return checks;
        }
    }

    internal sealed partial class EditorForm
    {
        internal static void TestCaptureGuides(){
            using(var form=new EditorForm(new Bitmap(800,500)))
            using(var view=new Bitmap(800,500))
            using(var g=Graphics.FromImage(view))
            using(var args=new PaintEventArgs(g,form.whole)){
                using(var pixels=Graphics.FromImage(form.source))pixels.Clear(Color.White);
                form.area=new Rectangle(-420,-120,800,500);
                form.selection=Rectangle.Empty;
                form.SyncCapturePointer(new Point(-37,108));
                form.DrawEditor(args);
                TestPreferences220.Check(form.CaptureGuides && form.mouse==new Point(383,228) &&
                    view.GetPixel(0,228).B>220 && view.GetPixel(799,228).B>220 &&
                    view.GetPixel(383,0).B>220 && view.GetPixel(383,499).B>220,"crosshair on first frame across virtual desktop");
                form.OnMouseMove(new MouseEventArgs(MouseButtons.None,0,520,195,0));
                form.DrawEditor(args);
                TestPreferences220.Check(view.GetPixel(0,195).B>220 && view.GetPixel(520,0).B>220 &&
                    view.GetPixel(0,228).B<200 && view.GetPixel(383,0).B<200,"hover moves both lines without trails");
                form.CaptureGuides=false;form.DrawEditor(args);
                TestPreferences220.Check(view.GetPixel(0,195).B<200 && view.GetPixel(520,0).B<200,"disabled before press");
                form.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,520,195,0));
                form.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,695,325,0));
                g.Clear(Color.Transparent);form.PaintCaptureGuides(g);
                TestPreferences220.Check(form.drag==Drag.New && view.GetPixel(0,325).A==0,"disabled during drag");
                form.CaptureGuides=true;form.PaintCaptureGuides(g);
                TestPreferences220.Check(view.GetPixel(0,325).A>0 && view.GetPixel(695,0).A>0,"guides during drag");
                form.CancelDrag();g.Clear(Color.Transparent);form.PaintCaptureGuides(g);
                TestPreferences220.Check(form.selection==Rectangle.Empty && view.GetPixel(0,325).A>0,"cancel first drag returns to crosshair");
                form.OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,520,195,0));
                form.OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,695,325,0));
                g.Clear(Color.Transparent);form.PaintCaptureGuides(g);
                TestPreferences220.Check(form.selection!=Rectangle.Empty && view.GetPixel(0,325).A==0,"hide on release");
                form.mouse=new Point(540,220);
                foreach(var kind in new[]{Drag.Move,Drag.Resize,Drag.Vertex,Drag.Trace,Drag.Radius}){
                    form.drag=kind;g.Clear(Color.Transparent);form.PaintCaptureGuides(g);
                    TestPreferences220.Check(view.GetPixel(0,220).A>0 && view.GetPixel(540,0).A>0,"adjust "+kind);
                }
                using(var image=form.FlattenSelection())
                    TestPreferences220.Check(image.GetPixel(20,25).ToArgb()==Color.White.ToArgb() &&
                        form.source.GetPixel(540,220).ToArgb()==Color.White.ToArgb(),"guide never exported");
                form.drag=Drag.Mark;g.Clear(Color.Transparent);form.PaintCaptureGuides(g);
                TestPreferences220.Check(view.GetPixel(540,220).A==0,"no guides when annotating");
                using(var longEdit=new EditorForm(new Bitmap(800,500),true)){
                    longEdit.mouse=form.mouse;longEdit.drag=Drag.Crop;longEdit.PaintCaptureGuides(g);
                    TestPreferences220.Check(view.GetPixel(540,220).A==0,"no guides in image editor");
                }
            }
        }
    }
}
