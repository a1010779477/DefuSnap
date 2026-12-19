using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DefuSnap
{
    // Preview is independent of the persisted settings. Keeping the window near
    // the bottom of the display leaves the top of the screen available.
    internal sealed class PinSettingsForm : Form
    {
        readonly SnapUi u=new SnapUi(550,429);
        readonly PinShelf shelf;
        readonly SnapButton[] choices=new SnapButton[PinShelf.Styles.Length];
        readonly Slider offset,zoom;
        readonly SettingsForm.Toggle hints;
        internal bool ShowHints {get{return hints.Checked;}}
        bool started,ended;
        int style;
        internal int StyleIndex {get{return style;}}
        internal int TopOffset {get{return offset.Value;}}
        internal int ScalePercent {get{return zoom.Value;}}
        internal PinSettingsForm(PinShelf shelf,int theme,int top,int percent,bool showHints=true)
        {
            this.shelf=shelf;style=theme;
            Text="页面钉设置 · 德芙截图工具";
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.Manual;MinimizeBox=MaximizeBox=false;
            ShowInTaskbar=false;DoubleBuffered=true;BackColor=SnapUi.Background;
            ClientSize=u.R(0,0,550,429).Size;
            var work=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(work.Left+(work.Width-Width)/2,Math.Max(work.Top,work.Bottom-Height-u.P(30)));
            for(int i=0;i<choices.Length;i++){
                int n=i;
                choices[i]=u.Button(this,PinShelf.Styles[i],"",style==i?"record":"normal",u.R(22+i*102,68,97,38),delegate{SelectStyle(n);});
            }
            offset=new Slider(u,0,200,top){Bounds=u.R(124,134,309,41),AccessibleName="挂绳距屏幕顶部的偏移"};
            zoom=new Slider(u,55,180,percent){Bounds=u.R(124,201,309,41),AccessibleName="挂图大小百分比"};
            Controls.Add(offset);Controls.Add(zoom);
            offset.Changed+=Preview;zoom.Changed+=Preview;
            hints=new SettingsForm.Toggle(u){
                Checked=showHints,Bounds=u.R(457,268,46,25),BackColor=Color.White,
                AccessibleName="显示功能提示区"
            };
            hints.CheckedChanged+=delegate{Preview();};
            Controls.Add(hints);
            u.Button(this,"恢复默认","","flat",u.R(22,367,103,40),delegate{
                offset.Value=0;zoom.Value=100;hints.Checked=true;SelectStyle(0);
            });
            CancelButton=u.Button(this,"取消","","normal",u.R(277,367,93,40),delegate{DialogResult=DialogResult.Cancel;});
            AcceptButton=u.Button(this,"应用到设置","","primary",u.R(383,367,145,40),delegate{DialogResult=DialogResult.OK;});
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
            try{shelf.PreviewLayout(style,offset.Value,zoom.Value,hints.Checked);}
            catch(Exception ex){End();MessageBox.Show(this,"预览失败。"+ex.Message,"页面钉预览");}
        }
        void End(){if(!ended && started){ended=true;shelf.EndPreview();}}
        protected override void OnFormClosed(FormClosedEventArgs e){End();base.OnFormClosed(e);}
        protected override void Dispose(bool d){if(d){End();u.Dispose();}base.Dispose(d);}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            u.Text(g,"页面钉设置",u.Title,SnapUi.Ink,u.R(23,14,210,42));
            u.Text(g,"实时预览  ·  请看主屏幕上方",u.Mid,SnapUi.Dark,u.R(241,17,286,37),ContentAlignment.MiddleRight);
            u.Box(g,u.R(22,119,506,193),11,Color.White,SnapUi.Line);
            using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(39),u.P(188),u.P(508),u.P(188));
            using(var p=new Pen(SnapUi.Line))g.DrawLine(p,u.P(39),u.P(253),u.P(508),u.P(253));
            u.Text(g,"显示功能提示区",u.Strong,SnapUi.Ink,u.R(41,261,122,39));
            u.Text(g,"在挂图下方显示编辑、拖出和复制说明",u.Small,SnapUi.Muted,u.R(163,261,283,39));
            u.Text(g,"晾绳高低",u.Strong,SnapUi.Ink,u.R(41,135,84,39));
            u.Text(g,"挂图大小",u.Strong,SnapUi.Ink,u.R(41,202,84,39));
            u.Text(g,offset.Value==0?"贴顶":"+"+offset.Value+" px",u.Strong,SnapUi.Dark,u.R(434,135,74,39),ContentAlignment.MiddleRight);
            u.Text(g,zoom.Value+"%",u.Strong,SnapUi.Dark,u.R(434,202,74,39),ContentAlignment.MiddleRight);
            u.Text(g,"应用后，请在主页面开启「页面钉」并点「保存设置」。",u.Mid,SnapUi.Muted,u.R(24,319,510,33));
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
