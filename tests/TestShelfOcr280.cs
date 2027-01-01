using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    // Exercise the application's rack commands and real options writer without
    // registering shortcuts, showing a tray icon, or reading a user's profile.
    internal sealed partial class SnapContext
    {
        internal SnapContext(string profile,out PinShelf shelf){
            optionsFile=profile;
            store=new HistoryStore(Path.GetDirectoryName(profile));
            ball=new QuickBall(BallCommand,SaveButtons,new[]{"snap","delay","history"});
            shelf=pins;
            string[] data=File.Exists(profile)?File.ReadAllLines(profile):new string[0];
            pinsEnabled=data.Length==0 || data[3]=="1";
            pins.RackEnabled=data.Length==0 || data[8]=="1";
            committedExtra=data.Length==0?"1|1|0|0|0||0":data[12];
            pins.SetDefaults(true,committedExtra.Split('|')[1]=="1");
            pins.LinkDrag=ReadRackLink(data);
            pins.ShowHints=data.Length==0 || data[7]=="1";
            StartRack(ReadRackHold(data));
        }
    }

    internal static class TestShelfOcr280
    {
        const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("Shelf/OCR: "+message);
            checks++;
        }
        static T Field<T>(object host,string name){
            return (T)host.GetType().GetField(name,Hidden).GetValue(host);
        }
        static void Click(OcrForm form,string name){
            var button=Field<SnapButton>(form,name);
            Check(button.Enabled,"button enabled "+name);
            typeof(Button).GetMethod("OnClick",Hidden).Invoke(button,new object[]{EventArgs.Empty});
        }
        static void Rack(){
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rack-"+Guid.NewGuid().ToString("N")+".ini");
            Check(!SnapContext.ReadRackHold(new string[23]),"older profiles default to auto-hide");
            PinShelf shelf;
            using(new SnapContext(file,out shelf)){
                Check(shelf.Active && !shelf.RackHeld && shelf.Pages.Count==0 && shelf.RevealRack(),"empty rack accessible");
                var strip=Field<PinStrip>(shelf,"strip");
                strip.ToggleHold();
                Check(shelf.RackHeld && SnapContext.ReadRackHold(File.ReadAllLines(file)),"hold saved immediately");
                shelf.RequestDragLink();
                shelf.RequestHideHints();
                var data=File.ReadAllLines(file);
                Check(data[7]=="0" && data[8]=="1" && SnapContext.ReadRackLink(data) && SnapContext.ReadRackHold(data),
                    "other controls preserve hold");
                shelf.Add(new Bitmap(20,12));
                Check(!shelf.Floating(shelf.Pages[0]),"new pin goes to rack");
            }
            using(new SnapContext(file,out shelf)){
                var strip=Field<PinStrip>(shelf,"strip");
                Check(shelf.RackHeld && shelf.ToRack && shelf.LinkDrag && !shelf.ShowHints && shelf.Pages.Count==0 &&
                    strip.Width>100 && !strip.Visible,"restart renders empty held rack offscreen without persisting photos");
                shelf.Suspended=true;
                Check(!shelf.RevealRack() && shelf.RackHeld,"suspension does not clear hold");
                shelf.Suspended=false;
                shelf.Add(new Bitmap(12,14));
                shelf.Remove(shelf.Pages[0]);
                Check(shelf.RackHeld && shelf.RevealRack(),"last pin closed without disabling rack");
                strip.Dismiss();
                var data=File.ReadAllLines(file);
                Check(!shelf.RackHeld && !SnapContext.ReadRackHold(data) && SnapContext.ReadRackLink(data),
                    "explicit dismissal saved independently of drag mode");
            }
            using(new SnapContext(file,out shelf)){
                Check(!shelf.RackHeld && shelf.RevealRack(),"dismissed rack stays collapsed but accessible");
                shelf.RackEnabled=false;
                shelf.RequestDragLink();
                Check(!shelf.Active && !shelf.RevealRack() && !shelf.RackHeld,"disabled rack stays off");
            }
            using(var isolated=new PinShelf()){
                isolated.RackEnabled=true;
                Check(!isolated.Active && !isolated.RevealRack(),"independent pin sessions still require pages");
                isolated.EnableEmptyRack(false,true);
                Check(!isolated.RackHeld && !isolated.Active,"global pin disable wins over stale hold");
                isolated.EnableEmptyRack(true);
                isolated.HoldRequested+=delegate{return false;};
                Field<PinStrip>(isolated,"strip").ToggleHold();
                Check(!isolated.RackHeld,"failed save leaves hold unchanged");
            }
        }
        static void Ocr(){
            const string sample="甲乙丙丁";
            foreach(string name in new[]{"copyPicked","copyAll"})
            foreach(bool editing in new[]{false,true}){
                string written=null;
                using(var image=new Bitmap(160,90))
                using(var form=new OcrForm(image,true,text=>written=text)){
                    var grid=Field<OcrGrid>(form,"grid");
                    grid.SetText(sample);
                    if(editing){
                        typeof(OcrForm).GetMethod("Edit",Hidden).Invoke(form,new object[]{-1});
                        var editor=Field<TextBox>(form,"editor");
                        editor.Select(1,2);
                        typeof(OcrForm).GetMethod("UpdateButtons",Hidden).Invoke(form,null);
                    }else grid.SelectFromImage(1,2);
                    Check(Field<SnapButton>(form,"copyAll").Text=="一键复制","selection label");
                    Click(form,name);
                    Check(written=="乙丙" && form.DialogResult==DialogResult.OK,"selected text finishes capture "+name);
                }
            }
            bool fail=true;
            string copied=null;
            using(var image=new Bitmap(160,90))
            using(var form=new OcrForm(image,true,delegate(string text){
                if(fail)throw new InvalidOperationException("mock clipboard busy");
                copied=text;
            })){
                var grid=Field<OcrGrid>(form,"grid");
                grid.SetText(sample);grid.SelectFromImage(0,1);
                Click(form,"copyPicked");
                Check(copied==null && form.DialogResult==DialogResult.None && grid.Model.SelectedText()=="甲乙",
                    "failure keeps selection and dialog");
                fail=false;
                Field<ContextMenuStrip>(form,"copyMenu").Items[0].PerformClick();
                Check(copied=="甲乙" && form.DialogResult==DialogResult.None,"context copy stays open");
                Click(form,"clear");
                Check(Field<SnapButton>(form,"copyAll").Text=="一键复制全部" && !Field<SnapButton>(form,"copyPicked").Enabled,
                    "clear restores all-text option");
                Click(form,"copyAll");
                Check(copied==sample && form.DialogResult==DialogResult.OK,"all text copied when no selection");
            }
            using(var image=new Bitmap(160,90))
            using(var form=new OcrForm(image,false,text=>copied=text)){
                var grid=Field<OcrGrid>(form,"grid");
                grid.SetText(sample);grid.SelectFromImage(0,1);
                Click(form,"copyPicked");
                Check(copied=="甲乙" && form.DialogResult==DialogResult.None,"history selection stays open");
                Click(form,"copyAll");
                Check(copied==sample && form.DialogResult==DialogResult.None,"history all-text remains unchanged");
            }
            foreach(bool panoramic in new[]{false,true})
            using(var editor=new EditorForm(new Bitmap(840,600),new Rectangle(0,0,840,600),panoramic)){
                var type=typeof(EditorForm);
                var end=type.GetMethod("EndRecognition",Hidden);
                bool published=false;
                editor.Confirmed+=delegate(Bitmap result){published=true;result.Dispose();};
                Check((bool)type.GetProperty("CaptureOcr",Hidden).GetValue(editor,null)==!panoramic,"image imports excluded");
                if(panoramic)editor.LongCaptureRegion=new Rectangle(10,10,360,240);
                end.Invoke(editor,new object[]{DialogResult.Cancel});
                Check(!editor.IsDisposed && !published,"cancel returns to capture");
                end.Invoke(editor,new object[]{DialogResult.OK});
                Check(editor.IsDisposed && Field<bool>(editor,"consumed") && !published,"close capture without publishing pixels");
            }
        }
        internal static int Run(){
            checks=0;
            bool old=PinGlass.TestOffscreen;
            try{PinGlass.TestOffscreen=true;Rack();Ocr();}
            finally{PinGlass.TestOffscreen=old;}
            return checks;
        }
    }
}
