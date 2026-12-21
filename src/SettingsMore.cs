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
        internal bool PinTopmost=true, PinToRack;
        internal bool StackPins {get{return stackToggle!=null && stackToggle.Checked;}}
        internal bool BallEnabled {get{return ballToggle!=null && ballToggle.Checked;}}
        internal int BallTransparency {get{return fade.Value;}}
        internal event Action LogsRequested,ResetBallRequested;
        internal event Action<int> TransparencyPreview,PinTransparencyPreview;
        internal Keys ActiveClipboardKey{get{return pinToggle.Checked && clipboardToggle.Checked?clipboardBox.Value:Keys.None;}}
        internal static string DefaultFolder{get{return HistoryStore.DefaultFolder;}}
        bool savedBall,savedRack,savedText,editDouble;
        int hdr;
        string savedFolder,savedExtra;
        SnapButton textManual,textAuto,closePin,editPin;
        readonly SnapButton[] hdrChoices=new SnapButton[3];
        Toggle ballToggle,stackToggle,clipboardToggle;
        KeyBox clipboardBox;
        TextBox path;
        TrackBar fade,pinFade;
        readonly Dictionary<string,KeyBox> boxes=new Dictionary<string,KeyBox>();
        KeyBox RecordingBox{
            get{if(key!=null&&key.Recording)return key;if(clipboardBox!=null && clipboardBox.Recording)return clipboardBox;foreach(var b in boxes.Values)if(b.Recording)return b;return null;}
        }
        internal Dictionary<string,Keys> Bindings{
            get{var map=Shortcuts.Defaults();foreach(var entry in boxes)map[entry.Key]=entry.Value.Value;return map;}
        }
        internal string Extra{get{return (PinTopmost?"1":"0")+"|"+(PinToRack?"1":"0")+"|"+BallTransparency+"|"+hdr+"|"+(editDouble?"1":"0")+"|"+Shortcuts.Encode(Bindings)+"|"+(StackPins?"1":"0")+"|"+new DesktopPinOptions(clipboardBox.Value,clipboardToggle.Checked,pinFade.Value).Encode();}}
        bool MoreDirty {get{return savedBall!=BallEnabled || savedRack!=Rack || savedText!=AutoText || !string.Equals(savedFolder,Folder,StringComparison.OrdinalIgnoreCase) || (savedExtra!=null && savedExtra!=Extra);}}
        void SaveMoreState(){savedBall=BallEnabled;savedRack=Rack;savedText=AutoText;savedFolder=Folder;savedExtra=Extra;}
        internal void ConfigureMore(string location,bool copy,bool ball,bool rack,bool top=true,bool toRack=false,int alpha=0,int mode=0,bool stack=false,DesktopPinOptions desktop=null){
            if(desktop==null)desktop=new DesktopPinOptions();
            clipboardBox.Stop(desktop.Key);clipboardToggle.Checked=desktop.Enabled;pinFade.Value=desktop.Transparency;
            Folder=location;path.Text=location;path.Select(0,0);
            Rack=rack;PinTopmost=top;PinToRack=toRack;ballToggle.Checked=ball;stackToggle.Checked=stack;
            fade.Value=Math.Max(0,Math.Min(100,alpha));
            SelectOCR(copy);SelectHDR(mode);DoubleAction(Shortcuts.DoubleClickEdit);
            SaveMoreState();UpdateState();
        }
        void SelectOCR(bool copy){AutoText=copy;textManual.Highlight(!copy);textAuto.Highlight(copy);Changed();}
        void SelectHDR(int mode){hdr=Math.Max(0,Math.Min(2,mode));for(int i=0;i<3;i++)hdrChoices[i].Highlight(hdr==i);Changed();}
        void DoubleAction(bool edit){editDouble=edit;editPin.Highlight(edit);closePin.Highlight(!edit);Changed();}
        void CreateMore(Panel storage){
            var screen=pages[1];Header(screen,"截图与识别");
            Card(screen,44,193,118);
            Row(screen,54,"文字识别","从悬浮球识别时不保存图片",354);
            textManual=u.Button(screen,"逐字选择","","record",u.R(354,63,107,37),delegate{SelectOCR(false);});
            textAuto=u.Button(screen,"直接复制","","normal",u.R(470,63,105,37),delegate{SelectOCR(true);});
            Row(screen,128,"HDR 防过曝","按显示器单独处理",273);
            string[] modes={"智能适配","强制开启","关闭"};
            for(int i=0;i<3;i++){int j=i;hdrChoices[i]=u.Button(screen,modes[i],"","normal",u.R(273+103*i,138,97,37),delegate{SelectHDR(j);});}
            Note(screen,"开启 HDR 的屏幕会尝试转换为适合分享的普通图片。设备不支持时沿用常规截图。",207);
            Caption(screen,"选区操作",9,267,500,25,u.Strong,SnapUi.Dark);
            Caption(screen,"单击选中窗口，或按住左键框选。少框了一块，点选区外的目标位置即可扩展。",9,300,569,27,u.Mid,SnapUi.Muted);
            Caption(screen,"在比例栏选择异形截图，保存 PNG 可保留轮廓外的透明区域。",9,333,569,28,u.Mid,SnapUi.Muted);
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
            Note(pin,"0% 完全可见，100% 完全透明。贴图透明度只影响桌面显示，不改变原图。",395);
            Folder=savedFolder=DefaultFolder;
            Caption(storage,"历史截图保存路径",14,134,228,31,u.Strong,SnapUi.Ink);
            path=new TextBox{ReadOnly=true,Font=u.Mid,BackColor=SnapUi.Background,ForeColor=SnapUi.Ink,AccessibleName="历史截图保存路径",Text=Folder,Bounds=u.R(9,177,565,33)};
            storage.Controls.Add(path);
            u.FrameInput(path,u.R(12,173,562,32));
            u.Button(storage,"更改路径","folder","normal",u.R(470,131,105,35),PickFolder);
            u.Button(storage,"恢复默认","","flat",u.R(359,131,100,35),delegate{ChooseFolder(DefaultFolder);});
            Caption(storage,"保存设置时自动迁移历史、分组和标注，目标目录同名图片会自动编号。",14,211,554,26,u.Small,SnapUi.Muted);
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
            slider.ValueChanged+=delegate{amount.Text=slider.Value+"%";preview(slider.Value);Changed();};
            return slider;
        }
        // Retain the native TrackBar input, accessibility and value mapping.
        // Use its own thumb rectangle so painted and draggable positions agree.
        sealed class TransparencyTrack : TrackBar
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
                BackColor=Color.White;Cursor=Cursors.Hand;TickStyle=TickStyle.None;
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
        void CreateKeys(){
            var host=pages[2];
            Header(host,"快捷键");
            Card(host,71,200,148);
            u.Button(host,"恢复默认","","normal",u.R(417,3,130,34),delegate{
                foreach(var b in Shortcuts.All)boxes[b.Id].Stop(b.Original);
                key.Stop(Keys.Control|Keys.Alt|Keys.F8);clipboardBox.Stop(Keys.F3);clipboardToggle.Checked=true;DoubleAction(false);
            });
            Caption(host,"全局截图键在「通用设置」。单击按键框录入，保存设置后生效。",9,43,540,27,u.Small,SnapUi.Muted);
            Caption(host,"剪切板钉图",9,77,213,34,u.Strong,SnapUi.Ink);
            clipboardBox=new KeyBox(u,Keys.F3){Bounds=u.R(246,76,226,36),AccessibleName="剪切板钉图全局快捷键"};
            clipboardBox.Changed+=Changed;host.Controls.Add(clipboardBox);
            clipboardToggle=new Toggle(u){AccessibleName="启用剪切板钉图快捷键",Bounds=u.R(500,81,46,25),Checked=true};
            clipboardToggle.CheckedChanged+=delegate{clipboardBox.Enabled=clipboardToggle.Checked;Changed();};
            host.Controls.Add(clipboardToggle);
            Caption(host,"需启用钉图。按键将文字或图片钉到桌面，关闭右侧开关可释放全局键。",9,115,540,27,u.Small,SnapUi.Muted);
            Caption(host,"双击钉图",9,160,220,34,u.Strong,SnapUi.Ink);
            closePin=u.Button(host,"关闭钉图","","record",u.R(320,158,109,36),delegate{DoubleAction(false);});
            editPin=u.Button(host,"进入编辑","","normal",u.R(437,158,110,36),delegate{DoubleAction(true);});
            int y=205;
            var now=Shortcuts.Snapshot();
            foreach(bool pin in new[]{true,false}){
                Caption(host,pin?"钉图操作":"截图与编辑",9,y,540,36,u.Strong,SnapUi.Dark);
                y+=41;
                int start=y;
                foreach(var item in Shortcuts.All)if(item.Pin==pin){
                    Caption(host,item.Label,9,y,285,33,u.Normal,SnapUi.Ink);
                    var box=new KeyBox(u,now[item.Id]){Bounds=u.R(320,y,227,33),AccessibleName=item.Label+" 快捷键"};
                    box.Changed+=Changed;host.Controls.Add(box);boxes.Add(item.Id,box);y+=43;
                }
                Card(host,start-5,y-5);
            }
            host.AutoScrollMinSize=new Size(0,u.P(y+10));
        }
        void ChooseFolder(string folder){
            Folder=Path.GetFullPath(folder);path.Text=Folder;path.Select(path.TextLength,0);path.ScrollToCaret();Changed();
        }
        void PickFolder(){
            using(var d=new FolderBrowserDialog{Description="选择新位置。点「保存设置」后会把现有历史截图、分组和标注移入这里。",SelectedPath=Folder,ShowNewFolderButton=true}){
                if(d.ShowDialog(this)==DialogResult.OK)ChooseFolder(d.SelectedPath);
            }
        }
    }
}
