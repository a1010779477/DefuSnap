using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace DefuSnap
{
    // Inject events directly. No system hotkey registrations or live input.
    internal static class TestHotGestures250
    {
        const BindingFlags Local=BindingFlags.Instance|BindingFlags.NonPublic;
        const Keys Left=Keys.Control|Keys.LButton,Right=Keys.Control|Keys.RButton;
        static readonly Keys DoubleA=HotGesture.Twice(Keys.A),DoubleCtrl=HotGesture.Twice(Keys.ControlKey);
        static int checks;
        static void Check(bool ok,string name){
            if(!ok)throw new InvalidOperationException("Gesture: "+name);
            checks++;
        }
        static Keys Tap(HotGesture.Taps taps,Keys key,int time,int hold=40){
            var mods=HotGesture.Modifier(HotGesture.Normalize(key));
            Check(taps.Step(key,true,mods,time,true)==Keys.None,"defer until release");
            return taps.Step(key,false,Keys.None,unchecked(time+hold),true);
        }
        static void Recognition(){
            var taps=new HotGesture.Taps();
            Check(Tap(taps,Keys.A,10)==Keys.None && Tap(taps,Keys.A,130)==DoubleA &&
                Tap(taps,Keys.A,220)==Keys.None,"one action per pair");
            Check(Tap(taps,Keys.A,610)==Keys.None,"slow pair");
            Check(Tap(taps,Keys.LControlKey,720)==Keys.None && Tap(taps,Keys.RControlKey,900)==DoubleCtrl,"Ctrl");
            Check(Tap(taps,Keys.A,1100,500)==Keys.None && Tap(taps,Keys.A,1610)==Keys.None,"long hold");
            taps.Step(Keys.A,true,0,1700,true);
            taps.Step(Keys.A,true,0,1730,true);
            Check(taps.Step(Keys.A,false,0,1750,true)==Keys.None && taps.Pending==0,"auto repeat");
            Tap(taps,Keys.A,1800);
            taps.Step(Keys.B,true,0,1870,false);
            Check(Tap(taps,Keys.A,1930)==0,"interrupted by other key");
            Tap(taps,Keys.ControlKey,2000);
            taps.Step(Keys.ControlKey,true,Keys.Control,2120,true);
            taps.Step(Keys.A,true,Keys.Control,2130,true);
            Check(taps.Step(Keys.ControlKey,false,0,2150,true)==0 && taps.Pending==0,"chord is not double Ctrl");
            Tap(taps,Keys.ControlKey,2200);taps.Reset();
            Check(Tap(taps,Keys.ControlKey,2300)==0,"mouse interruption");
            Check(Tap(taps,Keys.A,int.MaxValue-100)==0 && Tap(taps,Keys.A,int.MinValue+40)==DoubleA,"time wrap");
            var click=new HotGesture.Click();
            var point=new Point(-60,400);
            var drag=new Size(6,6);
            click.Press(Left,100,point,drag);
            Check(click.MoveOrRelease(1,100,point)==0 && click.MoveOrRelease(2,180,point)==Left &&
                click.MoveOrRelease(2,190,point)==0,"Ctrl+left release once");
            click.Press(Right,200,point,drag);
            Check(click.MoveOrRelease(8,300,point)==Right,"Ctrl+right release");
            click.Press(Right,330,point,drag);
            Check(click.MoveOrRelease(2,360,point)==0 && !click.Active,"wrong button");
            click.Press(Left,400,point,drag);
            click.MoveOrRelease(0,450,new Point(-72,404));
            Check(click.MoveOrRelease(2,500,point)==0,"drag away and back");
            click.Press(Left,650,point,drag);
            Check(click.MoveOrRelease(2,1200,point)==0,"long mouse hold");
        }
        static void Profiles(){
            var map=Shortcuts.Defaults();
            Check(Shortcuts.Validate(map,DoubleA,Left,Right,DoubleCtrl,Keys.Control|Keys.MButton)==null,"all global slots");
            Check(!Shortcuts.Valid(Keys.LButton) && !Shortcuts.Valid(HotGesture.DoubleFlag|Left) &&
                !Shortcuts.Valid(DoubleA|Keys.Control) && !Shortcuts.Valid(HotGesture.DoubleFlag),"invalid gestures");
            Check(Shortcuts.Valid(Keys.Control|Keys.Alt|Keys.Shift|Keys.F10),"three modifiers");
            Check(Shortcuts.Validate(map,DoubleA,DoubleA)!=null && Shortcuts.Validate(map,Left,Right,Left)!=null &&
                Shortcuts.Validate(map,HotGesture.Twice(Keys.F3),Keys.F3)!=null,"global conflicts");
            map["box"]=HotGesture.Twice(Keys.Enter);
            Check(Shortcuts.Validate(map,DoubleA)!=null,"retain editor confirmation");
            map["box"]=DoubleA;map["pinCopy"]=Right;
            Check(Shortcuts.Validate(map,DoubleCtrl,Left)==null && Shortcuts.Validate(map,DoubleA,Left)!=null &&
                Shortcuts.Validate(map,DoubleCtrl,Right)!=null,"local and global overlaps");
            var profile=Shortcuts.Encode(map,true);
            Shortcuts.Load(profile,false);
            Keys data=DoubleA;
            Check(Shortcuts.HasGestures && Shortcuts.EditorDouble && Shortcuts.BoundIn(false,data) &&
                !Shortcuts.Translate(ref data) && data==Keys.R && Shortcuts.Match(Right,"pinCopy"),"local dispatch");
            Shortcuts.Load(Shortcuts.Encode(map,false),false);
            Check(!Shortcuts.HasGestures && !Shortcuts.BoundIn(false,DoubleA) && !Shortcuts.Match(Right,"pinCopy") &&
                Shortcuts.Snapshot()["box"]==DoubleA,"master off");
            var access=new AccessKeys(DoubleCtrl,false,Right,true,DoubleA,true);
            Check(AccessKeys.Parse(access.Encode()).Encode()==access.Encode(),"access profile");
            var desktop=new DesktopPinOptions(Left);
            Check(DesktopPinOptions.Parse(("1|0|0|0|0||0|"+desktop.Encode()).Split('|')).Key==Left,"clipboard profile");
            Shortcuts.Load("box=81",true);
            Check(Shortcuts.Actual(Keys.R)==Keys.Q && !Shortcuts.HasGestures,"legacy profile");
            var os=new Dictionary<int,Keys>();
            var bindings=new GlobalHotkeys((id,key)=>{os.Add(id,key);return true;},id=>os.Remove(id));
            Keys failed;
            Check(bindings.Change(DoubleCtrl,Left,Right,DoubleA,Keys.F5,out failed) && os.Count==5,"activate");
            Check(!bindings.Change(Keys.F8,HotGesture.Twice(Keys.F8),out failed) &&
                os.Count==5 && bindings.Capture==DoubleCtrl,"reject ambiguous single and double, roll back");
            Check(bindings.Change(0,0,0,0,0,out failed) && os.Count==0,"release all");
        }
        static void LocalClicks(){
            var map=Shortcuts.Defaults();
            map["box"]=Left;map["pinCopy"]=Left;
            Shortcuts.Load(Shortcuts.Encode(map,true),false);
            var press=new MouseEventArgs(MouseButtons.Left,1,24,88,0);
            foreach(bool pin in new[]{false,true}){
                var click=new HotGesture.Click();
                int count=0;
                Action<MouseEventArgs> drag=delegate(MouseEventArgs e){
                    Check(e.Button==MouseButtons.Left && e.Clicks==1 && e.Location==press.Location,"original drag anchor");
                    count++;
                };
                Check(!click.LocalPress(pin,0,press,50) && !click.LocalPress(pin,Keys.Shift,press,50) &&
                    !click.LocalPress(pin,0,new MouseEventArgs(MouseButtons.Left,2,24,88,0),50),"ordinary input left alone");
                Check(click.LocalPress(pin,Keys.Control,press,100) && click.LocalMove(press.Location,drag) &&
                    click.MoveOrRelease(2,200,press.Location)==Left && count==0,"click dispatch on release");
                Check(click.LocalPress(pin,Keys.Control,press,300) && !click.LocalMove(new Point(330,440),drag) &&
                    !click.LocalMove(press.Location,drag) && count==1 && click.MoveOrRelease(2,400,press.Location)==0,
                    "Ctrl drag resumes once without triggering the click");
                click.LocalPress(pin,Keys.Control,press,500);click.Reset();
                Check(click.MoveOrRelease(2,560,press.Location)==0,"lost capture");
            }
        }
        static void Record(){
            Shortcuts.Load("",false);
            using(var form=new SettingsForm(Keys.Control|Keys.Alt|Keys.F8,false,10,0,null,
                delegate{return null;},delegate{},delegate{},delegate{},true,0)){
                var box=(Control)typeof(SettingsForm).GetField("key",Local).GetValue(form);
                var type=box.GetType();
                Action begin=()=>type.GetMethod("OnClick",Local).Invoke(box,new object[]{EventArgs.Empty});
                Action<Keys,bool,int> key=(k,down,time)=>type.GetMethod("KeyEvent",Local).Invoke(box,new object[]{k,down,time});
                Func<int,Keys,bool> mouse=(msg,mods)=>(bool)type.GetMethod("MouseEvent",Local).Invoke(box,new object[]{msg,mods});
                Func<Keys> value=()=>(Keys)type.GetField("Value").GetValue(box);
                begin();
                key(Keys.ControlKey|Keys.Control,true,10);key(Keys.ControlKey,false,30);
                key(Keys.ControlKey|Keys.Control,true,140);key(Keys.ControlKey,false,180);
                Check(!form.RecordingHotkey && value()==DoubleCtrl && box.Text=="双击 Ctrl","record Ctrl");
                begin();
                key(Keys.A,true,200);key(Keys.A,false,230);
                Check(form.RecordingHotkey,"allow a second letter");
                key(Keys.A,true,305);key(Keys.A,false,350);
                Check(value()==DoubleA && box.Text=="双击 A","record A");
                begin();
                Check(!mouse(0x201,0) && mouse(0x201,Keys.Control) && mouse(0x202,0) &&
                    value()==Left && box.Text=="Ctrl + 鼠标左键","record left");
                begin();
                Check(mouse(0x204,Keys.Control) && mouse(0x205,Keys.Control) && value()==Right &&
                    box.Text=="Ctrl + 鼠标右键","record right");
                begin();
                key(Keys.F7,true,400);key(Keys.F7,false,430);key(Keys.Escape,true,460);
                Check(!form.RecordingHotkey && value()==Right,"cancel");
                begin();
                key(Keys.F7,true,500);key(Keys.F7,false,540);
                type.GetMethod("SaveSingle",Local).Invoke(box,null);
                Check(value()==Keys.F7 && !form.RecordingHotkey,"single key retained");
                begin();
                form.RegisteredKey(Keys.F3,700);form.RegisteredKey(Keys.F3,800);
                Check(value()==HotGesture.Twice(Keys.F3) && !form.RecordingHotkey,"double a registered key");
            }
        }
        internal static int Run(){
            checks=0;
            string previous=Shortcuts.Encode(Shortcuts.Snapshot());
            bool edit=Shortcuts.DoubleClickEdit;
            try{Recognition();Profiles();LocalClicks();Record();return checks;}
            finally{Shortcuts.Load(previous,edit);}
        }
    }
}
