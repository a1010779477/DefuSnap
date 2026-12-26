using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DefuSnap
{
    internal static class TestPins210
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        static int checks;
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("Pin preferences: "+message);
            ++checks;
        }
        static T Field<T>(object host,string name){
            return (T)host.GetType().GetField(name,Local).GetValue(host);
        }
        static bool Dirty(SettingsForm form){
            return (bool)typeof(SettingsForm).GetProperty("Dirty",Local).GetValue(form,null);
        }
        [DllImport("user32.dll",EntryPoint="SendMessageW")]
        static extern IntPtr ReadRect(IntPtr h,int message,IntPtr arg,out Rectangle rect);
        static int Thumb(TrackBar slider,int value){
            slider.Value=value;
            Rectangle rect;
            ReadRect(slider.Handle,0x419,IntPtr.Zero,out rect); // TBM_GETTHUMBRECT, left coordinate only
            return rect.X;
        }
        static void Options(){
            const string old="1|0|19|1|0|pinEdit=113|1|114|0|73";
            var legacy=DesktopPinOptions.Parse(old.Split('|'));
            Check(legacy.Shadow && legacy.AddToHistory && !legacy.HideDuringCapture,"2.0 defaults");
            using(var dialog=new PinSettingsForm(null,2,56,119,false,false,false,false,legacy))
            using(var form=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,
                delegate{throw new Exception("parent save must not be invoked");},delegate{},delegate{},delegate{},false,0)){
                form.ConfigureMore(AppDomain.CurrentDomain.BaseDirectory,false,true,false,true,false,19,1,true,legacy);
                var rack=Field<CheckBox>(dialog,"rack");
                rack.Checked=true;
                Check(dialog.RackEnabled && dialog.PinToRack,"enable selects rack");
                typeof(PinSettingsForm).GetMethod("Target",Local).Invoke(dialog,new object[]{false});
                Check(dialog.RackEnabled && !dialog.PinToRack,"desktop can coexist with rack");
                rack.Checked=false;
                typeof(PinSettingsForm).GetMethod("Target",Local).Invoke(dialog,new object[]{true});
                Check(dialog.PinToRack && dialog.RackEnabled,"selecting rack also enables it");
                Field<CheckBox>(dialog,"history").Checked=false;
                Field<CheckBox>(dialog,"shadow").Checked=false;
                Field<CheckBox>(dialog,"hide").Checked=true;
                string merged=DesktopPinOptions.ApplyPinSettings(old,dialog);
                Check(merged=="0|1|19|1|0|pinEdit=113|1|114|0|73|0|0|1","independent commit preserves prior fields");
                var restored=DesktopPinOptions.Parse(merged.Split('|'));
                Check(!restored.Shadow && !restored.AddToHistory && restored.HideDuringCapture,"round trip");
                Check(DesktopPinOptions.ApplyPinSettings("1|0|0|0|0|",dialog).Split('|').Length==13,"upgrade partial legacy profile");
                form.ReflectPinSettings(dialog);
                Check(!Dirty(form) && form.Rack && form.PinToRack && !form.PinTopmost && !form.PinHints &&
                    form.PinOffset==56 && form.PinPercent==119 && form.PinStyle==2,"no second save required");
                Check(Field<CheckBox>(form,"pinToggle").Checked,"activates pinning");
                foreach(string name in new[]{"fade","pinFade"}){
                    var slider=Field<TrackBar>(form,name);
                    int previous=slider.Value,left=Thumb(slider,100),mid=Thumb(slider,50),right=Thumb(slider,0);
                    Check(left<mid && mid<right,"physical transparency direction "+name);
                    slider.Value=previous;
                }
                var fade=Field<TrackBar>(form,"pinFade");
                fade.Value=42;
                rack.Checked=false;
                form.ReflectPinSettings(dialog);
                Check(Dirty(form) && !form.Rack && !form.PinToRack && fade.Value==42,"other draft survives independent save");
                fade.Value=73;
                Check(!Dirty(form) && form.Extra.EndsWith("|114|0|73|0|0|1"),"discarding draft restores clean state");
            }
        }
        static void Display(){
            const int pad=7;
            using(var source=new Bitmap(62,41)){
                using(var g=Graphics.FromImage(source))g.Clear(Color.Orange);
                foreach(bool shadow in new[]{false,true})
                using(var image=PinWindow.Render(source,source.Size,pad,shadow)){
                    bool valid=true;
                    var inner=new Rectangle(pad,pad,source.Width,source.Height);
                    for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++){
                        var c=image.GetPixel(x,y);
                        if(inner.Contains(x,y))valid&=c.ToArgb()==Color.Orange.ToArgb();
                        else valid&=shadow ? c.A<=120 : c.A==0;
                    }
                    Check(valid && (image.GetPixel(pad-1,pad).A>0)==shadow,"no colored corners, shadow "+shadow);
                }
            }
        }
        static void Destination(){
            var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rack-"+Guid.NewGuid().ToString("N")+".png");
            try{
                using(var source=new Bitmap(70,54))source.Save(file,System.Drawing.Imaging.ImageFormat.Png);
                using(var shelf=new PinShelf()){
                    Check(!shelf.RevealRack(),"no rack to show");
                    shelf.Suspended=true; // no live desktop, keys, clipboard or real history
                    shelf.RackEnabled=true;
                    shelf.SetDefaults(true,true);
                    var area=new Rectangle(Screen.PrimaryScreen.WorkingArea.Location,new Size(70,54));
                    shelf.Add(new Bitmap(70,54),area);
                    var original=shelf.Pages[0];
                    Check(!shelf.Floating(original) && original.LastBounds==area,"capture lands on rack and remembers origin");
                    shelf.AddFiles(new[]{file});
                    Check(!shelf.Floating(shelf.Pages[0]),"history follows rack destination");
                    shelf.SetDefaults(false,false);
                    shelf.Add(new Bitmap(70,54),area);
                    var desktop=shelf.Pages[0];
                    var windows=Field<Dictionary<int,PinWindow>>(shelf,"windows");
                    Check(shelf.Floating(desktop) && windows[desktop.Id].ImageBounds==area && !desktop.OnTop,"desktop original location");
                    shelf.AddFiles(new[]{file});
                    Check(shelf.Floating(shelf.Pages[0]) && !shelf.Floating(original),"history follows desktop without moving older pins");
                    shelf.RackEnabled=false;
                    Check(!shelf.Pages.Contains(original) && !shelf.Floating(original) && windows[desktop.Id].ImageBounds==area,"disabling rack closes hanging images only");
                    Check(shelf.Pages.Count==2 && windows.Count==2 && File.Exists(file),"desktop pins and history source survive rack closure");
                    shelf.Capturing=true;
                    Check(!shelf.RevealRack() && !windows[desktop.Id].Visible,"no unexpected reveal during capture");
                }
            }finally{if(File.Exists(file))File.Delete(file);}
        }
        internal static int Run(){
            checks=0;Options();Display();Destination();
            return checks;
        }
    }
}
