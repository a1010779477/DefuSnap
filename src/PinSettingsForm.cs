using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    internal sealed class PinSettingsForm : Form
    {
        readonly SnapUi u=new SnapUi(550,532);
        readonly PinShelf shelf;
        readonly SnapButton[] choices=new SnapButton[PinShelf.Styles.Length];
        readonly Slider offset,zoom;
        readonly SettingsForm.Toggle hints,rack;
        internal bool ShowHints {get{return hints.Checked;}}
        internal bool RackEnabled {get{return rack.Checked;}}
        bool started,ended;
        int style;
        internal int StyleIndex {get{return style;}}
        internal int TopOffset {get{return offset.Value;}}
        internal int ScalePercent {get{return zoom.Value;}}
        internal PinSettingsForm(PinShelf shelf,int theme,int top,int percent,bool showHints=true,bool rackEnabled=false)
        {
            this.shelf=shelf;style=theme;
            Text="页面钉设置 · 德芙截图工具";
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.Manual;MinimizeBox=MaximizeBox=false;
            ShowInTaskbar=false;DoubleBuffered=true;BackColor=SnapUi.Background;
            ClientSize=u.R(0,0,550,532).Size;
            var work=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(work.Left+(work.Width-Width)/2,Math.Max(work.Top,work.Bottom-Height-u.P(24)));
            rack=new SettingsForm.Toggle(u){
                Checked=rackEnabled,Bounds=u.R(457,107,46,25),BackColor=Color.White,AccessibleName="开启晾衣架"
            };
            rack.CheckedChanged+=delegate{AppLog.Write(RackEnabled?"开启晾衣架预览":"关闭晾衣架预览");SwitchMode();};
            Controls.Add(rack);
            for(int i=0;i<choices.Length;i++){
                int n=i;
                choices[i]=u.Button(this,PinShelf.Styles[i],"",style==i?"record":"normal",u.R(22+i*102,170,97,38),delegate{SelectStyle(n);});
            }
            offset=new Slider(u,0,200,top){Bounds=u.R(124,236,309,41),AccessibleName="挂绳距屏幕顶部的偏移"};
            zoom=new Slider(u,55,180,percent){Bounds=u.R(124,303,309,41),AccessibleName="挂图大小百分比"};
            Controls.Add(offset);Controls.Add(zoom);
            offset.Changed+=Preview;zoom.Changed+=Preview;
            hints=new SettingsForm.Toggle(u){
                Checked=showHints,Bounds=u.R(457,370,46,25),BackColor=Color.White,
                AccessibleName="显示功能提示区"
            };
            hints.CheckedChanged+=delegate{Preview();};
            Controls.Add(hints);
            u.Button(this,"恢复默认","","flat",u.R(22,469,103,40),delegate{
                rack.Checked=false;offset.Value=0;zoom.Value=100;hints.Checked=true;SelectStyle(0);
            });
            CancelButton=u.Button(this,"取消","","normal",u.R(277,469,93,40),delegate{DialogResult=DialogResult.Cancel;});
            AcceptButton=u.Button(this,"应用到设置","","primary",u.R(383,469,145,40),delegate{DialogResult=DialogResult.OK;});
            SwitchMode();
        }
        void SwitchMode(){
            foreach(var c in choices)c.Visible=RackEnabled;
            offset.Visible=zoom.Visible=hints.Visible=RackEnabled;
            Preview();
        }
        void SelectStyle(int index){
            style=index;
            for(int i=0;i<choices.Length;i++)choices[i].Highlight(style==i);
            Preview();
        }
        protected override void OnShown(EventArgs e){base.OnShown(e);started=true;Preview();}
        void Preview(){
            Invalidate();
            if(!started||ended)return;
            if(!RackEnabled){shelf.EndPreview();return;}
            try{shelf.PreviewLayout(style,offset.Value,zoom.Value,hints.Checked);}
            catch(Exception ex){AppLog.Fault("晾衣架预览",ex);End();MessageBox.Show(this,"预览失败。"+ex.Message,"页面钉预览");}
        }
        void End(){if(!ended && started){ended=true;shelf.EndPreview();}}
        protected override void OnFormClosed(FormClosedEventArgs e){End();base.OnFormClosed(e);}
        protected override void Dispose(bool d){if(d){End();u.Dispose();}base.Dispose(d);}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"页面钉设置",u.Title,SnapUi.Ink,u.R(23,14,210,42));
            u.Text(g,RackEnabled?"实时预览  ·  请看主屏幕上方":"桌面置顶",u.Mid,SnapUi.Dark,u.R(241,17,286,37),ContentAlignment.MiddleRight);
            u.Text(g,"截图时点图钉，图片按选区原大小留在原处，并保持置顶。",u.Mid,SnapUi.Muted,u.R(24,50,504,26));
            u.Box(g,u.R(22,88,506,64),11,Color.White,SnapUi.Line);
            u.Text(g,"开启晾衣架",u.Strong,SnapUi.Ink,u.R(41,94,154,24));
            u.Text(g,"可将钉图挂到屏幕上方，历史批量钉图会直接挂入。",u.Small,SnapUi.Muted,u.R(41,118,402,24));
            if(RackEnabled){
                u.Box(g,u.R(22,221,506,193),11,Color.White,SnapUi.Line);
                using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(39),u.P(290),u.P(508),u.P(290));
                using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(39),u.P(355),u.P(508),u.P(355));
                u.Text(g,"显示功能提示区",u.Strong,SnapUi.Ink,u.R(41,363,122,39));
                u.Text(g,"在挂图下方显示编辑、拖出和复制说明",u.Small,SnapUi.Muted,u.R(163,363,283,39));
                u.Text(g,"晾绳高低",u.Strong,SnapUi.Ink,u.R(41,237,84,39));
                u.Text(g,"挂图大小",u.Strong,SnapUi.Ink,u.R(41,304,84,39));
                u.Text(g,offset.Value==0?"贴顶":"+"+offset.Value+" px",u.Strong,SnapUi.Dark,u.R(434,237,74,39),ContentAlignment.MiddleRight);
                u.Text(g,zoom.Value+"%",u.Strong,SnapUi.Dark,u.R(434,304,74,39),ContentAlignment.MiddleRight);
            }else{
                u.Text(g,"桌面钉图的用法",u.Strong,SnapUi.Ink,u.R(24,169,360,30));
                u.Box(g,u.R(22,211,506,203),11,Color.White,SnapUi.Line);
                string[] titles={"移动与缩放","编辑与保存","拖出图片","关闭钉图"};
                string[] help={"直接拖动可移位，拉四角或滚动滚轮可缩放。",
                    "双击编辑，移入图片可复制、另存或关闭。",
                    "按住 Ctrl 拖到文档或聊天窗口。","右键可关闭单张或全部，历史记录会保留。"};
                for(int i=0;i<4;i++){
                    int y=217+48*i;
                    u.Text(g,titles[i],u.Strong,SnapUi.Dark,u.R(41,y,100,46));
                    u.Text(g,help[i],u.Mid,SnapUi.Ink,u.R(148,y,364,46));
                    if(i>0)using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(41),u.P(y),u.P(508),u.P(y));
                }
            }
            u.Text(g,"应用后，请返回主页面点「保存设置」。",u.Mid,SnapUi.Muted,u.R(24,421,510,33));
        }
        sealed class Slider : Control {
            readonly SnapUi u;
            readonly int min,max;
            int value;
            internal event Action Changed;
            internal Slider(SnapUi ui,int lo,int hi,int start){
                u=ui;min=lo;max=hi;
                BackColor=Color.White;Cursor=Cursors.Hand;DoubleBuffered=true;TabStop=true;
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
            protected override void OnMouseWheel(MouseEventArgs e){Value+=Math.Sign(e.Delta)*5;}
            protected override bool IsInputKey(Keys k){return k==Keys.Left || k==Keys.Right || k==Keys.Up || k==Keys.Down || base.IsInputKey(k);}
            protected override void OnKeyDown(KeyEventArgs e){
                if(e.KeyCode==Keys.Left||e.KeyCode==Keys.Down)Value--;
                if(e.KeyCode==Keys.Right||e.KeyCode==Keys.Up)Value++;
                if(e.KeyCode==Keys.Home)Value=min;if(e.KeyCode==Keys.End)Value=max;
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                int y=Height/2,x=Pad+(int)Math.Round((Width-2*Pad)*(double)(Value-min)/(max-min)),r=u.P(8);
                using(var pen=new Pen(SnapUi.Line,u.P(5))){
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    g.DrawLine(pen,Pad,y,Width-Pad,y);
                    pen.Color=SnapUi.Accent;if(x>Pad)g.DrawLine(pen,Pad,y,x,y);
                }
                if(Focused)using(var brush=new SolidBrush(SnapUi.Mint))g.FillEllipse(brush,x-Pad,y-Pad,2*Pad,2*Pad);
                g.FillEllipse(Brushes.White,x-r,y-r,2*r,2*r);
                using(var pen=new Pen(SnapUi.Accent,u.P(3)))g.DrawEllipse(pen,x-r,y-r,r*2,r*2);
            }
        }
    }
}
