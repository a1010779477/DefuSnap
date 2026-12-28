using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class PinSettingsForm : SnapForm
    {
        readonly SnapUi u=new SnapUi(550,664);
        readonly PinShelf shelf;
        readonly SnapButton[] choices=new SnapButton[PinShelf.Styles.Length];
        readonly Slider offset,zoom,borderWidth;
        readonly SettingsForm.Toggle hints,link,rack,topmost,shadow,history,hide,border;
        readonly BorderColorButton borderColor;
        readonly SnapButton desktopButton,rackButton;
        internal bool PinTopmost {get{return topmost.Checked;}}
        internal bool ShowShadow {get{return shadow.Checked;}}
        internal PinBorder BorderOptions {get{return new PinBorder(border.Checked,borderColor.Choice.ToArgb()&0xffffff,borderWidth.Value);}}
        internal bool AddToHistory {get{return history.Checked;}}
        internal bool HideDuringCapture {get{return hide.Checked;}}
        internal bool PinToRack {get;private set;}
        internal bool ShowHints {get{return hints.Checked;}}
        internal bool LinkDrag {get{return link.Checked;}}
        internal bool RackEnabled {get{return rack.Checked;}}
        bool started,ended,resetting;
        internal event Func<bool> Changed;
        Action restore;
        void Remember(){
            // Restore the entire last committed state if a combined reset fails.
            bool onTop=PinTopmost,shadows=ShowShadow,save=AddToHistory,hidden=HideDuringCapture;
            var edges=BorderOptions;
            bool enabled=RackEnabled,toRack=PinToRack,show=ShowHints,linked=LinkDrag;
            int theme=style,top=TopOffset,percent=ScalePercent;
            restore=delegate{
                topmost.Checked=onTop;shadow.Checked=shadows;history.Checked=save;hide.Checked=hidden;
                border.Checked=edges.Enabled;borderColor.Choice=edges.Ink;borderWidth.Value=edges.Width;
                rack.Checked=enabled;Target(toRack);offset.Value=top;zoom.Value=percent;
                hints.Checked=show;link.Checked=linked;SelectStyle(theme);
            };
        }
        void Commit(object sender=null,EventArgs args=null){
            if(!started || ended || resetting || Changed==null)return;
            if(Changed()){Remember();return;}
            resetting=true;
            try{restore();}finally{resetting=false;}
            Preview();
        }
        int style;
        internal int StyleIndex {get{return style;}}
        internal int TopOffset {get{return offset.Value;}}
        internal int ScalePercent {get{return zoom.Value;}}
        SettingsForm.Toggle Switch(string caption,int x,int y,bool value){
            var toggle=new SettingsForm.Toggle(u){
                Checked=value,Bounds=u.R(x,y,46,25),BackColor=SnapUi.Surface,AccessibleName=caption
            };
            Controls.Add(toggle);
            return toggle;
        }
        internal PinSettingsForm(PinShelf shelf,int theme,int top,int percent,bool showHints=true,bool rackEnabled=false,
                                 bool pinTopmost=true,bool pinToRack=false,DesktopPinOptions options=null)
        {
            this.shelf=shelf;style=theme;
            Text="钉图设置 · 一得截图工具";
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.Manual;MinimizeBox=MaximizeBox=false;
            ShowInTaskbar=false;DoubleBuffered=true;BackColor=SnapUi.Background;
            ClientSize=u.R(0,0,550,664).Size;
            var work=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(work.Left+(work.Width-Width)/2,Math.Max(work.Top,work.Bottom-Height-u.P(24)));
            if(options==null)options=new DesktopPinOptions();
            topmost=Switch("全部钉图置顶",208,63,pinTopmost);
            shadow=Switch("显示钉图阴影",457,63,options.Shadow);
            history=Switch("钉图加入历史图组",208,99,options.AddToHistory);
            hide=Switch("截图时隐藏钉图",457,99,options.HideDuringCapture);
            border=Switch("显示钉图边框",208,138,options.Border.Enabled);
            borderColor=new BorderColorButton(u){Bounds=u.R(271,133,94,35),Choice=options.Border.Ink};
            borderWidth=new Slider(u,1,PinBorder.MaxWidth,options.Border.Width){Bounds=u.R(398,133,80,35),AccessibleName="边框粗细（像素）"};
            Controls.Add(borderColor);Controls.Add(borderWidth);
            border.CheckedChanged+=delegate{UpdateBorder();Commit();};
            borderColor.Click+=delegate{
                using(var picker=new ColorDialog{FullOpen=true,Color=borderColor.Choice}){
                    if(picker.ShowDialog(this)!=DialogResult.OK)return;
                    borderColor.Choice=picker.Color;
                    Commit();
                }
            };
            borderWidth.Changed+=delegate{Invalidate();if(!borderWidth.Capture)Commit();};
            borderWidth.MouseCaptureChanged+=delegate{if(!borderWidth.Capture)Commit();};
            UpdateBorder();
            desktopButton=u.Button(this,"桌面原位","","normal",u.R(283,178,107,34),delegate{Target(false);});
            rackButton=u.Button(this,"晾衣架","","normal",u.R(397,178,107,34),delegate{Target(true);});
            rack=Switch("开启晾衣架",457,244,rackEnabled);
            rack.CheckedChanged+=delegate{
                AppLog.Write(RackEnabled?"开启晾衣架预览":"关闭晾衣架预览");
                Target(RackEnabled);
                SwitchMode();
            };
            Target(pinToRack && rackEnabled);
            for(int i=0;i<choices.Length;i++){
                int n=i;
                choices[i]=u.Button(this,PinShelf.Styles[i],"",style==i?"record":"normal",u.R(22+i*102,304,97,38),delegate{SelectStyle(n);});
            }
            offset=new Slider(u,0,200,top){Bounds=u.R(124,370,309,41),AccessibleName="挂绳距屏幕顶部的偏移"};
            zoom=new Slider(u,55,180,percent){Bounds=u.R(124,437,309,41),AccessibleName="挂图大小百分比"};
            Controls.Add(offset);Controls.Add(zoom);
            offset.Changed+=delegate{Preview();if(!offset.Capture)Commit();};
            zoom.Changed+=delegate{Preview();if(!zoom.Capture)Commit();};
            offset.MouseCaptureChanged+=delegate{if(!offset.Capture)Commit();};
            zoom.MouseCaptureChanged+=delegate{if(!zoom.Capture)Commit();};
            topmost.CheckedChanged+=Commit;shadow.CheckedChanged+=Commit;
            history.CheckedChanged+=Commit;hide.CheckedChanged+=Commit;
            hints=Switch("显示功能提示区",208,504,showHints);
            hints.CheckedChanged+=delegate{Preview();Commit();};
            link=Switch("拖动钉图",457,504,shelf!=null && shelf.LinkDrag);
            link.CheckedChanged+=delegate{Preview();Commit();};
            u.Button(this,"恢复默认","","flat",u.R(22,602,103,40),delegate{
                resetting=true;
                topmost.Checked=shadow.Checked=history.Checked=true;hide.Checked=false;
                var defaults=new PinBorder();
                border.Checked=defaults.Enabled;borderColor.Choice=defaults.Ink;borderWidth.Value=defaults.Width;
                Target(false);rack.Checked=false;offset.Value=0;zoom.Value=100;hints.Checked=true;link.Checked=false;SelectStyle(0);
                resetting=false;Preview();Commit();
            });
            AcceptButton=CancelButton=u.Button(this,"关闭","","primary",u.R(383,602,145,40),Close);
            SwitchMode();
        }
        void UpdateBorder(){
            borderColor.Enabled=borderWidth.Enabled=border.Checked;
            Invalidate();
        }
        void Target(bool toRack){
            if(toRack && !RackEnabled){rack.Checked=true;return;}
            PinToRack=toRack;
            desktopButton.Highlight(!toRack);
            rackButton.Highlight(toRack);
            Invalidate();Commit();
        }
        void SwitchMode(){
            foreach(var c in choices)c.Visible=RackEnabled;
            offset.Visible=zoom.Visible=hints.Visible=link.Visible=RackEnabled;
            Preview();
        }
        void SelectStyle(int index){
            style=index;
            for(int i=0;i<choices.Length;i++)choices[i].Highlight(style==i);
            Preview();Commit();
        }
        protected override void OnShown(EventArgs e){base.OnShown(e);Remember();started=true;Preview();}
        void Preview(){
            Invalidate();
            if(!started||ended||resetting)return;
            if(!RackEnabled){shelf.EndPreview();return;}
            try{shelf.PreviewLayout(style,offset.Value,zoom.Value,hints.Checked,link.Checked);}
            catch(Exception ex){AppLog.Fault("晾衣架预览",ex);End();SnapPrompt.Show(this,"预览失败。"+ex.Message,"钉图预览");}
        }
        void End(){if(!ended && started){ended=true;shelf.EndPreview();}}
        protected override void OnFormClosed(FormClosedEventArgs e){End();base.OnFormClosed(e);}
        protected override void Dispose(bool d){if(d){End();u.Dispose();}base.Dispose(d);}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"钉图设置",u.Title,SnapUi.Ink,u.R(23,14,210,42));
            u.Text(g,RackEnabled?"实时预览  ·  请看主屏幕上方":"桌面钉图",u.Mid,SnapUi.Dark,u.R(241,17,286,37),ContentAlignment.MiddleRight);
            u.Box(g,u.R(22,53,506,167),11,SnapUi.Surface,SnapUi.Line);
            u.Text(g,topmost.AccessibleName,u.Strong,SnapUi.Ink,u.R(41,63,161,25));
            u.Text(g,shadow.AccessibleName,u.Strong,SnapUi.Ink,u.R(291,63,161,25));
            u.Text(g,history.AccessibleName,u.Strong,SnapUi.Ink,u.R(41,99,161,25));
            u.Text(g,hide.AccessibleName,u.Strong,SnapUi.Ink,u.R(291,99,161,25));
            u.Text(g,border.AccessibleName,u.Strong,SnapUi.Ink,u.R(41,138,161,25));
            u.Text(g,"粗细",u.Mid,border.Checked?SnapUi.Ink:SnapUi.Muted,u.R(369,133,33,35));
            u.Text(g,borderWidth.Value+" px",u.Mid,border.Checked?SnapUi.Dark:SnapUi.Muted,u.R(478,133,31,35),ContentAlignment.MiddleRight);
            using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(39),u.P(173),u.P(508),u.P(173));
            u.Text(g,"钉图去向",u.Strong,SnapUi.Ink,u.R(41,176,232,38));
            u.Box(g,u.R(22,229,506,57),11,SnapUi.Surface,SnapUi.Line);
            u.Text(g,rack.AccessibleName,u.Strong,SnapUi.Ink,u.R(41,234,154,22));
            u.Text(g,PinToRack?"新钉图直接挂上，关闭晾衣架会移除挂图。":RackEnabled?
                "新钉图留在桌面，关闭晾衣架只移除挂图。":"开启后默认挂图，也可在上方改选「桌面原位」。",
                u.Small,SnapUi.Muted,u.R(41,256,402,23));
            if(RackEnabled){
                u.Box(g,u.R(22,355,506,193),11,SnapUi.Surface,SnapUi.Line);
                using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(39),u.P(424),u.P(508),u.P(424));
                using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(39),u.P(489),u.P(508),u.P(489));
                u.Text(g,hints.AccessibleName,u.Strong,SnapUi.Ink,u.R(41,494,161,23));
                u.Text(g,"在挂图下方显示操作栏",u.Small,SnapUi.Muted,u.R(41,516,161,23));
                u.Text(g,link.AccessibleName,u.Strong,SnapUi.Ink,u.R(291,494,161,23));
                u.Text(g,LinkDrag?"拖出钉图，拖回挂图":"拖出保存到桌面，保留挂图",u.Small,SnapUi.Muted,u.R(291,516,161,23));
                u.Text(g,"晾绳高低",u.Strong,SnapUi.Ink,u.R(41,371,84,39));
                u.Text(g,"挂图大小",u.Strong,SnapUi.Ink,u.R(41,438,84,39));
                u.Text(g,offset.Value==0?"贴顶":"+"+offset.Value+" px",u.Strong,SnapUi.Dark,u.R(434,371,74,39),ContentAlignment.MiddleRight);
                u.Text(g,zoom.Value+"%",u.Strong,SnapUi.Dark,u.R(434,438,74,39),ContentAlignment.MiddleRight);
            }else{
                u.Text(g,"桌面钉图的用法",u.Strong,SnapUi.Ink,u.R(24,303,360,30));
                u.Box(g,u.R(22,345,506,203),11,SnapUi.Surface,SnapUi.Line);
                string[] titles={"移动与缩放","选字与加字","拖出图片","双击动作"};
                string[] help={"拖动空白处移位，拉四角或滚动滚轮缩放。",
                    "指向文字直接拖选，右键可加字。",
                    "按住 Ctrl 拖到文档或聊天窗口。",(Shortcuts.DoubleClickEdit?"双击编辑":"双击关闭")+"，可在「快捷键」中更改。"};
                for(int i=0;i<4;i++){
                    int y=351+48*i;
                    u.Text(g,titles[i],u.Strong,SnapUi.Dark,u.R(41,y,100,46));
                    u.Text(g,help[i],u.Mid,SnapUi.Ink,u.R(148,y,364,46));
                    if(i>0)using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(41),u.P(y),u.P(508),u.P(y));
                }
            }
            u.Glyph(g,"info",SnapUi.Symbol,u.P(32),u.P(572),16);
            string note=shelf!=null && shelf.StackPins && !PinToRack
                ?"桌面钉图将重叠。要放回原位，请先关闭「重叠钉图」。"
                :"修改后自动保存并启用钉图。";
            u.Text(g,note,u.Mid,SnapUi.Muted,u.R(49,555,482,33));
        }
        sealed class BorderColorButton : SnapButton {
            Color choice;
            internal BorderColorButton(SnapUi ui):base(ui,"边框颜色","","normal"){}
            internal Color Choice {
                get{return choice;}
                set{choice=value;AccessibleName=Text+" #"+(choice.ToArgb()&0xffffff).ToString("X6");Invalidate();}
            }
            protected override void DrawContent(Graphics g,Color ink,bool rail,bool selected){
                U.Box(g,U.R(8,9,17,17),4,choice,SnapUi.Muted);
                U.Text(g,Text,U.Mid,ink,U.R(31,0,60,35));
            }
        }
        sealed class Slider : Control {
            readonly SnapUi u;
            readonly SnapHover hover;
            readonly int min,max;
            int value;
            internal event Action Changed;
            internal Slider(SnapUi ui,int lo,int hi,int start){
                u=ui;min=lo;max=hi;hover=new SnapHover(this);
                BackColor=SnapUi.Surface;Cursor=Cursors.Hand;DoubleBuffered=true;TabStop=true;
                SetStyle(ControlStyles.Selectable,true);
                AccessibleRole=AccessibleRole.Slider;
                Value=start;
            }
            int Pad {get{return u.P(12);}}
            internal int Value{
                get{return value;}
                set{
                    value=Math.Max(min,Math.Min(value,max));if(this.value==value)return;
                    this.value=value;Invalidate();if(Changed!=null)Changed();
                }
            }
            void SetAt(int x){Value=min+(int)Math.Round((x-Pad)*(double)(max-min)/Math.Max(1,Width-2*Pad));}
            protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){Focus();Capture=true;SetAt(e.X);}}
            protected override void OnMouseMove(MouseEventArgs e){if(Capture && e.Button==MouseButtons.Left)SetAt(e.X);}
            protected override void OnMouseUp(MouseEventArgs e){if(e.Button==MouseButtons.Left && Capture){SetAt(e.X);Capture=false;}}
            protected override void OnMouseWheel(MouseEventArgs e){Value+=Math.Sign(e.Delta)*(max-min<=10?1:5);}
            protected override bool IsInputKey(Keys k){return k==Keys.Left || k==Keys.Right || k==Keys.Up || k==Keys.Down || base.IsInputKey(k);}
            protected override void OnKeyDown(KeyEventArgs e){
                if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Down)Value--;
                if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Up)Value++;
                if(e.KeyCode==Keys.Home)Value=min;if(e.KeyCode==Keys.End)Value=max;
            }
            protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
            protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
            protected override void OnPaint(PaintEventArgs e){
                int x=Pad+(int)Math.Round((Width-2*Pad)*(double)(Value-min)/(max-min));
                u.DrawSlider(e.Graphics,Width,Height/2,x,Pad,hover.Value,Focused&&ShowFocusCues);
            }
        }
    }
}
