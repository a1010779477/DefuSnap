using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace DefuSnap {
    internal sealed partial class SettingsForm {
        internal bool Rack {get;private set;}
        internal string Folder {get;private set;}
        internal bool AutoText {get;private set;}
        internal bool AutoDetect {get{return detectToggle==null || detectToggle.Checked;}}
        internal bool PinTopmost=true, PinToRack;
        DesktopPinOptions pinOptions=new DesktopPinOptions();
        internal bool StackPins {get{return stackToggle!=null && stackToggle.Checked;}}
        internal bool BallEnabled {get{return ballToggle!=null && ballToggle.Checked;}}
        internal int BallTransparency {get{return fade.Value;}}
        internal event Action LogsRequested,ResetBallRequested;
        internal event Action<int> TransparencyPreview,PinTransparencyPreview;
        internal Keys ActiveClipboardKey{get{return pinToggle.Checked && clipboardToggle.Checked?clipboardBox.Value:Keys.None;}}
        internal static string DefaultFolder{get{return HistoryStore.DefaultFolder;}}
        bool savedBall,savedRack,savedText,savedDetect=true,editDouble;
        int hdr;
        string savedFolder,savedExtra;
        SnapButton textManual,textAuto,closePin,editPin,resetShortcuts;
        readonly SnapButton[] hdrChoices=new SnapButton[3];
        Toggle ballToggle,stackToggle,clipboardToggle,detectToggle,shortcutsToggle;
        internal bool ShortcutsEnabled {get{return shortcutsToggle==null || shortcutsToggle.Checked;}}
        KeyBox clipboardBox;
        TextBox path;
        TrackBar fade,pinFade;
        readonly Dictionary<string,KeyBox> boxes=new Dictionary<string,KeyBox>();
        KeyBox RecordingBox{
            get{
                if(key!=null&&key.Recording)return key;
                if(clipboardBox!=null && clipboardBox.Recording)return clipboardBox;
                if(historyBox!=null && historyBox.Recording)return historyBox;
                if(rackBox!=null && rackBox.Recording)return rackBox;
                if(ocrBox!=null && ocrBox.Recording)return ocrBox;
                foreach(var b in boxes.Values)if(b.Recording)return b;
                return null;
            }
        }
        internal Dictionary<string,Keys> Bindings{
            get{var map=Shortcuts.Defaults();foreach(var entry in boxes)map[entry.Key]=entry.Value.Value;return map;}
        }
        internal string Extra{
            get{
                var desktop=new DesktopPinOptions(clipboardBox.Value,clipboardToggle.Checked,pinFade.Value,
                    pinOptions.Shadow,pinOptions.AddToHistory,pinOptions.HideDuringCapture,pinOptions.Border);
                return (PinTopmost?"1":"0")+"|"+(PinToRack?"1":"0")+"|"+BallTransparency+"|"+hdr+"|"+
                    (editDouble?"1":"0")+"|"+Shortcuts.Encode(Bindings,ShortcutsEnabled)+"|"+(StackPins?"1":"0")+"|"+desktop.Encode();
            }
        }
        bool MoreDirty {get{return savedBall!=BallEnabled || savedRack!=Rack || savedText!=AutoText || savedDetect!=AutoDetect ||
            !string.Equals(savedFolder,Folder,StringComparison.OrdinalIgnoreCase) || (savedExtra!=null && savedExtra!=Extra);}}
        void SaveMoreState(){savedBall=BallEnabled;savedRack=Rack;savedText=AutoText;savedDetect=AutoDetect;savedFolder=Folder;savedExtra=Extra;}
        internal void ConfigureMore(string location,bool copy,bool ball,bool rack,bool top=true,bool toRack=false,int alpha=0,int mode=0,bool stack=false,DesktopPinOptions desktop=null,bool autoDetect=true){
            if(desktop==null)desktop=new DesktopPinOptions();
            pinOptions=desktop;
            clipboardBox.Stop(desktop.Key);clipboardToggle.Checked=desktop.Enabled;pinFade.Value=desktop.Transparency;
            Folder=location;path.Text=location;path.Select(0,0);
            Rack=rack;PinTopmost=top;PinToRack=toRack;ballToggle.Checked=ball;stackToggle.Checked=stack;
            fade.Value=Math.Max(0,Math.Min(100,alpha));
            detectToggle.Checked=autoDetect;
            SelectOCR(copy);SelectHDR(mode);DoubleAction(Shortcuts.DoubleClickEdit);
            SaveMoreState();UpdateState();
        }
        void SelectOCR(bool copy){AutoText=copy;textManual.Highlight(!copy);textAuto.Highlight(copy);Changed();}
        void SelectHDR(int mode){hdr=Math.Max(0,Math.Min(2,mode));for(int i=0;i<3;i++)hdrChoices[i].Highlight(hdr==i);Changed();}
        void DoubleAction(bool edit){editDouble=edit;editPin.Highlight(edit);closePin.Highlight(!edit);Changed();}
        void CreateMore(Panel storage){
            var screen=pages[1];
            Caption(screen,"截图与识别",2,3,276,36,u.Title,SnapUi.Ink);
            const string hoverTitle="悬停蓝点显示识码结果";
            Caption(screen,hoverTitle,287,3,229,36,u.Mid,SnapUi.Ink).TextAlign=ContentAlignment.MiddleRight;
            hoverCodeToggle=Switch(screen,9,hoverTitle,false);
            hoverCodeToggle.AccessibleDescription="关闭时点蓝点查看内容。开启后移到蓝点即可查看，点复制文本才会写入剪贴板。";
            Card(screen,44,354,106,168,230,292);
            const string detection="自动识别窗口和控件";
            const string description="开启后，指向窗口或控件，单击选中。关闭后只能手动拖选。";
            Row(screen,48,detection,description,528);
            detectToggle=Switch(screen,63,detection,true);
            detectToggle.AccessibleDescription=description;
            const string quickNote="仅对截图快捷键生效。选好区域后直接复制，无需点对勾。";
            Row(screen,110,"快速截图",quickNote,528);
            quickToggle=Switch(screen,125,"快速截图",false);
            quickToggle.AccessibleDescription=quickNote;
            Row(screen,172,"文字识别","用识字快捷键或悬浮球时不存图",354);
            textManual=u.Button(screen,"逐字选择","","record",u.R(354,181,107,37),delegate{SelectOCR(false);});
            textAuto=u.Button(screen,"直接复制","","normal",u.R(470,181,105,37),delegate{SelectOCR(true);});
            Row(screen,234,"HDR 防过曝","按显示器单独处理",273);
            string[] modes={"智能适配","强制开启","关闭"};
            for(int i=0;i<3;i++){int j=i;hdrChoices[i]=u.Button(screen,modes[i],"","normal",u.R(273+103*i,244,97,37),delegate{SelectHDR(j);});}
            Row(screen,296,"截图辅助线","进入截图时，横线和竖线立即跟随鼠标",528);
            guideToggle=Switch(screen,311,"截图辅助线",true);
            Note(screen,"辅助线默认开启，选定后隐藏，不会出现在复制或保存的图片中。",359);
            Caption(screen,"按住左键拖动框选。少框了一块，单击选区外的目标位置即可扩展。",9,390,569,27,u.Mid,SnapUi.Muted);
            var pin=pages[3];
            Row(pin,196,"重叠钉图","首次拖放记住右上角。以后可右键钉图重设位置");
            stackToggle=Switch(pin,211,"重叠钉图，按图片右上角对齐",false);
            pinFade=TransparencySlider(pin,"贴图透明度",265,delegate(int value){
                if(PinTransparencyPreview!=null)PinTransparencyPreview(value);
            });
            u.Button(pin,"恢复可见","","normal",u.R(471,265,105,35),delegate{pinFade.Value=0;});
            Caption(pin,"悬浮球",14,315,94,26,u.Strong,SnapUi.Ink);
            Caption(pin,"悬停恢复可见，点「…」更换快捷操作",116,315,395,26,u.Small,SnapUi.Muted);
            ballToggle=Switch(pin,315,"启用悬浮球",false);
            fade=TransparencySlider(pin,"悬浮球透明度",348,delegate(int value){
                if(TransparencyPreview!=null)TransparencyPreview(value);
            });
            u.Button(pin,"重置位置","","normal",u.R(471,348,105,35),delegate{if(ResetBallRequested!=null)ResetBallRequested();});
            Note(pin,"向左变浅，最左 100% 完全透明。向右变深，最右 0% 完全可见。原图不变。",395);
            Folder=savedFolder=DefaultFolder;
            Caption(storage,"历史截图保存路径",14,134,228,31,u.Strong,SnapUi.Ink);
            path=new TextBox{ReadOnly=true,Font=u.Mid,BackColor=SnapUi.Background,ForeColor=SnapUi.Ink,AccessibleName="历史截图保存路径",Text=Folder,Bounds=u.R(9,177,565,33)};
            storage.Controls.Add(path);
            u.FrameInput(path,u.R(12,173,562,32));
            u.Button(storage,"更改路径","folder","normal",u.R(470,131,105,35),PickFolder);
            u.Button(storage,"恢复默认","","flat",u.R(359,131,100,35),delegate{ChooseFolder(DefaultFolder);});
            Caption(storage,"选好路径后即迁移历史、分组和标注，同名图片会自动编号。",14,211,554,26,u.Small,SnapUi.Muted);
            CreateKeys();
            SaveMoreState();
        }
        TrackBar TransparencySlider(Panel host,string title,int y,Action<int> preview){
            Caption(host,title,14,y,112,32,u.Strong,SnapUi.Ink);
            var amount=Caption(host,"0%",132,y,53,32,u.Mid,SnapUi.Dark);
            amount.TextAlign=ContentAlignment.MiddleRight;
            var slider=new TransparencyTrack(u){AutoSize=false,Bounds=u.R(191,y,273,35),Minimum=0,Maximum=100,
                SmallChange=1,LargeChange=10,TickFrequency=10,AccessibleName=title};
            host.Controls.Add(slider);
            slider.ValueChanged+=delegate{amount.Text=slider.Value+"%";preview(slider.Value);QueueSave(180);};
            slider.MouseUp+=delegate{ApplyPending();};
            return slider;
        }
        // Reverse the native thumb, preserving the stored transparency and
        // accessibility value. Read its physical position for custom painting.
        internal sealed class TransparencyTrack : TrackBar
        {
            const int GetThumbRect=0x419,GetChannelRect=0x41a;
            [StructLayout(LayoutKind.Sequential)]
            struct TrackRect { public int Left,Top,Right,Bottom; }
            [DllImport("user32.dll",EntryPoint="SendMessageW")]
            static extern IntPtr ReadRect(IntPtr window,int message,IntPtr arg,out TrackRect result);
            readonly SnapUi ui;
            readonly SnapHover hover;
            internal TransparencyTrack(SnapUi u){
                ui=u;hover=new SnapHover(this);
                RightToLeft=RightToLeft.Yes;
                BackColor=SnapUi.Surface;Cursor=Cursors.Hand;TickStyle=TickStyle.None;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            }
            protected override void OnValueChanged(EventArgs e){base.OnValueChanged(e);Invalidate();}
            protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
            protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
            protected override void OnPaint(PaintEventArgs e){
                TrackRect thumb,channel;
                ReadRect(Handle,GetThumbRect,IntPtr.Zero,out thumb);
                ReadRect(Handle,GetChannelRect,IntPtr.Zero,out channel);
                int x=(thumb.Left+thumb.Right)/2,y=Height/2;
                int pad=channel.Left+(thumb.Right-thumb.Left)/2;
                ui.DrawSlider(e.Graphics,Width,y,x,pad,hover.Value,Focused&&ShowFocusCues);
            }
        }
        void RefreshShortcutState(){
            // Change editability only. Keep all individual switches and key values intact.
            bool enabled=ShortcutsEnabled;
            key.Enabled=resetShortcuts.Enabled=enabled;
            foreach(var box in boxes.Values)box.Enabled=enabled;
            clipboardToggle.Enabled=historyToggle.Enabled=rackToggle.Enabled=ocrToggle.Enabled=enabled;
            clipboardBox.Enabled=enabled && clipboardToggle.Checked;
            historyBox.Enabled=enabled && historyToggle.Checked;
            rackBox.Enabled=enabled && rackToggle.Checked;
            ocrBox.Enabled=enabled && ocrToggle.Checked;
            keyCaption.Text=enabled?"点右侧后可单按、双按或按住 Ctrl 点鼠标":"总开关已关闭，可在「快捷键」中开启";
            ReflectDelay(seconds,useDelay);
        }
        void CreateKeys(){
            var host=pages[2];
            Caption(host,"快捷键",2,3,145,36,u.Title,SnapUi.Ink);
            Caption(host,"快捷键总开关",187,3,119,36,u.Strong,SnapUi.Ink);
            shortcutsToggle=new Toggle(u){AccessibleName="快捷键总开关",Bounds=u.R(311,8,46,25),Checked=Shortcuts.Enabled};
            shortcutsToggle.CheckedChanged+=delegate{RefreshShortcutState();Changed();};
            host.Controls.Add(shortcutsToggle);
            Card(host,71,335,118,163,208,283);
            resetShortcuts=u.Button(host,"恢复默认","","normal",u.R(417,3,130,34),delegate{
                applying=true;
                try{
                    foreach(var b in Shortcuts.All)boxes[b.Id].Stop(b.Original);
                    key.Stop(Keys.Control|Keys.Alt|Keys.F8);clipboardBox.Stop(Keys.F3);clipboardToggle.Checked=true;SetAccess(new AccessKeys());DoubleAction(false);
                }finally{applying=false;}
                Changed();
            });
            Caption(host,"截图键在「通用设置」。总开关关闭时，快捷键暂停使用、变灰且不可修改。",9,43,540,27,u.Small,SnapUi.Muted);
            var defaults=new AccessKeys();
            clipboardBox=GlobalRow(host,"剪切板钉图",76,Keys.F3,out clipboardToggle);
            historyBox=GlobalRow(host,"历史截图",123,defaults.History,out historyToggle);
            rackBox=GlobalRow(host,"晾衣架",168,defaults.Rack,out rackToggle);
            ocrBox=GlobalRow(host,"只识别文字，不存图",213,defaults.Ocr,out ocrToggle);
            savedAccess=Access.Encode();
            Caption(host,"右侧开关可释放全局键。调出晾衣架前，请先在「钉图设置」打开「开启晾衣架」。",9,251,540,27,u.Small,SnapUi.Muted);
            Caption(host,"双击钉图",9,293,220,34,u.Strong,SnapUi.Ink);
            closePin=u.Button(host,"关闭钉图","","record",u.R(320,291,109,36),delegate{DoubleAction(false);});
            editPin=u.Button(host,"进入编辑","","normal",u.R(437,291,110,36),delegate{DoubleAction(true);});
            int y=340;
            var now=Shortcuts.Snapshot();
            foreach(bool pin in new[]{true,false}){
                Caption(host,pin?"钉图操作":"截图与编辑",9,y,540,36,u.Strong,SnapUi.Dark);
                y+=41;
                int start=y;
                foreach(var item in Shortcuts.All)if(item.Pin==pin){
                    var label=Caption(host,item.Label,9,y,285,33,u.Normal,SnapUi.Ink);
                    var box=new KeyBox(u,now[item.Id],label){Bounds=u.R(320,y,227,33),AccessibleName=item.Label+" 快捷键"};
                    box.Changed+=Changed;host.Controls.Add(box);boxes.Add(item.Id,box);y+=43;
                }
                Card(host,start-5,y-5);
            }
            host.AutoScrollMinSize=new Size(0,u.P(y+10));
            RefreshShortcutState();
        }
        void ChooseFolder(string folder){
            Folder=Path.GetFullPath(folder);path.Text=Folder;path.Select(path.TextLength,0);path.ScrollToCaret();Changed();
        }
        void PickFolder(){
            using(var d=new FolderBrowserDialog{Description="选好新位置并确定后，会把现有历史截图、分组和标注移入这里。",SelectedPath=Folder,ShowNewFolderButton=true}){
                if(d.ShowDialog(this)==DialogResult.OK)ChooseFolder(d.SelectedPath);
            }
        }
    }
}
